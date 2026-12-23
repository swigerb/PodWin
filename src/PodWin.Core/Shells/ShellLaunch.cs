namespace PodWin.Core.Shells;

/// <summary>
/// Where a shell launch is, or how it ended. Each end state is one row of the design's result table, so the
/// interface can pick its text from the state alone.
/// </summary>
public enum ShellLaunchState
{
    /// <summary>The pipe is open and Windows Terminal is starting. Counts as an open shell.</summary>
    Pending,
    /// <summary><c>wslc</c> was started and is inside the first seconds. Counts as an open shell.</summary>
    Running,
    /// <summary><c>wslc</c> has run for the whole first window. Counts as an open shell.</summary>
    Opened,
    /// <summary>Exit 0, or an exit after the first window.</summary>
    Ended,
    /// <summary>Exit 126 or 127 inside the first window: the image may not have the shell.</summary>
    ShellNotFound,
    /// <summary>Any other failure inside the first window, or <c>wslc</c> could not be started.</summary>
    StartFailed,
    ConnectionLost,
    /// <summary>No broker connected before the token ended.</summary>
    NoBroker,
    TerminalNotStarted,
    ElevationDiffers,
    /// <summary>PodWin went no further and nothing was started; the reason says which check failed.</summary>
    Refused,
    /// <summary>The session or container changed since the review. Nothing was sent.</summary>
    Declined,
    Cancelled,
    /// <summary>Nothing was started because a prerequisite is missing; the reason says which.</summary>
    Unavailable
}

public enum ShellLaunchReason
{
    None,
    InvalidRequest,
    BrokerNotPackaged,
    BrokerAliasMissing,
    BrokerPathUnsafe,
    TerminalMissing,
    TerminalAliasOff,
    PipeUnavailable,
    PeerNotRunning,
    PeerStartedLate,
    PeerUnverifiable,
    UserDiffers,
    PackageDiffers,
    ImageDiffers,
    PeerClosedEarly,
    ProtocolError,
    ContainerChanged
}

public sealed record ShellLaunchResult(
    ShellLaunchState State, ShellLaunchReason Reason = ShellLaunchReason.None, int? ExitCode = null);

public sealed record ShellLaunchRequest(
    string SessionName, string ContainerId, string ShellPath, ShellBrokerTexts Texts, string DeclinedText);

/// <summary>Asks the interface, just before the request is sent, whether the session and container are still the reviewed ones.</summary>
public interface IShellLaunchGuard
{
    ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The log of a shell launch takes states and reasons and nothing else, so no name, ID, path, input or output can
/// reach it.
/// </summary>
public interface IShellLaunchLog
{
    void Record(ShellLaunchState state, ShellLaunchReason reason);
}

public sealed class NullShellLaunchLog : IShellLaunchLog
{
    public static readonly NullShellLaunchLog Instance = new();

    public void Record(ShellLaunchState state, ShellLaunchReason reason)
    {
    }
}

/// <summary>The one rule for how a <c>wslc</c> exit counts. The broker and PodWin both use it.</summary>
public static class ShellExitClassifier
{
    public static ShellLaunchState Classify(int exitCode, TimeSpan elapsed, TimeSpan earlyExitWindow)
    {
        if (exitCode == 0 || elapsed >= earlyExitWindow)
            return ShellLaunchState.Ended;
        return exitCode is 126 or 127 ? ShellLaunchState.ShellNotFound : ShellLaunchState.StartFailed;
    }
}
