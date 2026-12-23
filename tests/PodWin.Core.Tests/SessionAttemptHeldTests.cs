using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// #336, the blocker. A create that fails after PodWin took its private storage leaves PodWin holding that attempt: the
// storage lease keeps owner-v2.json open without sharing until PodWin closes. These tests use the real private
// storage in a scratch folder (under the test's own output folder, deleted at the end), the real owned-session service
// and the real flow, because a fake storage that let go of the attempt hid this fault.
[SupportedOSPlatform("windows")]
public sealed class SessionAttemptHeldTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly int generalFailure = unchecked((int)0x80004005);
    private static readonly int alreadyExists = unchecked((int)0x800700B7);
    private const int sharingViolation = 32;
    private const long keptSessionId = 29;

    [Fact]
    public async Task AFailedStartKeepsTheStorageLockedSoTheFolderCheckCannotAnswerUntilPodWinCloses()
    {
        await using var attempt = await Attempt.FailAsync(generalFailure);

        // PodWin still holds the attempt: the folder reads as unknown, never as none or unusable.
        Assert.True(attempt.Service.HoldsUnfinishedAttempt);
        Assert.Equal(RetainedSessionProbeResult.Unknown, attempt.Storage.ProbeRetainedSession(request));
        var sharing = Assert.Throws<Win32Exception>(() => attempt.Storage.ReadRetainedSessionRequest());
        Assert.Equal(sharingViolation, sharing.NativeErrorCode);
        Assert.Equal(request, await attempt.Service.GetUnconfirmedOwnerRequestAsync(CancellationToken.None));

        // Only closing PodWin lets go. What is left is a folder that PodWin can't reuse.
        await attempt.RestartAsync();
        Assert.False(attempt.Service.HoldsUnfinishedAttempt);
        Assert.Equal(RetainedSessionProbeResult.Unusable, attempt.Storage.ProbeRetainedSession(request));
        Assert.Equal(request, attempt.Storage.ReadRetainedSessionRequest());
    }

    [Theory]
    [InlineData(false, "FirstRunSessionResultUnknownHeld", FirstRunSessionSetupState.ResultUnknownHeld)]
    [InlineData(true, "SessionNameInUseHeld", FirstRunSessionSetupState.NameInUseHeld)]
    public async Task TheCardSaysThatPodWinStillHoldsTheAttemptAndToCloseAndReopenPodWin(
        bool nameTaken, string textKey, FirstRunSessionSetupState expected)
    {
        await using var attempt = await Attempt.FailAsync(nameTaken ? alreadyExists : generalFailure);

        Assert.Equal(expected, attempt.CardState());
        var card = attempt.CardText();

        // The way out is to close and reopen PodWin. Nothing on the card promises that a check can help.
        Assert.Contains("still holds", card, StringComparison.Ordinal);
        Assert.Contains("close PodWin", card, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(nameTaken
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, english.GetString(textKey), "PodWin")
            : english.GetString(textKey), card);
        // The one offer is Check again, which reports what it found. Create session and Reconnect stay away.
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, expected, false, false, SessionName: "PodWin"),
            english);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.SessionAction);
    }

    [Fact]
    public async Task EveryCheckOnRealStorageReportsAndNoneLiftsTheHoldWhilePodWinHoldsTheAttempt()
    {
        await using var attempt = await Attempt.FailAsync(generalFailure);
        var ports = attempt.Ports();

        await attempt.Flow.CheckAgainAsync(ports, CancellationToken.None);
        var firstStatus = attempt.Flow.StatusText;
        await attempt.Flow.CheckAgainAsync(ports, CancellationToken.None);

        // The folder couldn't answer, because PodWin itself locks it. The hold stays, and each press got an answer.
        Assert.Equal(RetainedSessionProbeResult.Unknown, ports.LastFolderProbe);
        Assert.Equal(SessionSetupHold.ResultUnknown, attempt.Flow.SetupHold);
        Assert.True(attempt.Flow.SetupHoldHeldByPodWin);
        Assert.Equal(SetupCheckReport.NothingChanged, attempt.Flow.SetupCheckReport);
        Assert.Equal(2, attempt.Flow.SetupCheckSerial);
        Assert.StartsWith(english.GetString("SessionCheckNothingChanged"), firstStatus, StringComparison.Ordinal);
        Assert.Contains(english.GetString("SessionAttemptHeldHint"), attempt.Flow.StatusText, StringComparison.Ordinal);
        Assert.Equal(2, ports.Discoveries);
    }

    [Fact]
    public async Task AProbeThatClaimsNothingIsKeptCannotLiftTheHoldWhilePodWinHoldsTheAttempt()
    {
        await using var attempt = await Attempt.FailAsync(generalFailure);
        var check = attempt.Flow.BeginSetupHoldCheck();

        // This is what a fake storage answered after a failed create. Real storage can't answer it while PodWin holds
        // the attempt, so the flow must not believe it.
        var outcome = attempt.Flow.CompleteSetupHoldCheck(check, RetainedSessionProbeResult.None, []);

        Assert.Equal(SetupHoldCheckOutcome.HeldByPodWin, outcome);
        Assert.Equal(SessionSetupHold.ResultUnknown, attempt.Flow.SetupHold);
    }

    [Fact]
    public async Task CreateAndReconnectAreRefusedWhilePodWinHoldsTheAttemptAndNeverSaySessionUnavailable()
    {
        await using var attempt = await Attempt.FailAsync(generalFailure);
        var dialogs = 0;
        Task<bool> Count(SessionLaunchConfirmation confirmation, CancellationToken token)
        {
            dialogs++;
            return Task.FromResult(true);
        }

        attempt.Flow.AuthorizeConsolidatedConnect();
        await attempt.Flow.CreateAsync(request, Count, CancellationToken.None);
        attempt.Flow.AuthorizeConsolidatedConnect();
        await attempt.Flow.ReconnectAsync(request, Count, CancellationToken.None);

        Assert.Equal(0, dialogs);
        Assert.NotEqual(english.GetString("OwnedSessionUnavailable"), attempt.Flow.StatusText);
        Assert.Equal(SessionSetupHold.ResultUnknown, attempt.Flow.SetupHold);
        Assert.Equal(1, attempt.OwnersCreated);
    }

    [Fact]
    public async Task AfterPodWinRestartsTheCardSaysThatTheKeptFolderMustBeRemovedFirstAndWhere()
    {
        await using var attempt = await Attempt.FailAsync(generalFailure);
        await attempt.RestartAsync();

        var probe = attempt.Storage.ProbeRetainedSessionWithRepairPath(request);
        var state = FirstRunSetupViewModel.FromRetainedProbe(probe.State);
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, false, false,
                BlockingStoragePath: attempt.Storage.GetEmptyPrivateSessionRootPath()),
            english);

        Assert.Equal(FirstRunSessionSetupState.Unusable, state);
        Assert.Contains("remove the folder", projection.SessionStatus, StringComparison.Ordinal);
        Assert.Contains("never deletes", projection.SessionStatus, StringComparison.Ordinal);
        // The card names the folder under the text, with a button that copies it.
        Assert.Equal(attempt.Root, projection.BlockingStoragePath);
        Assert.True(Directory.Exists(projection.BlockingStoragePath));
    }

    // The documented case where another program keeps PodWin's session open: the earlier run kept its folder, and the
    // session is still registered when PodWin opens again. The start of the reopen fails. PodWin proved nothing about
    // that session, so it must not claim it: no check could ever succeed on a session whose start was never validated,
    // and the card would offer Check & connect for good. It is the same attempt that any other failed start leaves.
    [Theory]
    [InlineData(false, FirstRunSessionSetupState.ResultUnknownReopenHeld)]
    [InlineData(true, FirstRunSessionSetupState.NameInUseHeld)]
    public async Task AFailedReopenOfASessionThatIsStillRegisteredLeavesAnAttemptPodWinHoldsAndNoSessionItClaims(
        bool nameTaken, FirstRunSessionSetupState expected)
    {
        await using var attempt = await Attempt.FailReopenAsync(
            nameTaken ? alreadyExists : generalFailure, stillRegistered: true);

        Assert.Null(attempt.Service.Lifecycle);
        Assert.Null(attempt.Flow.Target);
        Assert.True(attempt.Service.HoldsUnfinishedAttempt);
        Assert.Equal(expected, attempt.CardState());
        // No step failed while PodWin kept a session: there is none, so the card has nothing to check or connect.
        Assert.Equal(SessionSetupFailedStep.None, attempt.Flow.FailedStep);
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, attempt.CardState(), false, false,
                SessionName: attempt.Flow.SetupHoldName),
            english);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.SessionAction);
        Assert.Contains("close PodWin", projection.SessionStatus, StringComparison.OrdinalIgnoreCase);
        if (!nameTaken)
        {
            // PodWin asked WSLc to open a session. It never asks whether one was created, here or in the flyout.
            Assert.Equal(SessionSetupHold.ReopenResultUnknown, attempt.Flow.SetupHold);
            Assert.Equal(english.GetString("FirstRunSessionResultUnknownReopenHeld"), projection.SessionStatus);
            Assert.DoesNotContain("created", projection.SessionStatus, StringComparison.OrdinalIgnoreCase);
            var whileConnectedToAnotherProgram = attempt.FlyoutInput() with
            {
                ConnectedSessionName = "UI smoke", ConnectedIsOwned = false
            };
            var guidance = SessionFlyoutState.CalculateGuidance(whileConnectedToAnotherProgram, english);
            Assert.Equal(english.GetString("SessionFlyoutGuidanceExternalHeldReopen"), guidance);
            Assert.DoesNotContain("create", guidance, StringComparison.OrdinalIgnoreCase);
        }
        // The flyout offers the same way forward, and neither Check state nor Terminate for a session PodWin never proved.
        var flyout = SessionFlyoutActions.For(attempt.FlyoutInput());
        Assert.Equal([SessionFlyoutAction.CheckAgain, SessionFlyoutAction.Discover], flyout.Primary);
        Assert.Empty(flyout.Secondary);
        // PodWin's own lock keeps the folder unreadable, exactly as after a failed create.
        Assert.Equal(RetainedSessionProbeResult.Unknown, attempt.Storage.ProbeRetainedSession(request));
        Assert.Equal(1, attempt.OwnersCreated);
    }

    private sealed class Attempt : IAsyncDisposable
    {
        private readonly string parent;
        private readonly Runner discovery = new();
        private readonly Func<ISessionOwner> createOwner;
        private int ownersCreated;

        private Attempt(int startFailure)
        {
            parent = Path.Combine(AppContext.BaseDirectory, "podwin-held-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(parent);
            Root = Path.Combine(parent, "direct");
            Storage = new PrivateSessionStorage(Root);
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
            createOwner = () =>
            {
                ownersCreated++;
                return new FailingOwner(new COMException("start failed", startFailure));
            };
#pragma warning restore CA2201
            (Service, Flow) = Open();
        }

        public string Root { get; }
        public PrivateSessionStorage Storage { get; }
        public OwnedSessionService Service { get; private set; }
        public SessionLaunchFlowViewModel Flow { get; private set; }
        public int OwnersCreated => ownersCreated;

        public static async Task<Attempt> FailAsync(int startFailure)
        {
            var attempt = new Attempt(startFailure);
            attempt.Flow.AuthorizeConsolidatedConnect();
            var state = await attempt.Flow.CreateAsync(request, (_, _) => Task.FromResult(true), CancellationToken.None);
            // The start failed after PodWin took the storage, so nothing can say what was created.
            Assert.True(state is SessionLaunchFlowState.OutcomeUnknown or SessionLaunchFlowState.Failed, state.ToString());
            Assert.NotEqual(SessionSetupHold.None, attempt.Flow.SetupHold);
            return attempt;
        }

        // An earlier PodWin run kept a ready folder for session 29. The reopen fails when it starts the session. When
        // the session is still registered, discovery lists it, as WSLc does while another program keeps it open.
        public static async Task<Attempt> FailReopenAsync(int startFailure, bool stillRegistered)
        {
            var attempt = new Attempt(startFailure);
            using (var lease = attempt.Storage.CreateNew(request))
                lease.MarkReady(new RuntimeSession(keptSessionId, request.Name));
            if (stillRegistered)
                attempt.discovery.Sessions = [new RuntimeSession(keptSessionId, request.Name)];
            attempt.Flow.AuthorizeConsolidatedConnect();
            var state = await attempt.Flow.ReconnectAsync(request, (_, _) => Task.FromResult(true), CancellationToken.None);
            Assert.True(state is SessionLaunchFlowState.OutcomeUnknown or SessionLaunchFlowState.Failed, state.ToString());
            Assert.NotEqual(SessionSetupHold.None, attempt.Flow.SetupHold);
            return attempt;
        }

        // What the shell tells the flyout, from the flow's own facts. The probe is the real read of the real folder.
        public SessionStatusInput FlyoutInput() => new(
            null, false, ContainerInventoryState.Ready, null,
            Flow.Target is not null, Flow.State, SessionStatusOperation.None,
            Flow.FlowState == SessionLaunchFlowState.OutcomeUnknown, Flow.FlowState == SessionLaunchFlowState.Failed,
            false, false, true, true, true,
            RetainedSession: Storage.ProbeRetainedSession(request),
            RetainedSessionProbeFailed: true,
            SetupHold: Flow.SetupHold, SetupHoldHeldByPodWin: Flow.SetupHoldHeldByPodWin);

        // Closing PodWin releases the lease and the owner. A new launch starts with a new service and a new flow.
        public async Task RestartAsync()
        {
            await Service.DisposeAsync();
            (Service, Flow) = Open();
        }

        public FirstRunSessionSetupState CardState() => FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = false,
            IsAwaitingConsent = Flow.IsAwaitingConsent,
            IsBusy = Flow.IsBusy,
            IsLaunchingOrObserving = false,
            HasTarget = Flow.Target is not null,
            IsRunning = false,
            IsStopped = Flow.State == SessionState.Stopped,
            HasFailedOrUnknownOutcome = Flow.FlowState is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
            Retained = RetainedSessionProbeResult.None,
            Step = Flow.SetupStep,
            FailedStep = Flow.FailedStep,
            Hold = Flow.SetupHold,
            HoldHeldByPodWin = Flow.SetupHoldHeldByPodWin
        });

        public string CardText() => FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, CardState(), false, false,
                SessionName: Flow.SetupHoldName, CheckReport: Flow.SetupCheckReport,
                CheckSerial: Flow.SetupCheckSerial),
            english).SessionStatus;

        // The ports as the flyout presenter gives them, over the real storage and a discovery that lists no session.
        public RealPorts Ports() => new(Storage, discovery);

        private (OwnedSessionService, SessionLaunchFlowViewModel) Open()
        {
            var service = new OwnedSessionService(Storage, new Factory(createOwner), new WslcClient(discovery));
            var flow = new SessionLaunchFlowViewModel(
                new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
                english, PodWinChannelCapabilities.Direct);
            return (service, flow);
        }

        public async ValueTask DisposeAsync()
        {
            await Service.DisposeAsync();
            Directory.Delete(parent, true);
        }
    }

    // What the flyout presenter does for Check again: discovery, then the same folder read that the probe coordinator
    // runs. A read that can't open the folder, because another program or PodWin itself holds it, is no answer.
    private sealed class RealPorts(PrivateSessionStorage storage, Runner discovery) : ISetupCheckPorts
    {
        private IReadOnlyList<RuntimeSession>? sessions;

        public int Discoveries { get; private set; }
        public RetainedSessionProbeResult? LastFolderProbe { get; private set; }
        public bool IsClosing => false;

        public IReadOnlyList<RuntimeSession>? DiscoveredSessions() => sessions;

        public async Task DiscoverAsync()
        {
            Discoveries++;
            sessions = (await new WslcClient(discovery).DiscoverAsync(CancellationToken.None)).Sessions;
        }

        public Task<FolderRead> ReadFoldersAsync(CancellationToken cancellationToken)
        {
            RetainedSessionProbeResult probe;
            try
            {
                var kept = storage.ReadRetainedSessionRequest();
                probe = kept is null ? RetainedSessionProbeResult.None : storage.ProbeRetainedSession(kept);
            }
            catch (Exception exception) when (exception is IOException or Win32Exception)
            {
                probe = RetainedSessionProbeResult.Unknown;
            }
            LastFolderProbe = probe;
            return Task.FromResult(new FolderRead(
                RetainedSessionProbeResult.None,
                probe == RetainedSessionProbeResult.Unknown ? null : probe));
        }
    }

    private sealed class Runner : ICommandRunner
    {
        // The sessions that WSLc lists. A session that another program keeps open stays listed.
        public IReadOnlyList<RuntimeSession> Sessions { get; set; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Only the read-only discovery answers. Anything else would be a call that no test may make.
            var listed = string.Join(",", Sessions.Select(session => $"{{\"ID\":{session.Id},\"Name\":\"{session.Name}\"}}"));
            return Task.FromResult(arguments.SequenceEqual(["info", "--format", "json"])
                ? new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[" +
                    listed + "]}}", "")
                : new CommandResult(1, "", "not allowed in a test"));
        }
    }

    private sealed class Factory(Func<ISessionOwner> createOwner) : ISessionOwnerFactory
    {
        public ISessionOwner Create(SessionCreationRequest creation, string storagePath) => createOwner();
    }

    private sealed class FailingOwner(Exception failure) : ISessionOwner
    {
        public event Action? Terminated
        {
            add { }
            remove { }
        }

        public void Start() => throw failure;
        public void Terminate() { }
        public void Dispose() { }
    }
}
