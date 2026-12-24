namespace PodWin.Core;

public sealed class ExternalSessionDiscovery(WslcClient client)
{
    public async Task<IReadOnlyList<RuntimeSession>> ListAsync(CancellationToken cancellationToken)
    {
        var environment = await client.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        return Array.AsReadOnly(environment.Sessions.ToArray());
    }
}

public sealed class SessionShutdownCoordinator(OwnedSessionService ownedSession)
{
    public Task ShutdownAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken,
        SessionCreationRequest? confirmedUnknownRequest = null) =>
        ownedSession.ShutdownAsync(confirmedTarget, cancellationToken, confirmedUnknownRequest);
}

public enum SessionLaunchFailureKind
{
    None,
    ConsentRequired,
    Busy,
    InvalidRequest,
    StorageUnavailable,
    RetainedSessionExists,
    RetainedSessionUnusable,
    OutcomeUnknown,
    Canceled,
    Failed,
    CapabilityUnavailable
}

public sealed record SessionLaunchOutcome(
    SessionLaunchFailureKind FailureKind, RuntimeSession? Target, string Message,
    string? RepairableStoragePath = null, WslcSdkFailure SdkFailure = WslcSdkFailure.None)
{
    public bool Succeeded => FailureKind == SessionLaunchFailureKind.None;
}

/// <summary>Explicitly authorizes an exact-session read that may start its VM.</summary>
public sealed class SessionLaunchCoordinator(OwnedSessionService ownedSession)
{
    public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
        ownedSession.ObserveWithReadAsync(confirmedTarget, cancellationToken);

    public Task<SessionLaunchOutcome> CreateAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken) =>
        LaunchAsync(request, confirmedRequest, ownedSession.CreateAsync, cancellationToken);

    public Task<SessionLaunchOutcome> ReconnectAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken) =>
        LaunchAsync(request, confirmedRequest, ownedSession.ReconnectAsync, cancellationToken);

    private static async Task<SessionLaunchOutcome> LaunchAsync(
        SessionCreationRequest request,
        SessionCreationRequest? confirmedRequest,
        Func<SessionCreationRequest, SessionCreationRequest?, CancellationToken, Task<SessionLifecycle>> launch,
        CancellationToken cancellationToken)
    {
        if (request != confirmedRequest)
            return Failure(SessionLaunchFailureKind.ConsentRequired);
        if (cancellationToken.IsCancellationRequested)
            return Failure(SessionLaunchFailureKind.Canceled);

        try
        {
            var lifecycle = await launch(request, confirmedRequest, cancellationToken).ConfigureAwait(false);
            return new(SessionLaunchFailureKind.None, lifecycle.Target,
                "Session setup completed. State remains unknown until a consented observation succeeds.");
        }
        catch (SessionOperationBusyException)
        {
            return Failure(SessionLaunchFailureKind.Busy);
        }
        catch (SessionCapabilityUnavailableException)
        {
            return Failure(SessionLaunchFailureKind.CapabilityUnavailable);
        }
        catch (SessionNameInUseException)
        {
            // Another program's session has the name, found before anything started: a known result, nothing is held.
            return Failure(SessionLaunchFailureKind.Failed, WslcSdkFailure.SessionNameInUse);
        }
        catch (SessionOwnerException exception)
        {
            // A refused name is a known result: WSLc created nothing. Any other failed call leaves the outcome unknown.
            var cause = WslcSdkFailures.Classify(exception);
            return Failure(
                cause == WslcSdkFailure.SessionNameInUse
                    ? SessionLaunchFailureKind.Failed
                    : SessionLaunchFailureKind.OutcomeUnknown,
                cause);
        }
        catch (OperationCanceledException)
        {
            return Failure(SessionLaunchFailureKind.OutcomeUnknown);
        }
        catch (ArgumentException)
        {
            return Failure(SessionLaunchFailureKind.InvalidRequest);
        }
        catch (RetainedSessionStorageExistsException exception)
        {
            return new(SessionLaunchFailureKind.RetainedSessionExists, null, exception.Message);
        }
        catch (RetainedSessionStorageUnusableException)
        {
            return Failure(SessionLaunchFailureKind.RetainedSessionUnusable);
        }
        catch (SessionStorageUnavailableException exception)
        {
            return new(SessionLaunchFailureKind.StorageUnavailable, null, exception.Message,
                exception.RepairablePath);
        }
        catch (SessionStorageOperationException)
        {
            return Failure(SessionLaunchFailureKind.StorageUnavailable);
        }
        catch (Exception exception)
        {
            return Failure(SessionLaunchFailureKind.Failed, WslcSdkFailures.Classify(exception));
        }
    }

    // A classified failure names a cause the user can fix. The kind still says what PodWin knows about the session.
    private static SessionLaunchOutcome Failure(
        SessionLaunchFailureKind kind, WslcSdkFailure sdkFailure = WslcSdkFailure.None) => new(kind, null, kind switch
    {
        SessionLaunchFailureKind.ConsentRequired =>
            "Confirm these exact session settings before creating or reconnecting.",
        SessionLaunchFailureKind.Busy => "Another session operation is in progress.",
        SessionLaunchFailureKind.InvalidRequest => "The session settings are invalid.",
        SessionLaunchFailureKind.StorageUnavailable => string.Empty,
        SessionLaunchFailureKind.RetainedSessionExists =>
            "A retained PodWin session already exists on this PC. Choose Reconnect to use it. " +
            "To start a new session instead, first remove the retained session; " +
            "see the Stored data section of the user guide.",
        SessionLaunchFailureKind.RetainedSessionUnusable => string.Empty,
        SessionLaunchFailureKind.OutcomeUnknown =>
            "The session operation outcome is unknown. Check the session before retrying.",
        SessionLaunchFailureKind.Canceled => "The operation was canceled before it started.",
        SessionLaunchFailureKind.CapabilityUnavailable =>
            "This PC is not qualified to create an owned session. Nothing was started or kept.",
        _ => "The session could not be created or reconnected."
    }, null, sdkFailure);
}
