using System.Runtime.Versioning;
using System.Xml.Linq;
using PodWin.App;
using PodWin.App.Shell;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// #343, review 1, F1. While PodWin compacts the disk of its own session, nothing may start that session: its attach would open
// the disk that Windows is moving blocks in. The flow refuses before it asks, locks or calls anything, says why in one
// sentence, and works again when the compaction ends. The flow runs here over the real private storage in a scratch folder,
// with a counting storage, a counting WSLc and a counting SDK, so each "nothing happened" is a count of zero.
// Review 2, N1: when that compaction ends in a way that PodWin can't tell, nothing proves that Windows has let go of the
// disk, so the block stays until PodWin closes and every place that shows it says that PodWin doesn't know.
[SupportedOSPlatform("windows")]
public sealed class SessionDiskCompactionBlockTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly RuntimeSession external = new(69, "UI smoke");
    private const long keptId = 29;

    private const string sentence =
        "PodWin is compacting the disk of your PodWin session. Wait until it ends, or cancel it on the Storage card.";

    // After a compaction of that disk whose end PodWin couldn't tell: nothing in PodWin can find out whether Windows still
    // works on the disk, so the block stays until PodWin closes, and this is what every place that shows it says.
    private const string unknownSentence =
        "PodWin doesn't know whether Windows is still working on the disk. Restart Windows before you start the session.";

    // ----- the flow, over the real storage -----

    [Fact]
    public async Task AReconnectWhilePodWinCompactsTheSessionDiskTouchesNothingSaysWhyAndWorksAgainAfterwards()
    {
        await using var pc = await Pc.OpenAsync(kept: true);
        var statusBefore = pc.Flow.StatusText;
        var hold = pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction);

        var refused = await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.DiskCompacting, refused);
        pc.AssertNothingWasTouched();
        Assert.True(pc.Flow.IsStartBlocked);
        Assert.Equal(sentence, pc.Flow.StartBlockedText);
        // The refusal answers one request. The flow keeps the state it was in, so nothing else changes its text or its buttons.
        Assert.Equal(SessionLaunchFlowState.Ready, pc.Flow.FlowState);
        Assert.Equal(statusBefore, pc.Flow.StatusText);
        Assert.False(pc.Flow.IsBusy);
        Assert.Null(pc.Flow.Target);

        hold!.Dispose();

        Assert.False(pc.Flow.IsStartBlocked);
        var opened = await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, opened);
        Assert.Equal(1, pc.Confirmations);
        Assert.Equal(1, pc.Storage.Leases);
        Assert.Equal(1, pc.World.OwnersCreated);
        Assert.Equal(1, pc.World.Starts);
        Assert.Contains("info --format json", pc.World.Commands);
    }

    [Fact]
    public async Task ACreateWhilePodWinCompactsTheSessionDiskTouchesNothingAndWorksAgainAfterwards()
    {
        await using var pc = await Pc.OpenAsync(kept: false);
        var hold = pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction);

        var refused = await pc.Flow.CreateAsync(request, pc.Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.DiskCompacting, refused);
        pc.AssertNothingWasTouched();

        hold!.Dispose();
        var created = await pc.Flow.CreateAsync(request, pc.Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, created);
        Assert.Equal(1, pc.Confirmations);
        Assert.Equal(1, pc.Storage.Leases);
        Assert.Equal(1, pc.World.OwnersCreated);
        Assert.Equal(1, pc.World.Starts);
    }

    [Fact]
    public async Task AReconnectThatRunsWhilePodWinMeasuresOrRemovesIsNotRefused()
    {
        await using var pc = await Pc.OpenAsync(kept: true);
        // A measurement, a removal and the compaction of a sandbox's disk hold the gate too, and none of them has this disk.
        using var hold = pc.Gate.TryEnter(StorageOperationKind.General);

        Assert.False(pc.Flow.IsStartBlocked);
        var opened = await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, opened);
        Assert.Equal(1, pc.World.Starts);
    }

    [Fact]
    public async Task APersonWhoDeclinesAfterTheCompactionEndedStillHasAnUntouchedPc()
    {
        await using var pc = await Pc.OpenAsync(kept: true);
        pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();
        pc.AcceptConsent = false;

        var declined = await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None);

        // The refusal is not sticky: a request after the compaction asks as usual, and Cancel changes nothing.
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, declined);
        Assert.Equal(1, pc.Confirmations);
        Assert.Equal(0, pc.Storage.Leases);
        Assert.Equal(0, pc.World.OwnersCreated);
    }

    [Fact]
    public async Task EveryPageIsToldWhenTheBlockStartsAndEndsAndNeverForAnotherOperationOrAfterTheFlowIsDisposed()
    {
        await using var pc = await Pc.OpenAsync(kept: true);
        List<string> told = [];
        pc.Flow.PropertyChanged += (_, args) => told.Add(args.PropertyName + ":" + pc.Flow.IsStartBlocked);

        using (pc.Gate.TryEnter(StorageOperationKind.General))
            Assert.Empty(told);
        var compaction = pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction);
        Assert.Equal([nameof(SessionLaunchFlowViewModel.IsStartBlocked) + ":True"], told);
        compaction!.Dispose();
        Assert.Equal(
            [nameof(SessionLaunchFlowViewModel.IsStartBlocked) + ":True", nameof(SessionLaunchFlowViewModel.IsStartBlocked) + ":False"],
            told);

        pc.Flow.Dispose();
        told.Clear();
        pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();

        Assert.Empty(told);
    }

    [Fact]
    public async Task AFlowThatOpensWhilePodWinAlreadyCompactsStartsBlocked()
    {
        var gate = new StorageOperationGate();
        using var hold = gate.TryEnter(StorageOperationKind.SessionDiskCompaction);
        await using var pc = await Pc.OpenAsync(kept: true, gate);

        Assert.True(pc.Flow.IsStartBlocked);
        Assert.Equal(SessionLaunchFlowState.DiskCompacting,
            await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None));
        pc.AssertNothingWasTouched();
    }

    // ----- an end of the compaction that PodWin could not tell -----

    [Fact]
    public async Task AnUnknownEndKeepsEveryStartRefusedWithItsOwnSentenceAfterTheGateIsFreeAndTouchesNothing()
    {
        await using var pc = await Pc.OpenAsync(kept: true);
        var hold = pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction);
        Assert.Equal(sentence, pc.Flow.StartBlockedText);
        List<string> told = [];
        pc.Flow.PropertyChanged += (_, args) =>
            told.Add(args.PropertyName + ":" + pc.Flow.IsStartBlocked + ":" + pc.Flow.IsSessionDiskUnknown);

        pc.Gate.MarkSessionDiskUnknown();
        hold!.Dispose();

        // The block never lets go, so only the reason is told, once, and the sentence changes with it.
        Assert.Equal([nameof(SessionLaunchFlowViewModel.IsSessionDiskUnknown) + ":True:True"], told);
        Assert.True(pc.Flow.IsStartBlocked);
        Assert.Equal(unknownSentence, pc.Flow.StartBlockedText);
        Assert.Equal(SessionLaunchFlowState.DiskCompacting,
            await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None));
        Assert.Equal(SessionLaunchFlowState.DiskCompacting,
            await pc.Flow.CreateAsync(request, pc.Confirm, CancellationToken.None));
        pc.AssertNothingWasTouched();
        Assert.Equal(SessionLaunchFlowState.Ready, pc.Flow.FlowState);
        Assert.False(pc.Flow.IsBusy);
        // Another compaction of the same disk ends, and the block and its sentence stay.
        pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();
        Assert.True(pc.Flow.IsStartBlocked);
        Assert.Equal(unknownSentence, pc.Flow.StartBlockedText);
        Assert.Equal([nameof(SessionLaunchFlowViewModel.IsSessionDiskUnknown) + ":True:True"], told);
    }

    [Fact]
    public async Task AFlowThatOpensAfterAnUnknownEndStartsBlockedWithTheSentenceOfThatReason()
    {
        var gate = new StorageOperationGate();
        gate.MarkSessionDiskUnknown();
        await using var pc = await Pc.OpenAsync(kept: true, gate);
        List<string?> told = [];
        pc.Flow.PropertyChanged += (_, args) => told.Add(args.PropertyName);

        Assert.True(pc.Flow.IsStartBlocked);
        Assert.True(pc.Flow.IsSessionDiskUnknown);
        Assert.Equal(unknownSentence, pc.Flow.StartBlockedText);
        Assert.Equal(SessionLaunchFlowState.DiskCompacting,
            await pc.Flow.ReconnectAsync(request, pc.Confirm, CancellationToken.None));
        pc.AssertNothingWasTouched();
        // A flow that already knows the reason is not told again when another operation enters and leaves the gate.
        gate.TryEnter(StorageOperationKind.General)!.Dispose();
        Assert.Empty(told);
    }

    [Fact]
    public async Task AnOrdinaryEndLiftsTheBlockWithTheSentenceOfTheCompactionAndNeverTheUnknownOne()
    {
        await using var pc = await Pc.OpenAsync(kept: true);

        pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();

        Assert.False(pc.Flow.IsStartBlocked);
        Assert.False(pc.Flow.IsSessionDiskUnknown);
        Assert.Equal(sentence, pc.Flow.StartBlockedText);
    }

    // ----- Switch to PodWin session -----

    [Theory]
    [InlineData(SessionSwitchPlan.Create)]
    [InlineData(SessionSwitchPlan.Reopen)]
    public async Task APreparationThatTheCompactionOvertookTouchesNothingAndSaysWhy(SessionSwitchPlan plan)
    {
        await using var pc = await Pc.OpenAsync(kept: plan == SessionSwitchPlan.Reopen);
        var review = new SessionSwitchReview(plan, external, request.Name, null, request);
        using var hold = pc.Gate.TryEnter(StorageOperationKind.SessionDiskCompaction);

        var failure = await Assert.ThrowsAsync<SessionSwitchPrepareException>(() =>
            new SessionSwitchPreparation(pc.Flow, (_, _) => Task.FromResult(true))
                .PrepareAsync(review, CancellationToken.None));

        Assert.Equal(sentence, failure.Detail);
        pc.AssertNothingWasTouched();
    }

    [Theory]
    [InlineData(SessionSwitchPlan.Create)]
    [InlineData(SessionSwitchPlan.Reopen)]
    public async Task APreparationThatAnUnknownEndOvertookTouchesNothingAndSaysThatPodWinDoesNotKnow(SessionSwitchPlan plan)
    {
        await using var pc = await Pc.OpenAsync(kept: plan == SessionSwitchPlan.Reopen);
        var review = new SessionSwitchReview(plan, external, request.Name, null, request);
        pc.Gate.MarkSessionDiskUnknown();

        var failure = await Assert.ThrowsAsync<SessionSwitchPrepareException>(() =>
            new SessionSwitchPreparation(pc.Flow, (_, _) => Task.FromResult(true))
                .PrepareAsync(review, CancellationToken.None));

        Assert.Equal(unknownSentence, failure.Detail);
        pc.AssertNothingWasTouched();
    }

    [Fact]
    public void TheSwitchIsNotOfferedWhileTheDiskIsCompactedAndComesBackWhenItEnds()
    {
        foreach (var (retained, offered) in new[]
        {
            (RetainedSessionProbeResult.None, SessionSwitchPlan.Create),
            (RetainedSessionProbeResult.Reusable, SessionSwitchPlan.Reopen)
        })
        {
            Assert.Equal(offered, SessionSwitchPlanner.For(Connected(retained)));
            Assert.Equal(SessionSwitchPlan.None, SessionSwitchPlanner.For(Connected(retained, compacting: true)));
            Assert.Equal(offered, SessionSwitchPlanner.For(Connected(retained, compacting: false)));
        }
    }

    [Fact]
    public void TheSwitchStaysOffAfterAnUnknownEndToo()
    {
        foreach (var retained in new[] { RetainedSessionProbeResult.None, RetainedSessionProbeResult.Reusable })
        {
            Assert.Equal(SessionSwitchPlan.None,
                SessionSwitchPlanner.For(Connected(retained, compacting: true, unknown: true)));
            var page = new SessionSwitchViewModel(english);
            page.Update(Connected(retained, compacting: true, unknown: true));
            Assert.False(page.IsOffered);
            Assert.Equal(SessionSwitchAction.OpenSessionControls, page.Action);
        }
    }

    [Fact]
    public void ThePagesThatNeedThePodWinSessionOfferTheSessionControlsInsteadOfTheSwitchWhileItIsOff()
    {
        var page = new SessionSwitchViewModel(english);

        page.Update(Connected(RetainedSessionProbeResult.None));
        Assert.True(page.IsOffered);
        Assert.Equal(SessionSwitchAction.Switch, page.Action);

        page.Update(Connected(RetainedSessionProbeResult.None, compacting: true));
        Assert.False(page.IsOffered);
        Assert.Equal(SessionSwitchAction.OpenSessionControls, page.Action);
        Assert.True(page.HasAction);

        page.Update(Connected(RetainedSessionProbeResult.None));
        Assert.True(page.IsOffered);
    }

    // ----- what the flyout and the setup card say -----

    [Fact]
    public void TheFlyoutSaysWhyTheButtonsAreOffWhateverTheConnectionIsAndKeepsItsOwnTextOtherwise()
    {
        var withoutBlock = SessionFlyoutState.Calculate(Connected(RetainedSessionProbeResult.None), english).Guidance;
        Assert.NotNull(withoutBlock);
        Assert.NotEqual(sentence, withoutBlock);

        var external = SessionFlyoutState.Calculate(Connected(RetainedSessionProbeResult.None, compacting: true), english);
        var disconnected = SessionFlyoutState.Calculate(
            Connected(RetainedSessionProbeResult.None, compacting: true) with
            {
                ConnectedSessionName = null, ConnectedIsOwned = false
            }, english);

        Assert.Equal(sentence, external.Guidance);
        Assert.Equal(sentence, disconnected.Guidance);
        // Create session stays in the flyout, because the window turns it off and the text says why.
        Assert.True(disconnected.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.Equal(SessionSwitchPlan.None, external.SwitchPlan);
        Assert.Null(SessionFlyoutState.CalculateGuidance(
            Connected(RetainedSessionProbeResult.None) with { ConnectedSessionName = null }, english));
    }

    [Fact]
    public void TheFlyoutSaysThatPodWinDoesNotKnowAfterAnUnknownEndWhateverTheConnectionIs()
    {
        var unknown = Connected(RetainedSessionProbeResult.None, compacting: true, unknown: true);
        var external = SessionFlyoutState.Calculate(unknown, english);
        var disconnected = SessionFlyoutState.Calculate(unknown with { ConnectedSessionName = null, ConnectedIsOwned = false }, english);

        Assert.Equal(unknownSentence, external.Guidance);
        Assert.Equal(unknownSentence, disconnected.Guidance);
        Assert.True(disconnected.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.Equal(SessionSwitchPlan.None, external.SwitchPlan);
        // The compaction sentence stays for a compaction that runs, and the reason alone says nothing.
        Assert.Equal(sentence, SessionFlyoutState.CalculateGuidance(
            Connected(RetainedSessionProbeResult.None, compacting: true), english));
        Assert.NotEqual(unknownSentence, SessionFlyoutState.CalculateGuidance(
            Connected(RetainedSessionProbeResult.None, unknown: true), english));
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.None, FirstRunSetupAction.Create, true)]
    [InlineData(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect, true)]
    [InlineData(FirstRunSessionSetupState.Started, FirstRunSetupAction.CheckAndConnect, false)]
    [InlineData(FirstRunSessionSetupState.Running, FirstRunSetupAction.Connect, false)]
    [InlineData(FirstRunSessionSetupState.ResultUnknown, FirstRunSetupAction.CheckAgain, false)]
    public void TheSetupCardTurnsOffAndExplainsOnlyTheActionsThatWouldStartTheSession(
        FirstRunSessionSetupState session, FirstRunSetupAction action, bool blocked)
    {
        var card = new FirstRunSetupViewModel(english);
        var free = Card(session);
        var compacting = Card(session, startBlocked: true);

        card.Update(free);
        var freeText = card.SessionStatus;
        Assert.Equal(action, card.SessionAction);
        Assert.True(card.SessionActionEnabled);
        Assert.NotEqual(sentence, freeText);

        card.Update(compacting);

        Assert.Equal(action, card.SessionAction);
        Assert.Equal(!blocked, card.SessionActionEnabled);
        Assert.Equal(blocked ? sentence : freeText, card.SessionStatus);
        Assert.Equal(blocked, FirstRunSetupViewModel.BlocksSessionStart(compacting, action));
        Assert.False(FirstRunSetupViewModel.BlocksSessionStart(free, action));
        // The way forward stays visible: the button keeps its text, and the card is back to normal when the compaction ends.
        Assert.NotEqual("", card.SessionActionLabel);
        card.Update(free);
        Assert.True(card.SessionActionEnabled);
        Assert.Equal(freeText, card.SessionStatus);
    }

    [Fact]
    public void TheSetupCardSaysNothingAboutTheCompactionWhereNoSessionActionIsOffered()
    {
        var card = new FirstRunSetupViewModel(english);

        // The prerequisites are not met, so the card offers no session action and keeps its own text.
        card.Update(Card(FirstRunSessionSetupState.None, startBlocked: true) with
        {
            Prerequisites = FirstRunPrerequisiteState.NeedsAttention
        });

        Assert.Equal(FirstRunSetupAction.None, card.SessionAction);
        Assert.NotEqual(sentence, card.SessionStatus);
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.None, FirstRunSetupAction.Create, true)]
    [InlineData(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect, true)]
    [InlineData(FirstRunSessionSetupState.Started, FirstRunSetupAction.CheckAndConnect, false)]
    [InlineData(FirstRunSessionSetupState.Running, FirstRunSetupAction.Connect, false)]
    [InlineData(FirstRunSessionSetupState.ResultUnknown, FirstRunSetupAction.CheckAgain, false)]
    public void TheSetupCardSaysThatPodWinDoesNotKnowAfterAnUnknownEndForTheSameActionsAndTurnsThemOff(
        FirstRunSessionSetupState session, FirstRunSetupAction action, bool blocked)
    {
        var card = new FirstRunSetupViewModel(english);
        card.Update(Card(session));
        var freeText = card.SessionStatus;

        card.Update(Card(session, startBlocked: true, unknown: true));

        Assert.Equal(action, card.SessionAction);
        Assert.Equal(!blocked, card.SessionActionEnabled);
        Assert.Equal(blocked ? unknownSentence : freeText, card.SessionStatus);
        Assert.NotEqual("", card.SessionActionLabel);
        // The compaction that runs keeps its own sentence, and the reason alone says nothing.
        card.Update(Card(session, startBlocked: true));
        Assert.Equal(blocked ? sentence : freeText, card.SessionStatus);
        card.Update(Card(session, startBlocked: false, unknown: true));
        Assert.Equal(freeText, card.SessionStatus);
        Assert.True(card.SessionActionEnabled);
    }

    // ----- the presenter of the flyout -----

    // The presenter is WinUI code, so it is pinned by the order of its source: each of its three early refusals comes before
    // the first thing that opens a dialog, reads the session folder, authorizes a connection or runs the switch.
    private static List<string> PresenterGuardErrors(string source)
    {
        string Between(string start, string end)
        {
            var from = source.IndexOf(start, StringComparison.Ordinal);
            var to = from < 0 ? -1 : source.IndexOf(end, from, StringComparison.Ordinal);
            return from < 0 || to < 0 ? "" : source[from..to];
        }

        var errors = new List<string>();
        var create = Between("public async Task CreateOwnedSessionAsync()", "var request = await ConfigureOwnedSessionAsync();");
        if (!create.Contains("sessionFlow.RefuseWhileDiskIsCompacted() is { } compacting", StringComparison.Ordinal))
            errors.Add("Create session must be refused before its settings form opens.");

        var reconnect = Between("public Task ReconnectOwnedSessionAsync()", "private async void ObserveOwnedSession_Click");
        var refusal = reconnect.IndexOf("sessionFlow.RefuseWhileDiskIsCompacted() is { } compacting", StringComparison.Ordinal);
        var authorize = reconnect.IndexOf("sessionFlow.AuthorizeConsolidatedConnect();", StringComparison.Ordinal);
        var resolve = reconnect.IndexOf("RetainedSessionRequestResolver.Resolve(", StringComparison.Ordinal);
        if (refusal < 0 || authorize < 0 || resolve < 0 || refusal > authorize || refusal > resolve)
            errors.Add("Reconnect must be refused before anything is authorized and before the retained settings are read.");

        var switchStart = Between("public async Task SwitchToPodWinSessionAsync()", "await callbacks.RunOperationAsync(");
        if (!switchStart.Contains("sessionFlow.IsStartBlocked && callbacks.ConnectedSession() is { } connected", StringComparison.Ordinal) ||
            !switchStart.Contains("callbacks.ReportSwitch(", StringComparison.Ordinal))
            errors.Add("The switch must be refused, with its notice, before any review or settings form runs.");
        return errors;
    }

    [Fact]
    public void TheFlyoutPresenterRefusesBeforeItAsksAuthorizesOrOpensAnything() =>
        Assert.Empty(PresenterGuardErrors(SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs")));

    // The window is WinUI code too. It tells the setup card why the start is blocked, as it tells the session controls (the
    // argument list of that input is pinned with the other gates of the window).
    [Fact]
    public void TheWindowTellsTheSetupCardWhyTheStartIsBlocked()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "SessionStartBlocked: sessionFlow.IsStartBlocked,\n            SessionDiskUnknown: sessionFlow.IsSessionDiskUnknown));",
            source, StringComparison.Ordinal);
    }

    // ----- the sentence of the unknown end, in five languages -----

    [Theory]
    [InlineData("en-US", "Restart Windows")]
    [InlineData("de-DE", "Starten Sie Windows neu")]
    [InlineData("es-ES", "Reinicie Windows")]
    [InlineData("fr-FR", "Redémarrez Windows")]
    [InlineData("ja-JP", "Windows を再起動")]
    public void TheSentenceOfTheUnknownEndIsInEveryLanguageAndTellsThePersonToRestartWindows(string locale, string advice)
    {
        static string Text(string language, string name) => (string)XDocument
            .Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw")).Root!
            .Elements("data").Single(element => (string)element.Attribute("name")! == name).Element("value")!;

        var unknown = Text(locale, "SessionLaunchDiskUnknown");

        Assert.Contains(advice, unknown, StringComparison.Ordinal);
        Assert.NotEqual(Text(locale, "SessionLaunchDiskCompacting"), unknown);
        Assert.DoesNotContain('{', unknown);
        if (locale != "en-US")
            Assert.NotEqual(Text("en-US", "SessionLaunchDiskUnknown"), unknown);
    }

    [Theory]
    [InlineData("sessionFlow.RefuseWhileDiskIsCompacted() is { } compacting", "sessionFlow.RefuseUnqualifiedCreate() is { } compacting")]
    [InlineData("sessionFlow.IsStartBlocked && callbacks.ConnectedSession() is { } connected", "false && callbacks.ConnectedSession() is { } connected")]
    public void ThePresenterGuardContractRejectsMutationsOfProductionSource(string before, string after)
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        Assert.Contains(before, source);

        Assert.NotEmpty(PresenterGuardErrors(source.Replace(before, after, StringComparison.Ordinal)));
    }

    private static SessionStatusInput Connected(
        RetainedSessionProbeResult retained, bool compacting = false, bool unknown = false) => new(
        ConnectedSessionName: external.Name,
        ConnectedIsOwned: false,
        Inventory: ContainerInventoryState.Ready,
        SelectedSessionName: null,
        HasOwnedTarget: false,
        OwnedState: SessionState.Unknown,
        OwnedOperation: SessionStatusOperation.None,
        OwnedOutcomeUnknown: false,
        OwnedFlowFailed: false,
        DiscoveryInProgress: false,
        DiscoveryFailed: false,
        RuntimeReady: true,
        HasSuccessfulDiscovery: true,
        OwnedSessionsSupported: true,
        RetainedSession: retained,
        SessionDiskCompacting: compacting,
        SessionDiskUnknown: unknown);

    private static FirstRunSetupInput Card(
        FirstRunSessionSetupState session, bool startBlocked = false, bool unknown = false) => new(
        FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, session, Connected: false, IsBusy: false,
        SessionStartBlocked: startBlocked, SessionDiskUnknown: unknown);

    // The PC: the real private storage with or without a kept session, PodWin's service and flow over counting edges.
    private sealed class Pc : IAsyncDisposable
    {
        private readonly string parent = Path.Combine(
            AppContext.BaseDirectory, "podwin-compaction-block-" + Guid.NewGuid().ToString("N")[..12]);
        private readonly OwnedSessionService service;

        private Pc(bool kept, StorageOperationGate gate)
        {
            Directory.CreateDirectory(parent);
            var storage = new PrivateSessionStorage(Path.Combine(parent, "direct"));
            if (kept)
                using (var lease = storage.CreateNew(request))
                    lease.MarkReady(new RuntimeSession(keptId, request.Name));
            Storage = new CountingStorage(storage);
            Gate = gate;
            service = new OwnedSessionService(Storage, World, new WslcClient(World));
            Flow = new SessionLaunchFlowViewModel(
                new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
                english, PodWinChannelCapabilities.Direct, storageGate: gate);
        }

        public static Task<Pc> OpenAsync(bool kept, StorageOperationGate? gate = null) =>
            Task.FromResult(new Pc(kept, gate ?? new StorageOperationGate()));

        public CountingStorage Storage { get; }
        public World World { get; } = new();
        public StorageOperationGate Gate { get; }
        public SessionLaunchFlowViewModel Flow { get; }
        public int Confirmations { get; private set; }
        public bool AcceptConsent { get; set; } = true;

        // The dialog of the flow. It counts, so a test sees whether anything asked.
        public Task<bool> Confirm(SessionLaunchConfirmation confirmation, CancellationToken token)
        {
            Confirmations++;
            return Task.FromResult(AcceptConsent);
        }

        // No dialog, no storage lease or read, no SDK owner, and no wslc command.
        public void AssertNothingWasTouched()
        {
            Assert.Equal(0, Confirmations);
            Assert.Equal(0, Storage.Leases);
            Assert.Equal(0, Storage.Reads);
            Assert.Equal(0, World.OwnersCreated);
            Assert.Equal(0, World.Starts);
            Assert.Empty(World.Commands);
        }

        public async ValueTask DisposeAsync()
        {
            Flow.Dispose();
            await service.DisposeAsync();
            Directory.Delete(parent, true);
        }
    }

    private sealed class CountingStorage(ISessionStorage inner) : ISessionStorage
    {
        public int Leases { get; private set; }
        public int Reads { get; private set; }

        public ISessionStorageLease CreateNew(SessionCreationRequest creation)
        {
            Leases++;
            return inner.CreateNew(creation);
        }

        public ISessionStorageLease OpenExisting(SessionCreationRequest creation)
        {
            Leases++;
            return inner.OpenExisting(creation);
        }

        public SessionCreationRequest? ReadRetainedSessionRequest()
        {
            Reads++;
            return inner.ReadRetainedSessionRequest();
        }

        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest creation)
        {
            Reads++;
            return inner.ProbeRetainedSession(creation);
        }
    }

    // WSLc and the SDK. A session that PodWin starts is listed until PodWin lets go. Any call that a test did not expect
    // fails with a message, and every command is recorded.
    private sealed class World : ICommandRunner, ISessionOwnerFactory
    {
        private readonly List<RuntimeSession> listed = [];

        public List<string> Commands { get; } = [];
        public int OwnersCreated { get; private set; }
        public int Starts { get; private set; }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Commands.Add(string.Join(' ', arguments));
            if (arguments.SequenceEqual(["info", "--format", "json"]))
            {
                var sessions = string.Join(",", listed.Select(session => $"{{\"ID\":{session.Id},\"Name\":\"{session.Name}\"}}"));
                return Task.FromResult(new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[" +
                    sessions + "]}}", ""));
            }
            if (arguments is ["--session", _, "container", "list", ..] or ["--session", _, "image", "list", ..])
                return Task.FromResult(new CommandResult(0, "", ""));
            return Task.FromResult(new CommandResult(1, "", "not allowed in a test"));
        }

        public ISessionOwner Create(SessionCreationRequest creation, string storagePath)
        {
            OwnersCreated++;
            return new Owner(this, creation.Name);
        }

        private sealed class Owner(World world, string name) : ISessionOwner
        {
            public event Action? Terminated;

            public void Start()
            {
                world.Starts++;
                world.listed.Add(new RuntimeSession(70, name));
            }

            public void Terminate() => Terminated?.Invoke();

            public void Dispose() => world.listed.RemoveAll(session => session.Name == name);
        }
    }
}
