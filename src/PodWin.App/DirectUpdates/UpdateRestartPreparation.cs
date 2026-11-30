using PodWin.Core;

namespace PodWin.App.DirectUpdates;

internal static class UpdateRestartPreparation
{
    internal static async Task PrepareAsync(SessionLifecycle? lifecycle, RuntimeSession? confirmedTarget,
        Func<CancellationToken, Task> releaseOwnerAsync, CancellationToken cancellationToken)
    {
        if (lifecycle is not null &&
            await lifecycle.TerminateAsync(confirmedTarget, cancellationToken) != SessionState.Stopped)
            throw new InvalidOperationException("The owned session has not confirmed it stopped. Retry after shutdown completes.");
        await releaseOwnerAsync(cancellationToken);
    }
}
