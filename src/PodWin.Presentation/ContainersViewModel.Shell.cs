using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Shells;

namespace PodWin.Presentation;

// Open shell (#338): when it is offered, the review, the launch and what the page says about it.
public sealed partial class ContainersViewModel
{
    private static readonly TimeSpan stoppedCheckLimit = TimeSpan.FromSeconds(10);

    private ContainerShellHost? shellHost;
    private EventHandler? shellListChanged;
    private ContainerSummary? requestedShell;

    /// <summary>"Opening shell…" while a shell is in its first seconds. Empty otherwise.</summary>
    [ObservableProperty]
    public partial string ShellStatus { get; private set; } = "";

    /// <summary>
    /// Tells the page where the shells live and how to start one. Call it once, when the window is built. The page then
    /// follows the list of shells without keeping any shell alive: an entry is only a name and a state.
    /// </summary>
    public void ConfigureShells(ContainerShellHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (shellHost is not null && shellListChanged is not null)
            shellHost.Shells.Changed -= shellListChanged;
        shellHost = host;
        shellListChanged = (_, _) => host.Post(UpdateShellStatus);
        host.Shells.Changed += shellListChanged;
        UpdateShellStatus();
    }

    /// <summary>False hides Open shell everywhere. A page without a host has no such action.</summary>
    public bool ShowsShellAction => shellHost?.IsVisible() == true;

    /// <summary>How many shells are open or opening in a container of a session.</summary>
    public ShellCounts ShellCountsFor(RuntimeSession? session, string? containerId) =>
        shellHost?.Shells.CountsFor(session, containerId) ?? ShellCounts.None;

    public ShellUnavailableReason ShellUnavailable(ContainerSummary row) =>
        CheckShell(row, CanUseIdentity(row)).Reason;

    /// <summary>Why Open shell can't be used on the row, in words. Empty when it can be used or is not offered.</summary>
    public string ShellUnavailableText(ContainerSummary row)
    {
        var (reason, detail) = CheckShell(row, CanUseIdentity(row));
        return OpenShellText.Reason(strings, reason, detail);
    }

    /// <summary>
    /// What the row menu and the Details menu show for Open shell. The one place that decides it, so that the two menus
    /// agree: the item is there only where the action is offered, it can be used only when every check holds, and an item
    /// that is there and can't be used always says why. Where the action isn't offered, there is no item and no reason.
    /// </summary>
    public ShellMenuState ShellMenu(ContainerSummary row)
    {
        var (reason, detail) = CheckShell(row, CanUseIdentity(row));
        return reason == ShellUnavailableReason.Hidden
            ? ShellMenuState.Hidden
            : new(true, reason == ShellUnavailableReason.None, OpenShellText.Reason(strings, reason, detail));
    }

    public bool CanOpenShell(ContainerSummary row) => ShellUnavailable(row) == ShellUnavailableReason.None;

    /// <summary>The Details dialog closes first and asks the page to open the review, like it does for a mutation.</summary>
    public void RequestShell(ContainerSummary row)
    {
        if (CanOpenShell(row))
            requestedShell = row;
    }

    public bool TakeRequestedShell(ContainerSummary row)
    {
        var requested = requestedShell is { } request && (ReferenceEquals(request, row) || request == row);
        requestedShell = null;
        return requested;
    }

