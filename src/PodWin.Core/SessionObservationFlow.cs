namespace PodWin.Core;

/// <summary>
/// UI-independent consumer for a specific observe confirmation. Construction performs no reads.
/// The UI must show the exact target and warn that observing may start its VM before confirming.
/// </summary>
public sealed class SessionObservationFlow(
    OwnedSessionService ownedSession, SessionLaunchCoordinator launch)
{
    public RuntimeSession? Target => ownedSession.Lifecycle?.Target;

    // Read the live owner state rather than caching Running across failures or termination.
    public SessionState State => ownedSession.Lifecycle?.State ?? SessionState.Unknown;

    public async Task<SessionState> ObserveAsync(
        RuntimeSession? confirmedTarget, bool hasExplicitConsent, CancellationToken cancellationToken)
    {
        if (!hasExplicitConsent || confirmedTarget is null || confirmedTarget != Target)
            throw new InvalidOperationException("Explicit consent to observe this exact owned session is required.");

        await launch.ObserveAsync(confirmedTarget, cancellationToken).ConfigureAwait(false);
        return State;
    }
}
