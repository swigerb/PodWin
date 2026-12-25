using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// The TAR of a copy into a container, packed into a private file on this PC before WSLc starts, because WSLc needs a
/// file as its standard input (see <see cref="ContainerCopyInput"/>). The file is made in a private folder of the current
/// user (<see cref="PrivateRunEnvironmentFiles"/> has the rules) and is deleted by Windows when the last handle to it
/// closes, so that it goes in every outcome, also when PodWin ends without a chance to clean up. PodWin holds the file open
/// for writing from its creation until <see cref="Dispose"/>, so that nobody else can write to it, and gives WSLc a second
/// handle that can only read. The archive also knows where each file lies in the TAR, so that the bytes that WSLc has taken
/// can be told as files and as the file that can be cut off.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ContainerUploadArchive : IDisposable
{
    internal const string NamePrefix = "copy-";
    internal const string NameSuffix = ".tar";
    private const int bufferBytes = 81_920;

    private readonly FileStream owner;
    private readonly ContainerUploadLayout layout;
    private readonly long totalBytes;
    private int disposed;

    private ContainerUploadArchive(
        FileStream owner, SafeFileHandle handle, ContainerUploadLayout layout, long totalBytes, string filePath)
    {
        this.owner = owner;
        this.layout = layout;
        this.totalBytes = totalBytes;
        Handle = handle;
        Length = layout.Length;
        FilePath = filePath;
    }

    /// <summary>The file for WSLc: complete, read-only, synchronous and standing at its start.</summary>
    public SafeFileHandle Handle { get; }

    /// <summary>The length of the file in bytes.</summary>
    public long Length { get; }

    public string FilePath { get; }

    /// <summary>
    /// The exact length of the TAR that the plan makes, known before anything is written: the header of each entry, the data
    /// of each file with the padding that fills its last block, and the two blocks that end a TAR.
    /// </summary>
    public static long LengthOf(ContainerUploadPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        long length = TarHeaderWriter.EndMarker().Length;
        foreach (var entry in plan.Entries)
        {
            length += TarHeaderWriter.Entry(entry.Name, entry.IsFolder, entry.IsFolder ? 0 : entry.Size, entry.ModifiedUnixSeconds).Length;
            if (!entry.IsFolder)
                length += entry.Size + TarHeaderWriter.PaddingFor(entry.Size);
        }
        return length;
    }

    /// <summary>
    /// Packs the plan into a new private file in the folder, which is made when it is not there. Nothing is sent to WSLc by
    /// it, so every way it can end has sent nothing. It throws <see cref="ContainerUploadRefusedException"/> for a source that
    /// changed or can't be read, for a drive that would keep less than PodWin's limit free after the file and the same amount
    /// again in the container (<see cref="ContainerUploadRefusal.NotEnoughSpace"/>, checked before anything is written), and for a file that can't
    /// be created or written (<see cref="ContainerUploadRefusal.TemporaryFileFailed"/>, or the same reason for a full
    /// disk). A cancel ends it with an <see cref="OperationCanceledException"/>. The file is gone when it throws.
    /// </summary>
    /// <param name="progress">Told how much is packed, with <see cref="ContainerCopyProgress.Preparing"/> set.</param>
    public static async Task<ContainerUploadArchive> CreateAsync(
        ContainerUploadPlan plan, string folder, ContainerCopyDisk disk, IProgress<ContainerCopyProgress>? progress,
        CloudReader? cloudReader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(disk);
        cancellationToken.ThrowIfCancellationRequested();
        var length = LengthOf(plan);
        FileStream? owner = null;
        SafeFileHandle? handle = null;
        var created = false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A current-user identity is required.");
            var root = PrivateFolder(folder, user);
            // The container stores the files as well, on the virtual disk of the session. That disk grows on the same drive, so
            // the copy needs its size twice: once for the TAR and once more while WSLc unpacks it.
            if (disk.FreeBytes(root) - 2 * length < ContainerCopyLimits.DefaultMinFreeBytes)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.NotEnoughSpace);

            var path = Path.Combine(root, NamePrefix + Guid.NewGuid().ToString("N") + NameSuffix);
            // CreateNew never opens an existing file. Windows deletes the file when the last handle closes, and nobody can open
            // it for writing meanwhile.
            owner = new FileInfo(path).Create(
                FileMode.CreateNew, FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete,
                FileShare.Read | FileShare.Delete, bufferBytes, FileOptions.DeleteOnClose,
                PrivateRunEnvironmentFiles.PrivateFileSecurity(user));
            var layout = new ContainerUploadLayout();
            var writer = disk.OpenArchiveWriter(owner);
            await ContainerUploadWriter.WriteAsync(plan, writer, progress, cloudReader, cancellationToken, layout).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (layout.Length != length)
                throw new IOException("The temporary file does not have the length that its plan gives.");

            // A synchronous handle: the position of the file is shared with WSLc only then, and the position says how much it took.
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var archive = new ContainerUploadArchive(owner, handle, layout, plan.TotalBytes, path);
            created = true;
            return archive;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ContainerUploadRefusedException(IsDiskFull(exception)
                ? ContainerUploadRefusal.NotEnoughSpace
                : ContainerUploadRefusal.TemporaryFileFailed);
        }
        finally
        {
            if (!created)
            {
                handle?.Dispose();
                CloseQuietly(owner);
            }
        }
    }

    /// <summary>What a copy has done when WSLc has taken this many bytes of the file: the bytes of file data, the complete files, and the total.</summary>
    public ContainerCopyProgress ProgressAt(long taken) => layout.ProgressAt(taken, totalBytes);

    /// <summary>The name of the file whose data WSLc can have cut off when it stopped at this many bytes, or null. See <see cref="ContainerUploadLayout.UnfinishedAt"/>.</summary>
    public string? UnfinishedAt(long taken) => layout.UnfinishedAt(taken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        Handle.Dispose();
        CloseQuietly(owner);
    }

    private static string PrivateFolder(string folder, SecurityIdentifier user)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            throw new IOException("The folder for private files is not available.");
        string root;
        try
        {
            root = Path.GetFullPath(folder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            throw new IOException("The folder for private files is not available.", exception);
        }

        PrivateRunEnvironmentFiles.EnsurePrivateDirectory(root, user);
        return root;
    }

    // A failure to flush what is left in the buffer must not replace the failure that is being reported, and the handle closes anyway.
    private static void CloseQuietly(FileStream? file)
    {
        try
        {
            file?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL.
    private static bool IsDiskFull(Exception exception) =>
        NativeFiles.ErrorOf(exception) is NativeFiles.ErrorDiskFull or NativeFiles.ErrorHandleDiskFull;
}
