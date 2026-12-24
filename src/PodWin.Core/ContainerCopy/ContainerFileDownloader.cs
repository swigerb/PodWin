using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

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
/// <param name="CanReplace">
/// True only when both are single files, the one there is not a link, and the name that is there is the name that the copy
/// would take. A name that only matches a short name of another file, such as REPORT~1.PDF, can't be replaced.
/// </param>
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
/// <param name="ReviewedCanMarkFiles">
/// What the review told the person about the drive of the folder: true when it kept quiet, because the drive keeps the
/// mark of the web, and false when it warned that the drive can't. Null when no review came first. A drive that can't
/// keep the mark although the review kept quiet is not what the person confirmed, so the copy is refused before it starts.
/// </param>
public sealed record ContainerDownloadRequest(
    RuntimeSession Session,
    string ContainerId,
    string LinuxPath,
    string TargetFolder,
    ContainerCopyLimits Limits,
    RuntimeCapabilityContext Capabilities,
    bool? ReviewedCanMarkFiles = null);

/// <param name="CanMarkFiles">False when the drive of the folder can't keep the mark of the web, as a FAT or exFAT drive can't.</param>
public sealed record ContainerCopyTarget(bool CanMarkFiles);

/// <summary>What a copy from a container did. It carries counts and fixed reasons, never a name from the container.</summary>
/// <param name="FinalPath">Where the copied item is, after a completed copy.</param>
/// <param name="MarksMissing">The files that could not get the mark of the web, for example on a FAT drive.</param>
/// <param name="AccessNotRestored">
/// True when the copied item could not take the permissions of the folder it landed in, although the drive keeps access
/// lists, so it still has the private list of the staging folder: only the user and the system can open it. A drive that
/// keeps none has nothing to reset, and this is false.
/// </param>
/// <param name="Started">
/// True once WSLc ran. A refusal before that is about the folder or the name that the person chose, not about what a
/// container sent, and nothing was asked of the container.
/// </param>
/// <param name="Cleanup">Whether the staging folder is gone. When it is not, its path is in it. Null when there was none.</param>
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
    bool AccessNotRestored = false,
    bool Started = false,
    ContainerCopyCleanup? Cleanup = null);

