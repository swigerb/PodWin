using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A failed step 3 stays until a connection to the PodWin session succeeds (#336). The card's Connect and the notice's
// Connect share one path with every other connect, so that path ends the failed step. These tests follow the order
// the app uses: Create & connect fails at step 3, the person selects Connect, then disconnects later.
public sealed class FailedStepTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly RuntimeSession podWin = new(70, "PodWin");
    private static readonly RuntimeSession external = new(69, "UI smoke");

    [Fact]
    public async Task AConnectFromTheCardOrTheNoticeEndsStepThreeSoALaterDisconnectShowsARunningSession()
    {
        var (flow, actions) = Flow();
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, (_, _) => Task.FromResult(true), CancellationToken.None);
        // The create worked and step 3 failed: the lists could not be read.
        flow.EndReadingLists(failed: true);
        Assert.Equal(podWin, flow.Target);
        Assert.Equal(FirstRunSessionSetupState.ReadFailed, Card(flow, connected: false, running: true));

        // The person selects Connect on the card or on the notice, and the connection works.
        flow.ConnectionSucceeded(podWin);

        Assert.Equal(SessionSetupFailedStep.None, flow.FailedStep);
        Assert.Equal(FirstRunSessionSetupState.Connected, Card(flow, connected: true, running: true));
        // Disconnect only clears PodWin's own connection. The session still runs, and no step failed.
        var afterDisconnect = Card(flow, connected: false, running: true);
        Assert.Equal(FirstRunSessionSetupState.Running, afterDisconnect);
        Assert.Equal(english.GetString("FirstRunSessionRunning"), Text(afterDisconnect));
        Assert.DoesNotContain("terminate", actions.Calls);
    }

    [Fact]
    public async Task AConnectionToAnotherSessionSaysNothingAboutAStepThatFailedForThePodWinSession()
    {
        var (flow, _) = Flow();
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, (_, _) => Task.FromResult(true), CancellationToken.None);
        flow.EndReadingLists(failed: true);

        flow.ConnectionSucceeded(external);

        Assert.Equal(SessionSetupFailedStep.Read, flow.FailedStep);
        Assert.Equal(FirstRunSessionSetupState.ReadFailed, Card(flow, connected: false, running: true));
    }

    [Fact]
    public async Task AFailedCheckKeepsItsStepUntilTheNextAttemptBeginsAndAConnectEndsOnlyStepThree()
    {
        var (flow, actions) = Flow();
        actions.Observation = SessionState.Unknown;
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, (_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(SessionSetupFailedStep.Check, flow.FailedStep);

        // Step 2 failed, so no connection exists to end it. Only a new attempt does.
        flow.ConnectionSucceeded(external);
        Assert.Equal(SessionSetupFailedStep.Check, flow.FailedStep);

        actions.Observation = SessionState.Running;
        flow.AuthorizeConsolidatedConnect();
        await flow.ObserveAsync((_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(SessionSetupFailedStep.None, flow.FailedStep);
    }

    [Fact]
    public void EveryConnectGoesThroughTheOnePathThatEndsTheFailedStep()
    {
        var window = Compact(@"src\PodWin.App\MainWindow.xaml.cs");

        // The card's and the notice's Connect, the picker, and the consolidated actions all end in ConnectTargetAsync.
        var connect = window.IndexOf("connectedSession=selected;", StringComparison.Ordinal);
        var ends = window.IndexOf("sessionFlow.ConnectionSucceeded(selected);", connect, StringComparison.Ordinal);
        Assert.True(connect >= 0 && ends > connect);
        Assert.Contains("privateTaskRunConnectAsync(RuntimeSessionselected)=>RunOperationAsync(token=>ConnectTargetAsync(selected,token));", window);
        Assert.Contains("awaitConnectTargetAsync(target,cancellationToken);", window);
    }

    private static FirstRunSessionSetupState Card(SessionLaunchFlowViewModel flow, bool connected, bool running) =>
        FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = connected,
            IsAwaitingConsent = flow.IsAwaitingConsent,
            IsBusy = flow.IsBusy,
            IsLaunchingOrObserving = false,
            HasTarget = flow.Target is not null,
            IsRunning = running,
            IsStopped = flow.State == SessionState.Stopped,
            HasFailedOrUnknownOutcome = flow.FlowState is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
            Retained = RetainedSessionProbeResult.None,
            Step = flow.SetupStep,
            FailedStep = flow.FailedStep,
            Hold = flow.SetupHold,
            HoldHeldByPodWin = flow.SetupHoldHeldByPodWin
        });

    private static string Text(FirstRunSessionSetupState state) =>
        FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, false, false), english).SessionStatus;

    private static string Compact(string relativePath) =>
        System.Text.RegularExpressions.Regex.Replace(SourceTree.ReadCode(relativePath), @"\s+", "");

    private static (SessionLaunchFlowViewModel Flow, Fake Actions) Flow()
    {
        var actions = new Fake();
        return (new SessionLaunchFlowViewModel(actions, english, PodWinChannelCapabilities.Direct), actions);
    }

    private sealed class Fake : ISessionLaunchFlowActions
    {
        public event Action<SessionState>? StateChanged
        {
            add { }
            remove { }
        }

        public RuntimeSession? Target { get; private set; }
        public SessionState State { get; private set; } = SessionState.Unknown;
        public bool HoldsUnfinishedAttempt => false;
        public SessionState Observation { get; set; } = SessionState.Running;
        public List<string> Calls { get; } = [];

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Calls.Add("create");
            Target = podWin;
            return Task.FromResult(new SessionLaunchOutcome(SessionLaunchFailureKind.None, podWin, "ok"));
        }

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add("observe");
            State = Observation;
            return Task.FromResult(Observation);
        }

        public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add("terminate");
            return Task.FromResult(SessionState.Stopped);
        }
    }
}
