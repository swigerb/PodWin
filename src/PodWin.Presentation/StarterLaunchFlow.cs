using PodWin.Core;
using PodWin.Core.Catalog;

namespace PodWin.Presentation;

/// <summary>Where "Pull &amp; run" is. A launch passes them in this order, and every way out of it ends in <see cref="Done"/>.</summary>
public enum StarterLaunchState
{
    Idle,

    /// <summary>Step 1: the review of the pull is on screen.</summary>
    ReviewPull,

    /// <summary>The pull was confirmed and runs.</summary>
    Pulling,

    /// <summary>The pull ended and the list that was read after it is searched for the image.</summary>
    ReadingImage,

    /// <summary>Step 2: the Run form is on screen.</summary>
    RunForm,

    /// <summary>Step 2: the review of the run is on screen. Nothing exists yet.</summary>
    ReviewRun,

    /// <summary>The run was confirmed and is on its way to the runtime.</summary>
    Starting,

    Done
}

/// <summary>How a launch ended. Each one that follows a pull has one banner that names what happened to the image and to the container.</summary>
public enum StarterLaunchExit
{
    None,

    /// <summary>The review of the pull was declined or never shown. Nothing happened.</summary>
    PullReviewDeclined,

    /// <summary>The pull failed, was canceled or has an unknown outcome. The pull showed its own result.</summary>
    PullNotCompleted,

    /// <summary>The image was pulled but PodWin can't say which row of the list it is, so nothing was started.</summary>
    ImageNotIdentified,

    /// <summary>The session or the list of images changed after the pull, so step 2 never came. Also: the list was never read.</summary>
    SessionChanged,

    /// <summary>The Run form was closed without Review.</summary>
    RunFormCanceled,

    /// <summary>The person declined the review of the run.</summary>
    RunReviewDeclined,

    /// <summary>The run was refused, failed, or never began because another operation ran or PodWin was closing.</summary>
    RunNotStarted,

    /// <summary>Nobody knows whether the container exists.</summary>
    RunUnknown,

    /// <summary>The container started and ended within the watch time.</summary>
    ExitedQuickly,

    Started
}

public enum StarterPullStatus { Declined, NotCompleted, Pulled }

/// <summary>
/// What step 1 left behind. <see cref="Inventory"/> is the one list that was read after the pull, inside the same operation, and
/// <see cref="Refresh"/> says whether that read worked.
/// </summary>
public sealed record StarterPullResult(
    StarterPullStatus Status, Inventory? Inventory = null, InventoryRefresh Refresh = InventoryRefresh.NotRun)
{
    public static StarterPullResult Declined { get; } = new(StarterPullStatus.Declined);

    public static StarterPullResult NotCompleted { get; } = new(StarterPullStatus.NotCompleted);
}

/// <param name="Starter">The starter whose exact pull reference is reviewed and pulled.</param>
/// <param name="Target">The session that the person was connected to when they chose Pull and run.</param>
public sealed record StarterPullRequest(StarterImageItem Starter, RuntimeSession Target);

/// <summary>What a launch needs from the window. The flow decides; these only show a dialog, read, or wait.</summary>
/// <param name="IsOwnerReady">Whether the running environment of the target is still the one that the person chose.</param>
/// <param name="ReviewAndPull">
/// Step 1: the review of the exact reference, then the pull and the one list read, in one operation. The action is called when
/// the person confirmed, before the pull starts.
/// </param>
/// <param name="WaitUntilVisible">Returns when the page that shows the dialogs is on screen. A dialog never opens over another page.</param>
/// <param name="CreateRunModel">The Run form for exactly this row of the list, or null when the window can't make one now.</param>
/// <param name="ShowRunForm">Shows the form. True only when the person chose Review.</param>
/// <param name="RunContainer">
/// Step 2: the review, the run and the read after it, in one operation. The window applies the decorator to the ports that it
/// gives the run, so the flow sees the review and the dispatch.
/// </param>
public sealed record StarterLaunchPorts(
    Func<bool> IsOwnerReady,
    Func<StarterPullRequest, Action, CancellationToken, Task<StarterPullResult>> ReviewAndPull,
    Func<CancellationToken, Task> WaitUntilVisible,
    Func<ImageSummary, ContainerRunViewModel?> CreateRunModel,
    Func<ContainerRunViewModel, CancellationToken, Task<bool>> ShowRunForm,
    Func<ContainerRunViewModel, Func<ContainerRunHostPorts, ContainerRunHostPorts>, CancellationToken,
        Task<ContainerRunFlowResult>> RunContainer);

