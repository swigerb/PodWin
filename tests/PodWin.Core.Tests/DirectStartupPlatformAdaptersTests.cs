using PodWin.App.DirectStartup;

namespace PodWin.Core.Tests;

public sealed class DirectStartupPlatformAdaptersTests
{
    private const string installedRoot = @"C:\Program Files\PodWin";
    private const string installedCurrent = installedRoot + @"\current";
    private const string expectedCommand = "\"" + installedRoot + @"\PodWin.exe" + "\"";
    private const string consentCommand = "\"C:\\Program Files\\PodWin\\PodWin.exe\"";

    [Fact]
    public void VelopackLayoutResolvesOnlyTheQuotedRootStub()
    {
        var locator = new DirectStartupCommandLocator(
            () => installedCurrent + "\\",
            new FakeFileSystem(
                [installedRoot, installedCurrent],
                [Path.Combine(installedRoot, "PodWin.exe"), Path.Combine(installedRoot, "Update.exe")]));

        Assert.Equal(expectedCommand, locator.GetCommand());
    }

    [Theory]
    [InlineData(@"C:\repo\src\PodWin.App\bin\Debug\net11.0-windows10.0.26100.0")]
    [InlineData(@"C:\publish")]
    public void UnknownDevelopmentAndPublishLayoutsAreUnavailable(string baseDirectory)
    {
        var rootDirectory = Directory.GetParent(Path.GetFullPath(baseDirectory))!.FullName;
        var locator = new DirectStartupCommandLocator(
            () => baseDirectory,
            new FakeFileSystem(
                [rootDirectory, baseDirectory],
                [Path.Combine(rootDirectory, "PodWin.exe"), Path.Combine(rootDirectory, "Update.exe")]));
        var registration = new DirectStartupRegistration(
            new FakeStore(),
            locator,
            new FakeApproval(WindowsStartupApprovalState.Enabled));

        var result = registration.GetStatus();

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, result.Failure);
    }

    [Fact]
    public void PortablePackageWithVelopackMarkerIsUnavailable()
    {
        const string portableRoot = @"D:\PodWin-portable";
        const string portableCurrent = portableRoot + @"\current";
        var locator = new DirectStartupCommandLocator(
            () => portableCurrent,
            new FakeFileSystem(
                [portableRoot, portableCurrent],
                [
                    Path.Combine(portableRoot, "PodWin.exe"),
                    Path.Combine(portableRoot, "Update.exe"),
                    Path.Combine(portableRoot, ".portable")
                ]));
        var registration = new DirectStartupRegistration(
            new FakeStore(),
            locator,
            new FakeApproval(WindowsStartupApprovalState.Enabled));

        var result = registration.GetStatus();

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, result.Failure);
    }

    [Theory]
    [InlineData(@"D:\PodWin-portable\current", true, "GetStatus")]
    [InlineData(@"D:\PodWin-portable\current", true, "Enable")]
    [InlineData(@"D:\PodWin-portable\current", true, "Disable")]
    [InlineData(@"C:\repo\src\PodWin.App\bin\Debug\net11.0-windows10.0.26100.0", false, "GetStatus")]
    [InlineData(@"C:\repo\src\PodWin.App\bin\Debug\net11.0-windows10.0.26100.0", false, "Enable")]
    [InlineData(@"C:\repo\src\PodWin.App\bin\Debug\net11.0-windows10.0.26100.0", false, "Disable")]
    [InlineData(@"C:\publish", false, "GetStatus")]
    [InlineData(@"C:\publish", false, "Enable")]
    [InlineData(@"C:\publish", false, "Disable")]
    public void UnavailableLayoutNeverAccessesTheInstalledRegistration(
        string baseDirectory, bool portable, string operation)
    {
        var root = Directory.GetParent(Path.GetFullPath(baseDirectory))!.FullName;
        var files = new List<string> { Path.Combine(root, "PodWin.exe"), Path.Combine(root, "Update.exe") };
        if (portable)
            files.Add(Path.Combine(root, ".portable"));
        var locator = new DirectStartupCommandLocator(
            () => baseDirectory, new FakeFileSystem([root, baseDirectory], files));
        var store = new FakeStore { Command = expectedCommand };
        var facade = new DirectStartupRegistrationFacade(
            new DirectStartupRegistration(store, locator, new FakeApproval(WindowsStartupApprovalState.Enabled)));

        var result = operation switch
        {
            "GetStatus" => facade.GetStatus(),
            "Enable" => facade.Enable(new DirectStartupConsent(expectedCommand)),
            "Disable" => facade.Disable(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, result.Failure);
        Assert.True(store.ReadCalls == 0 && store.WriteCalls == 0 && store.DeleteCalls == 0 &&
            store.Command == expectedCommand,
            $"reads={store.ReadCalls}, writes={store.WriteCalls}, deletes={store.DeleteCalls}, value={store.Command ?? "<null>"}");
    }

    [Fact]
    public void InstalledLayoutCanDisableItsRegistrationThroughFacade()
    {
        var locator = new DirectStartupCommandLocator(
            () => installedCurrent,
            new FakeFileSystem(
                [installedRoot, installedCurrent],
                [Path.Combine(installedRoot, "PodWin.exe"), Path.Combine(installedRoot, "Update.exe")]));
        var store = new FakeStore { Command = expectedCommand };
        var facade = new DirectStartupRegistrationFacade(
            new DirectStartupRegistration(store, locator, new FakeApproval(WindowsStartupApprovalState.Enabled)));

        var result = facade.Disable();

        Assert.Equal(DirectStartupStatus.Disabled, result.Status);
        Assert.Equal(DirectStartupFailure.None, result.Failure);
        Assert.Equal(1, store.DeleteCalls);
        Assert.Null(store.Command);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    public void VelopackLayoutRequiresCurrentDirectoryRootStubAndUpdater(
        bool hasCurrentDirectory,
        bool hasStub,
        bool hasUpdater)
    {
        var directories = new List<string> { installedRoot };
        var files = new List<string>();
        if (hasCurrentDirectory)
            directories.Add(installedCurrent);
        if (hasStub)
            files.Add(Path.Combine(installedRoot, "PodWin.exe"));
        if (hasUpdater)
            files.Add(Path.Combine(installedRoot, "Update.exe"));
        var locator = new DirectStartupCommandLocator(
            () => installedCurrent,
            new FakeFileSystem(directories, files));

        var registration = new DirectStartupRegistration(
            new FakeStore(),
            locator,
            new FakeApproval(WindowsStartupApprovalState.Enabled));

        var result = registration.GetStatus();

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, result.Failure);
    }

    [Fact]
    public void RootStubAndUpdaterOutsideCurrentLayoutAreUnavailable()
    {
        const string portableRoot = @"D:\portable";
        const string appDirectory = portableRoot + @"\app";
        var locator = new DirectStartupCommandLocator(
            () => appDirectory,
            new FakeFileSystem(
                [portableRoot, appDirectory],
                [Path.Combine(portableRoot, "PodWin.exe"), Path.Combine(portableRoot, "Update.exe")]));
        var registration = new DirectStartupRegistration(
            new FakeStore(),
            locator,
            new FakeApproval(WindowsStartupApprovalState.Enabled));

        var result = registration.GetStatus();

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, result.Failure);
    }

    [Theory]
    [MemberData(nameof(ApprovalValues))]
    public void StartupApprovalParserAcceptsOnlyKnownTwelveByteStates(
        byte[] value,
        WindowsStartupApprovalState expected)
    {
        Assert.Equal(expected, WindowsStartupApprovalParser.Parse(value));
    }

    public static TheoryData<byte[], WindowsStartupApprovalState> ApprovalValues => new()
    {
        { [0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], WindowsStartupApprovalState.Enabled },
        { [0x03, 0, 0, 0, 0x80, 0x14, 0xA7, 0x01, 0, 0, 0, 0], WindowsStartupApprovalState.Disabled },
        { [0x02], WindowsStartupApprovalState.Unknown },
        { [0x04, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], WindowsStartupApprovalState.Unknown },
        { [0x02, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], WindowsStartupApprovalState.Unknown },
        { new byte[13], WindowsStartupApprovalState.Unknown }
    };

    [Fact]
    public async Task DisableWaitsForRunningEnableAndDoesNotCancelIt()
    {
        using var writeEntered = new ManualResetEventSlim();
        using var releaseWrite = new ManualResetEventSlim();
        using var deleteEntered = new ManualResetEventSlim();
        using var disableStarted = new ManualResetEventSlim();
        var store = new GatedStore(writeEntered, releaseWrite, deleteEntered);
        var registration = new DirectStartupRegistration(
            store,
            new FixedProvider(consentCommand),
            new FakeApproval(WindowsStartupApprovalState.Enabled));
        var facade = new DirectStartupRegistrationFacade(registration);

        var enable = Task.Run(() => facade.Enable(new DirectStartupConsent(consentCommand)));
        Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)), "Enable did not reach the controllable store gate.");

        var disable = Task.Factory.StartNew(
            () =>
            {
                disableStarted.Set();
                return facade.Disable();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        Assert.True(disableStarted.Wait(TimeSpan.FromSeconds(5)), "Disable did not start.");
        Assert.False(deleteEntered.Wait(TimeSpan.FromMilliseconds(200)),
            "Disable entered the store before the in-flight Enable completed.");

        releaseWrite.Set();
        var results = await Task.WhenAll(enable, disable).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(DirectStartupStatus.Enabled, results[0].Status);
        Assert.Equal(DirectStartupStatus.Disabled, results[1].Status);
        Assert.True(deleteEntered.IsSet);
        Assert.Null(store.Command);
    }

    private sealed class FakeFileSystem(IEnumerable<string> directories, IEnumerable<string> files)
        : IDirectStartupFileSystem
    {
        private readonly HashSet<string> directoryPaths = directories.ToHashSet(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> filePaths = files.ToHashSet(StringComparer.OrdinalIgnoreCase);

        public bool DirectoryExists(string path) => directoryPaths.Contains(path);

        public bool FileExists(string path) => filePaths.Contains(path);
    }

    private sealed class FakeStore : IDirectStartupStore
    {
        public string? Command { get; set; }
        public int ReadCalls { get; private set; }
        public int WriteCalls { get; private set; }
        public int DeleteCalls { get; private set; }

        public string? ReadCommand()
        {
            ReadCalls++;
            return Command;
        }

        public void WriteCommand(string command)
        {
            WriteCalls++;
            Command = command;
        }

        public void DeleteCommand()
        {
            DeleteCalls++;
            Command = null;
        }
    }

    private sealed class GatedStore(
        ManualResetEventSlim writeEntered,
        ManualResetEventSlim releaseWrite,
        ManualResetEventSlim deleteEntered) : IDirectStartupStore
    {
        public string? Command { get; private set; }

        public string? ReadCommand() => Command;

        public void WriteCommand(string command)
        {
            writeEntered.Set();
            if (!releaseWrite.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("The test did not release the startup write gate.");
            Command = command;
        }

        public void DeleteCommand()
        {
            deleteEntered.Set();
            Command = null;
        }
    }

    private sealed class FixedProvider(string command) : IDirectStartupCommandProvider
    {
        public string GetCommand() => command;
    }

    private sealed class FakeApproval(WindowsStartupApprovalState state) : IWindowsStartupApprovalReader
    {
        public WindowsStartupApprovalState ReadState() => state;
    }
}
