using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What <b>Switch to PodWin session</b> would do from an external connection.</summary>
public enum SessionSwitchPlan
{
    /// <summary>The switch is not offered. The flyout shows its own text and action for that state.</summary>
    None,

    /// <summary>No PodWin session exists. The settings form comes first, then one review, then PodWin creates it.</summary>
    Create,

    /// <summary>PodWin kept a session from before and can reopen it.</summary>
    Reopen,

    /// <summary>PodWin holds the session, but nothing has proven that it runs.</summary>
    Check,

    /// <summary>PodWin holds the session and has proven that it runs.</summary>
    UseRunning
}

/// <summary>
/// Why Pull, Load, and Run can't use the connection. Every entry point reads this, so each one says the same thing and
/// offers the same action.
/// </summary>
public enum SessionNeed
{
    /// <summary>The connection is the PodWin session and PodWin has proven that it runs, or nothing is connected.</summary>
    None,

    /// <summary>The connected session belongs to another program, so it is read-only.</summary>
    AnotherProgram,

    /// <summary>The PodWin session is the connection, but PodWin couldn't confirm that it runs.</summary>
    NotConfirmed,

    /// <summary>PodWin is switching to its session or working on it, so the page waits for the result.</summary>
    Working
}

public static class SessionSwitchPlanner
{
    /// <summary>
    /// What stands between the connection and Pull, Load, and Run. Another program's session is read-only. The PodWin
    /// session needs a confirmed run first: a session that ended late, a check that failed, and an unknown result all
    /// leave it unconfirmed. While PodWin changes or checks its own session, the page waits for that result and says so.
    /// </summary>
    public static SessionNeed NeedFor(SessionStatusInput input, bool switching = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.ConnectedSessionName is null)
            return SessionNeed.None;
        if (switching)
            return SessionNeed.Working;
        if (!input.ConnectedIsOwned)
            return SessionNeed.AnotherProgram;
        if (input.OwnedOperation != SessionStatusOperation.None)
            return SessionNeed.Working;
        return input.OwnedState == SessionState.Running && !input.OwnedOutcomeUnknown && !input.OwnedFlowFailed
            ? SessionNeed.None
            : SessionNeed.NotConfirmed;
    }

    /// <summary>
    /// Offers the switch only from an external connection and only for a PodWin session that PodWin can use. A kept
    /// session that can't be reused, a folder that needs repair or removal, a stopped session, an unknown result, and
    /// a kept-session check that failed all keep their own text and action.
    /// </summary>
    public static SessionSwitchPlan For(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.ConnectedSessionName is null || input.ConnectedIsOwned)
            return SessionSwitchPlan.None;
        if (!input.OwnedSessionsSupported || !input.RuntimeReady || !input.HasSuccessfulDiscovery ||
            input.DiscoveryFailed || input.DiscoveryInProgress ||
            input.OwnedOperation != SessionStatusOperation.None)
            return SessionSwitchPlan.None;
        if (input.HasOwnedTarget)
        {
            if (input.OwnedState == SessionState.Stopped)
                return SessionSwitchPlan.None;
            return input.OwnedState == SessionState.Running && !input.OwnedOutcomeUnknown && !input.OwnedFlowFailed
                ? SessionSwitchPlan.UseRunning
                : SessionSwitchPlan.Check;
        }

        if (input.SetupHold != SessionSetupHold.None || input.RetainedSessionProbeInFlight ||
            input.RetainedSessionProbeFailed)
            return SessionSwitchPlan.None;
        return input.RetainedSession switch
        {
            RetainedSessionProbeResult.None => SessionSwitchPlan.Create,
            RetainedSessionProbeResult.Reusable => SessionSwitchPlan.Reopen,
            _ => SessionSwitchPlan.None
        };
    }
}

/// <summary>
/// What the review names: the connection that closes, the PodWin session, and the settings when the session is created
/// or reopened.
/// </summary>
public sealed record SessionSwitchReview(
    SessionSwitchPlan Plan,
    RuntimeSession Connection,
    string PodWinSessionName,
    RuntimeSession? PodWinSession,
    SessionCreationRequest? Settings);

public enum SessionSwitchOutcome
{
    Switched,

    /// <summary>The person canceled. Nothing was dispatched and nothing changed.</summary>
    Canceled,

