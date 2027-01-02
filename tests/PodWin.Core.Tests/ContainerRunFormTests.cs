using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;
using static PodWin.Core.Tests.WindowsPathNames;

namespace PodWin.Core.Tests;

// What the Run form needs from this PC, as fakes that can be changed in the middle of a test.
internal static class RunFormFixtures
{
    internal const string ImageId =
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    internal static readonly ImageSummary Image = new(ImageId, "synthetic/run", "latest", "1");
    internal static readonly RuntimeSession Target = new(7, "owned");

    internal static RuntimeCapabilityContext Capabilities(string version = "3.1.1") =>
        new(version, version, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    internal static ContainerRunViewModel Create(RunFormServices? services = null, string version = "3.1.1") =>
        new(LocalizationTests.English, Image, Target, Capabilities(version), services: services);

    /// <summary>The English text of a resource, with the arguments filled in.</summary>
    internal static string T(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, LocalizationTests.English.GetString(key), arguments);

    internal sealed class FakePorts(IEnumerable<int>? inUse, Func<int, HostPortState>? probe = null) : IHostPortReader
    {
        public IEnumerable<int>? InUse { get; set; } = inUse;
        public Func<int, HostPortState>? Probe { get; set; } = probe;
        public int Reads { get; private set; }

        public HostPortSnapshot Read()
        {
            Reads++;
            return new(InUse, Probe);
        }
    }

    /// <summary>The answer of a fake that has no real path of its own: a folder that is fine is the folder as it was typed.</summary>
    internal static RunFolderCheck FolderAnswer(RunFolderProblem problem, string path) =>
        problem == RunFolderProblem.None
            ? RunFolderCheck.Shareable(RunFolderRules.Normalize(path))
            : RunFolderCheck.Refused(problem);

    internal sealed class FakeFolders(Func<string, RunFolderProblem> decide, Func<string, string>? realPath = null) : IRunFolderChecker
    {
        public List<string> Checked { get; } = [];

        public RunFolderCheck Check(string path)
        {
            Checked.Add(path);
            var problem = decide(path);
            return problem == RunFolderProblem.None && realPath is not null
                ? RunFolderCheck.Shareable(realPath(path))
                : FolderAnswer(problem, path);
        }
    }

    internal sealed class FakePicker(Func<string?> pick) : IRunFolderPicker
    {
        public Task<string?> PickAsync(CancellationToken cancellationToken) => Task.FromResult(pick());
    }

    internal sealed class MemoryPresetStore : IRunPresetStore
    {
        public RunPresetLoadResult Loaded { get; set; } = new([]);
        public ImmutableArray<RunPreset> Saved { get; private set; } = [];

        public Task<RunPresetLoadResult> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Loaded);

        public Task SaveAsync(ImmutableArray<RunPreset> presets, CancellationToken cancellationToken)
        {
            Saved = presets;
            Loaded = new(presets);
            return Task.CompletedTask;
        }

        public Task StartNewAsync(CancellationToken cancellationToken)
        {
            Loaded = new([]);
            return Task.CompletedTask;
        }
    }
}

public sealed class ContainerRunFormTests
{
    private static readonly string[] restartLabels = ["No restart", "On failure", "Always", "Unless stopped"];

    private static ContainerRunViewModel Create(RunFormServices? services = null, string version = "3.1.1") =>
        RunFormFixtures.Create(services, version);

    private static string T(string key, params object[] arguments) => RunFormFixtures.T(key, arguments);

    private static ContainerRunViewModel Named(RunFormServices? services = null, string version = "3.1.1")
    {
        var model = Create(services, version);
        model.Name = "demo";
        return model;
    }

    [Fact]
    public void WithoutAnyNewFieldTheFormIsTheFormOfToday()
    {
        var model = Named();

        Assert.True(model.IsRunEnabled);
        var plan = model.Plan!;
        Assert.Empty(plan.Ports);
        Assert.Empty(plan.Environment);
        Assert.Empty(plan.Mounts);
        Assert.Equal("", plan.WorkingDirectory);
        Assert.Equal(OrdinaryRestartPolicy.No, plan.Restart);
        Assert.Equal(OrdinaryRunRoute.Sdk, plan.Route);
        Assert.False(model.IsMorePortsExpanded || model.IsEnvironmentExpanded || model.IsMountsExpanded || model.IsAdvancedExpanded);
        Assert.Equal(T("ContainerRunGroupMorePorts"), model.MorePortsHeader);
        Assert.Equal(T("ContainerRunGroupAdvanced"), model.AdvancedHeader);
    }

