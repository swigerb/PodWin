namespace PodWin.Core.Shells;

/// <summary>
/// Where a shell launch is, or how it ended. Each end state is one row of the design's result table, so the
/// interface can pick its text from the state alone. Every launch ends in exactly one end state, whatever goes wrong on
/// the way.
/// </summary>
public enum ShellLaunchState
{
    /// <summary>PodWin started Windows Terminal with the broker, and the broker has not connected yet. Counts as an open shell.</summary>
    Pending,
    /// <summary><c>wslc</c> was started and is inside the first seconds. Counts as an open shell.</summary>
    Running,
    /// <summary>
    /// <c>wslc</c> has run for the whole first window. Counts as an open shell. PodWin cannot observe that the shell is in
    /// Windows Terminal, only that <c>wslc</c> runs, so the banner says "Shell opened for {name}." and not "in Windows
    /// Terminal".
    /// </summary>
    Opened,
    /// <summary>Exit 0, or an exit after the first window.</summary>
    Ended,
    /// <summary>Exit 126 or 127 inside the first window: the image may not have the shell.</summary>
    ShellNotFound,
    /// <summary>Any other failure inside the first window, or <c>wslc</c> could not be started.</summary>
    StartFailed,
    /// <summary>
    /// The pipe broke, or ended without the report that <c>wslc</c> ended, after the request was sent. The shell and programs
    /// started in it may keep running.
    /// </summary>
    ConnectionLost,
    /// <summary>No broker connected before the token ended.</summary>
    NoBroker,
    TerminalNotStarted,
    /// <summary>
    /// The program that connected is not at PodWin's elevation, or its token cannot be read, which is all that a process
    /// that is not elevated sees of one that is. The state does not say which side is elevated. Nothing was sent.
    /// </summary>
    ElevationDiffers,
    /// <summary>PodWin went no further and nothing was started; the reason says which check failed.</summary>
    Refused,
    /// <summary>
    /// Nothing was sent. The session or container changed since the review, or PodWin couldn't confirm within 15 seconds
    /// that it hadn't. The reason says which.
    /// </summary>
    Declined,
    /// <summary>The caller canceled before the request was sent. Nothing was started.</summary>
    Cancelled,
    /// <summary>
    /// The caller canceled after the request was sent. The broker may have started <c>wslc</c> and PodWin no longer follows
    /// it, so a shell may be running that PodWin does not list.
    /// </summary>
    Abandoned,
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
    /// <summary>The check before the request said that the session or container is no longer the reviewed one.</summary>
    ContainerChanged,
    /// <summary>The check before the request failed or did not answer within 15 seconds, so nothing could be confirmed.</summary>
    NotConfirmed,
    /// <summary>Something that PodWin did not expect went wrong before the request was sent. Nothing was started.</summary>
    UnexpectedFailure
}

public sealed record ShellLaunchResult(
    ShellLaunchState State, ShellLaunchReason Reason = ShellLaunchReason.None, int? ExitCode = null);

public sealed record ShellLaunchRequest(
    string SessionName, string ContainerId, string ShellPath, ShellBrokerTexts Texts, string DeclinedText);

/// <summary>
/// Asks the interface, just before the request is sent, whether the session and container are still the reviewed ones.
/// No, a failure, and no answer within 15 seconds all decline the launch, because nothing was confirmed. The limit holds
/// for a guard that ignores its cancellation token too, but a guard should honor it so that its work stops.
/// </summary>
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
