using System.Runtime.Versioning;

namespace PodWin.Core.Shells;

/// <summary>Builds the shell launch with the Windows implementations. The interface asks for this and nothing else.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsShellLaunch
{
    /// <summary>Returns <see cref="ShellLaunchReason.None"/> when a shell can be opened, or the reason it cannot.</summary>
    public static ShellLaunchReason CheckPrerequisites()
    {
        var environment = new WindowsShellEnvironment();
        return ShellLaunchPrerequisites.Check(new ShellBrokerLocator(environment), new WindowsTerminalLauncher(environment));
    }

    public static ShellLaunchCoordinator CreateCoordinator(IShellLaunchLog? log = null)
    {
        var environment = new WindowsShellEnvironment();
        return new ShellLaunchCoordinator(
            new WindowsShellPipeServerFactory(), new WindowsTerminalLauncher(environment),
            new ShellBrokerLocator(environment), new WindowsShellPeerInspector(), log);
    }
}
