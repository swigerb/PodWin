using System.Runtime.Versioning;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// The real Windows implementation, read only. It starts nothing and changes nothing.
[SupportedOSPlatform("windows")]
public sealed class WindowsShellEnvironmentTests
{
    private readonly WindowsShellEnvironment environment = new();

    [Fact]
    public void TheKnownFoldersAreTheOnesWindowsReports()
    {
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), environment.LocalAppDataFolder);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), environment.ProgramFilesFolder);
        Assert.Equal(AppContext.BaseDirectory, environment.InstallDirectory);
    }

    [Fact]
    public void AnUnpackagedProcessHasNoPackageFamilyAndSoNoBroker()
    {
        Assert.Null(environment.CurrentPackageFamilyName);
        Assert.Equal(
            ShellLaunchReason.BrokerNotPackaged,
            ShellLaunchPrerequisites.Check(new ShellBrokerLocator(environment), new WindowsTerminalLauncher(environment)));
    }

    [Fact]
    public void ThePackageQuestionIsAnsweredForTheCurrentUser()
    {
        Assert.False(environment.IsPackageInstalledForCurrentUser("Contoso.NotInstalledAnywhere_1234567890abc"));

        // Windows Terminal puts its aliases in a folder named after its family when it is installed for this user.
        var aliasFolder = Path.Combine(
            environment.LocalAppDataFolder!, "Microsoft", "WindowsApps", WindowsTerminalLauncher.TerminalPackageFamily);
        if (Directory.Exists(aliasFolder))
            Assert.True(environment.IsPackageInstalledForCurrentUser(WindowsTerminalLauncher.TerminalPackageFamily));
    }

    [Fact]
    public void FileExistsAnswersForRealFiles()
    {
        Assert.True(environment.FileExists(typeof(WindowsShellEnvironmentTests).Assembly.Location));
        Assert.False(environment.FileExists(Path.Combine(AppContext.BaseDirectory, "no-such-file.exe")));
    }
}
