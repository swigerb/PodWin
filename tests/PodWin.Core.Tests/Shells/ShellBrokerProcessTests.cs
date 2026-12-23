using System.Diagnostics;
using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// A harmless cmd.exe child stands in for wslc. It waits for a line on its input and exits with the code the test chose.
// Every child is stopped by its exact process ID. No test here starts wslc, wsl or Windows Terminal.
[SupportedOSPlatform("windows")]
public sealed class ShellBrokerProcessTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(60);

    private static async Task<(ShellLaunchResult Result, int BrokerExit)> RunToTheEndAsync(
        ShellHarness harness, HarmlessProcessLauncher child, Func<Task>? whileRunning = null)
    {
        try
        {
            var run = harness.RunAsync();
            await harness.Progress.WaitForAsync(ShellLaunchState.Running);
            if (whileRunning is not null)
                await whileRunning();
            child.Release();
            var result = await run.WaitAsync(patience);
            await harness.Terminal.BrokerTask!.WaitAsync(patience);
            return (result, await harness.BrokerExit!);
        }
        finally { child.KillIfRunning(); }
    }

    [Theory]
    [InlineData(0, ShellLaunchState.Ended)]
    [InlineData(1, ShellLaunchState.StartFailed)]
    [InlineData(127, ShellLaunchState.ShellNotFound)]
    public async Task TheExitCodeOfARealChildReachesPodWinOverThePipeAndTheBrokerEndsWithZero(int exitCode, ShellLaunchState expected)
    {
        await using var harness = new ShellHarness();
        var child = new HarmlessProcessLauncher(exitCode);
        harness.Launcher = child;

        var (result, brokerExit) = await RunToTheEndAsync(harness, child);

        Assert.Equal(new ShellLaunchResult(expected, ShellLaunchReason.None, exitCode), result);
        // PodWin has the code of the child from the pipe. The broker itself ends with 0, like a shell window that closes.
        Assert.Equal(0, brokerExit);
        Assert.Equal(
            ["--session", "PodWin", "container", "exec", "--interactive", "--tty", ShellTestData.ContainerId, "/bin/sh"],
            Assert.Single(child.Arguments));
    }

    [Fact]
    public async Task An127ThatComesAfterTheFirstSecondsIsAnEndedShell()
    {
        await using var harness = new ShellHarness();
        // The child really ends, then the shared test clock moves past the first window, as if it had run that long.
        var child = new HarmlessProcessLauncher(127, afterExit: () => harness.Time.Advance(TimeSpan.FromSeconds(11)));
        harness.Launcher = child;

        var (result, brokerExit) = await RunToTheEndAsync(harness, child);

        Assert.Equal(ShellLaunchState.Ended, result.State);
        Assert.Equal(127, result.ExitCode);
        Assert.Equal(0, brokerExit);
        Assert.Equal(["Banner line"], harness.Console.Lines);
        Assert.Equal(0, harness.Console.EnterWaits);
    }

    [Fact]
    public async Task APipeThatBreaksWhileTheChildRunsLeavesTheChildAloneAndTheBrokerEndsWhenItDoes()
    {
        await using var harness = new ShellHarness();
        var capture = new CapturingServerFactory(harness.Pipes);
        harness.Pipes = capture;
        var child = new HarmlessProcessLauncher(5);
        harness.Launcher = child;

        var (result, brokerExit) = await RunToTheEndAsync(harness, child, async () =>
        {
            await capture.Accepted!.DisposeAsync();
            // Give the broker every chance to react to the break. wslc must still be running afterwards.
            await Task.Delay(500);
            Assert.False(Process.GetProcessById(child.ProcessId).HasExited);
            Assert.False(harness.BrokerExit!.IsCompleted);
        });

        Assert.Equal(ShellLaunchState.ConnectionLost, result.State);
        Assert.Equal(0, brokerExit);
    }

    [Fact]
    public void TheBrokerCannotEndOrSignalWslcBecauseItsProcessSeamOnlyWaits()
    {
        var declared = typeof(IShellProcess).GetMembers().Select(member => member.Name).Order(StringComparer.Ordinal);

        Assert.Equal(["WaitForExitAsync"], declared);
        Assert.Equal([typeof(IDisposable)], typeof(IShellProcess).GetInterfaces());
    }
}
