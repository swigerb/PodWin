using System.Runtime.Versioning;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.App.ContainerShells;

/// <summary>
/// Starts a shell launch with the Windows implementations: the pipe, the identity check, Windows Terminal and the broker.
/// This is the only code of the app that does. The interface-test build leaves the whole folder out and compiles a fake in
/// its place, so it can never start a terminal.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsContainerShellLauncher(IShellLaunchLog log) : IContainerShellLauncher
{
    public ShellLaunchReason CheckPrerequisites() => WindowsShellLaunch.CheckPrerequisites();

    public Task<ShellLaunchResult> LaunchAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress,
        CancellationToken cancellationToken) =>
        WindowsShellLaunch.CreateCoordinator(log).RunAsync(request, guard, progress, cancellationToken);
}
