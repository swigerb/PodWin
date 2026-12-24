using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Windows Terminal keeps the window of a nonzero exit open and offers to restart the broker, and a restarted broker has a
// token that is used up. So every screen that tells the person to press Enter ends with 0 after Enter, and a broker without
// a pipe says so at once. Nothing here starts wslc, wsl or Windows Terminal.
[SupportedOSPlatform("windows")]
public sealed class ShellBrokerScreenTests
{
    private const string pipeIsGone = "the pipe is gone";
    private const string pipeCannotBeReached = "the pipe cannot be reached";
    private const string notPodWin = "the other end is not PodWin";
    private const string noRequest = "PodWin sends no request";
    private const string podWinDeclines = "PodWin declines";
    private const string wslcCannotStart = "wslc cannot be started";

    private static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    public static TheoryData<string, int> Failures() => new()
    {
        { pipeIsGone, ShellBrokerExitCodes.ShellEnded },
        { pipeCannotBeReached, ShellBrokerExitCodes.PodWinUnreachable },
        { notPodWin, ShellBrokerExitCodes.PodWinRefused },
        { noRequest, ShellBrokerExitCodes.ProtocolError },
        { podWinDeclines, ShellBrokerExitCodes.Declined },
        { wslcCannotStart, ShellBrokerExitCodes.StartFailed }
    };

    private static ShellBrokerSession SessionWithoutPipe(FakePipeClient pipe, FakeBrokerConsole console, FakeShellProcessLauncher wslc) =>
        new(pipe,
            new FakePeerInspector(ShellTestData.Identity(ShellTestData.BrokerImage), ShellTestData.Identity(ShellTestData.AppImage)),
            wslc, console, culture: ShellTestData.English);

