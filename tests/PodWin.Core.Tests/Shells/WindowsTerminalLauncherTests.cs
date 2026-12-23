using System.ComponentModel;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class WindowsTerminalLauncherTests
{
    private sealed class RecordingStarter : IWindowsTerminalProcessStarter
    {
        public List<(string FileName, IReadOnlyList<string> Arguments)> Starts { get; } = [];

        public Exception? Failure { get; set; }

        public void Start(string fileName, IReadOnlyList<string> arguments)
        {
            Starts.Add((fileName, arguments));
            if (Failure is not null)
                throw Failure;
        }
    }

    private static (WindowsTerminalLauncher Launcher, FakeShellEnvironment Environment, RecordingStarter Starter) Create()
    {
        var environment = new FakeShellEnvironment();
        var starter = new RecordingStarter();
        return (new WindowsTerminalLauncher(environment, starter), environment, starter);
    }

    [Fact]
    public void TheAliasInThePackagesOwnFolderStartsWithTheArgumentsFromTheOneFunction()
    {
        var (launcher, _, starter) = Create();
        var token = ShellLaunchToken.Create();

        var result = launcher.Start(ShellTestData.BrokerAlias, token);

        Assert.Equal(WindowsTerminalStartResult.Started, result);
        var start = Assert.Single(starter.Starts);
        Assert.Equal(ShellTestData.TerminalAlias, start.FileName);
        Assert.EndsWith(
            @"Microsoft\WindowsApps\Microsoft.WindowsTerminal_8wekyb3d8bbwe\wt.exe", start.FileName, StringComparison.Ordinal);
        Assert.Equal(WindowsTerminalArguments.Build(ShellTestData.BrokerAlias, token), start.Arguments);
    }

    [Fact]
    public void TheFolderComesFromTheKnownFolderTheEnvironmentReportsAndNothingElse()
    {
        var (launcher, environment, starter) = Create();
        environment.LocalAppDataFolder = @"D:\Redirected\Local";
        environment.Files.Add(@"D:\Redirected\Local\Microsoft\WindowsApps\Microsoft.WindowsTerminal_8wekyb3d8bbwe\wt.exe");

        Assert.Equal(WindowsTerminalStartResult.Started, launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
        Assert.StartsWith(@"D:\Redirected\Local\", Assert.Single(starter.Starts).FileName, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutThePackageNothingIsStarted()
    {
        var (launcher, environment, starter) = Create();
        environment.Packages.Clear();

        Assert.Equal(WindowsTerminalAvailability.PackageMissing, launcher.Probe());
        Assert.Equal(WindowsTerminalStartResult.PackageMissing, launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
        Assert.Empty(starter.Starts);
    }

    [Fact]
    public void ASwitchedOffAliasIsReportedAndNothingIsStarted()
    {
        var (launcher, environment, starter) = Create();
        environment.Files.Remove(ShellTestData.TerminalAlias);

        Assert.Equal(WindowsTerminalAvailability.AliasMissing, launcher.Probe());
        Assert.Equal(WindowsTerminalStartResult.AliasMissing, launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
        Assert.Empty(starter.Starts);
    }

    [Fact]
    public void AnUnknownLocalAppDataFolderCountsAsAMissingAlias()
    {
        var (launcher, environment, starter) = Create();
        environment.LocalAppDataFolder = null;

        Assert.Equal(WindowsTerminalAvailability.AliasMissing, launcher.Probe());
        Assert.Equal(WindowsTerminalStartResult.AliasMissing, launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
        Assert.Empty(starter.Starts);
    }

    [Theory]
    [InlineData(@"C:\Users\a;b\podwin-mcp.exe")]
    [InlineData(@"C:\Users\%USERNAME%\podwin-mcp.exe")]
    [InlineData("podwin-mcp.exe")]
    public void ABrokerPathTerminalCannotCarryIsRefusedBeforeAnyStart(string brokerPath)
    {
        var (launcher, _, starter) = Create();

        Assert.Equal(WindowsTerminalStartResult.PathRefused, launcher.Start(brokerPath, ShellLaunchToken.Create()));
        Assert.Empty(starter.Starts);
    }

    [Theory]
    [InlineData(typeof(Win32Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(FileNotFoundException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void ABlockedOrRemovedTerminalIsAFailedStartNotACrash(Type failure)
    {
        var (launcher, _, starter) = Create();
        starter.Failure = (Exception)Activator.CreateInstance(failure)!;

        Assert.Equal(WindowsTerminalStartResult.StartFailed, launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
        Assert.Single(starter.Starts);
    }

    [Fact]
    public void ABugInTheStarterIsNotHiddenAsAFailedStart()
    {
        var (launcher, _, starter) = Create();
        starter.Failure = new NotSupportedException();

        Assert.Throws<NotSupportedException>(() => launcher.Start(ShellTestData.BrokerAlias, ShellLaunchToken.Create()));
    }
}

public sealed class ShellLaunchPrerequisitesTests
{
    private static ShellLaunchReason Check(FakeShellEnvironment environment) => ShellLaunchPrerequisites.Check(
        new ShellBrokerLocator(environment), new WindowsTerminalLauncher(environment, new NeverStarts()));

    private sealed class NeverStarts : IWindowsTerminalProcessStarter
    {
        public void Start(string fileName, IReadOnlyList<string> arguments) =>
            throw new InvalidOperationException("A prerequisite check must never start Windows Terminal.");
    }

    [Fact]
    public void EverythingInPlaceMeansAShellCanBeOpened() =>
        Assert.Equal(ShellLaunchReason.None, Check(new FakeShellEnvironment()));

    [Fact]
    public void EachMissingPieceHasItsOwnReason()
    {
        var direct = new FakeShellEnvironment { CurrentPackageFamilyName = null };
        var brokerAliasOff = new FakeShellEnvironment();
        brokerAliasOff.Files.Remove(ShellTestData.BrokerAlias);
        var noTerminal = new FakeShellEnvironment();
        noTerminal.Packages.Clear();
        var terminalAliasOff = new FakeShellEnvironment();
        terminalAliasOff.Files.Remove(ShellTestData.TerminalAlias);
        var unsafePath = new FakeShellEnvironment { LocalAppDataFolder = @"C:\Users\a;b\AppData\Local" };
        unsafePath.Files.Add(Path.Combine(
            @"C:\Users\a;b\AppData\Local", "Microsoft", "WindowsApps", ShellTestData.PackageFamily, ShellPrograms.BrokerAlias));

        Assert.Equal(ShellLaunchReason.BrokerNotPackaged, Check(direct));
        Assert.Equal(ShellLaunchReason.BrokerAliasMissing, Check(brokerAliasOff));
        Assert.Equal(ShellLaunchReason.TerminalMissing, Check(noTerminal));
        Assert.Equal(ShellLaunchReason.TerminalAliasOff, Check(terminalAliasOff));
        Assert.Equal(ShellLaunchReason.BrokerPathUnsafe, Check(unsafePath));
    }

    [Fact]
    public void TheBrokerIsCheckedBeforeTerminalBecauseWithoutItTerminalWouldNotHelp()
    {
        var environment = new FakeShellEnvironment { CurrentPackageFamilyName = null };
        environment.Packages.Clear();

        Assert.Equal(ShellLaunchReason.BrokerNotPackaged, Check(environment));
    }
}

public sealed class ShellBrokerLocatorTests
{
    [Fact]
    public void ThePackagedBrokerIsTheAliasOfThisPackageAndTheProgramFileInTheInstallFolder()
    {
        var location = new ShellBrokerLocator(new FakeShellEnvironment()).Locate();

        Assert.Equal(ShellBrokerAvailability.Available, location.Availability);
        Assert.Equal(ShellTestData.BrokerAlias, location.AliasPath);
        Assert.Equal(ShellTestData.BrokerImage, location.ImagePath);
    }

    [Fact]
    public void ABuildWithoutPackageIdentityHasNoBroker()
    {
        var location = new ShellBrokerLocator(new FakeShellEnvironment { CurrentPackageFamilyName = null }).Locate();

        Assert.Equal(ShellBrokerAvailability.NotPackaged, location.Availability);
        Assert.Null(location.AliasPath);
        Assert.Null(location.ImagePath);
    }

    [Fact]
    public void ASwitchedOffBrokerAliasIsReported()
    {
        var environment = new FakeShellEnvironment();
        environment.Files.Remove(ShellTestData.BrokerAlias);

        var location = new ShellBrokerLocator(environment).Locate();

        Assert.Equal(ShellBrokerAvailability.AliasMissing, location.Availability);
        Assert.Equal(ShellTestData.BrokerAlias, location.AliasPath);
    }
}
