using System.Runtime.Versioning;

namespace PodWin.Core.ContainerCopy;

public enum ContainerCopyClashChoice
{
    /// <summary>Keeps the file that is there and gives the new one a number. This is the default.</summary>
    KeepBoth,

    /// <summary>Replaces the file that is there. Offered only for a single file.</summary>
    Replace,

    Cancel
}

/// <summary>A name in the chosen folder that the copy would take.</summary>
/// <param name="CanReplace">True only when both are single files and the one there is not a link.</param>
public sealed record ContainerCopyClash(string Name, bool ExistingIsFolder, bool NewIsFolder, bool CanReplace);

public enum ContainerCopyStatus
{
    Completed,
    Canceled,

    /// <summary>PodWin did not keep what the container sent, or did not start. The reason is in the result.</summary>
    Refused,

    /// <summary>The container has nothing at that path.</summary>
    PathNotFound,

    /// <summary>The container does not exist any more.</summary>
    ContainerNotFound,

    /// <summary>WSLc or the disk failed.</summary>
    Failed
}

/// <param name="TargetFolder">The folder that the person chose, as an absolute path of this PC.</param>
public sealed record ContainerDownloadRequest(
    RuntimeSession Session,
    string ContainerId,
    string LinuxPath,
    string TargetFolder,
    ContainerCopyLimits Limits,
    RuntimeCapabilityContext Capabilities);

/// <summary>What a copy from a container did. It carries counts and fixed reasons, never a name from the container.</summary>
/// <param name="FinalPath">Where the copied item is, after a completed copy.</param>
/// <param name="MarksMissing">The files that could not get the mark of the web, for example on a FAT drive.</param>
/// <param name="Cleanup">Whether the staging folder is gone. When it is not, its path is in it.</param>
public sealed record ContainerDownloadResult(
    ContainerCopyStatus Status,
    ContainerCopyRefusal? Refusal = null,
    string? FinalPath = null,
    bool KeptBoth = false,
    bool Replaced = false,
    int Files = 0,
    int Folders = 0,
    long Bytes = 0,
    int MarksMissing = 0,
    ContainerCopyCleanup? Cleanup = null);

