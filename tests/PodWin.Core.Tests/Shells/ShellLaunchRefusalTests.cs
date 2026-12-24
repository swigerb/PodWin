using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Every case below ends with zero process starts: wslc is never asked to start, because nothing was sent.
[SupportedOSPlatform("windows")]
public sealed class ShellLaunchRefusalTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    private static bool PipeExists(ShellLaunchToken token) =>
        Directory.EnumerateFiles(@"\\.\pipe\", token.PipeName).Any();

    public static TheoryData<string, ShellPeerIdentity, ShellLaunchState, ShellLaunchReason> NotTheBroker() => new()
    {
        { "another user", ShellTestData.Identity(ShellTestData.BrokerImage, user: ShellTestData.OtherUserSid),
            ShellLaunchState.Refused, ShellLaunchReason.UserDiffers },
        { "elevated", ShellTestData.Identity(ShellTestData.BrokerImage, elevation: ShellElevation.Elevated),
            ShellLaunchState.ElevationDiffers, ShellLaunchReason.None },
        { "token cannot be read", ShellTestData.Identity(ShellTestData.BrokerImage, user: null, elevation: ShellElevation.Unknown),
            ShellLaunchState.ElevationDiffers, ShellLaunchReason.None },
        { "another package", ShellTestData.Identity(ShellTestData.BrokerImage, package: "Contoso.Other_1234567890abc"),
            ShellLaunchState.Refused, ShellLaunchReason.PackageDiffers },
        { "no package", ShellTestData.Identity(ShellTestData.BrokerImage, package: null),
            ShellLaunchState.Refused, ShellLaunchReason.PackageDiffers },
        { "PodWin itself", ShellTestData.Identity(ShellTestData.AppImage),
            ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers },
        { "another program", ShellTestData.Identity(ShellProcessPaths.Cmd),
            ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers },
        { "another program outside the package", ShellTestData.Identity(ShellProcessPaths.Cmd, package: null),
            ShellLaunchState.Refused, ShellLaunchReason.PackageDiffers },
        { "an older PodWin version",
            ShellTestData.Identity(@"C:\Program Files\WindowsApps\MightyB.PodWin_6.0.0.0_x64__d0y5j9g26c5nc\PodWin.McpServer.exe"),
            ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers },
        { "a reused process ID", ShellTestData.Identity(
                ShellTestData.BrokerImage, startedAt: new DateTimeOffset(2026, 12, 23, 12, 0, 1, TimeSpan.Zero)),
            ShellLaunchState.Refused, ShellLaunchReason.PeerStartedLate },
        { "a process that ended", ShellTestData.Identity(ShellTestData.BrokerImage, running: false),
            ShellLaunchState.Refused, ShellLaunchReason.PeerNotRunning },
        { "no start time", ShellTestData.Identity(ShellTestData.BrokerImage) with { StartedAt = null },
            ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable }
    };

    public static TheoryData<string, ShellPeerIdentity> NotPodWin() => new()
    {
        { "another user", ShellTestData.Identity(ShellTestData.AppImage, user: ShellTestData.OtherUserSid) },
        { "elevated", ShellTestData.Identity(ShellTestData.AppImage, elevation: ShellElevation.Elevated) },
        { "another package", ShellTestData.Identity(ShellTestData.AppImage, package: "Contoso.Other_1234567890abc") },
        { "the broker itself", ShellTestData.Identity(ShellTestData.BrokerImage) },
        { "another program", ShellTestData.Identity(ShellProcessPaths.PowerShell, package: null) },
        { "a program of an older version",
            ShellTestData.Identity(@"C:\Program Files\WindowsApps\MightyB.PodWin_6.0.0.0_x64__d0y5j9g26c5nc\PodWin.exe") }
    };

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

    [Theory]
    [MemberData(nameof(NotTheBroker))]
    public async Task AProgramThatIsNotTheBrokerGetsNothingAndStartsNothing(
        string name, ShellPeerIdentity peer, ShellLaunchState state, ShellLaunchReason reason)
    {
        await using var harness = new ShellHarness();
        harness.AppInspector.Peer = peer;

        var (result, brokerExit) = await FinishAsync(harness, harness.RunAsync());

        Assert.True(result == new ShellLaunchResult(state, reason), $"{name}: {result}");
        Assert.Equal(0, harness.Wslc.StartCount);
        // The person read the sentence and pressed Enter, so the window ends with 0 and Windows Terminal closes it.
        Assert.Equal(0, brokerExit);
        Assert.Equal(1, harness.Console.EnterWaits);
        Assert.Equal([ShellBrokerSession.NotStartedSentence], harness.Console.Lines);
        Assert.DoesNotContain(ShellLaunchState.Running, harness.Progress.States);
    }

    [Theory]
    [MemberData(nameof(NotPodWin))]
    public async Task ABrokerThatDoesNotFindPodWinAtTheOtherEndStartsNothing(string name, ShellPeerIdentity server)
    {
        await using var harness = new ShellHarness();
        harness.BrokerInspector.Peer = server;

        var (result, brokerExit) = await FinishAsync(harness, harness.RunAsync());

        Assert.True(
            result == new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly), $"{name}: {result}");
        Assert.Equal(0, brokerExit);
        Assert.Equal(1, harness.Console.EnterWaits);
        Assert.Equal(0, harness.Wslc.StartCount);
        Assert.Equal([ShellBrokerSession.NotStartedSentence], harness.Console.Lines);
    }

    [Fact]
    public async Task APeerThatCannotBeInspectedIsRefusedOnBothSides()
    {
        await using var appSide = new ShellHarness();
        appSide.AppInspector.OpenFailure = new ShellPeerException("denied");
        await using var brokerSide = new ShellHarness();
        brokerSide.BrokerInspector.OpenFailure = new ShellPeerException("denied");

        var (app, _) = await FinishAsync(appSide, appSide.RunAsync());
        var (broker, brokerExit) = await FinishAsync(brokerSide, brokerSide.RunAsync());

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable), app);
        Assert.Equal(ShellLaunchReason.PeerClosedEarly, broker.Reason);
        Assert.Equal(0, brokerExit);
        Assert.Equal(0, appSide.Wslc.StartCount + brokerSide.Wslc.StartCount);
    }

    [Fact]
    public async Task AProgramThatClosesThePipeBeforePodWinWaitsIsAPeerThatClosedEarly()
    {
        await using var harness = new ShellHarness();
        harness.Pipes = new ClosedBeforeAcceptServerFactory();
        harness.Terminal.Broker = null;

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly), result);
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task APipeThatClosesUnderTheFirstReadIsAPeerThatClosedEarly()
    {
        await using var harness = new ShellHarness();
        harness.Pipes = new FixedConnectionServerFactory(new ClosingPipeConnection());
        harness.Terminal.Broker = null;

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly), result);
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    public static TheoryData<string, Func<IShellPipeConnection, ShellLaunchToken, Task>, ShellLaunchReason> MisbehavingBrokers() => new()
    {
        {
            "wrong token in its first message",
            (c, _) => Send(c, new ShellBrokerHello(ShellLaunchToken.Create().Value)), ShellLaunchReason.ProtocolError
        },
        { "a message before the first message", (c, _) => Send(c, new ShellStartedMessage()), ShellLaunchReason.ProtocolError },
        { "a message of the wrong side", (c, _) => Send(c, new ShellDeclinedMessage("No", "Enter")), ShellLaunchReason.ProtocolError },
        {
            "bytes that are not a message",
            async (c, _) => await c.Stream.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 1, 2, 3 }),
            ShellLaunchReason.ProtocolError
        },
        { "closing at once", (c, _) => c.DisposeAsync().AsTask(), ShellLaunchReason.PeerClosedEarly }
    };

    [Theory]
    [MemberData(nameof(MisbehavingBrokers))]
    public async Task APeerThatDoesNotSpeakTheProtocolIsRefusedAndNothingIsStarted(
        string name, Func<IShellPipeConnection, ShellLaunchToken, Task> behavior, ShellLaunchReason reason)
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = async (_, token) =>
        {
            await using var connection = await harness.Client.ConnectAsync(token, TimeSpan.FromSeconds(10), CancellationToken.None);
            await behavior(connection, token);
            // Wait for PodWin to hang up, so that the refusal is what ends the conversation.
            await ShellMessageCodec.ReadAsync(connection.Stream, ShellMessageSource.App, CancellationToken.None);
        };

        var result = await harness.RunAsync().WaitAsync(patience);

        Assert.True(result == new ShellLaunchResult(ShellLaunchState.Refused, reason), $"{name}: {result}");
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task APeerThatConnectsAndSaysNothingIsRefusedWhenThePatienceEnds()
    {
        await using var harness = new ShellHarness();
        // Only the coordinator's own patience may end this launch, so the token lasts far longer.
        harness.Options = new ShellLaunchOptions { TokenLifetime = TimeSpan.FromHours(1) };
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Terminal.Broker = async (_, token) =>
        {
            await using var connection = await harness.Client.ConnectAsync(token, TimeSpan.FromSeconds(10), CancellationToken.None);
            connected.SetResult();
            await ShellMessageCodec.ReadAsync(connection.Stream, ShellMessageSource.App, CancellationToken.None);
        };
        var run = harness.RunAsync();
        await connected.Task.WaitAsync(patience);

        await harness.AdvanceUntilAsync(() => run.IsCompleted, TimeSpan.FromSeconds(1), patience);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Refused, ShellLaunchReason.ProtocolError), await run.WaitAsync(patience));
        Assert.Equal(0, harness.Wslc.StartCount);
    }

    [Fact]
    public async Task AUsedTokenFindsNoPipeTheSecondTime()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await harness.Progress.WaitForAsync(ShellLaunchState.Running);
        harness.Wslc.Exit.SetResult(0);
        await FinishAsync(harness, run);
        var second = new FakeShellProcessLauncher();
        var console = new FakeBrokerConsole();

        var late = new ShellBrokerSession(
            new WindowsShellPipeClient(harness.Time), harness.BrokerInspector, second, console, harness.Time,
            culture: ShellTestData.English);

        Assert.False(PipeExists(harness.Terminal.Token!));
        // Windows Terminal offers to restart a window that stayed open. The restarted broker says at once that the shell
        // has ended, and after Enter it ends with 0, so the window closes.
        Assert.Equal(0, await late.RunAsync(harness.Terminal.Token!, CancellationToken.None).WaitAsync(patience));
        Assert.Equal(0, second.StartCount);
        Assert.Equal([ShellBrokerSession.EndedSentence], console.Lines);
        Assert.Equal(1, console.EnterWaits);
    }

    [Fact]
    public async Task AnExpiredTokenFindsNoPipeAndStartsNothing()
    {
        await using var harness = new ShellHarness();
        harness.Terminal.Broker = null;
        var run = harness.RunAsync();
        await harness.Progress.WaitForAsync(ShellLaunchState.Pending);
        await harness.AdvanceUntilAsync(() => run.IsCompleted, TimeSpan.FromSeconds(5), patience);
        Assert.Equal(new ShellLaunchResult(ShellLaunchState.NoBroker), await run.WaitAsync(patience));
        var second = new FakeShellProcessLauncher();
        var console = new FakeBrokerConsole();

        var late = new ShellBrokerSession(
            new WindowsShellPipeClient(harness.Time), harness.BrokerInspector, second, console, harness.Time,
            culture: ShellTestData.English);

        Assert.False(PipeExists(harness.Terminal.Token!));
        Assert.Equal(0, await late.RunAsync(harness.Terminal.Token!, CancellationToken.None).WaitAsync(patience));
        Assert.Equal(0, second.StartCount);
        Assert.Equal([ShellBrokerSession.EndedSentence], console.Lines);
    }

    private static async Task Send(IShellPipeConnection connection, ShellMessage message) =>
        await ShellMessageCodec.WriteAsync(connection.Stream, message, CancellationToken.None);
}
