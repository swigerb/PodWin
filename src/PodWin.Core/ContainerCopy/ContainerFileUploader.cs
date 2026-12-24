using System.Diagnostics;
using System.Runtime.Versioning;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Writes the TAR of a copy into a container. It never walks the source again: it opens each file of the plan and finds
/// out whether it is still the file that the person saw. A different file, a link in its place, a file that grew or
/// shrank, or one that can't be read ends the copy, so that what reaches the container is what the review showed. A
/// file that a cloud service keeps is opened again the way Windows opens it, so that Windows downloads what is only
/// online, and it has to be the same file.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ContainerUploadWriter
{
    private static readonly long progressInterval = Stopwatch.Frequency / 10;

    public static Task WriteAsync(
        ContainerUploadPlan plan, Stream output, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken) =>
        WriteAsync(plan, output, progress, cloudReader: null, cancellationToken);

    /// <param name="cloudReader">How a file that a cloud service keeps is opened to be read. Null opens it the way Windows does.</param>
    /// <param name="sending">
    /// Told the path of each file that has data, just before its header goes out, and null once everything of the file went
    /// out. When the copy ends in between, the container has the file cut off, or nothing of it: its extractor replaces a
    /// file when it reads the header, and it keeps what arrived when the stream stops.
    /// </param>
    internal static async Task WriteAsync(
        ContainerUploadPlan plan, Stream output, IProgress<ContainerCopyProgress>? progress, CloudReader? cloudReader,
        CancellationToken cancellationToken, Action<string?>? sending = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(output);
        var buffer = new byte[81_920];
        long bytes = 0;
        var files = 0;
        var lastReport = Stopwatch.GetTimestamp();

        foreach (var entry in plan.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsFolder)
            {
                await output.WriteAsync(
                    TarHeaderWriter.Entry(entry.Name, true, 0, entry.ModifiedUnixSeconds), cancellationToken).ConfigureAwait(false);
                continue;
            }

            using var handle = OpenPlanned(plan.PathOf(entry), entry, cloudReader, out var info);
            // The file is open and checked before its header is written, so nothing is sent for a file that changed.
            // A file without data can't be cut off, so only a file with data is told.
            if (entry.Size > 0)
                sending?.Invoke(entry.Name);
            await output.WriteAsync(
                TarHeaderWriter.Entry(entry.Name, false, entry.Size, info.ModifiedUnixSeconds), cancellationToken).ConfigureAwait(false);
            await using var source = new FileStream(handle, FileAccess.Read, 81_920, isAsync: false);
            var remaining = entry.Size;
            while (remaining > 0)
            {
                var count = await ReadAsync(source, buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken)
                    .ConfigureAwait(false);
                // A file that ends before its planned size has shrunk.
                if (count == 0)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                remaining -= count;
                bytes += count;
                if (Stopwatch.GetTimestamp() - lastReport >= progressInterval)
                {
                    lastReport = Stopwatch.GetTimestamp();
                    progress?.Report(new ContainerCopyProgress(bytes, files, plan.TotalBytes));
                }
            }

            // A file that goes on after its planned size has grown.
            if (await ReadAsync(source, buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) != 0)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
            var padding = TarHeaderWriter.PaddingFor(entry.Size);
            if (padding > 0)
                await output.WriteAsync(new byte[padding], cancellationToken).ConfigureAwait(false);
            if (entry.Size > 0)
                sending?.Invoke(null);
            files++;
        }

        await output.WriteAsync(TarHeaderWriter.EndMarker(), cancellationToken).ConfigureAwait(false);
        progress?.Report(new ContainerCopyProgress(bytes, files, plan.TotalBytes));
    }

    private static Microsoft.Win32.SafeHandles.SafeFileHandle OpenPlanned(
        string path, ContainerUploadEntry entry, CloudReader? cloudReader, out SourceInfo info)
    {
        Microsoft.Win32.SafeHandles.SafeFileHandle handle;
        try
        {
            handle = LocalSources.Open(path, forRead: true, cloudReader, out info);
        }
        catch (ContainerUploadRefusedException exception) when (exception.Reason == ContainerUploadRefusal.SourceMissing)
        {
            // It was there when the plan was made.
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
        }

        if (info.IsFolder || info.Identity != entry.Identity || info.Size != entry.Size)
        {
            handle.Dispose();
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
        }
        return handle;
    }

    // Only a failure to read the source is a refusal. A failure to write is the process's, and the caller decides.
    private static async ValueTask<int> ReadAsync(FileStream source, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            return await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceUnreadable);
        }
    }
}

/// <param name="LinuxFolder">An absolute folder of the container that exists. Its files with the same names are replaced.</param>
public sealed record ContainerUploadRequest(
    RuntimeSession Session,
    string ContainerId,
    string LinuxFolder,
    ContainerUploadPlan Plan,
    RuntimeCapabilityContext Capabilities);

/// <param name="PartialCopyMayRemain">The container may already hold some of the files: the copy started and did not complete.</param>
/// <param name="IncompleteEntry">
/// The path of the file whose data may not have reached the container whole, from the top-level name down, or null. The
/// container's extractor replaces a file as soon as it reads its header and keeps what arrived of it, so a copy that
/// stops in the middle of a file can leave a cut-off file under the name of a complete one.
/// </param>
public sealed record ContainerUploadResult(
    ContainerCopyStatus Status,
    ContainerUploadRefusal? Refusal = null,
    int Files = 0,
    int Folders = 0,
    long Bytes = 0,
    bool PartialCopyMayRemain = false,
    string? IncompleteEntry = null);

