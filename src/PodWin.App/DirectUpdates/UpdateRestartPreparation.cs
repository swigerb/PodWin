using PodWin.Core;

namespace PodWin.App.DirectUpdates;

internal static class UpdateRestartPreparation
{
    internal static async Task PrepareAsync(SessionLifecycle? lifecycle, RuntimeSession? confirmedTarget,
        Func<CancellationToken, Task> releaseOwnerAsync, CancellationToken cancellationToken)
    {
        if (lifecycle is not null)
        {
            SessionState state;
            try
            {
                state = await lifecycle.TerminateAsync(confirmedTarget, cancellationToken);
            }
            catch (SessionOperationBusyException)
            {
                throw new UpdateRestartRefusedException(UpdateRestartRefusalReason.SessionBusy);
            }
            if (state != SessionState.Stopped)
                throw new InvalidOperationException("The owned session has not confirmed it stopped. Retry after shutdown completes.");
        }
        await releaseOwnerAsync(cancellationToken);
    }
}
