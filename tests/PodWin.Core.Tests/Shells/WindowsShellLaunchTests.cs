using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// The real Windows wiring, without opening a pipe or starting anything.
[SupportedOSPlatform("windows")]
public sealed class WindowsShellLaunchTests
{
    [Fact]
    public void AnUnpackagedProcessCannotOpenAShellBecauseItHasNoBrokerAlias() =>
        Assert.Equal(ShellLaunchReason.BrokerNotPackaged, WindowsShellLaunch.CheckPrerequisites());

    [Fact]
    public async Task TheRealCoordinatorRefusesAnUnpackagedProcessBeforeItOpensAPipeOrStartsAnything()
    {
        // Without package identity the broker alias cannot exist, so the launch ends before it could start Terminal.
        Assert.Null(new WindowsShellEnvironment().CurrentPackageFamilyName);
        var log = new RecordingLog();
        var coordinator = WindowsShellLaunch.CreateCoordinator(log);

        var result = await coordinator.RunAsync(ShellTestData.Request(), new FixedGuard(), progress: null, CancellationToken.None);

        Assert.Equal(new ShellLaunchResult(ShellLaunchState.Unavailable, ShellLaunchReason.BrokerNotPackaged), result);
        Assert.Equal([(ShellLaunchState.Unavailable, ShellLaunchReason.BrokerNotPackaged)], log.Entries);
    }
}
