using PodWin.Core;
using PodWin.Core.ContainerCopy;

namespace PodWin.Presentation;

/// <summary>The real pickers of Windows, or fakes for the native smoke runs. Only the picker ever shows a dialog.</summary>
public interface IContainerCopyPicker
{
    /// <summary>The folder that a copy from a container is saved into. Null when the person dismissed the picker.</summary>
    Task<string?> PickTargetFolderAsync(CancellationToken cancellationToken);

    Task<string?> PickSourceFileAsync(CancellationToken cancellationToken);

    Task<string?> PickSourceFolderAsync(CancellationToken cancellationToken);
}

public sealed record ContainerCopyFromRequest(
    RuntimeSession Session,
    ContainerSummary Container,
    string LinuxPath,
    string TargetFolder,
    long LimitBytes,
    RuntimeCapabilityContext Capabilities);

public sealed record ContainerCopyToRequest(
    RuntimeSession Session,
    ContainerSummary Container,
    string LinuxFolder,
    ContainerUploadPlan Plan,
    RuntimeCapabilityContext Capabilities);

/// <param name="Report">What to show. Null when the person declined the review: nothing happened and nothing is said.</param>
/// <param name="FolderToOpen">The folder of a completed copy out, for Open folder.</param>
public sealed record ContainerCopyOutcome(OperationReport? Report, string? FolderToOpen = null);

/// <summary>What the shell does for a copy: the dialogs, the progress and the facts that only it knows.</summary>
public sealed class ContainerCopyHost
{
    /// <summary>The way back to the UI thread, for a question that the copy asks from its own thread.</summary>
    public required IRunUiThread Ui { get; init; }

    /// <summary>The connected session is the running session that PodWin created, and WSLc can copy.</summary>
    public required Func<bool> IsOwnerReady { get; init; }

    /// <summary>Reads the container again by its full ID. Null when it is not in the session any more.</summary>
    public required Func<ContainerSummary, CancellationToken, Task<ContainerSummary?>> ReadContainerAsync { get; init; }

    public required Func<ConsentContent, CancellationToken, Task<bool>> ConfirmAsync { get; init; }

    public required Func<ContainerCopyClash, string, CancellationToken, Task<ContainerCopyClashChoice>> ResolveClashAsync { get; init; }

    /// <summary>
    /// Shows the progress and a Cancel while the work runs. The token that the work gets ends when the person cancels.
    /// </summary>
    public required Func<string, Func<IProgress<ContainerCopyProgress>, CancellationToken, Task>, CancellationToken, Task>
        RunWithProgressAsync { get; init; }
}

/// <summary>
/// One copy, in order: review, then the container is read again, then the copy. Nothing that the person did not
/// confirm runs, and WSLc starts only when the container is still the one that was confirmed.
/// The host shows dialogs and progress, so the flow stays on the UI thread that starts it: no await here leaves that
/// thread with ConfigureAwait(false).
/// </summary>
public sealed class ContainerCopyFlow(IUiStrings strings, IContainerFileCopier copier, LocalDiagnostics? diagnostics = null)
{
    /// <summary>
    /// A container that isn't running can be copied only when WSLc mounts its volumes for the copy, which WSLc 3.0.3
    /// doesn't. The row menu and the flow ask this same question, the flow after it has read the container again.
    /// </summary>
    public static bool IsBlockedWhileStopped(ContainerSummary container, RuntimeCapabilityContext capabilities) =>
        !ContainerMutationConsentText.IsRunning(container) && !ContainerCopyCommandBuilder.CanCopyWhileStopped(capabilities);

