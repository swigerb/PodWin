using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Check again (#336). The flow decides what a check proves and says what it found. These tests drive that decision
// through the same ports that the flyout presenter gives it, in the order the app calls them.
public sealed class SetupCheckTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly RuntimeSession other = new(69, "UI smoke");

    [Fact]
    public async Task ACheckWithNothingHeldReadsOnlyTheFolderAndReportsWhatItFound()
    {
        var (flow, actions) = Flow();
        var ports = new Ports { Folders = new(RetainedSessionProbeResult.None, null) };

        await flow.CheckAgainAsync(ports, CancellationToken.None);

        // The folder couldn't answer: the report says so. Discovery is not needed when nothing is held.
        Assert.Equal(SetupCheckReport.CouldNotRead, flow.SetupCheckReport);
        Assert.Equal(["folders"], ports.Log);
        Assert.Empty(actions.Calls);

        ports.Folders = new(RetainedSessionProbeResult.Unusable, RetainedSessionProbeResult.Unusable);
        await flow.CheckAgainAsync(ports, CancellationToken.None);
        Assert.Equal(SetupCheckReport.NothingChanged, flow.SetupCheckReport);

        ports.Folders = new(RetainedSessionProbeResult.Unusable, RetainedSessionProbeResult.None);
        await flow.CheckAgainAsync(ports, CancellationToken.None);
        Assert.Equal(SetupCheckReport.Checked, flow.SetupCheckReport);
        // Every check that finishes counts, so a finding that repeats is announced again.
        Assert.Equal(3, flow.SetupCheckSerial);
    }

    [Fact]
    public async Task ACheckThatBeganBeforeANewerResultSaysNothingAboutIt()
    {
        var (flow, actions) = Flow();
        await Fail(flow, actions);
        var ports = new Ports { Sessions = [NewList()], Folders = new(RetainedSessionProbeResult.None, RetainedSessionProbeResult.None) };
        // A newer result lands while the check reads. The check began before it, so it can't clear it.
        ports.OnDiscover = async () =>
        {
            flow.AuthorizeConsolidatedConnect();
            await flow.CreateAsync(request with { Name = "Newer" }, Accept, CancellationToken.None);
            ports.Sessions.Add(NewList());
        };
        var serial = flow.SetupCheckSerial;

        await flow.CheckAgainAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.Equal("Newer", flow.SetupHoldName);
        Assert.Equal(serial, flow.SetupCheckSerial);
        Assert.Equal(SetupCheckReport.None, flow.SetupCheckReport);
    }

    [Fact]
    public async Task AListThatDiscoveryDidNotReplaceIsNotAnAnswer()
    {
        var (flow, actions) = Flow();
        await Fail(flow, actions);
        var stale = NewList();
        // Discovery failed or never ran, so the list is the old one. It names no session, but it proves nothing.
        var ports = new Ports
        {
            Sessions = [stale, stale],
            Folders = new(RetainedSessionProbeResult.None, RetainedSessionProbeResult.None)
        };

        await flow.CheckAgainAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.Equal(SetupCheckReport.CouldNotRead, flow.SetupCheckReport);

        // A new list that names no session with the requested name, and a folder that answers, lifts the hold.
        ports.Sessions = [stale, NewList()];
        await flow.CheckAgainAsync(ports, CancellationToken.None);
        Assert.Equal(SessionSetupHold.None, flow.SetupHold);
        Assert.Equal(SetupCheckReport.Checked, flow.SetupCheckReport);
    }

    [Fact]
    public async Task ACheckNeedsAFolderReadThatFinishedAfterItBegan()
    {
        var (flow, actions) = Flow();
        await Fail(flow, actions);
        // The read found a read already running and did nothing, so it brings no answer.
        var ports = new Ports { Sessions = [NewList(), NewList()], Folders = new(RetainedSessionProbeResult.None, null) };

        await flow.CheckAgainAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.Equal(SetupCheckReport.CouldNotRead, flow.SetupCheckReport);
        Assert.Equal(["list", "discover", "folders", "list"], ports.Log);
    }

    [Fact]
    public async Task ARegisteredSessionWithTheNameIsATakenNameAndAStillTakenNameChangesNothing()
    {
        var (flow, actions) = Flow();
        await Fail(flow, actions);
        var ports = new Ports
        {
            Sessions = [NewList(), NewList(new RuntimeSession(70, "podwin"))],
            Folders = new(RetainedSessionProbeResult.None, RetainedSessionProbeResult.None)
        };

        await flow.CheckAgainAsync(ports, CancellationToken.None);

        // The check found something new: the card's own text says it.
        Assert.Equal(SessionSetupHold.NameInUse, flow.SetupHold);
        Assert.Equal(SetupCheckReport.Checked, flow.SetupCheckReport);

        ports.Sessions = [NewList(), NewList(new RuntimeSession(70, "PodWin"))];
        await flow.CheckAgainAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSetupHold.NameInUse, flow.SetupHold);
        Assert.Equal(SetupCheckReport.NothingChanged, flow.SetupCheckReport);
        Assert.StartsWith(english.GetString("SessionCheckNothingChanged"), flow.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhilePodWinHoldsTheAttemptNoAnswerLiftsTheHoldAndEveryCheckStillReports()
    {
        var (flow, actions) = Flow();
        actions.FailureHoldsAttempt = true;
        await Fail(flow, actions);
        // Even a folder that claims nothing is kept and a list without the name can't lift it.
        var ports = new Ports
        {
            Sessions = [NewList(), NewList()],
            Folders = new(RetainedSessionProbeResult.None, RetainedSessionProbeResult.None)
        };

        await flow.CheckAgainAsync(ports, CancellationToken.None);
        var first = flow.SetupCheckSerial;
        ports.Sessions = [NewList(), NewList()];
        await flow.CheckAgainAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.True(flow.SetupHoldHeldByPodWin);
        Assert.Equal(SetupCheckReport.NothingChanged, flow.SetupCheckReport);
        // The same finding twice is still two answers to two presses.
        Assert.Equal(first + 1, flow.SetupCheckSerial);
        Assert.StartsWith(english.GetString("SessionCheckNothingChanged"), flow.StatusText, StringComparison.Ordinal);
        Assert.EndsWith(english.GetString("SessionAttemptHeldHint"), flow.StatusText, StringComparison.Ordinal);
        Assert.Equal(english.GetString("SessionLaunchOutcomeUnknownRecoveryHeld"), flow.RecoveryText);
        // A check never calls the runtime to create, reopen or read a session.
        Assert.Single(actions.Calls);
    }

    [Fact]
    public async Task ANewAttemptMakesTheLastFindingOldNews()
    {
        var (flow, actions) = Flow();
        await Fail(flow, actions);
        var ports = new Ports { Sessions = [NewList(), NewList()], Folders = new(RetainedSessionProbeResult.None, null) };
        await flow.CheckAgainAsync(ports, CancellationToken.None);
        Assert.Equal(SetupCheckReport.CouldNotRead, flow.SetupCheckReport);

        // Folder answers and no registered name: the hold lifts, so Create is possible again.
        ports.Folders = new(RetainedSessionProbeResult.None, RetainedSessionProbeResult.None);
        ports.Sessions = [NewList(), NewList()];
        await flow.CheckAgainAsync(ports, CancellationToken.None);
        Assert.Equal(SessionSetupHold.None, flow.SetupHold);

        actions.LaunchOutcome = new(SessionLaunchFailureKind.None, new RuntimeSession(70, "PodWin"), "ok");
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, Accept, CancellationToken.None);

        Assert.Equal(SetupCheckReport.None, flow.SetupCheckReport);
    }

    [Fact]
    public async Task ACreateWhilePodWinHoldsAnAttemptAsksNothingAndCallsNothing()
    {
        var (flow, actions) = Flow();
        actions.FailureHoldsAttempt = true;
        await Fail(flow, actions);
        var dialogs = 0;

        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, (_, _) =>
        {
            dialogs++;
            return Task.FromResult(true);
        }, CancellationToken.None);
        await flow.ReconnectAsync(request, (_, _) =>
        {
            dialogs++;
            return Task.FromResult(true);
        }, CancellationToken.None);

        Assert.Equal(0, dialogs);
        Assert.Single(actions.Calls);
        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.NotEqual(english.GetString("OwnedSessionUnavailable"), flow.StatusText);
    }

    [Fact]
    public async Task ACreateThatIsAlreadyRunningStillAnswersBusyBeforeAnyHeldAttemptIsConsidered()
    {
        var (flow, actions) = Flow();
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // The first create waits in its consent dialog. A second one meanwhile is busy, not a held attempt.
        flow.AuthorizeConsolidatedConnect();
        var first = flow.CreateAsync(request, (_, _) => release.Task, CancellationToken.None);
        actions.FailureHoldsAttempt = true;

        flow.AuthorizeConsolidatedConnect();
        var second = await flow.CreateAsync(request, Accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.Busy, second);
        Assert.Equal(SessionSetupHold.None, flow.SetupHold);
        release.SetResult(false);
        await first;
    }

    [Fact]
    public void TheCardPutsTheFindingBeforeItsOwnTextAndAnnouncesEachPressOnce()
    {
        var card = new FirstRunSetupViewModel(english);
        void Update(SetupCheckReport report, int serial) => card.Update(new(
            FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, FirstRunSessionSetupState.ResultUnknownHeld,
            false, false, SessionName: "PodWin", CheckReport: report, CheckSerial: serial));

        Update(SetupCheckReport.None, 0);
        Assert.Equal(english.GetString("FirstRunSessionResultUnknownHeld"), card.SessionStatus);
        Assert.Equal(FirstRunSetupAction.CheckAgain, card.SessionAction);

        Update(SetupCheckReport.NothingChanged, 1);
        Assert.Equal(
            "Checked again. Nothing changed. PodWin can't tell whether a session was created, and it still holds " +
            "that attempt. Close PodWin, then open it again.", card.SessionStatus);
        Assert.Equal(card.SessionStatus, card.SessionAnnouncement);
        Assert.Equal(1, card.SessionAnnouncementSerial);

        Update(SetupCheckReport.NothingChanged, 2);
        Assert.Equal(2, card.SessionAnnouncementSerial);

        // A finding never leads a state that no check ends in.
        card.Update(new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready,
            FirstRunSessionSetupState.StartingSession, false, true, CheckReport: SetupCheckReport.NothingChanged,
            CheckSerial: 3));
        Assert.Equal(english.GetString("FirstRunSessionStep1"), card.SessionStatus);
    }

    [Fact]
    public void TheGateSaysEachAnnouncementOnceAndAgainForANewSerialOrAfterItWasCleared()
    {
        var gate = new AnnouncementGate();

        Assert.True(gate.ShouldAnnounce("Step 1 of 3", 0));
        Assert.False(gate.ShouldAnnounce("Step 1 of 3", 0));
        Assert.False(gate.ShouldAnnounce("Step 1 of 3", 0));
        Assert.True(gate.ShouldAnnounce("Step 2 of 3", 0));
        // The same text for a new press is news again.
        Assert.True(gate.ShouldAnnounce("Step 2 of 3", 1));
        Assert.False(gate.ShouldAnnounce("Step 2 of 3", 1));
        Assert.False(gate.ShouldAnnounce(string.Empty, 1));
        Assert.True(gate.ShouldAnnounce("Step 2 of 3", 1));
    }

    [Fact]
    public async Task EachSuccessfulDiscoveryReturnsANewSessionListEvenWhenNoSessionExists()
    {
        var client = new WslcClient(new InfoRunner());

        var first = await client.DiscoverAsync(CancellationToken.None);
        var second = await client.DiscoverAsync(CancellationToken.None);

        Assert.Empty(first.Sessions);
        Assert.Empty(second.Sessions);
        // Check again takes a list as read by that check only when it is another object than before. A shared empty
        // list would stop every check of a person who has no other session.
        Assert.NotSame(first.Sessions, second.Sessions);
    }

    private static async Task Fail(SessionLaunchFlowViewModel flow, Fake actions)
    {
        actions.LaunchOutcome = new(SessionLaunchFailureKind.OutcomeUnknown, null, "unknown");
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, Accept, CancellationToken.None);
        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
    }

    private static (SessionLaunchFlowViewModel Flow, Fake Actions) Flow()
    {
        var actions = new Fake();
        return (new SessionLaunchFlowViewModel(actions, english, PodWinChannelCapabilities.Direct), actions);
    }

    private static Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken token) =>
        Task.FromResult(true);

    // Always a new instance, because a list that discovery made is never the same object as an earlier one.
    private static List<RuntimeSession> NewList(params RuntimeSession[] sessions) =>
        new(sessions);

    // The ports as the flyout presenter gives them. Each discovery that works makes a new list, so Sessions is the
    // sequence of lists that the flow sees: before the check, then after it. The same instance twice means that
    // discovery didn't replace the list. Setting Sessions starts the sequence again.
    private sealed class Ports : ISetupCheckPorts
    {
        private int listReads;
        private List<IReadOnlyList<RuntimeSession>> sessions = [];

        public List<IReadOnlyList<RuntimeSession>> Sessions
        {
            get => sessions;
            set
            {
                sessions = value;
                listReads = 0;
            }
        }

        public FolderRead Folders { get; set; }
        public List<string> Log { get; } = [];
        public Func<Task>? OnDiscover { get; set; }
        public bool IsClosing => false;

        public IReadOnlyList<RuntimeSession>? DiscoveredSessions()
        {
            Log.Add("list");
            return listReads < Sessions.Count ? Sessions[listReads++] : Sessions.LastOrDefault();
        }

        public async Task DiscoverAsync()
        {
            Log.Add("discover");
            if (OnDiscover is not null)
                await OnDiscover();
        }

        public Task<FolderRead> ReadFoldersAsync(CancellationToken cancellationToken)
        {
            Log.Add("folders");
            return Task.FromResult(Folders);
        }
    }

    private sealed class InfoRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token) =>
            Task.FromResult(arguments.SequenceEqual(["info", "--format", "json"])
                ? new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[]}}", "")
                : new CommandResult(1, "", "not allowed in a test"));
    }

    private sealed class Fake : ISessionLaunchFlowActions
    {
        public event Action<SessionState>? StateChanged
        {
            add { }
            remove { }
        }

        public RuntimeSession? Target { get; private set; }
        public SessionState State => SessionState.Unknown;
        public bool FailureHoldsAttempt { get; set; }
        public bool HoldsUnfinishedAttempt { get; private set; }
        public SessionLaunchOutcome LaunchOutcome { get; set; } = new(SessionLaunchFailureKind.Failed, null, "x");
        public List<string> Calls { get; } = [];

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token) =>
            Launch("create");

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token) =>
            Launch("reconnect");

        private Task<SessionLaunchOutcome> Launch(string operation)
        {
            Calls.Add(operation);
            if (LaunchOutcome.Succeeded)
                Target = LaunchOutcome.Target;
            else if (FailureHoldsAttempt)
                HoldsUnfinishedAttempt = true;
            return Task.FromResult(LaunchOutcome);
        }

        public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add("observe");
            return Task.FromResult(SessionState.Running);
        }

        public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add("terminate");
            return Task.FromResult(SessionState.Stopped);
        }
    }
}
