using System.ComponentModel;
using System.Diagnostics;

namespace PodWin.Core.Shells;

public enum ShellBrokerAvailability
{
    Available,
    /// <summary>No package identity, as in the Direct build: there is no broker alias.</summary>
    NotPackaged,
    AliasMissing
}

public sealed record ShellBrokerLocation(ShellBrokerAvailability Availability, string? AliasPath, string? ImagePath);

public interface IShellBrokerLocator
{
    ShellBrokerLocation Locate();
}

/// <summary>Finds the broker alias that Windows Terminal starts, and the program file that alias runs.</summary>
public sealed class ShellBrokerLocator(IShellEnvironment environment) : IShellBrokerLocator
{
    public ShellBrokerLocation Locate()
    {
        var family = environment.CurrentPackageFamilyName;
        var localAppData = environment.LocalAppDataFolder;
        if (string.IsNullOrEmpty(family))
            return new(ShellBrokerAvailability.NotPackaged, null, null);
        if (string.IsNullOrEmpty(localAppData))
            return new(ShellBrokerAvailability.AliasMissing, null, null);
        var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", family, ShellPrograms.BrokerAlias);
        var image = Path.Combine(environment.InstallDirectory, ShellPrograms.BrokerImage);
        return new(
            environment.FileExists(alias) ? ShellBrokerAvailability.Available : ShellBrokerAvailability.AliasMissing,
            alias, image);
    }
}

public enum WindowsTerminalAvailability
{
    Available,
    /// <summary>The Windows Terminal package is not installed for the current user.</summary>
    PackageMissing,
    /// <summary>The package is there, but its <c>wt.exe</c> alias is switched off or removed.</summary>
    AliasMissing
}

public enum WindowsTerminalStartResult
{
    Started,
    PackageMissing,
    AliasMissing,
    PathRefused,
    StartFailed
}

public interface IWindowsTerminalLauncher
{
    WindowsTerminalAvailability Probe();

    WindowsTerminalStartResult Start(string brokerPath, ShellLaunchToken token);
}

public interface IWindowsTerminalProcessStarter
{
    void Start(string fileName, IReadOnlyList<string> arguments);
}

/// <summary>
/// Finds Windows Terminal through its package and starts it. This is the only code that starts Windows Terminal.
/// The command line comes from <see cref="WindowsTerminalArguments"/> and from nothing else.
/// </summary>
public sealed class WindowsTerminalLauncher(
    IShellEnvironment environment, IWindowsTerminalProcessStarter? starter = null) : IWindowsTerminalLauncher
{
    public const string TerminalPackageFamily = "Microsoft.WindowsTerminal_8wekyb3d8bbwe";

    public const string TerminalAlias = "wt.exe";

    private readonly IWindowsTerminalProcessStarter processStarter = starter ?? new ProcessStarter();

    public WindowsTerminalAvailability Probe() => Locate().Availability;

    public WindowsTerminalStartResult Start(string brokerPath, ShellLaunchToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (!WindowsTerminalArguments.IsSafeBrokerPath(brokerPath))
            return WindowsTerminalStartResult.PathRefused;
        var location = Locate();
        if (location.Availability == WindowsTerminalAvailability.PackageMissing)
            return WindowsTerminalStartResult.PackageMissing;
        if (location.Availability == WindowsTerminalAvailability.AliasMissing)
            return WindowsTerminalStartResult.AliasMissing;
        try
        {
            processStarter.Start(location.AliasPath!, WindowsTerminalArguments.Build(brokerPath, token));
            return WindowsTerminalStartResult.Started;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
            IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return WindowsTerminalStartResult.StartFailed;
        }
    }

    // The package of the current user first, then the alias in that package's own folder.
    private (WindowsTerminalAvailability Availability, string? AliasPath) Locate()
    {
        if (!environment.IsPackageInstalledForCurrentUser(TerminalPackageFamily))
            return (WindowsTerminalAvailability.PackageMissing, null);
        var localAppData = environment.LocalAppDataFolder;
        if (string.IsNullOrEmpty(localAppData))
            return (WindowsTerminalAvailability.AliasMissing, null);
        var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", TerminalPackageFamily, TerminalAlias);
        return environment.FileExists(alias)
            ? (WindowsTerminalAvailability.Available, alias)
            : (WindowsTerminalAvailability.AliasMissing, alias);
    }

    private sealed class ProcessStarter : IWindowsTerminalProcessStarter
    {
        public void Start(string fileName, IReadOnlyList<string> arguments)
        {
            var info = new ProcessStartInfo(fileName) { UseShellExecute = false };
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);
            // Terminal hands the window to its own process, so there is nothing to wait for.
            using var process = Process.Start(info);
        }
    }
}
