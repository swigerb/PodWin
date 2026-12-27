using System.Collections.Immutable;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// #357: a Run that fails says at which step, what is known about a container, and nothing that WSLc wrote.
public sealed class ContainerRunFailureTests : IDisposable
{
    private const string name = "alpine-test";
    private const int unspecified = unchecked((int)0x80004005);
    private static readonly OrdinaryContainerRunResult unclassified =
        new(OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.Unclassified, null, null, unspecified);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "podwin-run-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private static ContainerSummary Container(string id, string containerName = name, string state = "exited") =>
        new(id, containerName, "synthetic/run:latest", state, "", "");

    private static string T(string key) => LocalizationTests.English.GetString(key);

    [Theory]
    [InlineData(0x800700B7L, OrdinaryContainerRunFailure.NameConflict, OrdinaryContainerRunFailure.Unclassified)]
    [InlineData(0x80040601L, OrdinaryContainerRunFailure.ImageMissing, OrdinaryContainerRunFailure.Unclassified)]
    [InlineData(0x80072740L, OrdinaryContainerRunFailure.PortConflict, OrdinaryContainerRunFailure.PortConflict)]
    [InlineData(0x800706BAL, OrdinaryContainerRunFailure.SessionLost, OrdinaryContainerRunFailure.SessionLost)]
    [InlineData(0x800706BEL, OrdinaryContainerRunFailure.SessionLost, OrdinaryContainerRunFailure.SessionLost)]
    [InlineData(0x80010108L, OrdinaryContainerRunFailure.SessionLost, OrdinaryContainerRunFailure.SessionLost)]
    [InlineData(0x80004005L, OrdinaryContainerRunFailure.Unclassified, OrdinaryContainerRunFailure.Unclassified)]
    public void ANumberMeansWhatItCanMeanAtItsStep(
        long hresult, OrdinaryContainerRunFailure onCreate, OrdinaryContainerRunFailure onStart)
    {
        Assert.Equal(onCreate, OrdinaryRunFailureCodes.OnCreate(unchecked((int)hresult)));
        Assert.Equal(onStart, OrdinaryRunFailureCodes.OnStart(unchecked((int)hresult)));
    }

    // ---- the four ways that the list can answer after an unclassified create failure ------------------------------------------