    // ---- more ports -------------------------------------------------------------------------------------------------

    [Fact]
    public void ExtraPortsFollowTheFirstOneInOrderAndAreNumberedFromOne()
    {
        var model = Named();
        model.PublishPort = true;
        model.HostPort = 8080;
        model.ContainerPort = 80;
        var second = model.AddPort()!;
        second.HostPort = 8081;
        second.ContainerPort = 81;
        var third = model.AddPort()!;
        third.HostPort = 8082;
        third.ContainerPort = 82;

        Assert.Equal([(8080, 80), (8081, 81), (8082, 82)], model.Plan!.Ports.Select(port => (port.HostPort, port.ContainerPort)));
        Assert.All(model.Plan.Ports, port => Assert.Equal("127.0.0.1", port.HostAddress));
        Assert.Equal([1, 2], model.MorePorts.Select(row => row.Number));
        Assert.Equal(T("ContainerRunGroupHeaderCount", T("ContainerRunGroupMorePorts"), 2), model.MorePortsHeader);

        model.RemovePort(second);

        Assert.Equal([8080, 8082], model.Plan!.Ports.Select(port => port.HostPort));
        Assert.Equal(1, third.Number);
        Assert.Equal(T("ContainerRunRowLabelPort", 1), third.Title);
    }

    [Fact]
    public void ExtraPortsNeedTheFirstPortAndStopAtTen()
    {
        var model = Named();

        Assert.False(model.CanAddPort);
        Assert.Null(model.AddPort());
        Assert.Equal(T("ContainerRunMorePortsNeedPublish"), model.MorePortsNote);

        model.PublishPort = true;
        for (var count = 0; count < ContainerRunViewModel.MaximumMorePorts; count++)
            Assert.NotNull(model.AddPort());

        Assert.False(model.CanAddPort);
        Assert.Null(model.AddPort());
        Assert.Equal(OrdinaryContainerRunPlan.MaximumPorts - 1, model.MorePorts.Count);

        model.PublishPort = false;
        model.HostPort = 8080;
        Assert.Empty(model.Plan!.Ports);
    }

