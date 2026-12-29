using System.Collections.Immutable;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.Core.Tests;

// #357: a Run that fails says at which step, what is known about a container, and what WSLc said about it without the private parts.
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

    [Theory]
    [InlineData("E_FAIL", 0x80004005L)]
    [InlineData("ERROR_DISK_FULL", 0x80070070L)]
    [InlineData("ERROR_TIMEOUT", 0x800705B4L)]
    [InlineData("E_ABORT", 0x80004004L)]
    [InlineData("E_OUTOFMEMORY", 0x8007000EL)]
    [InlineData("ERROR_NOT_FOUND", 0x80070490L)]
    [InlineData("ERROR_PIPE_NOT_CONNECTED", 0x800700E9L)]
    [InlineData("HCS_E_CONNECTION_TIMEOUT", 0x80370109L)]
    [InlineData("RPC_E_DISCONNECTED", 0x80010108L)]
    [InlineData("0x8004060b", 0x8004060BL)]
    [InlineData("0x80040615", 0x80040615L)]
    [InlineData("WSLC_E_SOMETHING_NEW", 0L)]
    [InlineData("0x1f90", 0L)]
    [InlineData("0x00001f90", 0L)]
    [InlineData("0x+8004060", 0L)]
    [InlineData("0x8004060bb", 0L)]
    [InlineData("8004060b", 0L)]
    [InlineData("", 0L)]
    [InlineData(null, 0L)]
    public void APrintedCodeIsAKnownNameOrTheNumberOfAnErrorAndNothingIsMadeUp(string? printed, long expected) =>
        Assert.Equal(unchecked((int)expected), OrdinaryRunFailureCodes.FromPrinted(printed));

    [Theory]
    [InlineData(0L, OrdinaryContainerRunOutcome.CreateFailed, null)]
    [InlineData(0x80004005L, OrdinaryContainerRunOutcome.CreateFailed, "0x80004005")]
    [InlineData(0x800705B4L, OrdinaryContainerRunOutcome.Unknown, "0x800705B4")]
    [InlineData(0x80004004L, OrdinaryContainerRunOutcome.Unknown, "0x80004004")]
    [InlineData(0x800700E9L, OrdinaryContainerRunOutcome.Unknown, "0x800700E9")]
    [InlineData(0x80370109L, OrdinaryContainerRunOutcome.Unknown, "0x80370109")]
    [InlineData(0x80010108L, OrdinaryContainerRunOutcome.Unknown, "0x80010108")]
    public async Task ACreateThatMayStillFinishIsUnknownAndACodeIsShownOnlyWhenWslcGaveOne(
        long hresult, OrdinaryContainerRunOutcome outcome, string? shown)
    {
        var plan = ContainerRunFlowTests.CreateModel().Plan!;
        var code = unchecked((int)hresult);

        var result = await OrdinaryContainerRunExecutor.RunAsync(plan, OrdinaryRunQualification.Qualified,
            () => new RefusingSession(plan, new(OrdinaryRunFailureCodes.OnCreate(code), code)), TimeProvider.System, default);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(shown is null ? null : code, result.NativeHResult);
        var detail = ContainerRunOutcomePresenter.Report(LocalizationTests.English, result).Detail;
        if (shown is null)
            Assert.DoesNotContain("0x", detail, StringComparison.Ordinal);
        else
            Assert.Contains($"Error code: {shown}.", detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, ContainerRunTraceState.NoMatch)]
    [InlineData(true, ContainerRunTraceState.NewMatch)]
    public async Task ALaterReadAnswersWhatTheFailedReadCouldNot(bool leftBehind, ContainerRunTraceState expected)
    {
        var (flow, _, _) = await RunFlowAsync(unclassified, [], after: null);
        Assert.Equal(ContainerRunTraceState.NotRead, flow.WithLaterRead(null).Trace.State);

        var later = flow.WithLaterRead(leftBehind ? [Container("c-new")] : []);

        Assert.Equal(expected, later.Trace.State);
        Assert.Equal(leftBehind ? "c-new" : null, later.Trace.Container?.Id);
        Assert.Same(unclassified, later.Result);
    }

    [Fact]
    public async Task ANameThatIsTakenByAContainerThatTheListDoesNotHaveSaysSo()
    {
        var conflict = new OrdinaryContainerRunResult(
            OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.NameConflict, null, null, unchecked((int)0x800700B7));
        var (flow, _, _) = await RunFlowAsync(conflict, [], []);

        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, conflict, flow.Trace);

        Assert.EndsWith(T("ContainerRunOutcomeTraceNone"), report.Detail, StringComparison.Ordinal);
        Assert.False(report.MayHaveChanged);
    }

    [Theory]
    [InlineData(ContainerRunTraceState.NewMatch, OperationResult.Unknown, "StarterLaunchOutcomeUnknownTitle")]
    [InlineData(ContainerRunTraceState.NoMatch, OperationResult.Failed, "StarterLaunchOutcomeNotStartedTitle")]
    public void TheBannerOfAStarterIsAsUncertainAsTheResultOfItsRun(
        ContainerRunTraceState state, OperationResult kind, string title)
    {
        var run = new ContainerRunFlowResult(ContainerRunFlowStatus.Completed, unclassified, null, ContainerRunPostRun.Refreshed)
        {
            Trace = new(state)
        };

        var banner = StarterLaunchOutcome.For(LocalizationTests.English, new(
            StarterLaunchExit.RunNotStarted, null!, new RuntimeSession(70, "PodWin"), InventoryRefresh.Succeeded, Run: run))!;

        Assert.Equal(kind, banner.Report.Result);
        Assert.Equal(T(title), banner.Report.Title);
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

        Assert.Equal(unclassified with
        {
            WslcMessage = NativeSmokeRuntime.ShownRunWslcText(reference),
            FailedStep = OrdinaryContainerRunStep.Create
        }, result);
        Assert.Equal(expected, ContainerRunTrace.Of(result, name, before, after).State);
    }

    [Fact]
    public async Task AProvenNameConflictSaysThatNothingWasCreatedAndLeadsToTheContainerThatHasTheName()
    {
        var conflict = new OrdinaryContainerRunResult(OrdinaryContainerRunOutcome.CreateFailed,
            OrdinaryRunFailureCodes.OnCreate(unchecked((int)0x800700B7)), null, null, unchecked((int)0x800700B7))
        {
            FailedStep = OrdinaryContainerRunStep.Create
        };
        var (flow, _, _) = await RunFlowAsync(conflict, [Container("c-old")], [Container("c-old")]);

        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result!, flow.Trace);

        Assert.Equal(T("ContainerRunOutcomeCreateNameConflictMessage") +
            " Step that failed: Create the container. Error code: 0x800700B7.", report.Detail);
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
        Assert.Contains("Error code: 0x80072740.", port.Detail, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunOutcomeExitedQuicklyZeroReason"), clean.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(T("ContainerRunOutcomeExitedQuicklyZeroReason"), failed.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunStep.ListImages, "LogStepListImages")]
    [InlineData(OrdinaryContainerRunStep.Create, "LogStepCreate")]
    [InlineData(OrdinaryContainerRunStep.ReadId, "LogStepReadId")]
    [InlineData(OrdinaryContainerRunStep.Start, "LogStepStart")]
    [InlineData(OrdinaryContainerRunStep.Observe, "LogStepObserve")]
    public void EveryFailedStepHasTheNameThatTheLogViewerGivesIt(OrdinaryContainerRunStep step, string key)
    {
        var detail = ContainerRunOutcomePresenter.Report(LocalizationTests.English, new OrdinaryContainerRunResult(
            OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, null, null, unchecked((int)0x800706BA))
        {
            FailedStep = step
        }).Detail;

        Assert.Contains($"Step that failed: {T(key)}. Error code: 0x800706BA.", detail, StringComparison.Ordinal);
    }

    // The SDK gives no exit code for a container without a first process, such as alpine with no arguments. Its inspect does.
    [Theory]
    [InlineData(null, "exited", 0, 0)]
    [InlineData(null, "exited", 3, 3)]
    [InlineData(null, "running", 0, null)]
    [InlineData(null, "created", 0, null)]
    [InlineData(null, "none", 0, null)]
    [InlineData(null, "fails", 0, null)]
    [InlineData(5, "exited", 0, 5)]
    public async Task AnExitCodeThatTheRunDoesNotHaveComesFromTheInspect(int? known, string status, int inspected, int? expected)
    {
        var inspects = 0;
        var (flow, _, _) = await RunFlowAsync(
            new(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "c-new", known, null),
            [], [Container("c-new")], id =>
            {
                inspects++;
                Assert.Equal("c-new", id);
                return status switch
                {
                    "none" => null,
                    "fails" => throw new IOException("private read text"),
                    _ => ContainerRunFlowTests.Inspect("127.0.0.1", status, inspected)
                };
            });

        Assert.Equal(expected, flow.Result!.ExitCode);
        Assert.Equal(OrdinaryContainerRunOutcome.ExitedQuickly, flow.Result.Outcome);
        Assert.Equal(known is null ? 1 : 0, inspects);
        var detail = ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result, flow.Trace).Detail;
        Assert.Equal(expected is not null, detail.Contains($"with exit code {expected}.", StringComparison.Ordinal));
        Assert.Equal(expected == 0, detail.Contains(T("ContainerRunOutcomeExitedQuicklyZeroReason"), StringComparison.Ordinal));
    }

    // The fixture of the journey has to leave the code out where the SDK does, or the journey can't see that PodWin lost it.
    [Theory]
    [InlineData(NativeSmokeRuntime.RunShellReference, "", null, 0)]
    [InlineData(NativeSmokeRuntime.RunShellReference, "true", 0, 0)]
    [InlineData(NativeSmokeRuntime.RunQuickExitReference, "", null, 3)]
    public async Task TheFixtureGivesAnExitCodeOnlyWhereTheSdkDoes(string reference, string argument, int? given, int inspected)
    {
        var fake = new NativeSmokeRuntime(ownedScenario: NativeSmokeOwnedScenario.Succeed, containerRun: true);
        fake.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var target = new RuntimeSession(70, "PodWin");
        ImmutableArray<string> command = argument.Length == 0 ? [] : [argument];
        var plan = new OrdinaryContainerRunPlan(
            target, reference, NativeSmokeRuntime.RunImageId(reference), name, command, port: null);

        var result = await ((IContainerRunOwner)owner).RunContainerAsync(plan, default);
        var inspect = await new WslcClient(fake).InspectContainerAsync(target, result.ContainerId!, default);

        Assert.Equal(given, result.ExitCode);
        Assert.Equal(inspected, inspect.State.ExitCode);
    }

    [Fact]
    public async Task SettingsThatCanNotBeBuiltAreRefusedBeforeTheCreate()
    {
        var plan = ContainerRunFlowTests.CreateModel().Plan!;

        var result = await OrdinaryContainerRunExecutor.RunAsync(plan, OrdinaryRunQualification.Qualified,
            () => new RefusingSession(plan, new(OrdinaryContainerRunFailure.SettingsRefused, unchecked((int)0x80070057))), TimeProvider.System, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, result);
        Assert.StartsWith(T("ContainerRunOutcomeRefusedSettingsMessage"), report.Detail, StringComparison.Ordinal);
        Assert.False(report.MayHaveChanged);
    }

    // ---- what WSLc said -------------------------------------------------------------------------------------------------------

    // The result and the log have the words of WSLc whole, with the real path and ID, without the values, the arguments and credentials.
    [Theory]
    [InlineData(OrdinaryRunRoute.Sdk)]
    [InlineData(OrdinaryRunRoute.Cli)]
    public async Task TheResultTheStarterBannerAndTheLogSayWhatWslcSaidAndNoValueOrArgument(OrdinaryRunRoute route)
    {
        const string wslc = @"mount C:\Data\web failed for 5f2c9d10-7a41 {0}";
        var plan = new OrdinaryContainerRunPlan(
            new RuntimeSession(70, "PodWin"), "docker.io/library/alpine:latest", "sha256:" + new string('a', 64), name,
            ["canary-argument"], ImmutableArray<OrdinaryRunPort>.Empty, route,
            environment: [new("MODE", new("canary-plain"), Hidden: false), new("TOKEN", new("canary-hidden"), Hidden: true)],
            restart: route == OrdinaryRunRoute.Cli ? OrdinaryRestartPolicy.Always : OrdinaryRestartPolicy.No);
        var cause = new IOException(
            wslc + "\r\nMODE=canary-plain, canary-plain canary-hidden canary-argument https://me:canary-credential@example.invalid/", unspecified);

        using var log = PodWinLog.Create(directory, new("9.8.7", "X64", 26300));

        var result = await OrdinaryContainerRunExecutor.RunAsync(plan, OrdinaryRunQualification.Qualified,
            () => RunLogging.Observe(new RefusingSession(
                plan, new(OrdinaryContainerRunFailure.Unclassified, unspecified, cause)), plan, log.Operations),
            TimeProvider.System, default);
        log.Operations.RunFinished(result);
        log.Dispose();

        var report = ContainerRunOutcomePresenter.Report(LocalizationTests.English, result);
        var banner = StarterLaunchOutcome.For(LocalizationTests.English, new(
            StarterLaunchExit.RunNotStarted, null!, plan.Target, InventoryRefresh.Succeeded,
            Run: new(ContainerRunFlowStatus.Completed, result, null, ContainerRunPostRun.Refreshed)))!;
        Assert.All([report.Detail, banner.Report.Detail], shown =>
        {
            Assert.Contains(Environment.NewLine + "WSLc said: " + wslc, shown, StringComparison.Ordinal);
            Assert.EndsWith(result.WslcMessage!, shown, StringComparison.Ordinal);
            Assert.DoesNotContain("canary", shown, StringComparison.Ordinal);
        });
        var written = string.Concat(Directory.GetFiles(directory).Select(File.ReadAllText));
        Assert.Contains("failed for 5f2c9d10-7a41", written, StringComparison.Ordinal);
        Assert.DoesNotContain("canary", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AResultWithoutWordsOfWslcDoesNotNameThem() =>
        Assert.DoesNotContain("WSLc said", ContainerRunOutcomePresenter.Report(LocalizationTests.English, unclassified).Detail,
            StringComparison.Ordinal);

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
            "ContainerRunResultViewInContainers", "ContainerRunErrorNameInUse", "ContainerRunOutcomeWslcSaid",
            "ContainerRunOutcomeFailedStep"
        ];

        Assert.All(keys, key => Assert.False(string.IsNullOrWhiteSpace(values[key]), key));
        Assert.Contains("{0}", values["ContainerRunOutcomeErrorCode"], StringComparison.Ordinal);
        Assert.Contains("{0}", values["ContainerRunOutcomeFailedStep"], StringComparison.Ordinal);
        Assert.EndsWith("{0}", values["ContainerRunOutcomeWslcSaid"], StringComparison.Ordinal);
    }

    private static async Task<(ContainerRunFlowResult Flow, int Runs, int Refreshes)> RunFlowAsync(
        OrdinaryContainerRunResult result, ContainerSummary[] before, ContainerSummary[]? after,
        Func<string, ContainerInspect?>? inspect = null)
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
            (id, _) => Task.FromResult(inspect?.Invoke(id)));
        return (await new ContainerRunFlow().RunAsync(model, ports, default), runs, refreshes);
    }

    private sealed class RefusingSession(
        OrdinaryContainerRunPlan plan, OrdinaryRunNativeException failure) : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() => true;

        public IReadOnlyList<OrdinaryNativeImage> ListImages() =>
            [new(plan.ImageReference, plan.ImageId["sha256:".Length..])];

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) =>
            throw failure;
    }
}