/// <summary>
/// Copies one file or folder out of a container into a folder of this PC. The container is untrusted: its TAR is read
/// into a private folder inside the chosen one, checked entry by entry, and only after the process has ended with
/// success is the result renamed to its place. Nothing is overwritten without asking. In every outcome the private
/// folder is removed, and the chosen folder is the way it was unless the copy completed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerFileDownloader(
    IContainerCopyProcess process, ContainerCopyDisk? disk = null, PodWinStorageGuard? storage = null)
{
    private readonly ContainerCopyDisk copyDisk = disk ?? ContainerCopyDisk.Real;
    private readonly PodWinStorageGuard storageGuard = storage ?? PodWinStorageGuard.None;

    public async Task<ContainerDownloadResult> DownloadAsync(
        ContainerDownloadRequest request,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(resolveClash);
        var limits = request.Limits;
        // The arguments are built first: a path or an ID that is not valid is a mistake of the caller, never a copy.
        var arguments = ContainerCopyCommandBuilder.BuildFromContainer(
            request.Session, request.ContainerId, request.LinuxPath, request.Capabilities);
        var top = ContainerCopyCommandBuilder.TopLevelName(
            ContainerCopyCommandBuilder.NormalizeLinuxPath(request.LinuxPath, allowRoot: false));

        if (Precheck(request, top, limits) is { } refusal)
            return new ContainerDownloadResult(ContainerCopyStatus.Refused, refusal);

        var target = Path.GetFullPath(request.TargetFolder);
        StagingFolder? staging = null;
        try
        {
            staging = StagingFolder.Create(target);
            return await RunAsync(
                arguments, staging, target, top, limits, resolveClash, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Canceled), staging).ConfigureAwait(false);
        }
        catch (ContainerCopyRefusedException exception)
        {
            return await FinishAsync(
                new ContainerDownloadResult(ContainerCopyStatus.Refused, exception.Reason), staging).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or TimeoutException or
                System.ComponentModel.Win32Exception)
        {
            return await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Failed), staging).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Anything else is a bug or the environment. The caller hears about it, and the folder is still left as it was.
            await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Failed), staging).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<ContainerDownloadResult> RunAsync(
        IReadOnlyList<string> arguments,
        StagingFolder staging,
        string target,
        string top,
        ContainerCopyLimits limits,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken)
    {
        var extractor = new ContainerDownloadExtractor(staging.Path, top, limits, copyDisk, progress);
        ExtractedDownload? extracted = null;
        ContainerCopyRefusedException? endedEarly = null;
        var result = await process.RunAsync(
            arguments,
            new ContainerCopyStreams(ReadOutput: async (stream, token) =>
            {
                try
                {
                    extracted = await extractor.ExtractAsync(stream, token).ConfigureAwait(false);
                }
                catch (ContainerCopyRefusedException exception) when (
                    extractor.StreamEnded &&
                    exception.Reason is ContainerCopyRefusal.NoEndMarker or ContainerCopyRefusal.TarTruncated)
                {
                    // The stream just ended. A failed WSLc looks like this, so its exit code decides, below.
                    endedEarly = exception;
                }
            }),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            var status = result.Failure switch
            {
                ContainerCopyProcessFailure.PathNotFound => ContainerCopyStatus.PathNotFound,
                ContainerCopyProcessFailure.ContainerNotFound => ContainerCopyStatus.ContainerNotFound,
                _ => ContainerCopyStatus.Failed
            };
            return await FinishAsync(new ContainerDownloadResult(status), staging).ConfigureAwait(false);
        }

        // An exit code of 0 with a stream that is not a whole TAR is not a copy. WSLc also exits with 0 when a prompt
        // is declined, with nothing on standard output.
        if (endedEarly is not null)
            throw endedEarly;
        if (extracted is null)
            throw new ContainerCopyRefusedException(ContainerCopyRefusal.NoEntries);

        var commit = await DownloadCommit.CommitAsync(
            Path.Combine(staging.Path, extracted.TopLevelName), target, extracted.TopLevelName, extracted.IsFolder,
            limits.MaxPathLength, resolveClash, cancellationToken).ConfigureAwait(false);
        var done = commit.Moved
            ? new ContainerDownloadResult(
                ContainerCopyStatus.Completed, null, commit.FinalPath, commit.KeptBoth, commit.Replaced,
                extracted.Files, extracted.Folders, extracted.Bytes, extracted.MarksMissing)
            : new ContainerDownloadResult(ContainerCopyStatus.Canceled);
        return await FinishAsync(done, staging).ConfigureAwait(false);
    }

    private async Task<ContainerDownloadResult> FinishAsync(ContainerDownloadResult result, StagingFolder? staging)
    {
        if (staging is null)
            return result with { Cleanup = ContainerCopyCleanup.Done };
        return result with { Cleanup = await staging.DeleteAsync(copyDisk.DeleteFolder).ConfigureAwait(false) };
    }

    private ContainerCopyRefusal? Precheck(ContainerDownloadRequest request, string top, ContainerCopyLimits limits)
    {
        // The name is known before anything starts, so a name that Windows can't store never wakes a session.
        if (ContainerCopyNames.CheckComponent(top, limits.MaxComponentLength) is { } nameRefusal)
            return nameRefusal;
        if (string.IsNullOrWhiteSpace(request.TargetFolder) || !Path.IsPathFullyQualified(request.TargetFolder))
            return ContainerCopyRefusal.TargetMissing;
        string target;
        try
        {
            target = Path.GetFullPath(request.TargetFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ContainerCopyRefusal.TargetMissing;
        }
        if (!Directory.Exists(target))
            return ContainerCopyRefusal.TargetMissing;
        if (storageGuard.IsInside(target))
            return ContainerCopyRefusal.TargetInPodWinStorage;
        if (target.Length + 1 + top.Length > limits.MaxPathLength)
            return ContainerCopyRefusal.PathTooLong;
        long free;
        try
        {
            free = copyDisk.FreeBytes(target);
        }
        catch (IOException)
        {
            return ContainerCopyRefusal.TargetMissing;
        }
        return free < limits.MinFreeBytes ? ContainerCopyRefusal.NotEnoughSpace : null;
    }
}