    private static async Task<(int Exit, FakeBrokerConsole Console)> RunAsync(string failure, bool interactive)
    {
        if (failure is pipeIsGone or pipeCannotBeReached)
        {
            var console = new FakeBrokerConsole { IsInteractive = interactive };
            var session = SessionWithoutPipe(
                new FakePipeClient { PipeExists = failure == pipeCannotBeReached }, console, new FakeShellProcessLauncher());
            return (await session.RunAsync(ShellLaunchToken.Create(), CancellationToken.None).WaitAsync(patience), console);
        }

        await using var harness = new ShellHarness();
        harness.Console.IsInteractive = interactive;
        IShellLaunchGuard? guard = null;
        switch (failure)
        {
            case notPodWin:
                harness.BrokerInspector.Peer = ShellTestData.Identity(ShellTestData.BrokerImage);
                break;
            case noRequest:
                harness.AppInspector.Peer = ShellTestData.Identity(ShellProcessPaths.Cmd, package: null);
                break;
            case podWinDeclines:
                guard = new FixedGuard(stillValid: false);
                break;
            case wslcCannotStart:
                harness.Wslc.StartFailure = new ShellProcessStartException("blocked");
                break;
        }

        await harness.RunAsync(guard: guard).WaitAsync(patience);
        await harness.Terminal.BrokerTask!.WaitAsync(patience);
        return (await harness.BrokerExit!, harness.Console);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task APersonWhoPressesEnterOnAFailureScreenEndsTheBrokerWithZero(string failure, int code)
    {
        var (exit, console) = await RunAsync(failure, interactive: true);

        Assert.True(exit == 0, $"{failure}: the broker ended with {exit}, not 0 (the failure code is {code}).");
        Assert.Equal(1, console.EnterWaits);
        Assert.NotEmpty(console.Lines);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task AWindowWithoutAKeyboardDoesNotWaitAndEndsWithTheCodeOfTheFailure(string failure, int code)
    {
        var (exit, console) = await RunAsync(failure, interactive: false);

        Assert.Equal(code, exit);
        Assert.Equal(0, console.EnterWaits);
        Assert.NotEmpty(console.Lines);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(127, true)]
    [InlineData(1, false)]
    [InlineData(127, false)]
    public async Task AShellThatRanEndsTheBrokerWithZeroWhateverItsCodeWasAndPodWinGetsTheCode(int exitCode, bool interactive)
    {
        await using var harness = new ShellHarness();
        harness.Console.IsInteractive = interactive;
        var run = harness.RunAsync();
        await harness.Progress.WaitForAsync(ShellLaunchState.Running);

        harness.Wslc.Exit.SetResult(exitCode);
        var result = await run.WaitAsync(patience);
        await harness.Terminal.BrokerTask!.WaitAsync(patience);

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal(0, await harness.BrokerExit!);
    }

    [Theory]
    [InlineData("de-DE", "de")]
    [InlineData("es-ES", "es")]
    [InlineData("fr-FR", "fr")]
    [InlineData("ja-JP", "ja")]
    [InlineData("it-IT", "en")]
    public async Task TheBrokersOwnSentencesAreInTheLanguageOfItsSession(string culture, string language)
    {
        var picked = System.Globalization.CultureInfo.GetCultureInfo(culture);
        var inspector = new FakePeerInspector(
            ShellTestData.Identity(ShellTestData.BrokerImage), ShellTestData.Identity(ShellTestData.AppImage));

        var gone = new FakeBrokerConsole();
        await new ShellBrokerSession(
                new FakePipeClient { PipeExists = false }, inspector, new FakeShellProcessLauncher(), gone, culture: picked)
            .RunAsync(ShellLaunchToken.Create(), CancellationToken.None).WaitAsync(patience);
        var unreachable = new FakeBrokerConsole();
        await new ShellBrokerSession(
                new FakePipeClient { PipeExists = true }, inspector, new FakeShellProcessLauncher(), unreachable, culture: picked)
            .RunAsync(ShellLaunchToken.Create(), CancellationToken.None).WaitAsync(patience);

        Assert.Equal([ShellBrokerSentences.Find(language, ShellBrokerSentence.Ended)!], gone.Lines);
        Assert.Equal([ShellBrokerSentences.Find(language, ShellBrokerSentence.NotStarted)!], unreachable.Lines);
    }

    [Fact]
    public async Task ABrokerWhosePipeIsGoneSaysSoAtOnceAndNeverTriesToConnect()
    {
        var pipe = new FakePipeClient { PipeExists = false };
        var console = new FakeBrokerConsole();
        var wslc = new FakeShellProcessLauncher();
        var session = SessionWithoutPipe(pipe, console, wslc);

        var exit = await session.RunAsync(ShellLaunchToken.Create(), CancellationToken.None).WaitAsync(patience);

        Assert.Equal(0, exit);
        Assert.Equal(["This shell has ended. Open a new one from PodWin."], console.Lines);
        Assert.Equal(1, console.EnterWaits);
        Assert.Equal(0, pipe.ConnectCount);
        Assert.Equal(0, wslc.StartCount);
    }

    [Fact]
    public async Task ABrokerThatStartsAgainAfterItsShellEndedFindsNoPipeAndEndsWithZeroEveryTime()
    {
        await using var harness = new ShellHarness();
        var run = harness.RunAsync();
        await harness.Progress.WaitForAsync(ShellLaunchState.Running);
        harness.Wslc.Exit.SetResult(1);
        await run.WaitAsync(patience);
        await harness.Terminal.BrokerTask!.WaitAsync(patience);
        var token = harness.Terminal.Token!;

        // Windows Terminal runs the broker again with the same token, each time the person presses Enter.
        for (var restart = 0; restart < 3; restart++)
        {
            var console = new FakeBrokerConsole();
            var again = new ShellBrokerSession(
                new WindowsShellPipeClient(harness.Time), harness.BrokerInspector, new FakeShellProcessLauncher(), console,
                harness.Time, culture: ShellTestData.English);

            Assert.Equal(0, await again.RunAsync(token, CancellationToken.None).WaitAsync(patience));
            Assert.Equal([ShellBrokerSession.EndedSentence], console.Lines);
        }
    }
}