/// <summary>
/// Copies one file or folder from this PC into a folder of a container. The plan was made once, and the review showed
/// it. Files with the same names in the container are replaced, because WSLc can't ask.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerFileUploader(
    IContainerCopyProcess process, PodWinStorageGuard? storage = null, ContainerUploadLimits? limits = null)
{
    private readonly PodWinStorageGuard storageGuard = storage ?? PodWinStorageGuard.None;

    /// <summary>Walks the source once. Throws <see cref="ContainerUploadRefusedException"/> with the reason when it can't be copied.</summary>
    public Task<ContainerUploadPlan> PlanAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.Run(() => ContainerUploadPlanner.Plan(sourcePath, storageGuard, limits, cancellationToken), cancellationToken);

    public async Task<ContainerUploadResult> UploadAsync(
        ContainerUploadRequest request, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var plan = request.Plan;
        // The arguments are built first: a folder or an ID that is not valid is a mistake of the caller, never a copy.
        var arguments = ContainerCopyCommandBuilder.BuildToContainer(
            request.Session, request.ContainerId, request.LinuxFolder, request.Capabilities);
        // The storage rule is checked again here, because the plan may be older than a change of the folder.
        if (storageGuard.IsInsideOrHolds(plan.SourcePath))
            return new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.PodWinStorage);
        // With the folder of the container in front of it, the longest name has to be one Linux path. WSLc would only fail later.
        var folder = ContainerCopyCommandBuilder.NormalizeLinuxPath(request.LinuxFolder, allowRoot: true).TrimEnd('/');
        if (System.Text.Encoding.UTF8.GetByteCount(folder) + 1 + plan.LongestNameBytes > ContainerCopyCommandBuilder.MaxLinuxPathBytes)
            return new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.NameNotRepresentable);

        var started = false;
        string? unfinished = null;
        try
        {
            var result = await process.RunAsync(
                arguments,
                new ContainerCopyStreams(WriteInput: (stream, token) =>
                    // Files can only be in the container once a byte was handed to WSLc. A source that changes before
                    // the first header is written has sent nothing.
                    ContainerUploadWriter.WriteAsync(
                        plan, new FirstWriteStream(stream, () => started = true), progress, cloudReader: null, token,
                        entry => unfinished = entry)),
                cancellationToken).ConfigureAwait(false);

            // WSLc that stopped reading early did not take the whole TAR, whatever its exit code says.
            if (result.ExitCode == 0 && !result.InputEndedEarly)
                return new ContainerUploadResult(ContainerCopyStatus.Completed, null, plan.FileCount, plan.FolderCount, plan.TotalBytes);
            var status = result.Failure switch
            {
                ContainerCopyProcessFailure.PathNotFound => ContainerCopyStatus.PathNotFound,
                ContainerCopyProcessFailure.ContainerNotFound => ContainerCopyStatus.ContainerNotFound,
                _ => ContainerCopyStatus.Failed
            };
            // The engine answers a folder or a container that is not there before it takes any file.
            var failed = started && status == ContainerCopyStatus.Failed;
            return new ContainerUploadResult(
                status, PartialCopyMayRemain: failed, IncompleteEntry: failed ? unfinished : null);
        }
        catch (OperationCanceledException)
        {
            return new ContainerUploadResult(
                ContainerCopyStatus.Canceled, PartialCopyMayRemain: started, IncompleteEntry: started ? unfinished : null);
        }
        catch (ContainerUploadRefusedException exception)
        {
            return new ContainerUploadResult(
                ContainerCopyStatus.Refused, exception.Reason, PartialCopyMayRemain: started,
                IncompleteEntry: started ? unfinished : null);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or TimeoutException or
                System.ComponentModel.Win32Exception)
        {
            return new ContainerUploadResult(
                ContainerCopyStatus.Failed, PartialCopyMayRemain: started, IncompleteEntry: started ? unfinished : null);
        }
    }
}

/// <summary>
/// The copies of this PC and a container, for the parts of PodWin that can't use the Windows-only classes. The
/// implementation is <see cref="WindowsContainerFileCopier"/>.
/// </summary>
public interface IContainerFileCopier
{
    Task<ContainerDownloadResult> DownloadAsync(
        ContainerDownloadRequest request,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken);

    Task<ContainerUploadPlan> PlanUploadAsync(string sourcePath, CancellationToken cancellationToken);

    /// <summary>What the drive of the folder for a copy out can do, so that the review says it before the person confirms.</summary>
    Task<ContainerCopyTarget> InspectTargetAsync(string targetFolder, CancellationToken cancellationToken);

    Task<ContainerUploadResult> UploadAsync(
        ContainerUploadRequest request, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsContainerFileCopier(
    IContainerCopyProcess process, ContainerCopyDisk? disk = null, PodWinStorageGuard? storage = null)
    : IContainerFileCopier
{
    private readonly ContainerFileDownloader downloader = new(process, disk, storage);
    private readonly ContainerFileUploader uploader = new(process, storage);

    public Task<ContainerDownloadResult> DownloadAsync(
        ContainerDownloadRequest request,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken) =>
        downloader.DownloadAsync(request, resolveClash, progress, cancellationToken);

    public Task<ContainerUploadPlan> PlanUploadAsync(string sourcePath, CancellationToken cancellationToken) =>
        uploader.PlanAsync(sourcePath, cancellationToken);

    public Task<ContainerCopyTarget> InspectTargetAsync(string targetFolder, CancellationToken cancellationToken) =>
        downloader.InspectTargetAsync(targetFolder, cancellationToken);

    public Task<ContainerUploadResult> UploadAsync(
        ContainerUploadRequest request, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken) =>
        uploader.UploadAsync(request, progress, cancellationToken);
}