/// <summary>
/// Copies one file or folder out of a container into a folder of this PC. The container is untrusted: its TAR is read
/// into a private folder inside the chosen one, checked entry by entry, and only after the process has ended with
/// success is the result renamed to its place. Nothing is overwritten without asking. In every outcome the private
/// folder is removed, and the chosen folder is the way it was unless the copy completed.
/// </summary>
/// <remarks>
/// The chosen folder and the private folder are held open from the first check until the copy has ended. A folder
/// that is exchanged meanwhile ends the copy, and nothing is written outside the folders that PodWin holds.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ContainerFileDownloader(
    IContainerCopyProcess process, ContainerCopyDisk? disk = null, PodWinStorageGuard? storage = null)
{
    private readonly ContainerCopyDisk copyDisk = disk ?? ContainerCopyDisk.Real;
    private readonly PodWinStorageGuard storageGuard = storage ?? PodWinStorageGuard.None;

    /// <summary>
    /// What the drive of the chosen folder can do for a copy, so that the review can say it before the person confirms.
    /// It only reads the drive. A folder that can't be read says nothing here: the copy itself reports it.
    /// </summary>
    public Task<ContainerCopyTarget> InspectTargetAsync(string targetFolder, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                var text = Path.GetFullPath(targetFolder);
                using var folder = PinnedFolder.OpenResolved(text);
                return new ContainerCopyTarget(copyDisk.CanMark(folder, text));
            }
            catch (Exception exception) when (
                exception is PinnedFolderException or IOException or UnauthorizedAccessException or ArgumentException or
                    NotSupportedException)
            {
                return new ContainerCopyTarget(CanMarkFiles: true);
            }
        }, cancellationToken);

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

        PinnedFolder? target = null;
        StagingFolder? staging = null;
        var started = false;
        try
        {
            if (Precheck(request, top, limits, out target) is { } refusal)
                return new ContainerDownloadResult(ContainerCopyStatus.Refused, refusal);

            var targetText = Path.GetFullPath(request.TargetFolder);
            // The review told the person whether this drive keeps the mark of the web. A drive that can't, when the review
            // kept quiet about it, is not what was confirmed, so nothing is asked of WSLc and no folder is made.
            var canMarkFiles = copyDisk.CanMark(target!, targetText);
            if (request.ReviewedCanMarkFiles == true && !canMarkFiles)
                return new ContainerDownloadResult(ContainerCopyStatus.Refused, ContainerCopyRefusal.DriveChangedSinceReview);
            staging = StagingFolder.Create(target!, targetText);
            return await RunAsync(
                arguments, staging, target!, targetText, top, limits, canMarkFiles, resolveClash, progress, () => started = true,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Canceled), staging, started).ConfigureAwait(false);
        }
        catch (ContainerCopyRefusedException exception)
        {
            return await FinishAsync(
                new ContainerDownloadResult(ContainerCopyStatus.Refused, exception.Reason), staging, started).ConfigureAwait(false);
        }
        catch (PinnedFolderException)
        {
            // A folder was exchanged or moved while the copy ran, or something was put into PodWin's temporary folder.
            return await FinishAsync(
                new ContainerDownloadResult(ContainerCopyStatus.Refused, ContainerCopyRefusal.FolderChanged), staging, started)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or TimeoutException or
                System.ComponentModel.Win32Exception)
        {
            return await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Failed), staging, started).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Anything else is a bug or the environment. The folder is still removed. When it can't be, the person has
            // to hear where it is, because nothing else will say so. Otherwise the caller hears about the failure.
            var failed = await FinishAsync(new ContainerDownloadResult(ContainerCopyStatus.Failed), staging, started).ConfigureAwait(false);
            if (failed.Cleanup is { Succeeded: false })
                return failed;
            throw;
        }
        finally
        {
            staging?.Dispose();
            target?.Dispose();
        }
    }

    private async Task<ContainerDownloadResult> RunAsync(
        IReadOnlyList<string> arguments,
        StagingFolder staging,
        PinnedFolder target,
        string targetText,
        string top,
        ContainerCopyLimits limits,
        bool canMarkFiles,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        Action markStarted,
        CancellationToken cancellationToken)
    {
        var extractor = new ContainerDownloadExtractor(staging, top, limits, copyDisk, canMarkFiles, progress);
        ExtractedDownload? extracted = null;
        ContainerCopyRefusedException? endedEarly = null;
        // From here on WSLc runs, and a refusal is about what came out of it or about what happened meanwhile.
        markStarted();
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
            return await FinishAsync(new ContainerDownloadResult(status), staging, started: true).ConfigureAwait(false);
        }

        // An exit code of 0 with a stream that is not a whole TAR is not a copy. WSLc also exits with 0 when a prompt
        // is declined, with nothing on standard output.
        if (endedEarly is not null)
            throw endedEarly;
        if (extracted is null)
            throw new ContainerCopyRefusedException(ContainerCopyRefusal.NoEntries);

        // What moves is exactly what PodWin created: the finished tree holds nothing else and no link, and the folders
        // that it is moved between are still the ones that PodWin holds.
        extractor.VerifyTree();
        target.EnsureUnchanged();
        var commit = await DownloadCommit.CommitAsync(
            staging, target, targetText, extracted, limits.MaxPathLength, copyDisk.RestoreAccess, resolveClash, cancellationToken)
            .ConfigureAwait(false);
        var done = commit.Moved
            ? new ContainerDownloadResult(
                ContainerCopyStatus.Completed, null, commit.FinalPath, commit.KeptBoth, commit.Replaced,
                extracted.Files, extracted.Folders, extracted.Bytes, extracted.MarksMissing,
                AccessNotRestored: !commit.AccessRestored && copyDisk.KeepsAccessLists(target))
            : new ContainerDownloadResult(ContainerCopyStatus.Canceled);
        return await FinishAsync(done, staging, started: true).ConfigureAwait(false);
    }

    // The result carries whether WSLc started. When there was no staging folder, nothing was made and nothing is
    // said about removing it.
    private async Task<ContainerDownloadResult> FinishAsync(ContainerDownloadResult result, StagingFolder? staging, bool started)
    {
        result = result with { Started = started };
        if (staging is null)
            return result;
        return result with { Cleanup = await staging.RemoveAsync(copyDisk).ConfigureAwait(false) };
    }

    // Holds the chosen folder open and checks it. A refusal never leaves it held.
    private ContainerCopyRefusal? Precheck(
        ContainerDownloadRequest request, string top, ContainerCopyLimits limits, out PinnedFolder? target)
    {
        target = null;
        // The name is known before anything starts, so a name that Windows can't store never wakes a session.
        if (ContainerCopyNames.CheckComponent(top, limits.MaxComponentLength) is { } nameRefusal)
            return nameRefusal;
        if (string.IsNullOrWhiteSpace(request.TargetFolder) || !Path.IsPathFullyQualified(request.TargetFolder))
            return ContainerCopyRefusal.TargetMissing;
        string text;
        try
        {
            text = Path.GetFullPath(request.TargetFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ContainerCopyRefusal.TargetMissing;
        }

        PinnedFolder pin;
        try
        {
            pin = PinnedFolder.OpenResolved(text);
        }
        catch (Exception exception) when (
            exception is PinnedFolderException or IOException or UnauthorizedAccessException)
        {
            return ContainerCopyRefusal.TargetMissing;
        }

        ContainerCopyRefusal? refusal;
        try
        {
            refusal = CheckTarget(pin, text, top, limits);
        }
        catch
        {
            pin.Dispose();
            throw;
        }

        if (refusal is not null)
        {
            pin.Dispose();
            return refusal;
        }
        target = pin;
        return null;
    }

    private ContainerCopyRefusal? CheckTarget(PinnedFolder pin, string text, string top, ContainerCopyLimits limits)
    {
        // The folder that is held is the one that counts, whatever the path says: links and short names are resolved.
        if (storageGuard.IsInside(NativeFiles.ToDisplayPath(pin.FinalPath)))
            return ContainerCopyRefusal.TargetInPodWinStorage;
        if (text.Length + 1 + top.Length > limits.MaxPathLength)
            return ContainerCopyRefusal.PathTooLong;
        long free;
        try
        {
            free = copyDisk.FreeBytes(text);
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

/// <summary>
/// The last step: a rename on the same drive, by the handle of the staged item into the folder that PodWin holds. A
/// name that exists is never overwritten without asking.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DownloadCommit
{
    private const int maxNumber = 9999;

    public static async Task<DownloadCommitResult> CommitAsync(
        StagingFolder staging,
        PinnedFolder target,
        string targetText,
        ExtractedDownload item,
        int maxPathLength,
        Func<string, bool, bool> restoreAccess,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        CancellationToken cancellationToken)
    {
        var name = item.TopLevelName;
        using var staged = StagedItem.Open(staging.Pin, item);
        var destinationName = name;
        var keptBoth = false;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = await RenameAsync(staged.Handle, target, destinationName, replace: false, cancellationToken)
                .ConfigureAwait(false);
            if (error == 0)
                return Moved(staging.Pin, target, targetText, staged, item, destinationName, keptBoth, replaced: false, restoreAccess);
            if (error is not (NativeFiles.ErrorAlreadyExists or NativeFiles.ErrorFileExists))
                throw NativeFiles.ToException(error, "The copy could not be moved to its place.");

            if (keptBoth)
            {
                // Somebody took the number meanwhile. The person already chose to keep both, so take the next one.
                destinationName = NextFreeName(target, targetText, name, item.IsFolder, maxPathLength);
                continue;
            }

            if (Describe(target, destinationName) is not { } existing)
                continue;
            var canReplace = CanReplace(item.IsFolder, existing, name);
            var choice = await resolveClash(
                new ContainerCopyClash(name, existing.IsFolder, item.IsFolder, canReplace), cancellationToken).ConfigureAwait(false);
            switch (choice)
            {
                case ContainerCopyClashChoice.KeepBoth:
                    keptBoth = true;
                    destinationName = NextFreeName(target, targetText, name, item.IsFolder, maxPathLength);
                    break;
                case ContainerCopyClashChoice.Replace when canReplace:
                    // The person answered for a file. Look again right before: if the name is not that file any more,
                    // nothing is replaced and the question is asked again.
                    if (Describe(target, destinationName) is not { } still || !CanReplace(item.IsFolder, still, name))
                        break;
                    error = await RenameAsync(staged.Handle, target, destinationName, replace: true, cancellationToken)
                        .ConfigureAwait(false);
                    if (error != 0)
                        throw NativeFiles.ToException(error, "The copy could not replace the file.");
                    return Moved(
                        staging.Pin, target, targetText, staged, item, destinationName, keptBoth: false, replaced: true, restoreAccess);
                default:
                    return new DownloadCommitResult(false, null, false, false, false);
            }
        }

        throw new IOException("The name in the chosen folder kept changing.");
    }

    // Only a plain single file may be replaced by a single file, and only when the name in the folder really is this
    // name. A name that only matches a short name of another file would replace that other file.
    internal static bool CanReplace(bool newIsFolder, ExistingItem existing, string name) =>
        !newIsFolder && !existing.IsFolder && !existing.IsLink &&
        string.Equals(existing.RealName, name, StringComparison.OrdinalIgnoreCase);

    // A virus scanner or an indexer that has a file of the staged folder open for a moment makes Windows refuse the
    // rename with "access denied" or a sharing violation. Nobody did anything wrong, and a person can't fix it, so a
    // valid copy waits for the program to let go before it fails. The chosen folder is asked again before every try, and
    // a cancel ends the wait.
    private static async Task<int> RenameAsync(
        SafeFileHandle staged, PinnedFolder target, string name, bool replace, CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            target.EnsureUnchanged();
            var error = NativeFiles.Rename(staged, target.ChildPath(name), replace);
            if (!NativeFiles.IsBusy(error) || retry >= StagingFolder.RetryDelays.Length)
                return error;
            await Task.Delay(StagingFolder.RetryDelays[retry], cancellationToken).ConfigureAwait(false);
        }
    }

    private static DownloadCommitResult Moved(
        PinnedFolder staging, PinnedFolder target, string targetText, StagedItem staged, ExtractedDownload item,
        string destinationName, bool keptBoth, bool replaced, Func<string, bool, bool> restoreAccess)
    {
        // Windows says where the item is now, and it has to be the place that PodWin named. If it is anywhere else, it
        // goes back to the staging folder, where the cleanup removes it, and the copy is refused.
        var final = NativeFiles.FinalPath(staged.Handle);
        if (!target.IsChildPath(final, destinationName))
        {
            _ = NativeFiles.Rename(staged.Handle, staging.ChildPath(item.TopLevelName), replace: false);
            throw new PinnedFolderException(PinProblem.Changed);
        }

        // The handle that renamed the item has the right to delete it, and a folder that is open with that right can't
        // pass its new access list on to the files in it. So the item is let go before its access list is reset.
        staged.Dispose();
        return new DownloadCommitResult(
            true, Path.Combine(targetText, destinationName), keptBoth, replaced,
            restoreAccess(NativeFiles.ToDisplayPath(final), item.IsFolder));
    }

    internal static string NextFreeName(PinnedFolder target, string targetText, string name, bool isFolder, int maxPathLength)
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
            var candidate = $"{stem} ({number}){extension}";
            if (Path.Combine(targetText, candidate).Length <= maxPathLength && Describe(target, candidate) is null)
                return candidate;
        }
        throw new IOException("No free name was found in the chosen folder.");
    }

    // What the folder holds under this name, asked by the item itself, never through a link. Null when nothing has this
    // name. Short names count as names, as they do for Windows, so a short name is found, with the real name of its file.
    private static ExistingItem? Describe(PinnedFolder target, string name)
    {
        using var handle = NativeFiles.Open(
            target.ChildPath(name), NativeFiles.FileReadAttributes, NativeFiles.ShareAll, NativeFiles.OpenExisting,
            NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint, out var error);
        if (error is NativeFiles.ErrorFileNotFound or NativeFiles.ErrorPathNotFound)
            return null;
        if (error != 0)
            throw NativeFiles.ToException(error, "A name in the chosen folder could not be read.");
        var facts = NativeFiles.Query(handle);
        return new ExistingItem(facts.IsDirectory, facts.IsLink, Path.GetFileName(NativeFiles.FinalPath(handle)));
    }

    /// <param name="IsFolder">True for a folder, also for a link to one.</param>
    /// <param name="IsLink">True for a link of any kind except a cloud placeholder.</param>
    /// <param name="RealName">The name that Windows says the item has, whatever name it was found by.</param>
    internal sealed record ExistingItem(bool IsFolder, bool IsLink, string RealName);

    /// <summary>The staged file or folder, held open with the right to rename it, and checked to be the one that PodWin wrote.</summary>
    private sealed class StagedItem : IDisposable
    {
        private readonly IDisposable owner;

        private StagedItem(SafeFileHandle handle, IDisposable owner)
        {
            Handle = handle;
            this.owner = owner;
        }

        public SafeFileHandle Handle { get; }

        public static StagedItem Open(PinnedFolder staging, ExtractedDownload item)
        {
            const uint renameAccess = NativeFiles.DeleteAccess | NativeFiles.ReadControl;
            if (item.IsFolder)
            {
                var folder = staging.OpenChild(item.TopLevelName, item.TopIdentity, renameAccess);
                return new StagedItem(folder.Handle, folder);
            }

            var path = staging.ChildPath(item.TopLevelName);
            var handle = NativeFiles.OpenOrThrow(
                path, renameAccess | NativeFiles.FileReadAttributes, NativeFiles.ShareRead, NativeFiles.OpenExisting,
                NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint);
            try
            {
                var facts = NativeFiles.Query(handle);
                // A placeholder of a sync client is the file that PodWin wrote: its file ID, size and place are checked.
                if (facts.IsDirectory || facts.IsLink || !facts.Identity.SameFileAs(item.TopIdentity) ||
                    !staging.IsChildPath(NativeFiles.FinalPath(handle), item.TopLevelName))
                    throw new PinnedFolderException(PinProblem.Changed);
                return new StagedItem(handle, handle);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public void Dispose() => owner.Dispose();
    }
}
