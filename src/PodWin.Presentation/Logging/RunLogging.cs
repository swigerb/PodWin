using System.Diagnostics;
using PodWin.Core;

namespace PodWin.Presentation.Logging;

/// <summary>
/// Puts the steps of a Run in the local log. Both parts only watch: every result and every exception goes on unchanged.
/// </summary>
public static class RunLogging
{
    /// <summary>Watches what happens around the WSLc calls: the last check, the result and the read of the list afterwards.</summary>
    public static ContainerRunHostPorts Observe(ContainerRunHostPorts host, OperationLog log)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(log);
        return host with
        {
            ReadInventory = (session, token) =>
                FollowAsync(() => host.ReadInventory(session, token), RunLogStage.Validate, log, token),
            Run = async (plan, confirmed, target, token) =>
            {
                log.RunRequested(plan.Route, plan.ImageReference, plan.Name);
                var result = await FollowAsync(
                    () => host.Run(plan, confirmed, target, token), RunLogStage.Create, log, token).ConfigureAwait(false);
                log.RunFinished(result);
                return result;
            },
            RefreshContainers = token => FollowAsync(() => host.RefreshContainers(token), RunLogStage.Refresh, log, token),
            InspectContainer = (id, token) => FollowAsync(() => host.InspectContainer(id, token), RunLogStage.Inspect, log, token)
        };
    }

    /// <summary>Watches each WSLc call of a Run, for the SDK route and for the command line route.</summary>
    public static IOrdinaryRunNativeSession Observe(IOrdinaryRunNativeSession session, OrdinaryContainerRunPlan plan, OperationLog log)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(log);
        return new LoggedSession(session, new StageLog(plan.Route, WslcErrorText.For(plan), log));
    }

    // The caller's synchronization context has to stay for the ports that touch the window, so there is no ConfigureAwait here.
#pragma warning disable CA2007
    private static async Task<T> FollowAsync<T>(
        Func<Task<T>> work, RunLogStage stage, OperationLog log, CancellationToken cancellationToken)
    {
        try
        {
            return await work();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            log.RunFollowUpFailed(exception, stage, exception.HResult);
            throw;
        }
    }
#pragma warning restore CA2007

    private sealed class StageLog(OrdinaryRunRoute route, WslcErrorText errors, OperationLog log)
    {
        public T Follow<T>(RunLogStage stage, Func<T> work)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = work();
                // PodWin looks at a new container several times a second, so only a failure to look is worth a line.
                var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (stage != RunLogStage.Observe)
                    log.RunStageCompleted(stage, elapsed, route);
                return result;
            }
            catch (Exception exception)
            {
                var failure = exception is OrdinaryRunNativeException native
                    ? native.Failure
                    : OrdinaryContainerRunFailure.Unclassified;
                if (OrdinaryContainerRunExecutor.WslcMessageOf(exception, errors) is { } text)
                    log.RunStageRefused(exception, stage, route, failure, exception.HResult, text);
                else
                    log.RunStageFailed(exception, stage, route, failure, exception.HResult);
                throw;
            }
        }
    }

    private sealed class LoggedSession(IOrdinaryRunNativeSession inner, StageLog stages) : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() => inner.IsCapabilityAvailable();
        public IReadOnlyList<OrdinaryNativeImage> ListImages() => stages.Follow(RunLogStage.ListImages, inner.ListImages);
        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) =>
            new LoggedContainer(stages.Follow(RunLogStage.Create, () => inner.Create(spec)), stages);
    }

    private sealed class LoggedContainer(IOrdinaryRunNativeContainer inner, StageLog stages) : IOrdinaryRunNativeContainer
    {
        public string Id => stages.Follow(RunLogStage.ReadId, () => inner.Id);
        public void Start() => stages.Follow(RunLogStage.Start, () => { inner.Start(); return true; });
        public OrdinaryNativeObservation Observe() => stages.Follow(RunLogStage.Observe, inner.Observe);
        public void Dispose() => inner.Dispose();
    }
}