    // The same order for the menu, the review and the check after it. During an operation the page is busy, so the caller
    // says whether the identity of the row is still current, like the mutations do.
    private (ShellUnavailableReason Reason, string? Detail) CheckShell(ContainerSummary row, bool currentIdentity)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (shellHost is not { } host || !host.IsVisible())
            return (ShellUnavailableReason.Hidden, null);
        if (!currentIdentity || !ShellInput.IsValidContainerId(row.Id))
            return (ShellUnavailableReason.Identity, null);
        if (host.PodWinSession() is not { } podWinSession || mutationSession != podWinSession ||
            inventorySession != podWinSession)
            return (ShellUnavailableReason.NotPodWinSession, null);
        if (managedContainerIds.Contains(row.Id))
            return (ShellUnavailableReason.Managed, null);
        if (!ContainerMutationConsentText.IsRunning(row))
            return (ShellUnavailableReason.NotRunning, null);
        if (mutationCapabilities is null || !ShellQualification.IsWslcQualified(mutationCapabilities))
            return (ShellUnavailableReason.WslcVersion, null);
        var capability = RuntimeCapabilities.Evaluate(mutationCapabilities, RuntimeOperation.ExternalTerminal);
        if (!capability.IsAvailable)
            return (ShellUnavailableReason.Capability, string.Join(" ", capability.UnavailableReasons));
        return (OpenShellText.FromPrerequisite(host.Launcher.CheckPrerequisites()), null);
    }

    private bool IdentityIsCurrent(ContainerSummary row) =>
        InventoryState == ContainerInventoryState.Ready && visibleRows.Contains(row) && uniqueContainerIds.Contains(row.Id);

    private void UpdateShellStatus() =>
        ShellStatus = shellHost?.Shells.IsAnyStarting == true ? OpenShellText.OpeningStatus(strings) : "";

    /// <summary>
    /// Reads the container once, shows the review, and after <b>Open shell</b> starts the launch and lets the page go: the
    /// shell is not an operation in the page's gate, so other actions stay available while it opens and while it is open.
    /// Cancel shows nothing. The result of the launch comes later through <see cref="Outcome"/>.
    /// </summary>
    /// <param name="review">Shows the review. It sets the choice on the model and returns true for <b>Open shell</b>.</param>
    /// <param name="cancellationToken">Ends the launch too, so it is the token of the window.</param>
    public async Task<ContainerShellOpened> OpenShellAsync(
        ContainerSummary row,
        Func<ConsentContent, ShellReviewModel, CancellationToken, Task<bool>> review,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(review);
        if (shellHost is not { } host)
            return ContainerShellOpened.NotStarted;
        ContainerActionStatus = "";
        Outcome.Dismiss();

        var matches = Items.Where(item =>
            ReferenceEquals(item, row) || string.Equals(item.Id, row.Id, StringComparison.Ordinal)).ToArray();
        var target = matches.Length == 1 ? matches[0] : null;
        (ShellUnavailableReason Reason, string? Detail) check = target is null
            ? (ShellUnavailableReason.Identity, null)
            : CheckShell(target, IdentityIsCurrent(target));
        if (target is null || check.Reason != ShellUnavailableReason.None || host.PodWinSession() is not { } session)
        {
            ContainerActionStatus = OpenShellText.Reason(strings, check.Reason, check.Detail);
            return ContainerShellOpened.NotStarted;
        }

        var generation = host.ConnectionGeneration();
        // One read before the review. After Open shell, exactly this container, user, shell and session count.
        ContainerInspect? reviewed;
        Exception? readFailure = null;
        try
        {
            reviewed = await ReadShellContainerAsync(host, session, target.Id, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            reviewed = null;
            readFailure = exception;
        }
        if (reviewed is null)
        {
            // WSLc refuses even this read when the organization turned off WSL containers, and the result says so.
            Outcome.Show(OpenShellText.NotRead(strings, readFailure), session);
            return ContainerShellOpened.NotStarted;
        }
        if (!reviewed.State.Running)
        {
            Outcome.Show(OpenShellText.NotOpened(strings, ShellUnavailableReason.NotRunning), session);
            return ContainerShellOpened.NotStarted;
        }
        if (!SameConnection(host, session, generation))
        {
            Outcome.Show(OpenShellText.NotOpened(strings, "ContainerShellDetailChanged", OperationResult.NeedsAttention), session);
            return ContainerShellOpened.NotStarted;
        }

        var name = OpenShellText.DisplayName(target.Name, target.Id);
        var model = new ShellReviewModel(strings);
        var content = OpenShellText.Review(strings, session, name, target.Id, reviewed.Config.User);
        if (!await review(content, model, cancellationToken))
            return ContainerShellOpened.NotStarted;
        cancellationToken.ThrowIfCancellationRequested();

        // The review was open for as long as the person wanted. Everything that it showed has to hold still.
        if (!SameConnection(host, session, generation) ||
            CheckShell(target, IdentityIsCurrent(target)).Reason != ShellUnavailableReason.None)
        {
            Outcome.Show(OpenShellText.NotOpened(strings, "ContainerShellDetailChanged", OperationResult.NeedsAttention), session);
            return ContainerShellOpened.NotStarted;
        }

        var path = model.ShellPath;
        var request = new ShellLaunchRequest(
            session.Name, target.Id, path, OpenShellText.BrokerTexts(strings, name, session.Name, path),
            OpenShellText.DeclinedText(strings));
        if (!model.IsValid || !ShellInput.IsValid(request))
        {
            Outcome.Show(OpenShellText.NotOpened(strings, "ContainerShellDetailNotPrepared"), session);
            return ContainerShellOpened.NotStarted;
        }

        var handle = host.Shells.Begin(session, target.Id, name);
        var guard = new ReviewedContainerGuard(host, session, generation, target.Id, reviewed.Config.User);
        return new(true, RunShellLaunchAsync(host, handle, request, guard, session, name, cancellationToken));
    }

    private bool SameConnection(ContainerShellHost host, RuntimeSession session, long generation) =>
        host.ConnectionGeneration() == generation && host.PodWinSession() == session &&
        mutationSession == session && inventorySession == session;

    private static async Task<ContainerInspect?> ReadShellContainerAsync(
        ContainerShellHost host, RuntimeSession session, string containerId, CancellationToken cancellationToken)
    {
        var inspect = WslcJson.ParseContainerInspect(await host.ReadInspectJson(session, containerId, cancellationToken));
        return string.Equals(inspect.Id, containerId, StringComparison.Ordinal) ? inspect : null;
    }

    private async Task RunShellLaunchAsync(
        ContainerShellHost host, OpenShellHandle handle, ShellLaunchRequest request, ReviewedContainerGuard guard,
        RuntimeSession session, string name, CancellationToken cancellationToken)
    {
        var path = request.ShellPath;
        var progress = new ShellProgress(handle, state =>
        {
            // PodWin can't see that the shell is in Windows Terminal, only that wslc has run for the whole first window.
            if (state == ShellLaunchState.Opened)
                host.Post(() => ShowShellResult(session, new(ShellLaunchState.Opened), name, path, false, false));
        });
        ShellLaunchResult result;
        try
        {
            result = await host.Launcher.LaunchAsync(request, guard, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new(ShellLaunchState.Cancelled);
        }
        catch (Exception)
        {
            // The launch always reports an end state, so a launcher that throws instead must not leave a pending shell.
            result = new(ShellLaunchState.Refused, ShellLaunchReason.UnexpectedFailure);
        }
        finally
        {
            handle.End();
        }

        var read = result.State == ShellLaunchState.StartFailed
            ? await ReadStoppedAsync(host, session, request.ContainerId, cancellationToken).ConfigureAwait(false)
            : default;
        // WSLc refused the read just before the request or the one after a failed start: PodWin learned why no shell opened.
        var refused = guard.RefusedByPolicy || read.RefusedByPolicy;
        host.Post(() => ShowShellResult(session, result, name, path, read.Stopped, refused));
    }

    /// <summary>What the read after a failed start found: the container is not running, or WSLc refused the read.</summary>
    private readonly record struct StoppedRead(bool Stopped, bool RefusedByPolicy);

    // "The container isn't running" is added only when PodWin has read that it is so.
    private static async Task<StoppedRead> ReadStoppedAsync(
        ContainerShellHost host, RuntimeSession session, string containerId, CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(stoppedCheckLimit);
            return new(
                await ReadShellContainerAsync(host, session, containerId, limit.Token).ConfigureAwait(false) is { State.Running: false },
                false);
        }
        catch (Exception exception)
        {
            return new(false, PolicyRefusal.Is(exception));
        }
    }

    // On the UI thread. A result belongs to the session that the shell was opened in, so it is shown only while PodWin is
    // still connected to it. A shell that opened or ended later doesn't take the banner from a result that still needs the
    // person: ShellReportRule decides that.
    private void ShowShellResult(
        RuntimeSession session, ShellLaunchResult result, string name, string path, bool containerStopped,
        bool refusedByPolicy)
    {
        if (mutationSession != session)
            return;
        if (OpenShellText.Report(strings, result, name, path, containerStopped, refusedByPolicy) is { } report &&
            ShellReportRule.MayReplace(result.State, Outcome.Current))
            Outcome.Show(report, session);
    }

    private sealed class ShellProgress(OpenShellHandle handle, Action<ShellLaunchState> reported) : IProgress<ShellLaunchState>
    {
        public void Report(ShellLaunchState state)
        {
            handle.Report(state);
            reported(state);
        }
    }

    // Just before the request goes out, the launch asks whether this is still the reviewed container: the same connection,
    // and a fresh read of that one container by its full ID that shows it running with the reviewed user.
    private sealed class ReviewedContainerGuard(
        ContainerShellHost host, RuntimeSession session, long generation, string containerId, string? user)
        : IShellLaunchGuard
    {
        private readonly string reviewedUser = user?.Trim() ?? "";

        /// <summary>WSLc refused the read of the check, because the organization turned off WSL containers.</summary>
        public bool RefusedByPolicy { get; private set; }

        public async ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
        {
            if (host.ConnectionGeneration() != generation)
                return false;
            ContainerInspect? fresh;
            try
            {
                fresh = await ReadShellContainerAsync(host, session, containerId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                // A read that failed confirms nothing. When WSLc refused it, the result says why.
                RefusedByPolicy = PolicyRefusal.Is(exception);
                return false;
            }
            return fresh is { State.Running: true } &&
                string.Equals(fresh.Config.User?.Trim() ?? "", reviewedUser, StringComparison.Ordinal) &&
                host.ConnectionGeneration() == generation;
        }
    }
}