/// <param name="PullRefresh">Whether the one list read after the pull worked.</param>
/// <param name="Image">The row of the list that the pull produced, from the moment that PodWin identified it.</param>
/// <param name="ContainerName">The name that the person reviewed, once the form was accepted.</param>
/// <param name="Run">What the run flow reported, when a run was reached.</param>
/// <param name="Problem">Why the form could not take the values of the starter, in the words of the form.</param>
public sealed record StarterLaunchResult(
    StarterLaunchExit Exit,
    StarterImageItem Starter,
    RuntimeSession Target,
    InventoryRefresh PullRefresh,
    ImageSummary? Image = null,
    string? ContainerName = null,
    ContainerRunViewModel? RunModel = null,
    ContainerRunFlowResult? Run = null,
    string? Problem = null);

/// <summary>
/// "Pull &amp; run": from a starter in the picker to a running app in two steps, each with its own confirmation. It has no
/// WinUI reference. The pages only show what it asks for.
/// </summary>
/// <remarks>
/// Nothing is created before the second confirmation, in every way out of the flow: the flow reaches the runtime only through
/// the run flow, which creates only after its review was confirmed, and the flow itself refuses a create that follows no
/// confirmation. The run uses the full ID of the row that the pull produced, never a name that could point somewhere else
/// later. A flow runs once, and it awaits on the context that called it, so the pages need no marshaling.
/// </remarks>
public sealed class StarterLaunchFlow(StarterLaunchPorts ports, TimeProvider? time = null)
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private int started;
    private bool reviewConfirmed;
    private StarterLaunchState state;

    public StarterLaunchState State => state;

    /// <summary>Raised once for each change, on the thread that changed the state.</summary>
    public event EventHandler<StarterLaunchState>? StateChanged;

    public async Task<StarterLaunchResult> RunAsync(
        StarterImageItem starter, RuntimeSession target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentNullException.ThrowIfNull(target);
        // Only a starter that keeps running has a second step. Everything else is offered Pull only.
        if (starter.LaunchKind != StarterLaunchKind.Service)
            throw new ArgumentException("Pull and run is only for a starter that keeps running.", nameof(starter));
        if (Interlocked.Exchange(ref started, 1) != 0)
            throw new InvalidOperationException("A launch runs once.");

        try
        {
            return await RunCoreAsync(starter, target, cancellationToken);
        }
        finally
        {
            Set(StarterLaunchState.Done);
        }
    }

    private async Task<StarterLaunchResult> RunCoreAsync(
        StarterImageItem starter, RuntimeSession target, CancellationToken cancellationToken)
    {
        Set(StarterLaunchState.ReviewPull);
        DateTimeOffset? pullConfirmedAt = null;
        var pull = await ports.ReviewAndPull(new(starter, target), () =>
        {
            pullConfirmedAt = clock.GetUtcNow();
            Set(StarterLaunchState.Pulling);
        }, cancellationToken);

        if (pull.Status != StarterPullStatus.Pulled)
        {
            return new(pull.Status == StarterPullStatus.Declined
                ? StarterLaunchExit.PullReviewDeclined
                : StarterLaunchExit.PullNotCompleted, starter, target, InventoryRefresh.NotRun);
        }

        Set(StarterLaunchState.ReadingImage);
        var inventory = pull.Inventory;
        var image = inventory is not null && pullConfirmedAt is { } confirmedAt && inventory.CapturedAt >= confirmedAt
            ? PulledImageIdentity.Find(starter.PullReference, inventory.Images).Image
            : null;
        var result = new StarterLaunchResult(StarterLaunchExit.None, starter, target, pull.Refresh, image);

        // A session that stopped or was replaced during the pull, or a window that was closing, leaves no list to search: the read was
        // never run. That is a change of the session, and not an image that can't be found, so the words about the image would
        // send the person to a list that they can't read. This goes before the identity for the same reason.
        if (!ports.IsOwnerReady() || (inventory is null && pull.Refresh == InventoryRefresh.NotRun))
            return result with { Exit = StarterLaunchExit.SessionChanged };
        if (image is null || inventory is null)
            return result with { Exit = StarterLaunchExit.ImageNotIdentified };

        // Step 2 never opens a dialog over another page, and never for a session that has gone.
        await ports.WaitUntilVisible(cancellationToken);
        if (!ports.IsOwnerReady() || ports.CreateRunModel(image) is not { IsAvailable: true } model)
            return result with { Exit = StarterLaunchExit.SessionChanged };

        result = result with { RunModel = model };
        var applied = model.ApplyStarter(starter, inventory.Containers.Select(container => container.Name));
        if (!applied.Applied)
            return result with { Exit = StarterLaunchExit.RunNotStarted, Problem = applied.Problem };

        Set(StarterLaunchState.RunForm);
        if (!await ports.ShowRunForm(model, cancellationToken))
            return result with { Exit = StarterLaunchExit.RunFormCanceled };

        result = result with { ContainerName = model.Plan?.Name ?? model.Name };
        var run = await ports.RunContainer(model, Observe, cancellationToken);
        return result with { Exit = ExitOf(run), Run = RunOf(run) };
    }

    // Sees the review and the dispatch of the run. A create that follows no confirmation is refused here as well, however it came.
    private ContainerRunHostPorts Observe(ContainerRunHostPorts host) => host with
    {
        Confirm = async (content, token) =>
        {
            Set(StarterLaunchState.ReviewRun);
            reviewConfirmed = await host.Confirm(content, token);
            return reviewConfirmed;
        },
        Run = (plan, confirmedPlan, runTarget, token) =>
        {
            if (!reviewConfirmed)
                throw new InvalidOperationException("The run was not confirmed.");
            Set(StarterLaunchState.Starting);
            return host.Run(plan, confirmedPlan, runTarget, token);
        }
    };

    private static StarterLaunchExit ExitOf(ContainerRunFlowResult run) => run.Status switch
    {
        // Only the person's Cancel is a declined review.
        ContainerRunFlowStatus.ConsentCanceled => StarterLaunchExit.RunReviewDeclined,
        ContainerRunFlowStatus.Busy => StarterLaunchExit.RunNotStarted,
        _ => run.Result?.Outcome switch
        {
            OrdinaryContainerRunOutcome.Running => StarterLaunchExit.Started,
            OrdinaryContainerRunOutcome.ExitedQuickly => StarterLaunchExit.ExitedQuickly,
            OrdinaryContainerRunOutcome.Unknown => StarterLaunchExit.RunUnknown,
            // A run that never began, because another operation was running or PodWin was closing, is not a review that the person
            // declined. No container was asked for, and the banner says so as the error that it is.
            _ => StarterLaunchExit.RunNotStarted
        }
    };

    // A run that is busy has no result of its own, and the banner still names why nothing started.
    private static ContainerRunFlowResult? RunOf(ContainerRunFlowResult run) => run.Status switch
    {
        ContainerRunFlowStatus.ConsentCanceled => null,
        ContainerRunFlowStatus.Busy => new(ContainerRunFlowStatus.Completed,
            new(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.OwnerBusy, null, null, null),
            null, ContainerRunPostRun.NotAttempted),
        _ => run
    };

    private void Set(StarterLaunchState next)
    {
        if (state == next)
            return;
        state = next;
        StateChanged?.Invoke(this, next);
    }
}