    /// <summary>The switch was not offered, or changed while a dialog was open. Nothing was dispatched.</summary>
    NotOffered,

    /// <summary>The PodWin session could not be proven. The current connection never closed.</summary>
    FailedBeforeClose,

    /// <summary>The current connection closed, then the connection to the PodWin session failed.</summary>
    FailedAfterClose
}

public sealed record SessionSwitchResult(
    SessionSwitchOutcome Outcome,
    RuntimeSession? Connection = null,
    RuntimeSession? PodWinSession = null,
    Exception? Failure = null);

/// <summary>Raised when the PodWin session could not be proven to run. The text says why, in the person's language.</summary>
public sealed class SessionSwitchPrepareException(string detail) : InvalidOperationException(detail)
{
    public string Detail { get; } = detail;
}

public interface ISessionSwitchPorts
{
    /// <summary>The external connection that would close, or null when PodWin isn't connected to one.</summary>
    RuntimeSession? Connection { get; }

    /// <summary>The plan that applies right now.</summary>
    SessionSwitchPlan CurrentPlan();

    /// <summary>The settings form. Returns null when the person cancels it.</summary>
    Task<SessionCreationRequest?> ChooseSettingsAsync(CancellationToken cancellationToken);

    SessionSwitchReview Describe(SessionSwitchPlan plan, RuntimeSession connection, SessionCreationRequest? chosen);

    /// <summary>The one review. Returns false for <b>Cancel</b>, which is the default.</summary>
    Task<bool> ReviewAsync(SessionSwitchReview review, CancellationToken cancellationToken);

    /// <summary>
    /// Creates, reopens, or checks the PodWin session while the connection stays open, and returns it only when it is
    /// proven to run. Throws <see cref="SessionSwitchPrepareException"/> otherwise.
    /// </summary>
    Task<RuntimeSession> PrepareAsync(
        SessionSwitchPlan plan, SessionCreationRequest? chosen, CancellationToken cancellationToken);

    /// <summary>Clears PodWin's own connection state. It stops, terminates, and changes nothing in any session.</summary>
    void CloseConnection(RuntimeSession connection);

    Task ConnectToPodWinSessionAsync(RuntimeSession target, CancellationToken cancellationToken);
}

/// <summary>
/// One command behind every entry point: review, then create, reopen, or check the PodWin session while the current
/// connection stays open, then close that connection, then connect to the PodWin session. Cancel dispatches nothing.
/// </summary>
public static class SessionSwitchFlow
{
    public static async Task<SessionSwitchResult> RunAsync(
        ISessionSwitchPorts ports, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ports);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = ports.Connection;
        var plan = ports.CurrentPlan();
        if (connection is null || plan == SessionSwitchPlan.None)
            return new(SessionSwitchOutcome.NotOffered);

        SessionCreationRequest? chosen = null;
        if (plan == SessionSwitchPlan.Create)
        {
            chosen = await ports.ChooseSettingsAsync(cancellationToken);
            if (chosen is null)
                return new(SessionSwitchOutcome.Canceled);
            if (!StillOffered(ports, connection, plan))
                return new(SessionSwitchOutcome.NotOffered);
        }

        var review = ports.Describe(plan, connection, chosen);
        if (!await ports.ReviewAsync(review, cancellationToken))
            return new(SessionSwitchOutcome.Canceled);
        // The review covers exactly this connection and plan. If either changed while it was open, nothing runs.
        if (!StillOffered(ports, connection, plan))
            return new(SessionSwitchOutcome.NotOffered);

        RuntimeSession target;
        try
        {
            target = await ports.PrepareAsync(plan, chosen, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new(SessionSwitchOutcome.FailedBeforeClose, connection, null, failure);
        }

        if (ports.Connection != connection)
            return new(SessionSwitchOutcome.FailedBeforeClose, connection, target,
                new InvalidOperationException("The connection changed while the PodWin session was prepared."));
        ports.CloseConnection(connection);
        try
        {
            await ports.ConnectToPodWinSessionAsync(target, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new(SessionSwitchOutcome.FailedAfterClose, connection, target, failure);
        }

        return new(SessionSwitchOutcome.Switched, connection, target);
    }

    private static bool StillOffered(
        ISessionSwitchPorts ports, RuntimeSession connection, SessionSwitchPlan plan) =>
        ports.Connection == connection && ports.CurrentPlan() == plan;
}
