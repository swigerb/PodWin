using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The setup card, the unknown-result hold, and Switch to PodWin session (#336). The card and the flyout read the same
// facts; these tests drive them in the order the app does: the flow runs first, then the shell projects what it knows.
public sealed class SessionSetupAndSwitchTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly RuntimeSession podWin = new(70, "PodWin");
    private static readonly RuntimeSession external = new(69, "UI smoke");

    // ---- The card: one action at a time ------------------------------------------------------------------------

    [Fact]
    public void CardOffersAtMostOneActionInEveryCombinationOfFlowFacts()
    {
        var checkedStates = new HashSet<FirstRunSessionSetupState>();
        foreach (var input in FlowFacts())
        {
            var session = FirstRunSetupViewModel.SessionStateFrom(input);
            checkedStates.Add(session);
            foreach (var storage in Enum.GetValues<FirstRunStorageState>())
            foreach (var prerequisites in Enum.GetValues<FirstRunPrerequisiteState>())
            {
                var projection = FirstRunSetupViewModel.Project(
                    new(prerequisites, storage, session, input.IsConnected, input.IsBusy, SessionName: "PodWin"),
                    english);
                var actions = new[] { projection.PrerequisiteAction, projection.StorageAction, projection.SessionAction }
                    .Count(action => action != FirstRunSetupAction.None);
                Assert.True(actions <= 1,
                    $"{session} with {storage} storage and {prerequisites} prerequisites offers {actions} actions.");
            }
        }

        // Every state of the table below is reachable from the flow's facts.
        Assert.Contains(FirstRunSessionSetupState.StartingSession, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.VerifyFailed, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.ReadFailed, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.ResultUnknown, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.NameInUse, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.ResultUnknownHeld, checkedStates);
        Assert.Contains(FirstRunSessionSetupState.NameInUseHeld, checkedStates);
    }

    [Fact]
    public void UnknownResultOrTakenNameNeverLeadsToCreateOrReconnect()
    {
        foreach (var input in FlowFacts().Where(input => input.Hold != SessionSetupHold.None))
        {
            var session = FirstRunSetupViewModel.SessionStateFrom(input);
            var projection = FirstRunSetupViewModel.Project(
                new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, session,
                    input.IsConnected, input.IsBusy, SessionName: "PodWin"),
                english);

            Assert.NotEqual(FirstRunSetupAction.Create, projection.SessionAction);
            // A held result keeps Reconnect away too, unless a kept session is already held by this process.
            if (!input.HasTarget)
                Assert.NotEqual(FirstRunSetupAction.Reconnect, projection.SessionAction);
        }
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.None, FirstRunSetupAction.Create, "FirstRunSessionCreate")]
    [InlineData(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect, "FirstRunSessionRetained")]
    [InlineData(FirstRunSessionSetupState.StartingSession, FirstRunSetupAction.None, "FirstRunSessionStep1")]
    [InlineData(FirstRunSessionSetupState.VerifyingSession, FirstRunSetupAction.None, "FirstRunSessionStep2")]
    [InlineData(FirstRunSessionSetupState.ReadingLists, FirstRunSetupAction.None, "FirstRunSessionStep3")]
    [InlineData(FirstRunSessionSetupState.VerifyFailed, FirstRunSetupAction.CheckAndConnect,
        "FirstRunSessionVerifyFailed")]
    [InlineData(FirstRunSessionSetupState.ReadFailed, FirstRunSetupAction.Connect, "FirstRunSessionReadFailed")]
    [InlineData(FirstRunSessionSetupState.ResultUnknown, FirstRunSetupAction.CheckAgain,
        "FirstRunSessionResultUnknown")]
    [InlineData(FirstRunSessionSetupState.CheckFailed, FirstRunSetupAction.CheckAgain,
        "FirstRunSessionCheckFailed")]
    public void EachSituationHasItsOwnTextAndOneAction(
        FirstRunSessionSetupState session, FirstRunSetupAction action, string textKey)
    {
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, session, false, false), english);

        Assert.Equal(action, projection.SessionAction);
        Assert.Equal(english.GetString(textKey), projection.SessionStatus);
    }

    [Fact]
    public void TheThreeStepsNameTheirPlaceAndTheFailuresKeepTheSession()
    {
        Assert.StartsWith("Step 1 of 3", english.GetString("FirstRunSessionStep1"), StringComparison.Ordinal);
        Assert.StartsWith("Step 2 of 3", english.GetString("FirstRunSessionStep2"), StringComparison.Ordinal);
        Assert.StartsWith("Step 3 of 3", english.GetString("FirstRunSessionStep3"), StringComparison.Ordinal);
        Assert.StartsWith("Step 2 of 3 failed", english.GetString("FirstRunSessionVerifyFailed"),
            StringComparison.Ordinal);
        Assert.StartsWith("Step 3 of 3 failed", english.GetString("FirstRunSessionReadFailed"),
            StringComparison.Ordinal);
        Assert.Contains("keeps", english.GetString("FirstRunSessionVerifyFailed"), StringComparison.Ordinal);
        Assert.Contains("keeps", english.GetString("FirstRunSessionReadFailed"), StringComparison.Ordinal);
        Assert.Equal("Check & connect", english.GetString("FirstRunActionCheckAndConnect"));
    }

    [Fact]
    public void TakenNameSaysWhichSessionAndOffersOnlyCheckAgain()
    {
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready,
                FirstRunSessionSetupState.NameInUse, false, false, SessionName: "My PodWin"),
            english);

        // The text names the button that the card offers, so the next step is the one that the card shows.
        Assert.Equal(
            "The session My PodWin is still running, because another program has it open. " +
            "Close that program, then select Check again.",
            projection.SessionStatus);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.SessionAction);
        Assert.Contains(english.GetString("FirstRunActionCheckAgain"), projection.SessionStatus,
            StringComparison.Ordinal);
    }

    // PodWin that reopens its kept session was never asked to create one, so the card asks whether the session was opened.
    // A create still asks whether a session was created. Both offer Check again, and the held ones say to close PodWin.
    [Theory]
    [InlineData(FirstRunSessionSetupState.ResultUnknown,
        "PodWin can't tell whether a session was created. Check again before you do anything else.")]
    [InlineData(FirstRunSessionSetupState.ResultUnknownHeld,
        "PodWin can't tell whether a session was created, and it still holds that attempt. Close PodWin, then open it again.")]
    [InlineData(FirstRunSessionSetupState.ResultUnknownReopen,
        "PodWin can't tell whether the session was opened. Check again before you do anything else.")]
    [InlineData(FirstRunSessionSetupState.ResultUnknownReopenHeld,
        "PodWin can't tell whether the session was opened, and it still holds that attempt. Close PodWin, then open it again.")]
    public void AnUnknownResultAsksWhetherASessionWasCreatedOrWhetherTheSessionWasOpened(
        FirstRunSessionSetupState state, string expected)
    {
        var projection = FirstRunSetupViewModel.Project(
            new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, false, false), english);

        Assert.Equal(expected, projection.SessionStatus);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.SessionAction);
    }

    [Fact]
    public void EachStepAndEachFailureHasAPhaseOfItsOwnAndAPlainOfferHasNone()
    {
        var card = new FirstRunSetupViewModel(english);
        (string Text, string Phase) Line(FirstRunSessionSetupState session)
        {
            card.Update(new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, session, false, false));
            return (card.SessionStatus, card.SessionPhase);
        }

        // An offer has no phase: its line is read whenever its text changes, like any other status line.
        Assert.Equal("", Line(FirstRunSessionSetupState.None).Phase);
        Assert.Equal("", Line(FirstRunSessionSetupState.Retained).Phase);
        Assert.Equal("", Line(FirstRunSessionSetupState.CheckFailed).Phase);
        Assert.Equal("", Line(FirstRunSessionSetupState.Unusable).Phase);
        var steps = new[]
        {
            (FirstRunSessionSetupState.StartingSession, "FirstRunSessionStep1"),
            (FirstRunSessionSetupState.VerifyingSession, "FirstRunSessionStep2"),
            (FirstRunSessionSetupState.ReadingLists, "FirstRunSessionStep3"),
            (FirstRunSessionSetupState.VerifyFailed, "FirstRunSessionVerifyFailed"),
            (FirstRunSessionSetupState.ReadFailed, "FirstRunSessionReadFailed")
        };
        var phases = new List<string>();
        foreach (var (state, key) in steps)
        {
            var line = Line(state);
            Assert.Equal(english.GetString(key), line.Text);
            Assert.NotEqual("", line.Phase);
            phases.Add(line.Phase);
        }
        // One phase per step: no two steps and no step and failure share one.
        Assert.Equal(phases.Count, phases.Distinct().Count());
        // The two ways a result can be unknown, and the two ways a name can be taken, are one phase each.
        Assert.Equal(Line(FirstRunSessionSetupState.ResultUnknown).Phase, Line(FirstRunSessionSetupState.ResultUnknownHeld).Phase);
        Assert.Equal(Line(FirstRunSessionSetupState.NameInUse).Phase, Line(FirstRunSessionSetupState.NameInUseHeld).Phase);
        Assert.NotEqual(Line(FirstRunSessionSetupState.ResultUnknown).Phase, Line(FirstRunSessionSetupState.NameInUse).Phase);
        // A reopen that ends without a result is an unknown result too, with the same phase.
        Assert.Equal(
            Line(FirstRunSessionSetupState.ResultUnknown).Phase, Line(FirstRunSessionSetupState.ResultUnknownReopen).Phase);
        Assert.Equal(
            Line(FirstRunSessionSetupState.ResultUnknown).Phase, Line(FirstRunSessionSetupState.ResultUnknownReopenHeld).Phase);
        Assert.True(card.SessionActionVisible);
        card.Update(new(FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready,
            FirstRunSessionSetupState.ReadingLists, false, true));
        Assert.True(card.SessionStepWorking);
        Assert.False(card.SessionActionVisible);
    }

    // ---- The flow: steps, the unknown-result hold, and the taken name -----------------------------------------

    [Fact]
    public async Task CreateAndConnectWorksThroughStepsOneToThreeInOrder()
    {
        var actions = new Fake { Observation = SessionState.Running };
        var flow = CreateFlow(actions);
        var steps = new List<SessionSetupStep>();
        flow.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(flow.SetupStep))
                steps.Add(flow.SetupStep);
        };
        actions.LaunchOutcome = Success();

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.CreateAsync(request, Accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, state);
        // The flow leaves step 3 for the connect, so the card never shows a Connect button in between.
        Assert.Equal([SessionSetupStep.Starting, SessionSetupStep.Checking, SessionSetupStep.Reading], steps);
        Assert.Equal(SessionSetupStep.Reading, flow.SetupStep);

        flow.EndReadingLists(failed: true);
        Assert.Equal(SessionSetupStep.None, flow.SetupStep);
        Assert.Equal(SessionSetupFailedStep.Read, flow.FailedStep);

        flow.BeginReadingLists();
        Assert.Equal(SessionSetupFailedStep.None, flow.FailedStep);
        flow.ConsentedConnectionCompleted(podWin);
        Assert.Equal(SessionSetupStep.None, flow.SetupStep);
        Assert.Equal(SessionLaunchFlowState.Running, flow.FlowState);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedCheckKeepsTheSessionAndNamesStepTwo(bool checkThrows)
    {
        // The check can fail by an exception or by a read that comes back without a state. Both are step 2.
        var actions = new Fake { LaunchOutcome = Success() };
        if (checkThrows)
            actions.Failure = new IOException("check failed");
        else
            actions.Observation = SessionState.Unknown;
        var flow = CreateFlow(actions);

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.CreateAsync(request, Accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal(podWin, flow.Target);
        Assert.Equal(SessionSetupFailedStep.Check, flow.FailedStep);
        Assert.Equal(SessionSetupStep.None, flow.SetupStep);
        // The session is kept, not a result that PodWin lost: nothing is held back.
        Assert.Equal(SessionSetupHold.None, flow.SetupHold);
        var card = FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false));
        Assert.Equal(FirstRunSessionSetupState.VerifyFailed, card);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACheckAndConnectThatFailsKeepsTheSessionAndNamesStepTwoAgain(bool checkThrows)
    {
        var actions = new Fake { Target = podWin, State = SessionState.Unknown };
        if (checkThrows)
            actions.Failure = new IOException("check failed");
        else
            actions.Observation = SessionState.Unknown;
        var flow = CreateFlow(actions);

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.ObserveAsync(Accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal(podWin, flow.Target);
        Assert.Equal(SessionSetupFailedStep.Check, flow.FailedStep);
        Assert.Equal(SessionSetupStep.None, flow.SetupStep);
        Assert.Equal(FirstRunSessionSetupState.VerifyFailed,
            FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false)));
    }

    [Fact]
    public async Task CheckAndConnectIsOneConsentThatCoversTheCheckAndTheConnection()
    {
        var actions = new Fake { Target = podWin, State = SessionState.Unknown, Observation = SessionState.Running };
        var flow = CreateFlow(actions);
        var consents = new List<ConsentContent>();

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.ObserveAsync((confirmation, _) =>
        {
            consents.Add(confirmation.Content);
            return Task.FromResult(true);
        }, CancellationToken.None);

        var consent = Assert.Single(consents);
        Assert.Equal("Check & connect", consent.PrimaryButton);
        Assert.Contains("read its container, image, and volume inventory", consent.Explanation,
            StringComparison.Ordinal);
        Assert.Contains("PodWin (ID 70)", consent.Title, StringComparison.Ordinal);
        Assert.Equal(SessionLaunchFlowState.Running, state);
        // Step 3 follows, so no second consent and no Connect button come in between.
        Assert.Equal(SessionSetupStep.Reading, flow.SetupStep);
    }

    [Fact]
    public async Task PlainStateCheckKeepsItsOwnConsentAndLeavesNoStepBehind()
    {
        var actions = new Fake { Target = podWin, State = SessionState.Unknown, Observation = SessionState.Running };
        var flow = CreateFlow(actions);
        ConsentContent? consent = null;

        await flow.ObserveAsync((confirmation, _) =>
        {
            consent = confirmation.Content;
            return Task.FromResult(true);
        }, CancellationToken.None);

        Assert.Equal("Check state", consent!.PrimaryButton);
        Assert.Equal(SessionSetupStep.None, flow.SetupStep);
    }

    [Fact]
    public async Task UnknownCreateResultHoldsCreateUntilALaterCheckFindsNothing()
    {
        var actions = new Fake
        {
            LaunchOutcome = new(SessionLaunchFailureKind.OutcomeUnknown, null, "unknown")
        };
        var flow = CreateFlow(actions);
        var checkBefore = flow.BeginSetupHoldCheck();

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.CreateAsync(request, Accept, CancellationToken.None);
        var callsAfterResult = actions.Calls.Count;

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);
        Assert.Equal("PodWin", flow.SetupHoldName);
        Assert.Equal(FirstRunSessionSetupState.ResultUnknown,
            FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false)));

        // A check that started before the result says nothing about it.
        Assert.Equal(SetupHoldCheckOutcome.NotCurrent,
            flow.CompleteSetupHoldCheck(checkBefore, RetainedSessionProbeResult.None, []));
        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);

        // A check that couldn't read the folders or the registered sessions proves nothing.
        var unreadable = flow.BeginSetupHoldCheck();
        Assert.Equal(SetupHoldCheckOutcome.Inconclusive,
            flow.CompleteSetupHoldCheck(unreadable, RetainedSessionProbeResult.Unknown, []));
        Assert.Equal(SetupHoldCheckOutcome.Inconclusive,
            flow.CompleteSetupHoldCheck(unreadable, RetainedSessionProbeResult.None, null));
        Assert.Equal(SetupHoldCheckOutcome.Inconclusive,
            flow.CompleteSetupHoldCheck(unreadable, null, []));
        Assert.Equal(SessionSetupHold.ResultUnknown, flow.SetupHold);

        // A later check that finds neither a kept session nor a registered session with the name lifts the hold.
        var check = flow.BeginSetupHoldCheck();
        Assert.Equal(SetupHoldCheckOutcome.Cleared,
            flow.CompleteSetupHoldCheck(check, RetainedSessionProbeResult.None, ["UI smoke"]));
        Assert.Equal(SessionSetupHold.None, flow.SetupHold);
        Assert.Equal(SessionLaunchFlowState.Ready, flow.FlowState);
        Assert.Equal(FirstRunSessionSetupState.None,
            FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false)));

        // The check read folders and ran discovery. It never called the runtime to create, reopen, or check anything.
        Assert.Equal(callsAfterResult, actions.Calls.Count);
    }

    [Theory]
    [InlineData("PodWin")]
    [InlineData("podwin")]
    public async Task ARegisteredSessionWithTheRequestedNameTurnsAnUnknownResultIntoATakenName(string registered)
    {
        var actions = new Fake
        {
            LaunchOutcome = new(SessionLaunchFailureKind.OutcomeUnknown, null, "unknown")
        };
        var flow = CreateFlow(actions);
        flow.AuthorizeConsolidatedConnect();
        await flow.CreateAsync(request, Accept, CancellationToken.None);

        var outcome = flow.CompleteSetupHoldCheck(
            flow.BeginSetupHoldCheck(), RetainedSessionProbeResult.None, [registered]);

        Assert.Equal(SetupHoldCheckOutcome.NameInUse, outcome);
        Assert.Equal(SessionSetupHold.NameInUse, flow.SetupHold);
        Assert.Equal(FirstRunSessionSetupState.NameInUse,
            FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false)));
        Assert.Equal(
            "The session PodWin is still running, because another program has it open. " +
            "Close that program, then select Check again.", flow.StatusText);
    }

    [Fact]
    public async Task RefusedNameIsAKnownResultAndPodWinKeepsHoldingTheAttemptUntilItCloses()
    {
        // WSLc refuses a taken name when the session starts, which is after PodWin took its storage. PodWin holds that
        // attempt until it closes, as the real service does.
        var actions = new Fake
        {
            LaunchOutcome = new(SessionLaunchFailureKind.Failed, null, "refused", null,
                WslcSdkFailure.SessionNameInUse),
            FailureHoldsAttempt = true
        };
        var flow = CreateFlow(actions);

        flow.AuthorizeConsolidatedConnect();
        var state = await flow.CreateAsync(request, Accept, CancellationToken.None);

        // A refusal is not an unknown result: WSLc created nothing.
        Assert.Equal(SessionLaunchFlowState.Failed, state);
        Assert.Equal(SessionSetupHold.NameInUse, flow.SetupHold);
        Assert.True(flow.SetupHoldHeldByPodWin);
        Assert.Equal(
            "The session PodWin is still running, because another program has it open. PodWin still holds this " +
            "attempt. Close that program, close PodWin, then open PodWin again.", flow.StatusText);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(FirstRunSessionSetupState.NameInUseHeld,
            FirstRunSetupViewModel.SessionStateFrom(CardFacts(flow, running: false)));
        Assert.Single(actions.Calls);

        // The name frees up, but PodWin still holds the attempt, so no check can lift the hold.
        Assert.Equal(SetupHoldCheckOutcome.HeldByPodWin,
            flow.CompleteSetupHoldCheck(flow.BeginSetupHoldCheck(), RetainedSessionProbeResult.None, []));
        Assert.Equal(SessionSetupHold.NameInUse, flow.SetupHold);
    }

    [Fact]
    public void WslcRefusingATakenNameIsClassifiedOnlyFromTheCallThatStartsTheSession()
    {
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
        var alreadyExists = new COMException("exists", unchecked((int)0x800700B7));
        var otherFailure = new COMException("other", unchecked((int)0x80004005));
#pragma warning restore CA2201

        Assert.Equal(WslcSdkFailure.SessionNameInUse, WslcSdkFailures.Classify(
            new SessionOwnerException("start", alreadyExists, startingSession: true)));
        Assert.Equal(WslcSdkFailure.SessionNameInUse, WslcSdkFailures.Classify(
            new SessionOwnerException("reconnect", alreadyExists, startingSession: true)));
        // A file that already exists in the storage step, or any other failed call, is not a taken name.
        Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify(
            new SessionOwnerException("create", alreadyExists)));
        Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify(
            new SessionOwnerException("start", otherFailure, startingSession: true)));
        Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify((int?)unchecked((int)0x800700B7)));
        Assert.Null(WslcSdkFailureText.MessageKey(WslcSdkFailure.SessionNameInUse));
    }

    // ---- Switch to PodWin session ------------------------------------------------------------------------------

    [Fact]
    public async Task AcceptedSwitchReviewsThenPreparesThenClosesThenConnects()
    {
        var ports = new Ports(SessionSwitchPlan.UseRunning);

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Switched, result.Outcome);
        Assert.Equal(podWin, result.PodWinSession);
        Assert.Equal(["review", "prepare", "close", "connect"], ports.Log);
    }

    [Theory]
    [InlineData(SessionSwitchPlan.UseRunning)]
    [InlineData(SessionSwitchPlan.Check)]
    [InlineData(SessionSwitchPlan.Reopen)]
    [InlineData(SessionSwitchPlan.Create)]
    public async Task CancelDispatchesNothingAndLeavesTheConnectionAlone(SessionSwitchPlan plan)
    {
        var ports = new Ports(plan) { Accept = false };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Canceled, result.Outcome);
        Assert.DoesNotContain("prepare", ports.Log);
        Assert.DoesNotContain("close", ports.Log);
        Assert.DoesNotContain("connect", ports.Log);
        Assert.Equal(external, ports.Connection);
    }

    [Fact]
    public async Task CancelingTheSettingsFormStopsBeforeTheReview()
    {
        var ports = new Ports(SessionSwitchPlan.Create) { Settings = null };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Canceled, result.Outcome);
        Assert.Equal(["settings"], ports.Log);
    }

    [Fact]
    public async Task CreatingAsksForSettingsFirstAndThenReviewsThemOnce()
    {
        var ports = new Ports(SessionSwitchPlan.Create) { Settings = request };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Switched, result.Outcome);
        Assert.Equal(["settings", "review", "prepare", "close", "connect"], ports.Log);
        Assert.Equal(request, ports.Reviewed!.Settings);
        Assert.Equal(1, ports.Log.Count(entry => entry == "review"));
    }

    [Fact]
    public async Task FailureBeforeTheConnectionClosesLeavesItOpen()
    {
        var ports = new Ports(SessionSwitchPlan.Reopen)
        {
            PrepareFailure = new SessionSwitchPrepareException("PodWin could not confirm the outcome.")
        };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.FailedBeforeClose, result.Outcome);
        Assert.Equal(external, result.Connection);
        Assert.Equal(["review", "prepare"], ports.Log);
        Assert.Equal(external, ports.Connection);
    }

    [Fact]
    public async Task FailureAfterTheConnectionClosesSaysSoAndKeepsTheConnectionNamed()
    {
        var ports = new Ports(SessionSwitchPlan.Check) { ConnectFailure = new IOException("read failed") };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.FailedAfterClose, result.Outcome);
        Assert.Equal(external, result.Connection);
        Assert.Equal(podWin, result.PodWinSession);
        Assert.Equal(["review", "prepare", "close", "connect"], ports.Log);
        Assert.Null(ports.Connection);
    }

    [Fact]
    public async Task ASwitchThatIsNotOfferedDispatchesNothing()
    {
        var ports = new Ports(SessionSwitchPlan.None);

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.NotOffered, result.Outcome);
        Assert.Empty(ports.Log);
    }

    [Fact]
    public async Task AReviewThatWentStaleWhileItWasOpenDispatchesNothingAndSaysSo()
    {
        var ports = new Ports(SessionSwitchPlan.Reopen);
        ports.OnReview = () => ports.ChangePlan(SessionSwitchPlan.None);

        var staleOffer = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Changed, staleOffer.Outcome);
        Assert.Equal(["review"], ports.Log);

        var otherPorts = new Ports(SessionSwitchPlan.UseRunning);
        otherPorts.OnReview = () => otherPorts.Connection = new RuntimeSession(81, "Other");

        var otherConnection = await SessionSwitchFlow.RunAsync(otherPorts, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Changed, otherConnection.Outcome);
        Assert.Equal(["review"], otherPorts.Log);

        // The settings form can go stale too, before the review is ever shown.
        var formPorts = new Ports(SessionSwitchPlan.Create);
        formPorts.OnSettings = () => formPorts.ChangePlan(SessionSwitchPlan.None);

        var staleForm = await SessionSwitchFlow.RunAsync(formPorts, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Changed, staleForm.Outcome);
        Assert.Equal(["settings"], formPorts.Log);
    }

    [Fact]
    public async Task APcThatDoesNotQualifyRefusesBeforeAnythingIsAskedAndLeavesTheConnectionOpen()
    {
        var ports = new Ports(SessionSwitchPlan.Create) { CreateRefusal = "This PC doesn't qualify." };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.FailedBeforeClose, result.Outcome);
        Assert.Equal("This PC doesn't qualify.", Assert.IsType<SessionSwitchPrepareException>(result.Failure).Detail);
        Assert.Equal(external, result.Connection);
        // Neither the settings form nor the review was shown, and nothing was prepared or closed.
        Assert.Empty(ports.Log);
        Assert.Equal(external, ports.Connection);
    }

    [Theory]
    [InlineData(SessionSwitchPlan.Reopen)]
    [InlineData(SessionSwitchPlan.Check)]
    [InlineData(SessionSwitchPlan.UseRunning)]
    public async Task OnlyCreatingIsRefusedForAPcThatDoesNotQualify(SessionSwitchPlan plan)
    {
        var ports = new Ports(plan) { CreateRefusal = "This PC doesn't qualify." };

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.Switched, result.Outcome);
    }

    [Fact]
    public async Task PreparingRunsExactlyTheReviewThatThePersonAccepted()
    {
        var reopen = new Ports(SessionSwitchPlan.Reopen);
        var created = new Ports(SessionSwitchPlan.Create) { Settings = new("Chosen", 4, 8192) };

        await SessionSwitchFlow.RunAsync(reopen, CancellationToken.None);
        await SessionSwitchFlow.RunAsync(created, CancellationToken.None);

        // The very review that was shown is the one that runs, so no setting is read again afterwards.
        Assert.Same(reopen.Reviewed, reopen.PreparedWith);
        Assert.Equal(request, reopen.PreparedWith!.Settings);
        Assert.Same(created.Reviewed, created.PreparedWith);
        Assert.Equal(new SessionCreationRequest("Chosen", 4, 8192), created.PreparedWith!.Settings);
        // A held session has no settings to prepare with.
        var check = new Ports(SessionSwitchPlan.Check);
        await SessionSwitchFlow.RunAsync(check, CancellationToken.None);
        Assert.Same(check.Reviewed, check.PreparedWith);
        Assert.Null(check.PreparedWith!.Settings);
    }

    [Fact]
    public async Task AConnectionThatChangedWhileThePodWinSessionWasPreparedClosesNothingAndSaysSo()
    {
        var ports = new Ports(SessionSwitchPlan.UseRunning);
        var changed = new RuntimeSession(81, "Other");
        ports.OnPrepare = () => ports.Connection = changed;

        var result = await SessionSwitchFlow.RunAsync(ports, CancellationToken.None);

        Assert.Equal(SessionSwitchOutcome.FailedBeforeClose, result.Outcome);
        Assert.IsType<SessionSwitchConnectionChangedException>(result.Failure);
        Assert.Equal(external, result.Connection);
        Assert.DoesNotContain("close", ports.Log);
        Assert.DoesNotContain("connect", ports.Log);
        Assert.Equal(changed, ports.Connection);
    }

    [Theory]
    [InlineData(SessionSwitchPlan.Create, RetainedSessionProbeResult.None, true)]
    [InlineData(SessionSwitchPlan.Reopen, RetainedSessionProbeResult.Reusable, true)]
    [InlineData(SessionSwitchPlan.None, RetainedSessionProbeResult.Unusable, true)]
    [InlineData(SessionSwitchPlan.None, RetainedSessionProbeResult.EmptyPrivateRoot, true)]
    [InlineData(SessionSwitchPlan.None, RetainedSessionProbeResult.Unknown, true)]
    [InlineData(SessionSwitchPlan.None, RetainedSessionProbeResult.None, false)]
    public void SwitchIsOfferedOnlyFromAnExternalConnectionAndForASessionPodWinCanUse(
        SessionSwitchPlan expected, RetainedSessionProbeResult retained, bool external)
    {
        var input = Status(
            connected: external ? "UI smoke" : "PodWin", connectedIsOwned: !external, retained: retained,
            hasOwnedTarget: !external);

        Assert.Equal(expected, SessionSwitchPlanner.For(input));
    }

    [Theory]
    [InlineData(SessionState.Running, false, false, SessionSwitchPlan.UseRunning)]
    [InlineData(SessionState.Unknown, false, false, SessionSwitchPlan.Check)]
    [InlineData(SessionState.Running, true, false, SessionSwitchPlan.Check)]
    [InlineData(SessionState.Running, false, true, SessionSwitchPlan.Check)]
    [InlineData(SessionState.Stopped, false, false, SessionSwitchPlan.None)]
    public void AHeldSessionIsUsedOnlyWhenItIsProvenRunning(
        SessionState state, bool outcomeUnknown, bool flowFailed, SessionSwitchPlan expected)
    {
        var input = Status(
            connected: "UI smoke", hasOwnedTarget: true, ownedState: state, outcomeUnknown: outcomeUnknown,
            flowFailed: flowFailed);

        Assert.Equal(expected, SessionSwitchPlanner.For(input));
    }

    [Theory]
    [InlineData(SessionSetupHold.ResultUnknown)]
    [InlineData(SessionSetupHold.NameInUse)]
    public void AHeldResultNeverOffersTheSwitchOrCreateAndSendsThePersonToCheckAgain(SessionSetupHold hold)
    {
        var input = Status(connected: "UI smoke", hold: hold, retained: RetainedSessionProbeResult.None);
        var disconnected = Status(hold: hold, retained: RetainedSessionProbeResult.None);

        Assert.Equal(SessionSwitchPlan.None, SessionSwitchPlanner.For(input));
        Assert.Equal("SessionFlyoutGuidanceExternalCheck", SessionFlyoutState.GuidanceKey(input));
        var actions = SessionFlyoutActions.For(disconnected);
        Assert.DoesNotContain(SessionFlyoutAction.Create, actions.Primary);
        Assert.DoesNotContain(SessionFlyoutAction.Reconnect, actions.Primary);
        Assert.DoesNotContain(SessionFlyoutAction.RemoveEmptyRoot, actions.Primary);
        Assert.Contains(SessionFlyoutAction.CheckAgain, actions.Primary);
        Assert.Equal(SessionStatusPrimaryAction.None,
            SessionStatusViewModel.Calculate(disconnected with { OwnedFlowFailed = true }, english).PrimaryAction);
    }

    [Fact]
    public void ReviewNamesBothSessionsExactlyAndSaysThatTheConnectionKeepsRunning()
    {
        var connection = new RuntimeSession(69, "UI smoke & more");
        var review = new SessionSwitchReview(
            SessionSwitchPlan.UseRunning, connection, "PodWin", podWin, null);

        var content = SessionConsentText.SwitchToPodWinSession(english, RuntimeChannel.Store, review);

        Assert.Contains(content.Fields, field => field.Label == "Connection that closes" && field.Value == "UI smoke & more");
        Assert.Contains(content.Fields, field => field.Label == "Connection ID" && field.Value == "69");
        Assert.Contains(content.Fields, field => field.Label == "PodWin session" && field.Value == "PodWin");
        Assert.Contains(content.Fields, field => field.Label == "PodWin session ID" && field.Value == "70");
        Assert.Contains("keeps running", content.Explanation, StringComparison.Ordinal);
        Assert.Contains("does not stop or change it", content.Explanation, StringComparison.Ordinal);
        Assert.Equal("Cancel", content.CloseButton);
        Assert.Equal("Switch", content.PrimaryButton);
    }

    [Theory]
    [InlineData(SessionSwitchPlan.Create, "SessionLaunchCreateConnectExplanationStore")]
    [InlineData(SessionSwitchPlan.Reopen, "SessionLaunchReconnectConnectExplanation")]
    [InlineData(SessionSwitchPlan.Check, "SessionSwitchCheckExplanation")]
    [InlineData(SessionSwitchPlan.UseRunning, "SessionSwitchUseRunningExplanation")]
    public void ReviewKeepsEveryFactOfTheConsentItReplaces(SessionSwitchPlan plan, string bodyKey)
    {
        var review = new SessionSwitchReview(
            plan, external, "PodWin", plan is SessionSwitchPlan.Check or SessionSwitchPlan.UseRunning ? podWin : null,
            plan is SessionSwitchPlan.Create or SessionSwitchPlan.Reopen ? request : null);

        var content = SessionConsentText.SwitchToPodWinSession(english, RuntimeChannel.Store, review);

        Assert.EndsWith(english.GetString(bodyKey), content.Explanation, StringComparison.Ordinal);
        Assert.Equal(plan is SessionSwitchPlan.Create or SessionSwitchPlan.Reopen,
            content.Fields.Any(field => field.Label == "CPUs"));
        Assert.Equal(plan is SessionSwitchPlan.Create or SessionSwitchPlan.Reopen,
            content.Fields.Any(field => field.Label == "Memory"));
    }

    // ---- The picker --------------------------------------------------------------------------------------------

    [Fact]
    public void PickerListsThePodWinSessionFirstWhileItIsTheConnectionAndThenTheOthers()
    {
        var items = SessionPickerItem.Build([external], podWin, english);

        Assert.Equal(2, items.Count);
        Assert.True(items[0].IsPodWinSession);
        Assert.Equal(podWin, items[0].Session);
        Assert.Equal("PodWin session (PodWin)", items[0].DisplayName);
        Assert.False(items[1].IsPodWinSession);
        Assert.Equal("UI smoke", items[1].DisplayName);
        Assert.Equal(["UI smoke"],
            SessionPickerItem.Build([external], null, english).Select(item => item.DisplayName));
    }

    // ---- Entry points, order, announcement and layout ---------------------------------------------------------

    [Fact]
    public void EveryEntryPointCallsTheOneSwitchCommandAndOnlyThePresenterOwnsIt()
    {
        var presenter = Compact(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var window = Compact(@"src\PodWin.App\MainWindow.xaml.cs");
        var networks = Compact(@"src\PodWin.App\NetworksPage.xaml.cs");
        var images = Compact(@"src\PodWin.App\ImagesPage.xaml.cs");
        var pulls = Compact(@"src\PodWin.App\ImagePullDialog.xaml.cs");

        // The flyout button, Networks, Images (bar and Pull dialog) and the window all end in the same method.
        Assert.Contains("parts.SwitchToPodWinSessionButton.Click+=SwitchToPodWinSession_Click;", presenter);
        Assert.Contains("awaitSwitchToPodWinSessionAsync();", presenter);
        Assert.Contains("awaitsessionFlyout.SwitchToPodWinSessionAsync();", window);
        Assert.Contains("SwitchToPodWinSession=SwitchToPodWinSession,", window);
        Assert.Contains("pages.SwitchToPodWinSession();", networks);
        Assert.Contains("pages.SwitchToPodWinSession();", images);
        Assert.Contains("RequestSessionSwitchAction();", images);
        Assert.DoesNotContain("SwitchToPodWinSession", pulls);

        // Nothing else implements the command, and nothing outside the presenter dispatches the flow.
        var definitions = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => Regex.IsMatch(
                SourceTree.ReadCode(Path.GetRelativePath(SourceTree.Root(), path)),
                @"\bTask\s+SwitchToPodWinSessionAsync\s*\("))
            .Select(path => Path.GetFileName(path) ?? string.Empty)
            .ToArray();
        Assert.Equal(["SessionFlyoutPresenter.cs"], definitions);
        Assert.DoesNotContain("SessionSwitchFlow.RunAsync", window + networks + images + pulls);
    }

    [Fact]
    public void TheOldConnectionIsDeselectedBeforeItClosesSoConnectReachesThePodWinSession()
    {
        var presenter = Compact(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var window = Compact(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Contains(
            "publicvoidCloseConnection(RuntimeSessionconnection){presenter.Select(null);" +
            "presenter.callbacks.CloseConnectionForSwitch();}",
            presenter);
        // Closing clears PodWin's own connection and runs no runtime call: the other session is never stopped.
        Assert.Contains(
            "privatevoidCloseConnectionForSwitch(){ClearConnection();viewModel.Networks.UpdateAvailability();" +
            "ApplySessionStatus();}",
            window);
        // The flow has no port that could stop, end, or change a session, so it cannot touch the other program's one.
        Assert.Equal(
            ["ChooseSettingsAsync", "CloseConnection", "ConnectToPodWinSessionAsync", "CurrentPlan", "Describe",
                "PrepareAsync", "ReviewAsync", "WhyCreateIsRefused", "get_Connection"],
            typeof(ISessionSwitchPorts).GetMethods().Select(method => method.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheCardSaysItsLineThroughTheSharedHelperWithAPhasePerStepAndNoLiveSettingOfItsOwn()
    {
        var xaml = Compact(@"src\PodWin.App\MainWindow.xaml");
        var window = Compact(@"src\PodWin.App\MainWindow.xaml.cs");

        var line = Assert.Single(Regex.Matches(xaml, @"<TextBlockx:Name=""FirstRunSessionStatusText""[^>]*>").Cast<Match>()).Value;
        Assert.Contains("controls:LiveText.Announces=\"Polite\"", line);
        Assert.Contains("controls:LiveText.Phase=\"{x:BindfirstRun.SessionPhase,Mode=OneWay}\"", line);
        // A TextBlock never raises the event, so a LiveSetting alone is silent. The helper raises it.
        Assert.DoesNotContain("LiveSetting", line);
        // The window no longer raises the event for the card, and it keeps no rule of its own for who speaks.
        Assert.DoesNotContain("AnnounceSessionStep", window);
        Assert.DoesNotContain("SessionVoices", window);
        Assert.DoesNotContain("SessionAnnouncement", window);
    }

    [Fact]
    public void TheCardReservesTheSameTwelveDipAsAStackedRowSoTheScrollBarNeverCoversItsButton()
    {
        var resources = SourceTree.Read(@"src\PodWin.App\Styles\DesignResources.xaml");
        var row = SourceTree.Read(@"src\PodWin.App\Controls\InventoryRow.cs");
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml");

        var gutter = Regex.Match(resources, @"<Thickness x:Key=""PodWinScrollBarGutter"">0,0,(?<right>[\d.]+),0</Thickness>");
        var reserved = Regex.Match(row, @"const double scrollBarWidth = (?<width>[\d.]+);");
        Assert.True(gutter.Success && reserved.Success);
        Assert.Equal(reserved.Groups["width"].Value, gutter.Groups["right"].Value);
        Assert.Contains("Margin=\"{StaticResource PodWinScrollBarGutter}\"", window);
    }

    private static string Compact(string relativePath) =>
        Regex.Replace(
            relativePath.EndsWith(".cs", StringComparison.Ordinal)
                ? SourceTree.ReadCode(relativePath)
                : SourceTree.Read(relativePath),
            @"\s+", "");

    // ---- Facts for the tests above ---------------------------------------------------------------------------

    private static IEnumerable<FirstRunSessionInput> FlowFacts()
    {
        foreach (var connected in new[] { false, true })
        foreach (var awaiting in new[] { false, true })
        foreach (var step in Enum.GetValues<SessionSetupStep>())
        foreach (var failed in Enum.GetValues<SessionSetupFailedStep>())
        foreach (var hold in Enum.GetValues<SessionSetupHold>())
        foreach (var heldByPodWin in new[] { false, true })
        foreach (var hasTarget in new[] { false, true })
        foreach (var running in new[] { false, true })
        foreach (var stopped in new[] { false, true })
        foreach (var unknownOrFailed in new[] { false, true })
        foreach (var retained in Enum.GetValues<RetainedSessionProbeResult>())
        foreach (var inFlight in new[] { false, true })
        foreach (var exhausted in new[] { false, true })
        foreach (var busy in new[] { false, true })
            yield return new()
            {
                IsConnected = connected,
                IsAwaitingConsent = awaiting,
                IsBusy = busy,
                IsLaunchingOrObserving = busy,
                HasTarget = hasTarget,
                IsRunning = running,
                IsStopped = stopped,
                HasFailedOrUnknownOutcome = unknownOrFailed,
                Retained = retained,
                IsRetainedProbeInFlight = inFlight,
                IsRetainedProbeExhausted = exhausted,
                Step = step,
                FailedStep = failed,
                Hold = hold,
                HoldHeldByPodWin = heldByPodWin
            };
    }

    private static FirstRunSessionInput CardFacts(SessionLaunchFlowViewModel flow, bool running) => new()
    {
        IsConnected = false,
        IsAwaitingConsent = flow.IsAwaitingConsent,
        IsBusy = flow.IsBusy,
        IsLaunchingOrObserving = flow.FlowState is SessionLaunchFlowState.Launching or SessionLaunchFlowState.Observing,
        HasTarget = flow.Target is not null,
        IsRunning = running,
        IsStopped = flow.State == SessionState.Stopped,
        HasFailedOrUnknownOutcome = flow.FlowState is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
        Retained = RetainedSessionProbeResult.None,
        Step = flow.SetupStep,
        FailedStep = flow.FailedStep,
        Hold = flow.SetupHold,
        HoldHeldByPodWin = flow.SetupHoldHeldByPodWin
    };

    private static SessionStatusInput Status(
        string? connected = null, bool connectedIsOwned = false, bool hasOwnedTarget = false,
        SessionState ownedState = SessionState.Unknown, bool outcomeUnknown = false, bool flowFailed = false,
        RetainedSessionProbeResult retained = RetainedSessionProbeResult.None,
        SessionSetupHold hold = SessionSetupHold.None) => new(
        connected, connectedIsOwned, ContainerInventoryState.Ready, null, hasOwnedTarget, ownedState,
        SessionStatusOperation.None, outcomeUnknown, flowFailed, false, false, true, true, true, retained,
        SetupHold: hold);

    private static Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken token) =>
        Task.FromResult(true);

    private static SessionLaunchOutcome Success() => new(SessionLaunchFailureKind.None, podWin, "not displayed");

    private static SessionLaunchFlowViewModel CreateFlow(Fake actions) =>
        new(actions, english, PodWinChannelCapabilities.Direct);

    private sealed record Call(string Operation);

    private sealed class Fake : ISessionLaunchFlowActions
    {
        public event Action<SessionState>? StateChanged { add { } remove { } }
        public RuntimeSession? Target { get; set; }
        public SessionState State { get; set; }
        // A create or reopen that fails after PodWin took its storage leaves PodWin holding the attempt, as the real
        // service does until PodWin closes. Nothing is held before such a failure.
        public bool FailureHoldsAttempt { get; set; }
        public bool HoldsUnfinishedAttempt { get; private set; }
        public SessionState Observation { get; set; } = SessionState.Running;
        public Exception? Failure { get; set; }
        public SessionLaunchOutcome LaunchOutcome { get; set; } = new(SessionLaunchFailureKind.Failed, null, "x");
        public List<Call> Calls { get; } = [];

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Calls.Add(new("create"));
            if (LaunchOutcome.Succeeded)
                Target = LaunchOutcome.Target;
            else if (FailureHoldsAttempt)
                HoldsUnfinishedAttempt = true;
            return Task.FromResult(LaunchOutcome);
        }

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest creation, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Calls.Add(new("reconnect"));
            if (LaunchOutcome.Succeeded)
                Target = LaunchOutcome.Target;
            else if (FailureHoldsAttempt)
                HoldsUnfinishedAttempt = true;
            return Task.FromResult(LaunchOutcome);
        }

        public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add(new("observe"));
            if (Failure is not null)
                return Task.FromException<SessionState>(Failure);
            State = Observation;
            return Task.FromResult(Observation);
        }

        public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add(new("terminate"));
            return Task.FromResult(SessionState.Stopped);
        }
    }

    // The fake that the cancel tests count. Every call that could change or start something is logged.
    private sealed class Ports(SessionSwitchPlan plan) : ISessionSwitchPorts
    {
        private SessionSwitchPlan currentPlan = plan;
        public List<string> Log { get; } = [];
        public RuntimeSession? Connection { get; set; } = external;
        public bool Accept { get; set; } = true;
        public SessionCreationRequest? Settings { get; set; } = request;
        public string? CreateRefusal { get; set; }
        public Exception? PrepareFailure { get; set; }
        public Exception? ConnectFailure { get; set; }
        public Action? OnReview { get; set; }
        public Action? OnSettings { get; set; }
        public Action? OnPrepare { get; set; }
        public SessionSwitchReview? Reviewed { get; private set; }
        public SessionSwitchReview? PreparedWith { get; private set; }

        public void ChangePlan(SessionSwitchPlan value) => currentPlan = value;
        public SessionSwitchPlan CurrentPlan() => currentPlan;
        public string? WhyCreateIsRefused() => CreateRefusal;

        public Task<SessionCreationRequest?> ChooseSettingsAsync(CancellationToken cancellationToken)
        {
            Log.Add("settings");
            OnSettings?.Invoke();
            return Task.FromResult(Settings);
        }

        public SessionSwitchReview Describe(
            SessionSwitchPlan switchPlan, RuntimeSession connection, SessionCreationRequest? chosen) =>
            SessionSwitchRules.Review(
                switchPlan, connection, chosen, switchPlan == SessionSwitchPlan.Reopen ? request : null, podWin);

        public Task<bool> ReviewAsync(SessionSwitchReview review, CancellationToken cancellationToken)
        {
            Log.Add("review");
            Reviewed = review;
            OnReview?.Invoke();
            return Task.FromResult(Accept);
        }

        public Task<RuntimeSession> PrepareAsync(SessionSwitchReview review, CancellationToken cancellationToken)
        {
            Log.Add("prepare");
            PreparedWith = review;
            OnPrepare?.Invoke();
            return PrepareFailure is null
                ? Task.FromResult(podWin)
                : Task.FromException<RuntimeSession>(PrepareFailure);
        }

        public void CloseConnection(RuntimeSession connection)
        {
            Log.Add("close");
            Connection = null;
        }

        public Task ConnectToPodWinSessionAsync(RuntimeSession target, CancellationToken cancellationToken)
        {
            Log.Add("connect");
            return ConnectFailure is null ? Task.CompletedTask : Task.FromException(ConnectFailure);
        }
    }
}
