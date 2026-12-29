using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerRunFlowStatus { Busy, ConsentCanceled, Completed }
public enum ContainerRunPostRun { NotAttempted, Refreshed, RefreshFailed, Skipped }
public sealed record ContainerRunFlowResult(
    ContainerRunFlowStatus Status,
    OrdinaryContainerRunResult? Result,
    PublishedPortLink? Link,
    ContainerRunPostRun PostRun)
{
    /// <summary>Whether the Run got as far as WSLc. If not, the log has no entry that says why it failed.</summary>
    public bool Dispatched { get; init; }

    /// <summary>What the list says about the container of a Run that did not end cleanly.</summary>
    public ContainerRunTrace Trace { get; init; } = ContainerRunTrace.NotNeeded;

    /// <summary>Compares a later read of the list with the one from before the Run. Only set when the read after the Run failed.</summary>
    public Func<IReadOnlyList<ContainerSummary>, ContainerRunTrace>? CompareLater { get; init; }

    /// <summary>The same result with what a later read of the list says.</summary>
    public ContainerRunFlowResult WithLaterRead(IReadOnlyList<ContainerSummary>? containers) =>
        CompareLater is null || containers is null ? this : this with { Trace = CompareLater(containers) };
}

public sealed record ContainerRunFlowPorts(
    Func<bool> IsOwnerReady,
    Func<ConsentContent, CancellationToken, Task<bool>> Confirm,
    Func<RuntimeSession, CancellationToken, Task<Inventory>> ReadInventory,
    Func<OrdinaryContainerRunPlan, OrdinaryContainerRunPlan?, RuntimeSession?,
        CancellationToken, Task<OrdinaryContainerRunResult>> Run,
    Action<OrdinaryContainerRunResult> ResultCaptured,
    Func<CancellationToken, Task<Inventory>> RefreshContainers,
    Func<string, CancellationToken, Task<ContainerInspect?>> InspectContainer);

public sealed class ContainerRunFlow
{
    private int inFlight;
    public async Task<ContainerRunFlowResult> RunAsync(
        ContainerRunViewModel model,
        ContainerRunFlowPorts ports,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(ports);
        if (Interlocked.CompareExchange(ref inFlight, 1, 0) != 0)
            return new(ContainerRunFlowStatus.Busy, null, null, ContainerRunPostRun.NotAttempted);

        try
        {
            return await RunCoreAsync(model, ports, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref inFlight, 0);
        }
    }
    private static async Task<ContainerRunFlowResult> RunCoreAsync(
        ContainerRunViewModel model,
        ContainerRunFlowPorts ports,
        CancellationToken cancellationToken)
    {
        if (!ports.IsOwnerReady() || !model.IsRunEnabled)
            return Complete(OrdinaryContainerRunFailure.SessionUnavailable);
        var reviewed = model.Plan;
        var content = model.ReviewContent;
        if (reviewed is null || content is null)
            return Complete(OrdinaryContainerRunFailure.StalePlan);

        bool confirmedByUser;
        try
        {
            confirmedByUser = await ports.Confirm(content, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Complete(OrdinaryContainerRunOutcome.NotStarted);
        }
        if (!confirmedByUser)
        {
            model.CancelReview();
            return new(ContainerRunFlowStatus.ConsentCanceled, null, null, ContainerRunPostRun.NotAttempted);
        }
        model.ConfirmReview();
        var confirmed = model.ConfirmedPlan;
        if (confirmed is null || !confirmed.Equals(reviewed))
            return Complete(OrdinaryContainerRunFailure.StalePlan);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            return Complete(OrdinaryContainerRunOutcome.NotStarted);
        }
        if (!ports.IsOwnerReady())
            return Complete(OrdinaryContainerRunFailure.SessionUnavailable);
        var dispatched = false;
        IReadOnlyList<ContainerSummary>? before = null;
        OrdinaryContainerRunResult? result;
        try
        {
            result = await model.ExecuteConfirmedAsync(
                async (session, token) =>
                {
                    var inventory = await ports.ReadInventory(session, token).ConfigureAwait(false);
                    before = inventory.Containers;
                    return inventory;
                },
                (plan, token) =>
                {
                    if (!ReferenceEquals(plan, confirmed))
                        return Task.FromResult(Failed(OrdinaryContainerRunFailure.StalePlan));
                    if (!ports.IsOwnerReady())
                        return Task.FromResult(Failed(OrdinaryContainerRunFailure.SessionUnavailable));
                    dispatched = true;
                    return ports.Run(reviewed, confirmed, model.Target, token);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!dispatched)
        {
            return Complete(OrdinaryContainerRunOutcome.NotStarted);
        }
        if (result is null)
            return Complete(OrdinaryContainerRunFailure.StalePlan);
        ports.ResultCaptured(result);
        if (cancellationToken.IsCancellationRequested)
            return new(ContainerRunFlowStatus.Completed, result, null, ContainerRunPostRun.Skipped) { Dispatched = dispatched };

        IReadOnlyList<ContainerSummary> after;
        try
        {
            after = (await ports.RefreshContainers(cancellationToken).ConfigureAwait(false)).Containers;
        }
        catch (Exception)
        {
            return new(ContainerRunFlowStatus.Completed, result, null, ContainerRunPostRun.RefreshFailed)
            {
                Dispatched = dispatched,
                Trace = ContainerRunTrace.Of(result, reviewed.Name, before, after: null),
                CompareLater = later => ContainerRunTrace.Of(result, reviewed.Name, before, later)
            };
        }
        PublishedPortLink? link = null;
        if (result.Outcome == OrdinaryContainerRunOutcome.Running &&
            model.LinkPort(reviewed) is { } port &&
            result.ContainerId is { } id)
        {
            try
            {
                var inspect = await ports.InspectContainer(id, cancellationToken).ConfigureAwait(false);
                if (inspect is not null)
                    link = PublishedPortLinkBuilder.BuildObservedExplicitLoopback(inspect, port);
            }
            catch (Exception)
            {
            }
        }
        // The SDK can't give the exit code of a container that was created without a first process, but its details have it.
        if (result is { Outcome: OrdinaryContainerRunOutcome.ExitedQuickly, ExitCode: null, ContainerId: { } exitedId })
        {
            try
            {
                var inspect = await ports.InspectContainer(exitedId, cancellationToken).ConfigureAwait(false);
                if (inspect?.State is { Running: false, Status: "exited" } state)
                    result = result with { ExitCode = state.ExitCode };
            }
            catch (Exception)
            {
            }
        }
        return new(ContainerRunFlowStatus.Completed, result, link, ContainerRunPostRun.Refreshed)
        {
            Dispatched = dispatched,
            Trace = ContainerRunTrace.Of(result, reviewed.Name, before, after)
        };
    }
    private static ContainerRunFlowResult Complete(OrdinaryContainerRunFailure failure) =>
        Complete(OrdinaryContainerRunOutcome.Refused, failure);
    private static ContainerRunFlowResult Complete(
        OrdinaryContainerRunOutcome outcome,
        OrdinaryContainerRunFailure failure = OrdinaryContainerRunFailure.None) =>
        new(ContainerRunFlowStatus.Completed, Failed(outcome, failure), null, ContainerRunPostRun.NotAttempted);
    private static OrdinaryContainerRunResult Failed(OrdinaryContainerRunFailure failure) =>
        Failed(OrdinaryContainerRunOutcome.Refused, failure);
    private static OrdinaryContainerRunResult Failed(
        OrdinaryContainerRunOutcome outcome,
        OrdinaryContainerRunFailure failure = OrdinaryContainerRunFailure.None) =>
        new(outcome, failure, null, null, null);
}
