using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>Which file a path names: the drive and the file's own number on it. Two names for one file share it.</summary>
internal readonly record struct SourceIdentity(ulong Volume, ulong FileIdLow, ulong FileIdHigh)
{
    /// <summary>False when the file system gives no file number, as some network shares don't. Such a number says nothing.</summary>
    public bool IsKnown => FileIdLow != 0 || FileIdHigh != 0;

    /// <summary>True when both name the same file, or when one of them can't say which file it is.</summary>
    public bool SameFileAs(SourceIdentity other) => !IsKnown || !other.IsKnown || this == other;
}

/// <param name="OnlineOnly">A file that a cloud service keeps and that is not on this PC yet. Reading it makes Windows download it.</param>
internal sealed record SourceInfo(
    bool IsFolder, long Size, long ModifiedUnixSeconds, SourceIdentity Identity, bool OnlineOnly = false);

/// <summary>
/// Opens a file that a cloud service keeps (OneDrive, for one) so that its content can be read: by its name, following
/// the reparse point, because that is what makes Windows get the content from the service. A test replaces it, because
/// no cloud service runs there.
/// </summary>
internal delegate SafeFileHandle CloudReader(string path);

/// <summary>
/// Opens something on this PC for a copy into a container. It opens the name itself and never follows a link, then asks
/// the open handle what it is, so that what is checked is what is read. A link, a device or a file on another PC is
/// refused with a fixed reason. A file or folder that a cloud service keeps is a normal file or folder for a person, so
/// it is allowed: it is recognized by its reparse tag, and no other tag is.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LocalSources
{
    private const uint fileTypeDisk = 1;
    private const uint driveRemote = 4;

    /// <summary>
    /// Opens a file for reading, so that nobody can write to it while it is read, or a folder or file only to ask about it.
    /// </summary>
    public static SafeFileHandle Open(string path, bool forRead, out SourceInfo info) =>
        Open(path, forRead, null, out info);

    /// <summary>
    /// A file that a cloud service keeps is first opened as the reparse point that it is, for the checks. To be read it is
    /// opened again by <paramref name="cloudReader"/>, and that must be the same file: a file that was swapped between the
    /// two opens, for a link to another file for example, has another number.
    /// </summary>
    public static SafeFileHandle Open(string path, bool forRead, CloudReader? cloudReader, out SourceInfo info)
    {
        var flags = NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint |
            (forRead ? NativeFiles.FlagSequentialScan : 0);
        var handle = NativeFiles.Open(
            path, forRead ? NativeFiles.GenericRead : NativeFiles.FileReadAttributes, forRead ? NativeFiles.ShareRead : NativeFiles.ShareAll,
            NativeFiles.OpenExisting, flags, out var error);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw Refused(error);
        }

        try
        {
            var facts = Describe(handle);
            var current = facts;
            if (forRead && facts.IsCloud && !facts.IsDirectory)
            {
                handle.Dispose();
                handle = (cloudReader ?? OpenFollowing)(path);
                current = Describe(handle);
                if (current.IsDirectory || !current.Identity.SameFileAs(facts.Identity))
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
            }

            info = new SourceInfo(
                current.IsDirectory, current.Size, current.ModifiedUnixSeconds, current.Identity,
                OnlineOnly: !facts.IsDirectory && facts.IsOnlineOnly);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>True when the path is on a network drive or a UNC share. PodWin copies from the drives of this PC only.</summary>
    public static bool IsOnAnotherPc(string fullPath)
    {
        // A UNC path is another PC whatever its server answers, so no request goes to the network to find out.
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) &&
            (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                !fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) && !fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)))
            return true;
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
            return true;
        return GetDriveTypeW(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar) == driveRemote;
    }

    private static SafeFileHandle OpenFollowing(string path)
    {
        var handle = NativeFiles.Open(
            path, NativeFiles.GenericRead, NativeFiles.ShareRead, NativeFiles.OpenExisting, NativeFiles.FlagSequentialScan, out var error);
        if (!handle.IsInvalid)
            return handle;
        handle.Dispose();
        throw Refused(error);
    }

    // What the open handle says, and a refusal for what PodWin never copies.
    private static FileFacts Describe(SafeFileHandle handle)
    {
        if (GetFileType(handle) != fileTypeDisk)
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceSpecialFile);
        FileFacts facts;
        try
        {
            facts = NativeFiles.Query(handle);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceUnreadable);
        }

        // A cloud placeholder is a reparse point too, and it is the only kind that PodWin accepts.
        if (facts.IsLink)
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceIsLink);
        if ((facts.Attributes & NativeFiles.AttributeDevice) != 0)
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceSpecialFile);
        return facts;
    }

    private static ContainerUploadRefusedException Refused(int error) => new(
        error is NativeFiles.ErrorFileNotFound or NativeFiles.ErrorPathNotFound
            ? ContainerUploadRefusal.SourceMissing
            : ContainerUploadRefusal.SourceUnreadable);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDriveTypeW(string root);
}
