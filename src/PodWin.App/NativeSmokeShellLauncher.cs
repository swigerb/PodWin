using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.App;

// Excluded from every configuration except NativeSmoke. It stands in for the Windows launcher of Open shell: it starts no
// terminal and no process, and it answers with the outcome that the shell chosen in the review selects. The trace gets state
// words only, like the real log.
internal sealed class NativeSmokeShellLauncher(NativeSmokeRuntime runtime) : IContainerShellLauncher
{
    // The shells that select an outcome. Any other path opens, and stays open until the window closes.
    internal const string MissingShellPath = "/bin/bash";
    internal const string FailingShellPath = "/opt/podwin/fails";
    internal const string NoTerminalPath = "/opt/podwin/no-terminal";
    // Opens like any other shell, but stays "opening" for a few seconds, so that a journey can look at the status line.
    internal const string SlowShellPath = "/opt/podwin/slow";

    private static readonly TimeSpan step = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan slowStep = TimeSpan.FromSeconds(4);

    private int terminalMissing;

    public ShellLaunchReason CheckPrerequisites() =>
        Volatile.Read(ref terminalMissing) != 0 ? ShellLaunchReason.TerminalMissing : ShellLaunchReason.None;

    public async Task<ShellLaunchResult> LaunchAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(progress);
        runtime.RecordShell("launch");

        // Windows Terminal goes missing while the launch starts. The next menu says so too.
        if (request.ShellPath == NoTerminalPath)
        {
            Interlocked.Exchange(ref terminalMissing, 1);
            return End(progress, new(ShellLaunchState.Unavailable, ShellLaunchReason.TerminalMissing));
        }

        try
        {
            progress.Report(ShellLaunchState.Pending);
            await Task.Delay(step, cancellationToken);
            if (!await guard.IsStillValidAsync(cancellationToken))
                return End(progress, new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged));
            runtime.RecordShell("sent");
            progress.Report(ShellLaunchState.Running);
            await Task.Delay(request.ShellPath == SlowShellPath ? slowStep : step, cancellationToken);
            if (request.ShellPath == MissingShellPath)
                return End(progress, new(ShellLaunchState.ShellNotFound, ShellLaunchReason.None, 127));
            if (request.ShellPath == FailingShellPath)
                return End(progress, new(ShellLaunchState.StartFailed, ShellLaunchReason.None, 1));
            runtime.RecordShell("opened");
            progress.Report(ShellLaunchState.Opened);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return End(progress, new(ShellLaunchState.Ended, ShellLaunchReason.None, 0));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The window closed. Like the real launch, this one is abandoned and the shell is left to run.
            return End(progress, new(ShellLaunchState.Abandoned));
        }
    }

    private ShellLaunchResult End(IProgress<ShellLaunchState> progress, ShellLaunchResult result)
    {
        runtime.RecordShell(result.State.ToString().ToLowerInvariant());
        progress.Report(result.State);
        return result;
    }
}
