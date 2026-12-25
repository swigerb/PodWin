using System.Diagnostics;
using System.Runtime;
using System.Runtime.Versioning;
using PodWin.Core;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// Disposing of a process leaves its output streams open once somebody has read from them. Each WSLc call kept two pipes
/// until the next garbage collection, so live usage gained hundreds of handles in ten minutes. The tests count the handles
/// of this process, so no other test may run next to them.
/// </summary>
[Collection("Memory")]
[SupportedOSPlatform("windows")]
public sealed class ProcessStreamHandleTests
{
    private const int runs = 40;
    private static readonly RuntimeSession session = new(7, "synthetic-session");
    private static readonly string commandPrompt = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
    // The arguments of WSLc follow, and "rem" ignores them.
    private static readonly string[] printNothing = ["/d", "/c", "rem"];

    [Theory]
    [InlineData("command")]
    [InlineData("JSON stream")]
    [InlineData("log")]
    [InlineData("copy")]
    public async Task AFinishedProcessLeavesNoStreamOpen(string reader)
    {
        await ReadAsync(reader); // Loads the code and starts the threads that all later runs share.
        Settle();
        var before = Handles();
        int after;
        // A collection would close what was left open, and hide it.
        Assert.True(GC.TryStartNoGCRegion(64 * 1024 * 1024));
        try
        {
            for (var run = 0; run < runs; run++)
                await ReadAsync(reader);
            after = Handles();
        }
        finally
        {
            if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion)
                GC.EndNoGCRegion();
        }

        // The thread pool of .NET itself keeps one event for each process that it waited for. Two streams came on top of it.
        Assert.True(after - before < 3 * runs / 2, $"{runs} runs of the {reader} reader left {after - before} handles open.");
    }

    // What earlier tests left must not close in the middle of the measurement.
    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }
    }

    private static async Task ReadAsync(string reader)
    {
        switch (reader)
        {
            case "command":
                var result = await new CommandRunner(commandPrompt, TimeSpan.FromSeconds(30)).RunAsync(printNothing, CancellationToken.None);
                Assert.Equal(0, result.ExitCode);
                break;
            case "JSON stream":
                await foreach (var _ in WslcProcessStreamReader.ReadAsync(
                    commandPrompt, session, session, new FakeRuntimePrerequisites(), RuntimeOperation.JsonStats, ["stats"],
                    line => line, printNothing))
                    Assert.Fail("The command printed something.");
                break;
            case "log":
                await foreach (var _ in new WslcContainerLogSource(commandPrompt, session, "id", new(), printNothing)
                    .ReadAsync(CancellationToken.None))
                    Assert.Fail("The command printed something.");
                break;
            case "copy":
                var copied = await new WslcCopyProcess(commandPrompt).RunAsync(printNothing, new(), CancellationToken.None);
                Assert.Equal(0, copied.ExitCode);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(reader));
        }
    }

    private static int Handles()
    {
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }
}