    [Fact]
    public void ABusyOrRepeatedHostPortIsFlaggedBesideItsOwnRowAndNamedInTheHint()
    {
        var model = Named(new RunFormServices { Ports = new RunFormFixtures.FakePorts([9000]) });
        model.PublishPort = true;
        model.HostPort = 8080;
        model.ContainerPort = 80;
        var busy = model.AddPort()!;
        busy.HostPort = 9000;
        busy.ContainerPort = 90;
        var repeated = model.AddPort()!;
        repeated.HostPort = 8080;
        repeated.ContainerPort = 91;

        Assert.Null(model.Plan);
        Assert.Equal(T("ContainerRunErrorPortHostPortInUse"), busy.HostPortMessage);
        Assert.Equal(T("ContainerRunErrorPortHostPortDuplicate"), repeated.HostPortMessage);
        Assert.Equal("", model.Messages.HostPort);
        Assert.Equal("", busy.ContainerPortMessage);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelPort", 1), T("ContainerRunErrorPortHostPortInUse")),
            model.ReviewHint);
        Assert.True(model.IsMorePortsExpanded);
    }

    [Fact]
    public void AHostPortThatWindowsReservesIsFlaggedWithItsNumberBesideItsFieldAndItsRowAndNeverCalledInUse()
    {
        var ports = new RunFormFixtures.FakePorts(
            [], port => port is 50001 or 50002 ? HostPortState.Reserved : HostPortState.Free);
        var model = Named(new RunFormServices { Ports = ports });
        model.PublishPort = true;
        model.HostPort = 50001;
        model.ContainerPort = 80;

        Assert.Null(model.Plan);
        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorPortHostPortReserved", 50001), model.Messages.HostPort);
        Assert.Equal(model.Messages.HostPort, model.ReviewHint);
        Assert.NotEqual(T("ContainerRunErrorPortHostPortInUse"), model.Messages.HostPort);

        model.HostPort = 8080;
        var row = model.AddPort()!;
        row.HostPort = 50002;
        row.ContainerPort = 81;

        Assert.Null(model.Plan);
        Assert.Equal(T("ContainerRunErrorPortHostPortReserved", 50002), row.HostPortMessage);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelPort", 1), T("ContainerRunErrorPortHostPortReserved", 50002)),
            model.ReviewHint);

        row.HostPort = 8081;

        Assert.Equal("", row.HostPortMessage);
        Assert.Equal([8080, 8081], model.Plan!.Ports.Select(port => port.HostPort));
    }

    // Trying a port binds it for a moment. Typing in Name validates the form at every keystroke, so it must not try a port at
    // every keystroke: 12 characters and two ports made 24 tries. A port edit reads the ports again, and that is when they
    // are tried again.
    [Fact]
    public void TypingInAnotherFieldNeverTriesThePortsAgainAndAPortEditDoes()
    {
        var tried = new List<int>();
        var ports = new RunFormFixtures.FakePorts([], port =>
        {
            tried.Add(port);
            return HostPortState.Free;
        });
        var model = Named(new RunFormServices { Ports = ports });
        model.PublishPort = true;
        model.HostPort = 8080;
        model.ContainerPort = 80;
        var row = model.AddPort()!;
        row.HostPort = 8081;
        row.ContainerPort = 81;
        Assert.Contains(8080, tried);
        Assert.Contains(8081, tried);
        var triedBeforeTyping = tried.Count;

        foreach (var length in Enumerable.Range(1, 12))
            model.Name = new string('a', length);

        Assert.Equal(triedBeforeTyping, tried.Count);
        Assert.True(model.IsRunEnabled);

        row.HostPort = 8082;

        Assert.Contains(8082, tried.Skip(triedBeforeTyping));
    }

    [Fact]
    public void ThePortsInUseAreReadAtOpenOnAHostPortEditAndAgainWhenReviewIsChosen()
    {
        var ports = new RunFormFixtures.FakePorts([]);
        var model = Named(new RunFormServices { Ports = ports });
        Assert.Equal(1, ports.Reads);

        model.PublishPort = true;
        model.Name = "other";
        Assert.Equal(1, ports.Reads);
        model.HostPort = 8080;
        model.ContainerPort = 80;
        Assert.Equal(2, ports.Reads);
        Assert.True(model.IsRunEnabled);

        // Something else on this PC takes the port while the form is open.
        ports.InUse = [8080];
        model.RefreshHostFacts();

        Assert.Equal(3, ports.Reads);
        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorPortHostPortInUse"), model.Messages.HostPort);
    }

    [Fact]
    public void APortListThatWindowsCouldNotReadSaysSoAndNeverClaimsThatAPortIsFree()
    {
        var model = Named(new RunFormServices { Ports = new RunFormFixtures.FakePorts(null) });

        Assert.Equal("", model.PortsNote);
        model.PublishPort = true;
        model.HostPort = 8080;
        model.ContainerPort = 80;

        Assert.Equal(T("ContainerRunPortsUnknown"), model.PortsNote);
        Assert.Equal("", model.Messages.HostPort);
        Assert.Equal("", Named().PortsNote);
    }

    // ---- working directory and restart policy ---------------------------------------------------------------------------

    [Fact]
    public void AWorkingDirectoryGoesToThePlanAndAnInvalidOneIsFlaggedBesideItsField()
    {
        var model = Named();
        Assert.Equal("", model.Messages.WorkingDirectory);

        model.WorkingDirectory = "app";

        Assert.Null(model.Plan);
        Assert.Equal(T("ContainerRunErrorWorkingDirectoryInvalid"), model.Messages.WorkingDirectory);
        Assert.Equal(model.Messages.WorkingDirectory, model.ReviewHint);
        Assert.True(model.IsAdvancedExpanded);
        Assert.Equal(T("ContainerRunGroupHeaderCount", T("ContainerRunGroupAdvanced"), 1), model.AdvancedHeader);

        model.WorkingDirectory = "/app";

        Assert.Equal("/app", model.Plan!.WorkingDirectory);
        Assert.Equal("", model.Messages.WorkingDirectory);
    }

    [Fact]
    public void ARestartPolicyChoosesTheCommandLineRouteOnlyWhenWslcCanCarryIt()
    {
        var current = Named();

        Assert.True(current.IsRestartAvailable);
        Assert.Equal("", current.RestartUnavailableReason);
        current.RestartIndex = (int)OrdinaryRestartPolicy.UnlessStopped;
        Assert.Equal(OrdinaryRestartPolicy.UnlessStopped, current.Plan!.Restart);
        Assert.Equal(OrdinaryRunRoute.Cli, current.Plan.Route);
        Assert.Equal(T("ContainerRunRestartNote"), current.RestartConsequence);
        current.RestartIndex = (int)OrdinaryRestartPolicy.No;
        Assert.Equal(OrdinaryRunRoute.Sdk, current.Plan!.Route);
        Assert.Equal(T("ContainerRunRestartNoteNo"), current.RestartConsequence);

        var old = Named(version: "3.0.4");
        Assert.False(old.IsRestartAvailable);
        Assert.Equal(T("ContainerRunRestartUnavailable"), old.RestartUnavailableReason);
        old.RestartIndex = (int)OrdinaryRestartPolicy.Always;

        Assert.Null(old.Plan);
        Assert.Equal(T("ContainerRunErrorRestartPolicyUnavailable"), old.Messages.Restart);
        Assert.Equal(old.Messages.Restart, old.ReviewHint);
        old.RestartIndex = (int)OrdinaryRestartPolicy.No;
        Assert.NotNull(old.Plan);
    }

    [Fact]
    public void TheRestartChoiceIgnoresAnIndexThatIsNotAPolicy()
    {
        var model = Named();
        model.RestartIndex = (int)OrdinaryRestartPolicy.Always;

        model.RestartIndex = -1;
        model.RestartIndex = 9;

        Assert.Equal(OrdinaryRestartPolicy.Always, model.Restart);
        Assert.Equal(
            restartLabels,
            new[] { model.RestartNoLabel, model.RestartOnFailureLabel, model.RestartAlwaysLabel, model.RestartUnlessStoppedLabel });
    }

    // ---- environment values -----------------------------------------------------------------------------------------

    [Fact]
    public void ANameThatSuggestsASecretStartsHiddenUntilThePersonDecidesForThatValue()
    {
        var model = Named();
        var row = model.AddEnvironment()!;

        row.Name = "DB_PASSWORD";
        Assert.True(row.IsHidden);
        Assert.True(row.ShowsPasswordBox);
        Assert.False(row.ShowsText);

        row.Name = "DB_HOST";
        Assert.False(row.IsHidden);
        Assert.True(row.ShowsText);

        row.IsHidden = true;
        row.Name = "DB_PORT";
        Assert.True(row.IsHidden);
    }

    [Fact]
    public void RevealShowsOneValueAndEndsWhenTheValueIsNoLongerHidden()
    {
        var model = Named();
        var first = model.AddEnvironment()!;
        var second = model.AddEnvironment()!;
        first.Name = second.Name = "API_TOKEN";

        first.IsRevealed = true;

        Assert.True(first.ShowsText);
        Assert.False(first.ShowsPasswordBox);
        Assert.True(second.ShowsPasswordBox);
        first.IsHidden = false;
        Assert.False(first.IsRevealed);
        Assert.True(first.ShowsText);
    }

    [Fact]
    public void ANewEmptyRowKeepsReviewOffAndTheHintNamesTheRowBeforeAnyFieldIsTouched()
    {
        var model = Named();
        var row = model.AddEnvironment()!;

        Assert.Null(model.Plan);
        Assert.Equal("", row.NameMessage);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 1), T("ContainerRunErrorEnvironmentNameRequired")),
            model.ReviewHint);

        row.Name = "1BAD";

        Assert.Equal(T("ContainerRunErrorEnvironmentNameInvalid"), row.NameMessage);
        Assert.True(model.IsEnvironmentExpanded);
        row.Name = "GOOD_NAME";
        Assert.Equal("", row.NameMessage);
        Assert.NotNull(model.Plan);
    }

    [Fact]
    public void AValueWithTheCtrlZCharacterIsFlaggedBesideItsValueOnBothRoutesAndClearsWhenItIsRemoved()
    {
        var model = Named();
        var row = model.AddEnvironment()!;
        row.Name = "MODE";
        row.Value = "smoke\u001Atail";

        var message = T("ContainerRunErrorEnvironmentValueControlZ");
        Assert.Null(model.Plan);
        Assert.False(model.IsRunEnabled);
        Assert.Equal(message, row.ValueMessage);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 1), message), model.ReviewHint);
        Assert.True(model.IsEnvironmentExpanded);

        // With a restart policy, WSLc would read the value from a file and cut it there. It is refused the same way.
        model.RestartIndex = (int)OrdinaryRestartPolicy.Always;
        Assert.Equal(message, row.ValueMessage);
        Assert.Null(model.Plan);

        row.Value = "smoke tail";

        Assert.Equal("", row.ValueMessage);
        Assert.Equal(OrdinaryRunRoute.Cli, model.Plan!.Route);
    }

    [Fact]
    public void AnEnvironmentNameThatRepeatsIsFlaggedOnTheSecondRow()
    {
        var model = Named();
        var first = model.AddEnvironment()!;
        first.Name = "MODE";
        var second = model.AddEnvironment()!;
        second.Name = "MODE";

        Assert.Equal("", first.NameMessage);
        Assert.Equal(T("ContainerRunErrorEnvironmentNameDuplicate"), second.NameMessage);
        Assert.Null(model.Plan);
    }

    [Fact]
    public void ARequiredValueAndALicenseAreNamedInTheHintUntilThePersonGivesThem()
    {
        var model = Named();
        var result = model.Apply(new RunFormValues
        {
            Name = "demo",
            Environment =
            [
                new("POSTGRES_PASSWORD", null, Hidden: true, Required: true),
                new("ACCEPT_EULA", new RunSecretText("Y"), License: new RunFormLicense("Acme license", "https://example.com/license"))
            ]
        });

        Assert.True(result.Applied);
        Assert.Null(model.Plan);
        var password = model.EnvironmentValues[0];
        var eula = model.EnvironmentValues[1];
        Assert.True(password.Required);
        Assert.True(password.ShowsPasswordBox);
        Assert.Equal(T("ContainerRunRowValueRequired"), password.ValuePlaceholder);
        Assert.Equal("", password.ValueMessage);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 1),
                T("ContainerRunErrorEnvironmentValueRequired", "POSTGRES_PASSWORD")),
            model.ReviewHint);

        password.Value = "hunter2";

        Assert.True(eula.HasLicense);
        Assert.Equal(new Uri("https://example.com/license"), eula.LicenseUri);
        Assert.Null(model.Plan);
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 2),
                T("ContainerRunErrorEnvironmentLicenseNotAccepted", "Acme license")),
            model.ReviewHint);

        eula.LicenseAccepted = true;

        var plan = model.Plan!;
        Assert.Equal("Acme license", plan.Environment[1].AcceptedLicense);
        Assert.Contains(
            T("ContainerRunReviewEnvironmentLicense", "ACCEPT_EULA", "Acme license"),
            model.ReviewContent!.Fields.Single(field => field.Label == "Environment values").Value);
    }

    [Fact]
    public void ALicenseLinkIsOnlyOfferedForHttps()
    {
        var model = Named();
        model.Apply(new RunFormValues
        {
            Environment =
            [
                new("A", null, License: new RunFormLicense("one", "http://example.com/license")),
                new("B", null, License: new RunFormLicense("two", "javascript:alert(1)")),
                new("C", null, License: new RunFormLicense("three"))
            ]
        });

        Assert.All(model.EnvironmentValues, row => Assert.False(row.HasLicenseLink));
        Assert.All(model.EnvironmentValues, row => Assert.Null(row.LicenseUri));
    }

    // ---- folders and volumes ---------------------------------------------------------------------------------------

    [Fact]
    public void AFolderStartsReadOnlyAndAVolumeStartsReadWrite()
    {
        var model = Named(new RunFormServices
        {
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            CurrentVolumeNames = () => ["data"]
        });

        var folder = model.AddFolder()!;
        var volume = model.AddVolume()!;

        Assert.True(folder.ReadOnly);
        Assert.True(folder.IsFolder);
        Assert.Equal(T("ContainerRunMountReadsFolder"), folder.AccessNote);
        folder.ReadOnly = false;
        Assert.Equal(T("ContainerRunMountChangesFolder"), folder.AccessNote);
        Assert.False(volume.ReadOnly);
        Assert.True(volume.IsVolume);
        Assert.Equal("", volume.AccessNote);
    }

    [Fact]
    public void WithoutACheckerNoFolderCanBeAddedAndWithoutACurrentListNoVolumeCan()
    {
        var plain = Named();

        Assert.False(plain.CanAddFolder);
        Assert.Null(plain.AddFolder());
        Assert.False(plain.CanAddVolume);
        Assert.Null(plain.AddVolume());
        Assert.Equal(T("ContainerRunVolumesUnavailable"), plain.VolumesUnavailableReason);

        var volumes = Named(new RunFormServices { CurrentVolumeNames = () => ["data"] });
        Assert.True(volumes.CanAddVolume);
        Assert.Equal("", volumes.VolumesUnavailableReason);
    }

    [Theory]
    [InlineData(RunFolderProblem.Missing, "ContainerRunErrorMountFolderMissing")]
    [InlineData(RunFolderProblem.Link, "ContainerRunErrorMountFolderLink")]
    [InlineData(RunFolderProblem.NotLocal, "ContainerRunErrorMountFolderNotLocal")]
    [InlineData(RunFolderProblem.DriveRoot, "ContainerRunErrorMountFolderDriveRoot")]
    [InlineData(RunFolderProblem.Protected, "ContainerRunErrorMountFolderProtected")]
    [InlineData(RunFolderProblem.Unreadable, "ContainerRunErrorMountFolderUnreadable")]
    [InlineData(RunFolderProblem.Invalid, "ContainerRunErrorMountFolderInvalid")]
    [InlineData(RunFolderProblem.RealPathUnknown, "ContainerRunErrorMountFolderRealPathUnknown")]
    public void AFolderThatTheCheckerRefusesIsFlaggedBesideItsFieldAndKeepsReviewOff(RunFolderProblem problem, string key)
    {
        var model = Named(new RunFormServices { Folders = new RunFormFixtures.FakeFolders(_ => problem) });
        var row = model.AddFolder()!;
        row.ContainerPath = "/data";

        row.Source = @"C:\somewhere";

        Assert.Null(model.Plan);
        Assert.Equal(T(key), row.SourceMessage);
        Assert.True(model.IsMountsExpanded);
        Assert.Equal(T("ContainerRunRowMessage", T("ContainerRunRowLabelMount", 1), T(key)), model.ReviewHint);
    }

    [Fact]
    public void AFolderIsSharedUnderTheRealPathThatTheCheckerGaveAndTheReviewSaysWhatTheContainerCanDo()
    {
        var folders = new RunFormFixtures.FakeFolders(
            _ => RunFolderProblem.None,
            path => path == "C:/PROJEC~1/app/" ? @"C:\Projects\app" : RunFolderRules.Normalize(path));
        var model = Named(new RunFormServices { Folders = folders });
        var read = model.AddFolder()!;
        read.Source = "C:/PROJEC~1/app/";
        read.ContainerPath = "/src";
        var write = model.AddFolder()!;
        write.Source = @"C:\Data";
        write.ContainerPath = "/data";
        write.ReadOnly = false;

        var mounts = model.Plan!.Mounts;
        Assert.Equal(new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\Projects\app", "/src", true), mounts[0]);
        Assert.Equal(new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\Data", "/data", false), mounts[1]);
        var review = model.ReviewContent!;
        var lines = review.Fields.Single(field => field.Label == "Folders and volumes").Value.Split(Environment.NewLine);
        Assert.Equal([@"C:\Projects\app → /src (read-only)", @"C:\Data → /data (read-write)"], lines);
        Assert.Contains(T("ContainerRunReviewWarnFolderRead"), review.Explanation, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunReviewWarnFolderWrite"), review.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFormWithTheRealCheckerSharesTheLongNameOfAShortNameAndRefusesPodWinStorageBehindItsShortName()
    {
        var temp = Path.Combine(Path.GetTempPath(), "podwin-form-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = Directory.CreateDirectory(Path.Combine(temp, "Projects With Spaces", "Application Folder")).FullName;
            var storage = Directory.CreateDirectory(Path.Combine(temp, "profile", ".podwin", "PodWin.RunFiles.Store")).FullName;
            if (!TryShortPath(project, out var shortProject) || !TryShortPath(storage, out var shortStorage))
                return;
            var model = Named(new RunFormServices { Folders = new WindowsRunFolderChecker([storage], temp + "-no-windows") });
            var row = model.AddFolder()!;
            row.ContainerPath = "/data";

            row.Source = shortProject;

            var shared = Assert.Single(model.Plan!.Mounts).Source;
            Assert.Equal(LongPath(project), shared);
            Assert.Equal(
                T("ContainerRunReviewMountFolder", LongPath(project), "/data", T("ContainerRunAccessReadOnly")),
                model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value);

            row.Source = shortStorage;

            Assert.Null(model.Plan);
            Assert.Equal(T("ContainerRunErrorMountFolderProtected"), row.SourceMessage);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void ContainerPathsMustBeAbsoluteAndEachUsedOnce()
    {
        var model = Named(new RunFormServices { Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None) });
        var first = model.AddFolder()!;
        first.Source = @"C:\A";
        first.ContainerPath = "data";
        var second = model.AddFolder()!;
        second.Source = @"C:\B";
        second.ContainerPath = "/data";

        Assert.Equal(T("ContainerRunErrorMountTargetInvalid"), first.TargetMessage);
        first.ContainerPath = "/data";

        Assert.Equal("", first.TargetMessage);
        Assert.Equal(T("ContainerRunErrorMountTargetDuplicate"), second.TargetMessage);
    }

    [Fact]
    public void ATrailingSlashInATypedTargetIsRemovedFromThePlanAndReviewButNotFromOtherPaths()
    {
        var model = Named(new RunFormServices
        {
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            CurrentVolumeNames = () => ["data"]
        });
        var row = model.AddFolder()!;
        row.Source = @"C:\Data";
        row.ContainerPath = "/usr/local/apache2/htdocs/";
        model.WorkingDirectory = "/work/";

        Assert.True(model.IsRunEnabled);
        Assert.Equal("/usr/local/apache2/htdocs", Assert.Single(model.Plan!.Mounts).ContainerPath);
        Assert.Equal("/work/", model.Plan.WorkingDirectory);
        var review = model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value;
        Assert.Equal(@"C:\Data → /usr/local/apache2/htdocs (read-only)", review);
        Assert.True(model.ConfirmReview());
        Assert.Equal("/usr/local/apache2/htdocs", Assert.Single(model.ConfirmedPlan!.Mounts).ContainerPath);

        var second = model.AddVolume()!;
        second.Source = "data";
        second.ContainerPath = "/usr/local/apache2/htdocs";
        Assert.Equal(T("ContainerRunErrorMountTargetDuplicate"), second.TargetMessage);
        Assert.False(model.IsReviewConfirmed);
        second.ContainerPath = "/data//";
        Assert.Equal(T("ContainerRunErrorMountTargetInvalid"), second.TargetMessage);
        second.ContainerPath = "/";
        Assert.Equal(T("ContainerRunErrorMountTargetInvalid"), second.TargetMessage);
        second.ContainerPath = "//";
        Assert.Equal(T("ContainerRunErrorMountTargetInvalid"), second.TargetMessage);
    }

    [Fact]
    public void FolderChecksAreKeptUntilTheFormReadsAgain()
    {
        var folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None);
        var model = Named(new RunFormServices { Folders = folders });
        var row = model.AddFolder()!;
        row.ContainerPath = "/data";
        row.Source = @"C:\Data";
        var checks = folders.Checked.Count(path => path == @"C:\Data");

        model.Name = "other";
        model.ArgumentsText = "a";
        model.WorkingDirectory = "/app";

        Assert.Equal(checks, folders.Checked.Count(path => path == @"C:\Data"));
        model.RefreshHostFacts();
        Assert.Equal(checks + 1, folders.Checked.Count(path => path == @"C:\Data"));
    }

    [Fact]
    public void AVolumeIsChosenFromTheCurrentListAndOneThatIsNotInItIsFlagged()
    {
        IReadOnlyList<string>? names = ["pgdata", "cache"];
        var model = Named(new RunFormServices { CurrentVolumeNames = () => names });
        var row = model.AddVolume()!;
        row.ContainerPath = "/var/lib/data";

        Assert.Equal(["cache", "pgdata"], row.VolumeChoices);
        row.SelectedVolume = "pgdata";

        var plan = model.Plan!;
        Assert.Equal(new OrdinaryRunMount(OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/data", false), plan.Mounts[0]);
        Assert.Equal("Volume “pgdata” → /var/lib/data (read-write)",
            model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value);

        // The list changes: the volume is gone, and the row still shows its name, with the reason beside it.
        names = ["cache"];
        model.RefreshHostFacts();

        Assert.Null(model.Plan);
        Assert.Equal(["cache", "pgdata"], row.VolumeChoices);
        Assert.Equal(T("ContainerRunErrorMountVolumeUnknown"), row.SourceMessage);

        // The list is no longer current: nothing can be chosen, and nothing is claimed about any volume.
        names = null;
        model.RefreshHostFacts();
        Assert.False(model.CanAddVolume);
        Assert.Equal(T("ContainerRunVolumesUnavailable"), model.VolumesUnavailableReason);
        Assert.Null(model.Plan);
    }

    [Fact]
    public async Task BrowseFillsInThePathAndAPickerThatFailsOrIsCanceledChangesNothing()
    {
        string? picked = @"C:\Picked";
        var model = Named(new RunFormServices
        {
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            FolderPicker = new RunFormFixtures.FakePicker(() => picked)
        });
        var row = model.AddFolder()!;

        await model.BrowseAsync(row);
        Assert.Equal(@"C:\Picked", row.Source);

        picked = null;
        row.Source = @"C:\Typed";
        await model.BrowseAsync(row);
        Assert.Equal(@"C:\Typed", row.Source);
        Assert.Equal("", row.BrowseMessage);

        var failing = Named(new RunFormServices
        {
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            FolderPicker = new RunFormFixtures.FakePicker(() => throw new InvalidOperationException())
        });
        var other = failing.AddFolder()!;
        await failing.BrowseAsync(other);
        Assert.Equal(T("ContainerRunBrowseFailed"), other.BrowseMessage);
        Assert.Equal("", other.Source);
        other.Source = @"C:\Typed";
        Assert.Equal("", other.BrowseMessage);
    }

    // ---- groups, hint and messages ----------------------------------------------------------------------------------

    [Fact]
    public void AGroupOpensWhenAMessageAppearsInItAndStaysAsThePersonLeavesIt()
    {
        var model = Named();
        model.PublishPort = true;
        model.HostPort = 8080;
        model.ContainerPort = 80;
        var row = model.AddPort()!;
        Assert.False(model.IsMorePortsExpanded);

        row.ContainerPort = 81;
        row.HostPort = 8080;
        Assert.True(model.IsMorePortsExpanded);

        // The person closes it. Typing elsewhere doesn't open it again, because nothing new is said in it.
        model.IsMorePortsExpanded = false;
        model.Name = "other";
        model.ArgumentsText = "run";
        Assert.False(model.IsMorePortsExpanded);

        row.HostPort = 8081;
        Assert.False(model.IsMorePortsExpanded);
        row.HostPort = 8080;
        Assert.True(model.IsMorePortsExpanded);
    }

    [Fact]
    public void TheHintNamesTheFirstProblemInTheOrderOfTheForm()
    {
        var model = Create();
        model.PublishPort = true;
        var row = model.AddPort()!;
        row.HostPort = 1;

        // The name comes first. Then the first port, and only then the rows.
        Assert.Equal(T("ContainerRunErrorNameRequired"), model.ReviewHint);
        model.Name = "demo";
        Assert.DoesNotContain(T("ContainerRunRowLabelPort", 1), model.ReviewHint, StringComparison.Ordinal);
        Assert.NotEqual("", model.ReviewHint);
        model.HostPort = 8080;
        model.ContainerPort = 80;
        Assert.Equal(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelPort", 1), T("ContainerRunErrorPortContainerPortOutOfRange")),
            model.ReviewHint);
    }

    [Fact]
    public void EveryMessageIsHeardOnceFromTheHintAndTheFieldsTogether()
    {
        var model = Named();
        model.WorkingDirectory = "app";
        var row = model.AddEnvironment()!;
        row.Name = "1BAD";

        var heard = model.CurrentMessages;

        Assert.Contains(T("ContainerRunErrorWorkingDirectoryInvalid"), heard);
        Assert.Contains(T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 1), T("ContainerRunErrorEnvironmentNameInvalid")), heard);
        Assert.True(model.IsInReviewHint(
            T("ContainerRunRowMessage", T("ContainerRunRowLabelEnvironment", 1), T("ContainerRunErrorEnvironmentNameInvalid"))));
    }

    [Fact]
    public void AnUnavailableFormSaysWhyAndStaysOffWhateverIsEntered()
    {
        var model = new ContainerRunViewModel(
            LocalizationTests.English, RunFormFixtures.Image, RunFormFixtures.Target, RunFormFixtures.Capabilities(),
            isAvailable: false, unavailableReason: "Not now.");
        model.Name = "demo";
        model.AddEnvironment()!.Name = "A";

        Assert.False(model.IsRunEnabled);
        Assert.Equal("Not now.", model.ReviewHint);
    }
}