    [Theory]
    [InlineData("none", ContainerRunTraceState.NoMatch)]
    [InlineData("other name, same image", ContainerRunTraceState.NoMatch)]
    [InlineData("older", ContainerRunTraceState.OlderMatch)]
    [InlineData("new", ContainerRunTraceState.NewMatch)]
    [InlineData("refresh fails", ContainerRunTraceState.NotRead)]
    public async Task TheListReadBeforeAndAfterSaysWhatIsKnownAboutTheContainer(string scenario, ContainerRunTraceState expected)
    {
        ContainerSummary[] before = scenario switch
        {
            "older" => [Container("c-old")],
            "other name, same image" => [Container("c-old", "somebody-else")],
            _ => []
        };
        ContainerSummary[] after = scenario == "new" ? [.. before, Container("c-new")] : before;
        var (flow, runs, refreshes) = await RunFlowAsync(unclassified, before, scenario == "refresh fails" ? null : after);

        Assert.Same(unclassified, flow.Result);
        Assert.Equal(expected, flow.Trace.State);
        Assert.Equal(
            expected switch { ContainerRunTraceState.OlderMatch => "c-old", ContainerRunTraceState.NewMatch => "c-new", _ => null },
            flow.Trace.Container?.Id);
        // One attempt and one read, whatever the outcome.
        Assert.Equal((1, 1), (runs, refreshes));

        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result!, flow.Trace);
        Assert.Contains("Error code: 0x80004005.", report.Detail, StringComparison.Ordinal);
        Assert.True(report.MayHaveChanged);
        var (title, trace) = expected switch
        {
            ContainerRunTraceState.NoMatch => ("ContainerRunOutcomeCreateFailedTitle", "ContainerRunOutcomeTraceNone"),
            ContainerRunTraceState.OlderMatch => ("ContainerRunOutcomeCreateFailedTitle", "ContainerRunOutcomeTraceOlder"),
            ContainerRunTraceState.NewMatch => ("ContainerRunOutcomeMayBeCreatedTitle", "ContainerRunOutcomeTraceNew"),
            _ => ("ContainerRunOutcomeCreateFailedTitle", "ContainerRunOutcomeTraceNotRead")
        };
        Assert.Equal(T(title), report.Title);
        Assert.Contains(T(trace), report.Detail, StringComparison.Ordinal);
        Assert.Equal(
            expected == ContainerRunTraceState.NewMatch ? OperationResult.Unknown : OperationResult.Failed, report.Result);
        // Only the proven failure may say that nothing could be created.
        Assert.Equal(expected != ContainerRunTraceState.NewMatch,
            report.Detail.Contains(T("ContainerRunOutcomeCreateFailedMessage"), StringComparison.Ordinal));
    }

    // The same, with the fixture that the native journey uses: its create fails without a cause, and its own list answers.
    [Theory]
    [InlineData(NativeSmokeRuntime.RunCreateFailureReference, ContainerRunTraceState.NoMatch)]
    [InlineData(NativeSmokeRuntime.RunCreateLeftoverReference, ContainerRunTraceState.NewMatch)]
    [InlineData(NativeSmokeRuntime.RunCreateUnreadReference, ContainerRunTraceState.NotRead)]
    public async Task TheFixtureOfTheJourneyGivesTheSameAnswers(string reference, ContainerRunTraceState expected)
    {
        var fake = new NativeSmokeRuntime(ownedScenario: NativeSmokeOwnedScenario.Succeed, containerRun: true);
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var target = new RuntimeSession(70, "PodWin");
        var client = new WslcClient(fake);
        var plan = new OrdinaryContainerRunPlan(
            target, reference, NativeSmokeRuntime.RunImageId(reference), name, ImmutableArray<string>.Empty, port: null);

        var before = (await client.ReadInventoryAsync(target, default)).Containers;
        var result = await ((IContainerRunOwner)owner).RunContainerAsync(plan, default);
        IReadOnlyList<ContainerSummary>? after = null;
        try
        {
            after = (await client.ReadInventoryAsync(target, default)).Containers;
        }
        catch (Exception) when (expected == ContainerRunTraceState.NotRead)
        {
        }

        Assert.Equal(unclassified, result);
        Assert.Equal(expected, ContainerRunTrace.Of(result, name, before, after).State);
    }

    [Fact]
    public async Task AProvenNameConflictSaysThatNothingWasCreatedAndLeadsToTheContainerThatHasTheName()
    {
        var conflict = new OrdinaryContainerRunResult(OrdinaryContainerRunOutcome.CreateFailed,
            OrdinaryRunFailureCodes.OnCreate(unchecked((int)0x800700B7)), null, null, unchecked((int)0x800700B7));
        var (flow, _, _) = await RunFlowAsync(conflict, [Container("c-old")], [Container("c-old")]);

        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result!, flow.Trace);

        Assert.Equal(T("ContainerRunOutcomeCreateNameConflictMessage"), report.Detail);
        Assert.False(report.MayHaveChanged);
        Assert.Equal("c-old", flow.Trace.Container?.Id);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown)]
    public async Task AResultWithAnIdFindsItsContainerByTheIdAlone(OrdinaryContainerRunOutcome outcome)
    {
        var (flow, _, _) = await RunFlowAsync(
            new(outcome, OrdinaryContainerRunFailure.None, "c-new", null, null), [], [Container("c-other"), Container("c-new", "renamed")]);

        Assert.Equal(ContainerRunTraceState.NotNeeded, flow.Trace.State);
        Assert.Equal("c-new", flow.Trace.Container?.Id);
    }

    [Fact]
    public void AStartPortConflictAndACleanExitSayWhy()
    {
        var port = ContainerRunOutcomePresenter.Report(LocalizationTests.English, new(
            OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.PortConflict, "c1", null, unchecked((int)0x80072740)));
        var clean = ContainerRunOutcomePresenter.Report(LocalizationTests.English, new(
            OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "c1", 0, null));
        var failed = ContainerRunOutcomePresenter.Report(LocalizationTests.English, new(
            OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "c1", 3, null));

        Assert.Contains(T("ContainerRunOutcomeStartPortConflictReason"), port.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", port.Detail, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunOutcomeExitedQuicklyZeroReason"), clean.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(T("ContainerRunOutcomeExitedQuicklyZeroReason"), failed.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsThatCanNotBeBuiltAreRefusedBeforeTheCreate()
    {
        var plan = ContainerRunFlowTests.CreateModel().Plan!;

        var result = await OrdinaryContainerRunExecutor.RunAsync(plan, OrdinaryRunQualification.Qualified,
            () => new RefusingSession(plan), TimeProvider.System, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, result);
        Assert.StartsWith(T("ContainerRunOutcomeRefusedSettingsMessage"), report.Detail, StringComparison.Ordinal);
        Assert.False(report.MayHaveChanged);
    }

    // ---- diagnostics ----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, false, null)]
    [InlineData(OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, true, null)]
    [InlineData(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.MountRefused, false, DiagnosticEvent.ContainerRunRefused)]
    [InlineData(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.Unclassified, false, DiagnosticEvent.ContainerRunImageCheckFailed)]
    [InlineData(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.SettingsRefused, false, DiagnosticEvent.ContainerRunSettingsRefused)]
    [InlineData(OrdinaryContainerRunOutcome.ImageChanged, OrdinaryContainerRunFailure.ImageChanged, false, DiagnosticEvent.ContainerRunRefused)]
    [InlineData(OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.NameConflict, false, DiagnosticEvent.ContainerRunCreateFailed)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, false, DiagnosticEvent.ContainerRunCreateUnknown)]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.Unclassified, true, DiagnosticEvent.ContainerRunStartFailed)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, true, DiagnosticEvent.ContainerRunStateUnknown)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, true, DiagnosticEvent.ContainerRunExitedQuickly)]
    public void EachStepHasItsOwnEvent(
        OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure, bool hasId, DiagnosticEvent? expected) =>
        Assert.Equal(expected, ContainerRunDiagnostics.EventFor(new(outcome, failure, hasId ? "c1" : null, null, null)));

    [Fact]
    public void TheLogLineHoldsTheEventAndTheNumberAndNothingElse()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        var result = unclassified with { Outcome = OrdinaryContainerRunOutcome.CreatedStartFailed, ContainerId = "private-id" };

        Assert.True(diagnostics.Record(ContainerRunDiagnostics.EventFor(result)!.Value, result.NativeHResult));

        Assert.Matches(@"^\S+ ContainerRunStartFailed HResult=-2147467259$",
            Assert.Single(File.ReadAllLines(Path.Combine(directory, "diagnostics.log"))));
    }

    // ---- the name of an existing container ------------------------------------------------------------------------------------

    [Fact]
    public void ANameThatAContainerHasKeepsReviewOffUntilItChangesAndAnUnknownListDoesNot()
    {
        IReadOnlyCollection<string>? names = [name];
        var model = RunFormFixtures.Create(new RunFormServices { CurrentContainerNames = () => names });

        model.Name = name;
        Assert.False(model.IsRunEnabled);
        Assert.Equal(T("ContainerRunErrorNameInUse"), model.Messages.Name);
        Assert.Equal(T("ContainerRunErrorNameInUse"), model.ReviewHint);

        model.Name = name + "-2";
        Assert.True(model.IsRunEnabled, model.ReviewHint);

        names = null;
        model.Name = name;
        Assert.True(model.IsRunEnabled, model.ReviewHint);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryNewTextExistsInEveryLocale(string locale)
    {
        var values = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw")).Root!
            .Elements("data").ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        string[] keys =
        [
            "ContainerRunOutcomeRefusedSettingsMessage", "ContainerRunOutcomeCreateImageMissingMessage",
            "ContainerRunOutcomeMayBeCreatedTitle", "ContainerRunOutcomeCreateReportedErrorMessage", "ContainerRunOutcomeTraceNew",
            "ContainerRunOutcomeTraceOlder", "ContainerRunOutcomeTraceNone", "ContainerRunOutcomeTraceNotRead",
            "ContainerRunOutcomeStartPortConflictReason", "ContainerRunOutcomeExitedQuicklyZeroReason",
            "ContainerRunResultViewInContainers", "ContainerRunErrorNameInUse"
        ];

        Assert.All(keys, key => Assert.False(string.IsNullOrWhiteSpace(values[key]), key));
        Assert.Contains("{0}", values["ContainerRunOutcomeErrorCode"], StringComparison.Ordinal);
    }

    private static async Task<(ContainerRunFlowResult Flow, int Runs, int Refreshes)> RunFlowAsync(
        OrdinaryContainerRunResult result, ContainerSummary[] before, ContainerSummary[]? after)
    {
        var (runs, refreshes) = (0, 0);
        var model = ContainerRunFlowTests.CreateModel();
        model.Name = name;
        var ports = new ContainerRunFlowPorts(
            () => true,
            (_, _) => Task.FromResult(true),
            (_, _) => Task.FromResult(new Inventory(before, [ContainerRunFlowTests.image], DateTimeOffset.UtcNow)),
            (_, _, _, _) =>
            {
                runs++;
                return Task.FromResult(result);
            },
            _ => { },
            _ =>
            {
                refreshes++;
                return after is null
                    ? Task.FromException<Inventory>(new IOException("private read text"))
                    : Task.FromResult(new Inventory(after, [ContainerRunFlowTests.image], DateTimeOffset.UtcNow));
            },
            (_, _) => Task.FromResult<ContainerInspect?>(null));
        return (await new ContainerRunFlow().RunAsync(model, ports, default), runs, refreshes);
    }

    private sealed class RefusingSession(OrdinaryContainerRunPlan plan) : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() => true;

        public IReadOnlyList<OrdinaryNativeImage> ListImages() =>
            [new(plan.ImageReference, plan.ImageId["sha256:".Length..])];

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) =>
            throw new OrdinaryRunNativeException(OrdinaryContainerRunFailure.SettingsRefused, unchecked((int)0x80070057));
    }
}
