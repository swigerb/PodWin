using PodWin.Core.Shells;

namespace PodWin.Presentation;

/// <summary>
/// The diagnostics log of a shell launch. It takes a state and a reason and nothing else, so no container name, ID, session
/// name, path, input or output can reach it. The number in the line is the reason (zero is left out).
/// </summary>
public sealed class ShellLaunchDiagnostics(LocalDiagnostics diagnostics) : IShellLaunchLog
{
    public void Record(ShellLaunchState state, ShellLaunchReason reason)
    {
        if (EventFor(state) is { } operation)
            diagnostics.Record(operation, reason == ShellLaunchReason.None ? null : (int)reason);
    }

    /// <summary>The event of a state. A shell that is still pending or starting is not an event yet.</summary>
    public static DiagnosticEvent? EventFor(ShellLaunchState state) => state switch
    {
        ShellLaunchState.Pending or ShellLaunchState.Running => null,
        ShellLaunchState.Opened => DiagnosticEvent.ShellOpened,
        ShellLaunchState.Ended => DiagnosticEvent.ShellEnded,
        ShellLaunchState.ShellNotFound => DiagnosticEvent.ShellNotFound,
        ShellLaunchState.StartFailed => DiagnosticEvent.ShellStartFailed,
        ShellLaunchState.ConnectionLost => DiagnosticEvent.ShellConnectionLost,
        ShellLaunchState.NoBroker => DiagnosticEvent.ShellNoBroker,
        ShellLaunchState.TerminalNotStarted => DiagnosticEvent.ShellTerminalNotStarted,
        ShellLaunchState.ElevationDiffers => DiagnosticEvent.ShellElevationDiffers,
        ShellLaunchState.Refused => DiagnosticEvent.ShellRefused,
        ShellLaunchState.Declined => DiagnosticEvent.ShellDeclined,
        ShellLaunchState.Cancelled => DiagnosticEvent.ShellCancelled,
        ShellLaunchState.Abandoned => DiagnosticEvent.ShellAbandoned,
        ShellLaunchState.Unavailable => DiagnosticEvent.ShellUnavailable,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