/// <param name="Moved">False when the person declined to keep both and declined to replace.</param>
internal sealed record DownloadCommitResult(bool Moved, string? FinalPath, bool KeptBoth, bool Replaced, bool AccessRestored);

/// <summary>The last step: a rename on the same drive. A name that exists is never overwritten without asking.</summary>
[SupportedOSPlatform("windows")]
internal static class DownloadCommit
{
    private const int maxNumber = 9999;

    public static async Task<DownloadCommitResult> CommitAsync(
        string stagedItem,
        string targetFolder,
        string name,
        bool isFolder,
        int maxPathLength,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        CancellationToken cancellationToken)
    {
        var destination = Path.Combine(targetFolder, name);
        var keptBoth = false;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Exists(destination))
            {
                if (TryMove(stagedItem, destination, isFolder))
                    return Moved(destination, isFolder, keptBoth, replaced: false);
                continue;
            }

            if (keptBoth)
            {
                // Somebody took the number meanwhile. The person already chose to keep both, so take the next one.
                destination = NextFreeName(targetFolder, name, isFolder, maxPathLength);
                continue;
            }

            var existingIsFolder = IsFolder(destination);
            var canReplace = !isFolder && !existingIsFolder && !IsReparsePoint(destination);
            var choice = await resolveClash(
                new ContainerCopyClash(name, existingIsFolder, isFolder, canReplace), cancellationToken).ConfigureAwait(false);
            switch (choice)
            {
                case ContainerCopyClashChoice.KeepBoth:
                    keptBoth = true;
                    destination = NextFreeName(targetFolder, name, isFolder, maxPathLength);
                    break;
                case ContainerCopyClashChoice.Replace when canReplace:
                    File.Move(stagedItem, destination, overwrite: true);
                    return Moved(destination, isFolder, keptBoth: false, replaced: true);
                default:
                    return new DownloadCommitResult(false, null, false, false, false);
            }
        }

        throw new IOException("The name in the chosen folder kept changing.");
    }

    private static DownloadCommitResult Moved(string destination, bool isFolder, bool keptBoth, bool replaced) =>
        new(true, destination, keptBoth, replaced, InheritedAccess.TryRestore(destination, isFolder));

    private static bool TryMove(string staged, string destination, bool isFolder)
    {
        try
        {
            if (isFolder)
                Directory.Move(staged, destination);
            else
                File.Move(staged, destination, overwrite: false);
            return true;
        }
        catch (IOException) when (Exists(destination))
        {
            return false;
        }
    }

    internal static string NextFreeName(string folder, string name, bool isFolder, int maxPathLength)
    {
        var extension = isFolder ? "" : Path.GetExtension(name);
        var stem = name[..^extension.Length];
        // A name like .bashrc is all extension. Keep it whole and number it after it.
        if (stem.Length == 0)
        {
            stem = name;
            extension = "";
        }

        for (var number = 2; number <= maxNumber; number++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({number}){extension}");
            if (candidate.Length <= maxPathLength && !Exists(candidate))
                return candidate;
        }
        throw new IOException("No free name was found in the chosen folder.");
    }

    // A link that points nowhere still holds its name, so existence is read from the attributes of the name itself.
    internal static bool Exists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static bool IsFolder(string path) => (File.GetAttributes(path) & FileAttributes.Directory) != 0;

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
