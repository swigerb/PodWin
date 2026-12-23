using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// The coordinator and an in-process broker talk over a real named pipe. The Windows parts (processes, packages,
// Windows Terminal, wslc) are replaced, so nothing here starts wslc or Windows Terminal.
[SupportedOSPlatform("windows")]
public sealed class ShellLaunchCoordinatorTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    private static readonly string[] expectedWslcArguments =
        ["--session", "PodWin", "container", "exec", "--interactive", "--tty", ShellTestData.ContainerId, "/bin/sh"];

    private static Task AdvanceUntilAsync(ShellHarness harness, Func<bool> condition, TimeSpan step) =>
        harness.AdvanceUntilAsync(condition, step, patience);

    private static async Task<(ShellLaunchResult Result, int? BrokerExit)> FinishAsync(
        ShellHarness harness, Task<ShellLaunchResult> run)
    {
        var result = await run.WaitAsync(patience);
        int? exit = null;
        if (harness.Terminal.BrokerTask is { } brokerTask)
        {
            await brokerTask.WaitAsync(patience);
            exit = await harness.BrokerExit!;
        }
        return (result, exit);
    }

    private static bool PipeExists(ShellLaunchToken? token) =>
        token is not null && Directory.EnumerateFiles(@"\\.\pipe\", token.PipeName).Any();

    private static async Task RunningAsync(Task<ShellLaunchResult> run, ShellHarness harness)
    {
        await harness.Progress.WaitForAsync(ShellLaunchState.Running);
        Assert.False(run.IsCompleted);
    }

    [Fact]
    public async Task AShellThatRunsPastTheFirstSecondsIsOpenedAndThenEndedWithTheExactWslcArguments()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await RunningAsync(run, harness);

        Assert.Equal(expectedWslcArguments, Assert.Single(harness.Wslc.Arguments));
        Assert.DoesNotContain(ShellLaunchState.Opened, harness.Progress.States);
        await AdvanceUntilAsync(harness, () => harness.Progress.States.Contains(ShellLaunchState.Opened), TimeSpan.FromSeconds(1));
        harness.Wslc.Exit.SetResult(0);
        var (result, brokerExit) = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Ended, ShellLaunchReason.None, 0), result);
        Assert.Equal(
            [ShellLaunchState.Pending, ShellLaunchState.Running, ShellLaunchState.Opened, ShellLaunchState.Ended],
            harness.Progress.States);
        Assert.Equal(0, brokerExit);
        Assert.Equal(["Banner line"], harness.Console.Lines);
        Assert.Equal(0, harness.Console.EnterWaits);
        Assert.Equal((1, 1), (harness.Console.GuardsOpened, harness.Console.GuardsClosed));
        Assert.Equal(ShellTestData.BrokerAlias, harness.Terminal.BrokerPath);
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Theory]
    [InlineData(0, ShellLaunchState.Ended, false)]
    [InlineData(1, ShellLaunchState.StartFailed, true)]
    [InlineData(2, ShellLaunchState.StartFailed, true)]
    [InlineData(126, ShellLaunchState.ShellNotFound, true)]
    [InlineData(127, ShellLaunchState.ShellNotFound, true)]
    [InlineData(128, ShellLaunchState.StartFailed, true)]
    public async Task AnExitInsideTheFirstWindowIsClassifiedByItsCode(int exitCode, ShellLaunchState expected, bool windowStays)
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await RunningAsync(run, harness);

        harness.Wslc.Exit.SetResult(exitCode);
        var (result, brokerExit) = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(expected, ShellLaunchReason.None, exitCode), result);
        Assert.DoesNotContain(ShellLaunchState.Opened, harness.Progress.States);
        // PodWin got the code over the pipe. The window ends with 0 after the person pressed Enter.
        Assert.Equal(0, brokerExit);
        Assert.Equal(windowStays ? 1 : 0, harness.Console.EnterWaits);
        var lines = harness.Console.Lines;
        Assert.Equal("Banner line", lines[0]);
        if (windowStays)
        {
            // wslc wrote its own error. The broker adds PodWin's line and keeps the window open.
            Assert.Equal(exitCode is 126 or 127 ? "No such shell" : "Ended early", lines[1]);
            Assert.Equal("Press Enter to close.", lines[2]);
        }
        else
        {
            Assert.Single(lines);
        }
    }

    [Fact]
    public async Task ASlowExit127IsAnEndedShellAndTheWindowIsNotHeldOpen()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await RunningAsync(run, harness);
        await AdvanceUntilAsync(harness, () => harness.Progress.States.Contains(ShellLaunchState.Opened), TimeSpan.FromSeconds(1));

        harness.Wslc.Exit.SetResult(127);
        var (result, brokerExit) = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Ended, ShellLaunchReason.None, 127), result);
        Assert.Equal(0, brokerExit);
        Assert.Equal(["Banner line"], harness.Console.Lines);
        Assert.Equal(0, harness.Console.EnterWaits);
    }

    [Fact]
    public async Task AnExitJustInsideTheFirstWindowIsStillAFailedStart()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await RunningAsync(run, harness);

        // The broker's clock stands at 9 seconds when wslc ends, and PodWin's timer has not fired.
        harness.Time.Advance(TimeSpan.FromSeconds(9));
        harness.Wslc.Exit.SetResult(127);
        var (result, _) = await FinishAsync(harness, run);

        Assert.Equal(ShellLaunchState.ShellNotFound, result.State);
        Assert.DoesNotContain(ShellLaunchState.Opened, harness.Progress.States);
    }

    [Fact]
    public async Task AWslcThatCannotBeStartedIsAFailedStartAndTheWindowSaysSo()
    {
        await using var harness = new ShellHarness();
        harness.Wslc.StartFailure = new ShellProcessStartException("blocked");
        var run = harness.RunAsync();

        var (result, brokerExit) = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.StartFailed), result);
        Assert.Equal(0, brokerExit);
        Assert.Equal(["Banner line", "Could not start", "Press Enter to close."], harness.Console.Lines);
        Assert.Equal(1, harness.Console.EnterWaits);
        Assert.DoesNotContain(ShellLaunchState.Running, harness.Progress.States);
    }

    [Fact]
    public async Task AWindowWithoutAKeyboardDoesNotWaitForEnterAndEndsWithTheCodeOfTheFailure()
    {
        await using var harness = new ShellHarness();
        harness.Console.IsInteractive = false;
        harness.Wslc.StartFailure = new ShellProcessStartException("blocked");

        var (_, brokerExit) = await FinishAsync(harness, harness.RunAsync());

        Assert.Equal(0, harness.Console.EnterWaits);
        Assert.Contains("Could not start", harness.Console.Lines);
        Assert.Equal(ShellBrokerExitCodes.StartFailed, brokerExit);
    }

    [Fact]
    public async Task APipeThatBreaksBeforeWslcEndsIsALostConnectionAndWslcIsLeftAlone()
    {
        await using var harness = new ShellHarness();
        var capture = new CapturingServerFactory(harness.Pipes);
        harness.Pipes = capture;
        var run = harness.RunAsync();
        await RunningAsync(run, harness);

        // PodWin's end of the pipe goes away, as if PodWin closed.
        await capture.Accepted!.DisposeAsync();
        var result = await run.WaitAsync(patience);
        Assert.Equal(new ShellLaunchResult(ShellLaunchState.ConnectionLost), result);
        harness.Wslc.Exit.SetResult(3);

        // The broker does not end or touch wslc. It reports into the void and ends when wslc ends, with 0 like any shell window.
        Assert.Equal(0, await harness.BrokerExit!.WaitAsync(patience));
        Assert.Equal(1, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task ABrokerThatVanishesIsALostConnection()
    {
        await using var harness = new ShellHarness();
        var client = new CapturingClient(harness.Client);
        harness.Client = client;
        var run = harness.RunAsync();
        await RunningAsync(run, harness);

        await client.Connection!.DisposeAsync();

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.ConnectionLost), await run.WaitAsync(patience));
        harness.Wslc.Exit.SetResult(0);
    }

    [Fact]
    public async Task NoBrokerWithinThirtySecondsIsReportedAndTheNameIsGone()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        var run = harness.RunAsync();
        await harness.Progress.WaitForAsync(ShellLaunchState.Pending);
        Assert.True(PipeExists(harness.Terminal.Token));

        await AdvanceUntilAsync(harness, () => run.IsCompleted, TimeSpan.FromSeconds(5));

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.NoBroker), await run);
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Theory]
    [InlineData(WindowsTerminalStartResult.StartFailed, ShellLaunchState.TerminalNotStarted, ShellLaunchReason.None)]
    [InlineData(WindowsTerminalStartResult.PackageMissing, ShellLaunchState.Unavailable, ShellLaunchReason.TerminalMissing)]
    [InlineData(WindowsTerminalStartResult.AliasMissing, ShellLaunchState.Unavailable, ShellLaunchReason.TerminalAliasOff)]
    [InlineData(WindowsTerminalStartResult.PathRefused, ShellLaunchState.Unavailable, ShellLaunchReason.BrokerPathUnsafe)]
    public async Task ATerminalThatCannotBeStartedEndsTheLaunchAtOnceAndClosesThePipe(
        WindowsTerminalStartResult start, ShellLaunchState state, ShellLaunchReason reason)
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Result = start;

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(state, reason), result);
        Assert.Equal(1, harness.Terminal.StartCount);
        Assert.False(PipeExists(harness.Terminal.Token));
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.DoesNotContain(ShellLaunchState.Pending, harness.Progress.States);
    }

    [Theory]
    [InlineData(WindowsTerminalAvailability.PackageMissing, ShellLaunchReason.TerminalMissing)]
    [InlineData(WindowsTerminalAvailability.AliasMissing, ShellLaunchReason.TerminalAliasOff)]
    public async Task AMissingTerminalIsReportedBeforeAnythingIsOpened(
        WindowsTerminalAvailability availability, ShellLaunchReason reason)
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Availability = availability;

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Unavailable, reason), result);
        Assert.Equal(0, harness.Terminal.StartCount);
    }

    [Fact]
    public async Task ABuildWithoutPackageIdentityOrBrokerAliasIsUnavailableWithItsReason()
    {
        await using var direct = new ShellHarness();
        direct.Environment.CurrentPackageFamilyName = null;
        await using var switchedOff = new ShellHarness();
        switchedOff.Environment.Files.Remove(ShellTestData.BrokerAlias);

        Assert.Equal(
            new ShellLaunchResult(ShellLaunchState.Unavailable, ShellLaunchReason.BrokerNotPackaged),
            await direct.RunAsync().WaitAsync(patience));
        Assert.Equal(
            new ShellLaunchResult(ShellLaunchState.Unavailable, ShellLaunchReason.BrokerAliasMissing),
            await switchedOff.RunAsync().WaitAsync(patience));
        Assert.Equal(0, direct.Terminal.StartCount + switchedOff.Terminal.StartCount);
    }

    [Fact]
    public async Task APipeThatCannotBeCreatedStopsTheLaunchBeforeTerminalStarts()
    {
        await using var harness = new ShellHarness();
        harness.Pipes = new ThrowingServerFactory();

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Unavailable, ShellLaunchReason.PipeUnavailable), result);
        Assert.Equal(0, harness.Terminal.StartCount);
    }

    [Fact]
    public async Task ARequestThatBreaksTheSharedRulesStartsNothing()
    {
        await using var harness = new ShellHarness();

        var result = await harness.RunAsync(ShellTestData.Request(session: "-session")).WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.InvalidRequest), result);
        Assert.Equal(0, harness.Terminal.StartCount);
    }

    [Fact]
    public async Task CancelingWhileTerminalOpensClosesThePipeAndReportsCancelled()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        using var cancel = new CancellationTokenSource();
        var run = harness.RunAsync(cancellationToken: cancel.Token);
        await harness.Progress.WaitForAsync(ShellLaunchState.Pending);

        await cancel.CancelAsync();

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Cancelled), await run.WaitAsync(patience));
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Fact]
    public async Task WhenTheSessionOrContainerChangedAfterTheReviewNothingIsSentAndTheWindowSaysSo()
    {
        await using var harness = new ShellHarness();
        var guard = new FixedGuard(stillValid: false);

        var (result, brokerExit) = await FinishAsync(harness, harness.RunAsync(guard: guard));

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged), result);
        Assert.Equal(1, guard.Calls);
        Assert.Equal(0, brokerExit);
        Assert.Equal(["Not started", "Press Enter to close."], harness.Console.Lines);
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task AGuardThatDoesNotAnswerInTimeDeclinesTheLaunch()
    {
        await using var harness = new ShellHarness();
        // Only the guard's own timer may end this launch, so the other timers are far away.
        harness.Options = new ShellLaunchOptions
        {
            TokenLifetime = TimeSpan.FromHours(1),
            BrokerRequestTimeout = TimeSpan.FromHours(1)
        };
        var guard = new HangingGuard();
        var run = harness.RunAsync(guard: guard);
        await guard.Asked.WaitAsync(patience);

        await AdvanceUntilAsync(harness, () => run.IsCompleted, TimeSpan.FromSeconds(1));

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged), await run);
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task ABrokerThatEndedBetweenTheCheckAndTheSendGetsNothing()
    {
        await using var harness = new ShellHarness();

        var run = harness.RunAsync(guard: new CallbackGuard(() => harness.AppInspector.LastPeer!.Running = false));
        var (result, _) = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.PeerNotRunning), result);
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task TheLogHoldsStatesAndReasonsAndNothingElse()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync(ShellTestData.Request(session: "secret-session-name", shell: "/opt/secret/shell"));
        await RunningAsync(run, harness);
        harness.Wslc.Exit.SetResult(1);
        await FinishAsync(harness, run);

        Assert.Equal(
        [
            (ShellLaunchState.Pending, ShellLaunchReason.None),
            (ShellLaunchState.Running, ShellLaunchReason.None),
            (ShellLaunchState.StartFailed, ShellLaunchReason.None)
        ], harness.Log.Entries);
        var logMethod = Assert.Single(typeof(IShellLaunchLog).GetMethods());
        Assert.Equal([typeof(ShellLaunchState), typeof(ShellLaunchReason)], logMethod.GetParameters().Select(p => p.ParameterType));
    }

    private sealed class HangingGuard : IShellLaunchGuard
    {
        private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Asked => asked.Task;

        public async ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
        {
            asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return true;
        }
    }

    private sealed class CallbackGuard(Action callback) : IShellLaunchGuard
    {
        public ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
        {
            callback();
            return ValueTask.FromResult(true);
        }
    }

    private sealed class ThrowingServerFactory : IShellPipeServerFactory
    {
        public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) =>
            throw new ShellPipeException("No pipe.");
    }
}
