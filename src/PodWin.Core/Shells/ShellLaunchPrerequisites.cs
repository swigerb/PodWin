namespace PodWin.Core.Shells;

/// <summary>
/// What has to be there before a shell can be opened. The interface asks this before it offers the action, so that it
/// can say why the action is unavailable, and the launch asks it again before it opens a pipe.
/// </summary>
public static class ShellLaunchPrerequisites
{
    /// <summary>Returns <see cref="ShellLaunchReason.None"/> when a shell can be opened, or the reason it cannot.</summary>
    public static ShellLaunchReason Check(IShellBrokerLocator broker, IWindowsTerminalLauncher terminal) =>
        Check(broker, terminal, out _);

    internal static ShellLaunchReason Check(
        IShellBrokerLocator broker, IWindowsTerminalLauncher terminal, out ShellBrokerLocation location)
    {
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(terminal);
        location = broker.Locate();
        if (location.Availability == ShellBrokerAvailability.NotPackaged)
            return ShellLaunchReason.BrokerNotPackaged;
        if (location.Availability == ShellBrokerAvailability.AliasMissing)
            return ShellLaunchReason.BrokerAliasMissing;
        if (!WindowsTerminalArguments.IsSafeBrokerPath(location.AliasPath) || location.ImagePath is null)
            return ShellLaunchReason.BrokerPathUnsafe;
        return terminal.Probe() switch
        {
            WindowsTerminalAvailability.PackageMissing => ShellLaunchReason.TerminalMissing,
            WindowsTerminalAvailability.AliasMissing => ShellLaunchReason.TerminalAliasOff,
            _ => ShellLaunchReason.None
        };
    }
}