    public async Task<ContainerCopyOutcome> CopyFromAsync(
        ContainerCopyFromRequest request, ContainerCopyHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        var container = request.Container;
        var path = ContainerCopyCommandBuilder.NormalizeLinuxPath(request.LinuxPath, allowRoot: false);
        if (!host.IsOwnerReady())
            return new(ContainerCopyText.Unavailable(strings));
        // The drive of the folder may not keep the mark of the web. The review says it, because it can't change later.
        var target = await copier.InspectTargetAsync(request.TargetFolder, cancellationToken);
        if (!await host.ConfirmAsync(
                ContainerCopyText.FromReview(
                    strings, request.Session, container, path, request.TargetFolder, request.LimitBytes, target.CanMarkFiles),
                cancellationToken))
            return new(null);

        cancellationToken.ThrowIfCancellationRequested();
        // The confirmation covered this container, this path and this folder. WSLc starts only if all are still there.
        if (!host.IsOwnerReady())
            return new(ContainerCopyText.Unavailable(strings));
        var current = await host.ReadContainerAsync(container, cancellationToken);
        if (current is null || !string.Equals(current.Id, container.Id, StringComparison.Ordinal))
            return new(ContainerCopyText.ContainerGone(strings, container));
        if (IsBlockedWhileStopped(current, request.Capabilities))
            return new(ContainerCopyText.StoppedContainerBlocked(strings, container));

        var limits = new ContainerCopyLimits { MaxBytes = request.LimitBytes };
        // What the review said about the mark of the web goes with the request, so that a drive that changed since then ends the copy.
        var download = new ContainerDownloadRequest(
            request.Session, container.Id, path, request.TargetFolder, limits, request.Capabilities, target.CanMarkFiles);
        ContainerDownloadResult? result = null;
        await host.RunWithProgressAsync(
            ContainerCopyText.ProgressTitle(strings, fromContainer: true, container),
            async (progress, token) => result = await copier.DownloadAsync(
                download,
                // A window that closes may never get to the question, so the wait for the answer ends with the token.
                (clash, clashToken) => host.Ui
                    .InvokeAsync(() => host.ResolveClashAsync(clash, request.TargetFolder, clashToken)).WaitAsync(clashToken),
                progress, token),
            cancellationToken);

        result ??= new ContainerDownloadResult(ContainerCopyStatus.Canceled);
        Log(result.Status, fromContainer: true);
        var report = ContainerCopyText.FromResult(strings, container, path, result, request.LimitBytes);
        return new(report, result.Status == ContainerCopyStatus.Completed && result.FinalPath is { } final
            ? Path.GetDirectoryName(final)
            : null);
    }

    public async Task<ContainerCopyOutcome> CopyToAsync(
        ContainerCopyToRequest request, ContainerCopyHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        var container = request.Container;
        var folder = ContainerCopyCommandBuilder.NormalizeLinuxPath(request.LinuxFolder, allowRoot: true);
        if (!host.IsOwnerReady())
            return new(ContainerCopyText.Unavailable(strings));
        if (!await host.ConfirmAsync(
                ContainerCopyText.ToReview(strings, request.Session, container, request.Plan, folder),
                cancellationToken))
            return new(null);

        cancellationToken.ThrowIfCancellationRequested();
        if (!host.IsOwnerReady())
            return new(ContainerCopyText.Unavailable(strings));
        var current = await host.ReadContainerAsync(container, cancellationToken);
        if (current is null || !string.Equals(current.Id, container.Id, StringComparison.Ordinal))
            return new(ContainerCopyText.ContainerGone(strings, container));
        if (IsBlockedWhileStopped(current, request.Capabilities))
            return new(ContainerCopyText.StoppedContainerBlocked(strings, container));

        var upload = new ContainerUploadRequest(request.Session, container.Id, folder, request.Plan, request.Capabilities);
        ContainerUploadResult? result = null;
        await host.RunWithProgressAsync(
            ContainerCopyText.ProgressTitle(strings, fromContainer: false, container),
            async (progress, token) => result = await copier.UploadAsync(upload, progress, token),
            cancellationToken);

        result ??= new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true);
        Log(result.Status, fromContainer: false);
        return new(ContainerCopyText.ToResult(strings, container, folder, request.Plan, result));
    }

    // The log has the direction and the result as a fixed event name, like every other event: no HRESULT, no count, no size
    // and never a name, a path or anything from the container.
    private void Log(ContainerCopyStatus status, bool fromContainer)
    {
        var (completed, refused, failed, canceled) = fromContainer
            ? (DiagnosticEvent.ContainerCopyFromCompleted, DiagnosticEvent.ContainerCopyFromRefused,
                DiagnosticEvent.ContainerCopyFromFailed, DiagnosticEvent.ContainerCopyFromCanceled)
            : (DiagnosticEvent.ContainerCopyToCompleted, DiagnosticEvent.ContainerCopyToRefused,
                DiagnosticEvent.ContainerCopyToFailed, DiagnosticEvent.ContainerCopyToCanceled);
        var operation = status switch
        {
            ContainerCopyStatus.Completed => completed,
            ContainerCopyStatus.Canceled => canceled,
            ContainerCopyStatus.Refused => refused,
            _ => failed
        };
        diagnostics?.Record(operation);
    }
}
