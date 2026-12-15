using PodWin.Core;

namespace PodWin.Presentation;

public interface IRunUiThread
{
    Task<T> InvokeAsync<T>(Func<Task<T>> work);
}

public sealed record ContainerRunHostPorts(
    Func<bool> IsOwnerReady,
    Func<ConsentContent, CancellationToken, Task<bool>> Confirm,
    Func<RuntimeSession, CancellationToken, Task<Inventory>> ReadInventory,
    Func<OrdinaryContainerRunPlan, OrdinaryContainerRunPlan?, RuntimeSession?,
        CancellationToken, Task<OrdinaryContainerRunResult>> Run,
    Func<CancellationToken, Task<Inventory>> RefreshContainers,
    Func<string, CancellationToken, Task<ContainerInspect?>> InspectContainer);

// The flow continues off the UI thread (ConfigureAwait(false)), so every port that touches UI state is
// marshaled here. IsOwnerReady is a synchronous snapshot read and ReadInventory/Run touch no UI state, so they
// run where the flow runs. The final ui.InvokeAsync(() => Task.FromResult(outcome)) gives no thread affinity:
// the caller resumes wherever it completes. The UI-thread guarantee for binding the result comes from the
// caller's await chain (OperationErrorBoundary.RunAsync, RunOperationAsync, Run_Click), not from this call.
public static class ContainerRunComposition
{
    public static async Task<ContainerRunFlowResult> RunAsync(
        ContainerRunFlow flow,
        ContainerRunViewModel model,
        ContainerRunHostPorts host,
        IRunUiThread ui,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        var dispatched = false;
        OrdinaryContainerRunResult? captured = null;
        var ports = new ContainerRunFlowPorts(
            host.IsOwnerReady,
            (content, token) => ui.InvokeAsync(() => host.Confirm(content, token)),
            host.ReadInventory,
            (plan, confirmedPlan, target, token) =>
            {
                dispatched = true;
                return host.Run(plan, confirmedPlan, target, token);
            },
            result => captured = result,
            t => ui.InvokeAsync(() => host.RefreshContainers(t)),
            (id, t) => ui.InvokeAsync(() => host.InspectContainer(id, t)));

        ContainerRunFlowResult outcome;
        try
        {
            outcome = await flow.RunAsync(model, ports, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // After dispatch the container may exist, so the honest outcome is Unknown, never NotStarted.
            var result = captured ?? (dispatched
                ? new OrdinaryContainerRunResult(
                    OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, null, null, null)
                : new OrdinaryContainerRunResult(
                    OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null));
            outcome = new(ContainerRunFlowStatus.Completed, result, null, ContainerRunPostRun.NotAttempted);
        }

        try
        {
            return await ui.InvokeAsync(() => Task.FromResult(outcome)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return outcome;
        }
    }
}
