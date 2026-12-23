using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Every launch ends in one end state, whatever goes wrong, and a request that was sent is never reported as canceled,
// because the broker may start wslc after it. Nothing here starts wslc, wsl or Windows Terminal.
[SupportedOSPlatform("windows")]
public sealed class ShellLaunchEndTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    private static bool PipeExists(ShellLaunchToken? token) =>
        token is not null && Directory.EnumerateFiles(@"\\.\pipe\", token.PipeName).Any();

    private static async Task<ShellLaunchResult> FinishAsync(ShellHarness harness, Task<ShellLaunchResult> run)
    {
        var result = await run.WaitAsync(patience);
        if (harness.Terminal.BrokerTask is { } broker)
            await broker.WaitAsync(patience);
        return result;
    }

    [Fact]
    public async Task CancelingAfterTheRequestWasSentIsAbandonedBecauseWslcStillStarts()
    {
        await using var harness = new ShellHarness();
        var launcher = new BlockingProcessLauncher();
        harness.Launcher = launcher;
        using var cancel = new CancellationTokenSource();
        var run = harness.RunAsync(cancellationToken: cancel.Token);
        // The broker has the request and is inside the start of wslc.
        await launcher.Entered.WaitAsync(patience);

        await cancel.CancelAsync();
        var result = await run.WaitAsync(patience);
        launcher.Release();
        launcher.Exit.SetResult(0);
        await harness.Terminal.BrokerTask!.WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Abandoned), result);
        Assert.Equal(1, launcher.Started);
        Assert.Equal(ShellLaunchState.Abandoned, harness.Progress.States.Last());
        Assert.Equal((ShellLaunchState.Abandoned, ShellLaunchReason.None), harness.Log.Entries.Last());
        Assert.DoesNotContain(ShellLaunchState.Cancelled, harness.Progress.States);
        Assert.False(PipeExists(harness.Terminal.Token));
        Assert.Equal(0, await harness.BrokerExit!);
    }

    [Fact]
    public async Task CancelingWhileTheShellRunsIsAbandonedAndTheBrokerKeepsGoing()
    {
        await using var harness = new ShellHarness();
        using var cancel = new CancellationTokenSource();
        var run = harness.RunAsync(cancellationToken: cancel.Token);
        await harness.Progress.WaitForAsync(ShellLaunchState.Running);

        await cancel.CancelAsync();
        var result = await run.WaitAsync(patience);
        harness.Wslc.Exit.SetResult(0);
        await harness.Terminal.BrokerTask!.WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Abandoned), result);
        Assert.Equal([ShellLaunchState.Pending, ShellLaunchState.Running, ShellLaunchState.Abandoned], harness.Progress.States);
        Assert.Equal(1, harness.Wslc.StartCount);
        Assert.Equal(0, await harness.BrokerExit!);
    }

    [Fact]
    public async Task CancelingWhileTheGuardIsAskedIsCancelledBecauseNothingWasSent()
    {
        await using var harness = new ShellHarness();
        var guard = new HangingGuard();
        using var cancel = new CancellationTokenSource();
        var run = harness.RunAsync(guard: guard, cancellationToken: cancel.Token);
        await guard.Asked.WaitAsync(patience);

        await cancel.CancelAsync();
        var result = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Cancelled), result);
        Assert.Equal(ShellLaunchState.Cancelled, harness.Progress.States.Last());
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Fact]
    public async Task ACancellationThatComesBeforeTheRequestSendsNothingEvenWhenTheGuardAnswersYes()
    {
        await using var harness = new ShellHarness();
        var guard = new StubbornGuard();
        using var cancel = new CancellationTokenSource();
        var run = harness.RunAsync(guard: guard, cancellationToken: cancel.Token);
        await guard.Asked.WaitAsync(patience);

        // The guard does not look at the token, so only the check before the send keeps the request from the broker.
        await cancel.CancelAsync();
        guard.Answer(stillValid: true);
        var result = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Cancelled), result);
        Assert.Equal(ShellLaunchState.Cancelled, harness.Progress.States.Last());
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGuardThatFailsDeclinesTheLaunchAndTheWindowSaysSo(bool failsAfterAwaiting)
    {
        await using var harness = new ShellHarness();
        var guard = new ThrowingGuard(new InvalidOperationException("The check failed."), failsAfterAwaiting);

        var result = await FinishAsync(harness, harness.RunAsync(guard: guard));

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.NotConfirmed), result);
        Assert.Equal(["Not started", "Press Enter to close."], harness.Console.Lines);
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.Equal(ShellLaunchState.Declined, harness.Progress.States.Last());
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    [Fact]
    public async Task AGuardThatIgnoresItsTokenIsStillDeclinedWhenTheLimitEnds()
    {
        await using var harness = new ShellHarness();
        // Only the limit of the guard may end this launch, so the other timers are far away.
        harness.Options = new ShellLaunchOptions
        {
            TokenLifetime = TimeSpan.FromHours(1),
            BrokerRequestTimeout = TimeSpan.FromHours(1)
        };
        var guard = new StubbornGuard();
        var run = harness.RunAsync(guard: guard);
        await guard.Asked.WaitAsync(patience);

        // The guard never answers and never looks at its token.
        await harness.AdvanceUntilAsync(() => run.IsCompleted, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
        var result = await FinishAsync(harness, run);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.NotConfirmed), result);
        Assert.Equal(["Not started", "Press Enter to close."], harness.Console.Lines);
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.Equal(ShellLaunchState.Declined, harness.Progress.States.Last());
        Assert.False(PipeExists(harness.Terminal.Token));
    }

    public static TheoryData<string> FailuresBeforeTheRequest() => new()
    {
        "the broker locator", "the check of Terminal", "the own process", "the creation of the pipe",
        "the start of Terminal", "the wait for the broker", "the process of the broker"
    };

    [Theory]
    [MemberData(nameof(FailuresBeforeTheRequest))]
    public async Task WhateverFailsBeforeTheRequestTheLaunchEndsRefusedAndTheCallerGetsThatEndState(string failure)
    {
        await using var harness = new ShellHarness();
        var unexpected = new InvalidOperationException("Nobody expects this.");
        switch (failure)
        {
            case "the broker locator":
                harness.Locator = new ThrowingLocator();
                break;
            case "the check of Terminal":
                harness.Terminal.ProbeFailure = unexpected;
                break;
            case "the own process":
                harness.AppInspector.SelfFailure = unexpected;
                break;
            case "the creation of the pipe":
                harness.Pipes = new FaultyServerFactory(onCreate: unexpected);
                break;
            case "the start of Terminal":
                harness.Terminal.StartFailure = unexpected;
                break;
            case "the wait for the broker":
                harness.Pipes = new FaultyServerFactory(onAccept: unexpected);
                break;
            case "the process of the broker":
                harness.AppInspector.OpenFailure = unexpected;
                break;
        }

        var result = await FinishAsync(harness, harness.RunAsync());

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.UnexpectedFailure), result);
        Assert.Equal(ShellLaunchState.Refused, harness.Progress.States.Last());
        Assert.Equal((ShellLaunchState.Refused, ShellLaunchReason.UnexpectedFailure), harness.Log.Entries.Last());
        Assert.False(PipeExists(harness.Terminal.Token));
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task AFailureThatNobodyExpectsAfterTheRequestWasSentIsAConnectionLost()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        var script = new ScriptedServerFactory(new InvalidOperationException("Nobody expects this."));
        harness.Pipes = script;

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.ConnectionLost), result);
        Assert.Equal(ShellLaunchState.ConnectionLost, harness.Progress.States.Last());
        // The request went out before the failure, which is why the launch cannot say that nothing was started.
        var written = script.Stream!.Written.ToArray();
        Assert.IsType<ShellStartMessage>(ShellMessageCodec.Decode(written.AsSpan(4), ShellMessageSource.App));
    }

    [Fact]
    public async Task TheRequestIsWrittenWithoutTheCancellationOfTheCallerSoItGoesWholeOrNotAtAll()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        var script = new ScriptedServerFactory(new InvalidOperationException("Nobody expects this."));
        harness.Pipes = script;
        using var cancel = new CancellationTokenSource();

        await harness.RunAsync(cancellationToken: cancel.Token).WaitAsync(patience);

        // A write that a cancellation could stop halfway leaves PodWin unable to say whether the broker has the request.
        Assert.NotEmpty(script.Stream!.WriteTokens);
        Assert.All(script.Stream.WriteTokens, token => Assert.False(token.CanBeCanceled));
    }

    [Fact]
    public async Task APipeThatFailsToCloseDoesNotReplaceTheEndState()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        harness.Pipes = new ScriptedServerFactory(
            new InvalidOperationException("Nobody expects this."), failureOnClose: new IOException("The pipe is broken."));

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.ConnectionLost), result);
        Assert.Equal(ShellLaunchState.ConnectionLost, harness.Progress.States.Last());
    }

    [Fact]
    public async Task ALogAndAProgressHandlerThatFailDoNotKeepTheEndStateFromTheCaller()
    {
        await using var harness = new ShellHarness();
        var coordinator = new ShellLaunchCoordinator(
            harness.Pipes, harness.Terminal, new ShellBrokerLocator(harness.Environment), harness.AppInspector,
            new ThrowingLog(), harness.Time, harness.Options);

        var result = await coordinator.RunAsync(
            ShellTestData.Request(session: "-session"), new FixedGuard(), new ThrowingProgress(), CancellationToken.None)
            .WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.InvalidRequest), result);
    }

    [Fact]
    public async Task ALogAndAProgressHandlerThatFailInTheMiddleDoNotEndTheLaunch()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        var coordinator = new ShellLaunchCoordinator(
            harness.Pipes, harness.Terminal, new ShellBrokerLocator(harness.Environment), harness.AppInspector,
            new ThrowingLog(), harness.Time, harness.Options);
        using var cancel = new CancellationTokenSource();
        var progress = new ThrowingProgress();

        // Pending is reported right after Terminal was started, and both the log and the handler throw.
        var run = coordinator.RunAsync(ShellTestData.Request(), new FixedGuard(), progress, cancel.Token);
        await progress.Called.WaitAsync(patience);
        await cancel.CancelAsync();

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Cancelled), await run.WaitAsync(patience));
    }
}
