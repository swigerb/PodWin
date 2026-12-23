using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class FirstRunSetupViewModelTests
{
    [Fact]
    public void MainWindowGluesSetupCardToContainerEmptyStateSuppression()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        const string glue = "viewModel.Containers.SuppressDisconnectedEmptyState = firstRun.SuppressDisconnectedEmptyState;";
        const string prerequisiteGlue =
            "viewModel.Containers.SuppressPrerequisiteBlockedEmptyState =";
        var update = source.IndexOf("firstRun.Update(", StringComparison.Ordinal);
        var glueIndex = source.IndexOf(glue, StringComparison.Ordinal);
        var prerequisiteGlueIndex = source.IndexOf(prerequisiteGlue, StringComparison.Ordinal);

        Assert.True(glueIndex >= 0, "MainWindow must apply the setup-card empty-state suppression flag.");
        Assert.True(prerequisiteGlueIndex >= 0,
            "MainWindow must apply the prerequisite-panel empty-state suppression flag.");
        Assert.True(update >= 0 && update < glueIndex,
            "MainWindow must apply the container suppression after firstRun.Update.");
        Assert.True(update >= 0 && update < prerequisiteGlueIndex,
            "MainWindow must apply the prerequisite suppression after firstRun.Update.");
        Assert.Contains("PrerequisitePanelVisible: prerequisitePanelVisible", source,
            StringComparison.Ordinal);
        Assert.Contains("ApplyFirstRunSetup()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NonRetryablePrerequisiteHidesFirstRunCardAndOmitsRetry()
    {
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.NeedsAttention,
                FirstRunStorageState.Ready,
                FirstRunSessionSetupState.None,
                false,
                false,
                PrerequisitesCanRetry: false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSetupAction.None, projection.PrerequisiteAction);
        Assert.False(projection.IsVisible);
    }

    [Fact]
    public void PrerequisitePanelOwnsStepOneRetryAndNotifiesDependentVisibility()
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);
        var changes = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        viewModel.Update(new(
            FirstRunPrerequisiteState.NeedsAttention,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.None,
            false,
            false,
            RuntimeAvailability: RuntimeAvailability.PrerequisitesBlocked));
        Assert.True(viewModel.PrerequisiteActionVisible);
        Assert.False(viewModel.SuppressPrerequisiteBlockedEmptyState);

        changes.Clear();
        viewModel.Update(new(
            FirstRunPrerequisiteState.NeedsAttention,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.None,
            false,
            false,
            RuntimeAvailability: RuntimeAvailability.PrerequisitesBlocked,
            PrerequisitePanelVisible: true));

        Assert.False(viewModel.PrerequisiteActionVisible);
        Assert.True(viewModel.SuppressPrerequisiteBlockedEmptyState);
        Assert.Contains(nameof(viewModel.PrerequisiteActionVisible), changes);
        Assert.Contains(nameof(viewModel.SuppressPrerequisiteBlockedEmptyState), changes);

        changes.Clear();
        viewModel.Update(new(
            FirstRunPrerequisiteState.NeedsAttention,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.None,
            false,
            false,
            RuntimeAvailability: RuntimeAvailability.PrerequisitesBlocked));

        Assert.True(viewModel.PrerequisiteActionVisible);
        Assert.False(viewModel.SuppressPrerequisiteBlockedEmptyState);
        Assert.Contains(nameof(viewModel.PrerequisiteActionVisible), changes);
        Assert.Contains(nameof(viewModel.SuppressPrerequisiteBlockedEmptyState), changes);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(200, 152)]
    [InlineData(320, 272)]
    [InlineData(400, 352)]
    [InlineData(600, 552)]
    public void FirstRunCardHeightReservesMeaningfulFrameSpace(
        double availableHeight, double expected)
    {
        Assert.Equal(expected, FirstRunCardLayout.MaxCardHeight(availableHeight));
    }

    // The third step at 900x640 and 200% text: 250-420 in a 293-high card that opened at the top.
    [Theory]
    [InlineData(250, 420, 293, 0, 127)]
    [InlineData(250, 420, 600, 0, 0)]
    [InlineData(20, 90, 293, 127, 20)]
    [InlineData(250, 420, 293, 200, 200)]
    [InlineData(100, 500, 293, 0, 100)]
    public void TheCardScrollsAsLittleAsPossibleToShowTheWholeCurrentStep(
        double top, double bottom, double viewport, double offset, double expected)
    {
        var target = FirstRunCardLayout.OffsetToShow(top, bottom, viewport, offset);

        Assert.Equal(expected, target);
        Assert.True(top >= target, "The step's title must be visible.");
        if (bottom - top <= viewport)
            Assert.True(bottom <= target + viewport, "The step's button must be visible.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    [InlineData(320)]
    [InlineData(400)]
    public void FirstRunCardHeightAlwaysLeavesThePageFrameVisible(double availableHeight)
    {
        var frameHeight = availableHeight - FirstRunCardLayout.MaxCardHeight(availableHeight);

        Assert.True(frameHeight > 0);
        Assert.True(frameHeight <= FirstRunCardLayout.ReservedFrameHeight);
    }

    [Fact]
    public void UnknownRetainedProbeOffersRetryWhileHidingCreate()
    {
        var state = FirstRunSetupViewModel.FromRetainedProbe(RetainedSessionProbeResult.Unknown);
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Checking,
                state,
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSessionSetupState.Checking, state);
        Assert.Equal(FirstRunSetupAction.None, projection.SessionAction);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.StorageAction);
        Assert.Single(new[]
        {
            projection.PrerequisiteAction,
            projection.StorageAction,
            projection.SessionAction
        }, action => action != FirstRunSetupAction.None);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionChecking"),
            projection.SessionStatus);
    }

    [Fact]
    public void ExhaustedUnknownRetainedProbeOffersCheckAgainInsteadOfCreate()
    {
        var state = FirstRunSetupViewModel.FromRetainedProbe(
            RetainedSessionProbeResult.Unknown, retriesExhausted: true);
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.CheckFailed,
                state,
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSessionSetupState.CheckFailed, state);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.SessionAction);
        Assert.NotEqual(FirstRunSetupAction.Create, projection.SessionAction);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionCheckFailed"),
            projection.SessionStatus);
    }

    [Fact]
    public void InFlightRetainedProbeShowsCheckingWithOneRetryAction()
    {
        var state = FirstRunSetupViewModel.FromRetainedProbe(
            RetainedSessionProbeResult.Unknown,
            probeInFlight: true,
            retriesExhausted: true);
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Checking,
                state,
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSessionSetupState.Checking, state);
        Assert.Equal(FirstRunSetupAction.None, projection.SessionAction);
        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.StorageAction);
    }

    [Fact]
    public void CheckAgainReturnsToCheckingAndReconnectsForReusableProbe()
    {
        var failed = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.CheckFailed,
                FirstRunSetupViewModel.FromRetainedProbe(
                    RetainedSessionProbeResult.Unknown, retriesExhausted: true),
                false,
                false),
            LocalizationTests.English);
        var checking = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Checking,
                FirstRunSetupViewModel.FromRetainedProbe(
                    RetainedSessionProbeResult.Unknown, probeInFlight: true),
                false,
                false),
            LocalizationTests.English);
        var reusable = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Ready,
                FirstRunSetupViewModel.FromRetainedProbe(
                    RetainedSessionProbeResult.Reusable),
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSetupAction.CheckAgain, failed.SessionAction);
        Assert.Equal(FirstRunSetupAction.None, checking.SessionAction);
        Assert.Equal(FirstRunSetupAction.CheckAgain, checking.StorageAction);
        Assert.Equal(FirstRunSetupAction.Reconnect, reusable.SessionAction);

        var handler = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .Replace("\r", "", StringComparison.Ordinal)
            .Replace("\n", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);
        Assert.Contains(
            "caseFirstRunSetupAction.CheckAgain:awaitsessionFlyout.RefreshRetainedSessionAsync(lifetime.Token);",
            handler, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadyPrerequisitesAndNewStorageLeadToCreate()
    {
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Ready,
                FirstRunSessionSetupState.None,
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(FirstRunSetupAction.None, projection.PrerequisiteAction);
        Assert.Equal(FirstRunSetupAction.None, projection.StorageAction);
        Assert.Equal(FirstRunSetupAction.Create, projection.SessionAction);
        Assert.True(projection.IsVisible);
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect)]
    [InlineData(FirstRunSessionSetupState.EmptyPrivateRoot, FirstRunSetupAction.RemoveEmptyRoot)]
    [InlineData(FirstRunSessionSetupState.Unusable, FirstRunSetupAction.None)]
    public void RetainedStorageSelectsReconnectOrGuide(
        FirstRunSessionSetupState session, FirstRunSetupAction expected)
    {
        var projection = FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Ready,
                session,
                false,
                false),
            LocalizationTests.English);

        Assert.Equal(expected, projection.SessionAction);
    }

    [Fact]
    public void Arm64AvailabilityHidesSetupAndExposesSinglePresentationFlags()
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);

        viewModel.Update(new(
            FirstRunPrerequisiteState.NeedsAttention,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.None,
            false,
            false,
            PrerequisitesCanRetry: false,
            RuntimeAvailability: RuntimeAvailability.UnavailableOnThisPc));

        Assert.True(viewModel.IsRuntimeUnavailableOnThisPc);
        Assert.False(viewModel.ShowSetupCard);
        Assert.False(viewModel.SuppressDisconnectedEmptyState);
    }

    [Fact]
    public void CompletedStepsHaveNoActionsAndOnlyTheBlockingStepIsActionable()
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);

        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.NeedsRepair,
            FirstRunSessionSetupState.None,
            false,
            false));

        Assert.True(viewModel.PrerequisiteComplete);
        Assert.False(viewModel.PrerequisiteActionVisible);
        Assert.True(viewModel.StorageActionVisible);
        Assert.False(viewModel.SessionActionVisible);
        Assert.Equal(1, new[]
        {
            viewModel.PrerequisiteActionVisible,
            viewModel.StorageActionVisible,
            viewModel.SessionActionVisible
        }.Count(visible => visible));
    }

    [Fact]
    public void ManualAttentionExposesExactBlockingPathWithoutASecondGuideAction()
    {
        const string path = @"C:\Users\example\AppData\Local\PodWin.Sessions.Direct";
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);

        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.Unusable,
            false,
            false,
            BlockingStoragePath: path));

        Assert.Equal(path, viewModel.BlockingStoragePath);
        Assert.True(viewModel.BlockingStoragePathVisible);
        Assert.False(viewModel.SessionActionVisible);
    }

    [Fact]
    public void EmptyPrivateRootOffersOnlyConsentfulRemovalAction()
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);
        var state = FirstRunSetupViewModel.FromRetainedProbe(
            RetainedSessionProbeResult.EmptyPrivateRoot);

        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.Ready,
            state,
            false,
            false));

        Assert.Equal(FirstRunSessionSetupState.EmptyPrivateRoot, state);
        Assert.Equal(FirstRunSetupAction.RemoveEmptyRoot, viewModel.SessionAction);
        Assert.Equal("Remove empty folder", viewModel.SessionActionLabel);
    }

    [Fact]
    public void StartedSessionOffersCheckState()
    {
        var projection = Project(FirstRunSessionSetupState.Started);

        Assert.Equal(FirstRunSetupAction.CheckState, projection.SessionAction);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionStarted"),
            projection.SessionStatus);
    }

    [Fact]
    public void RunningSessionOffersConnect()
    {
        var projection = Project(FirstRunSessionSetupState.Running);

        Assert.Equal(FirstRunSetupAction.Connect, projection.SessionAction);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionRunning"),
            projection.SessionStatus);
    }

    [Fact]
    public void StoppedSessionOffersNoAction()
    {
        var projection = Project(FirstRunSessionSetupState.Stopped);

        Assert.Equal(FirstRunSetupAction.None, projection.SessionAction);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionStopped"),
            projection.SessionStatus);
    }

    [Fact]
    public void AwaitingConsentUsesHonestStatusAndOffersNoCompetingAction()
    {
        var projection = Project(FirstRunSessionSetupState.AwaitingConsent);

        Assert.Equal(FirstRunSetupAction.None, projection.SessionAction);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunSessionAwaitingConsent"),
            projection.SessionStatus);
        Assert.Equal("Waiting for your confirmation.", projection.SessionStatus);
    }

    [Fact]
    public void ConnectedWinsOverAwaitingConsent()
    {
        var state = FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = true,
            IsAwaitingConsent = true,
            IsBusy = true,
            IsLaunchingOrObserving = true,
            HasTarget = true,
            IsRunning = true,
            IsStopped = false,
            HasFailedOrUnknownOutcome = true,
            Retained = RetainedSessionProbeResult.Reusable
        });

        Assert.Equal(FirstRunSessionSetupState.Connected, state);
    }

    [Fact]
    public void AwaitingConsentWinsOverBusyLaunchingAndObserving()
    {
        var state = FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = false,
            IsAwaitingConsent = true,
            IsBusy = true,
            IsLaunchingOrObserving = true,
            HasTarget = true,
            IsRunning = true,
            IsStopped = false,
            HasFailedOrUnknownOutcome = false,
            Retained = RetainedSessionProbeResult.Reusable
        });

        Assert.Equal(FirstRunSessionSetupState.AwaitingConsent, state);
    }

    [Theory]
    [InlineData(SessionLaunchFlowState.Failed)]
    [InlineData(SessionLaunchFlowState.OutcomeUnknown)]
    [InlineData(SessionLaunchFlowState.Stopped)]
    public void AwaitingConsentOverridesEveryPreservedFlowState(SessionLaunchFlowState priorFlow)
    {
        var state = FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = false,
            IsAwaitingConsent = true,
            IsBusy = true,
            IsLaunchingOrObserving = false,
            HasTarget = priorFlow != SessionLaunchFlowState.Failed,
            IsRunning = false,
            IsStopped = priorFlow == SessionLaunchFlowState.Stopped,
            HasFailedOrUnknownOutcome =
                priorFlow is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
            Retained = RetainedSessionProbeResult.None
        });

        Assert.Equal(FirstRunSessionSetupState.AwaitingConsent, state);
    }

    [Theory]
    [InlineData(true, false, true, false, false, false, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.Creating)]
    [InlineData(false, true, true, false, false, false, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.Creating)]
    [InlineData(false, false, true, true, false, false, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.Running)]
    [InlineData(false, false, true, false, true, false, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.Stopped)]
    [InlineData(false, false, true, false, false, true, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.Started)]
    [InlineData(false, false, false, false, false, false, RetainedSessionProbeResult.None,
        FirstRunSessionSetupState.None)]
    [InlineData(false, false, false, false, false, false, RetainedSessionProbeResult.Reusable,
        FirstRunSessionSetupState.Retained)]
    [InlineData(false, false, false, false, false, false, RetainedSessionProbeResult.EmptyPrivateRoot,
        FirstRunSessionSetupState.EmptyPrivateRoot)]
    [InlineData(false, false, false, false, false, false, RetainedSessionProbeResult.Unusable,
        FirstRunSessionSetupState.Unusable)]
    public void SessionStateMappingIsUnchangedOutsideAwaitingConsent(
        bool isBusy,
        bool isLaunchingOrObserving,
        bool hasTarget,
        bool isRunning,
        bool isStopped,
        bool failedOrOutcomeUnknown,
        RetainedSessionProbeResult retained,
        FirstRunSessionSetupState expected)
    {
        var state = FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = false,
            IsAwaitingConsent = false,
            IsBusy = isBusy,
            IsLaunchingOrObserving = isLaunchingOrObserving,
            HasTarget = hasTarget,
            IsRunning = isRunning,
            IsStopped = isStopped,
            HasFailedOrUnknownOutcome = failedOrOutcomeUnknown,
            Retained = retained
        });

        Assert.Equal(expected, state);
    }

    [Fact]
    public void DefaultSessionSetupStateRemainsChecking()
    {
        Assert.Equal(FirstRunSessionSetupState.Checking, default(FirstRunSessionSetupState));
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.Started)]
    [InlineData(FirstRunSessionSetupState.Running)]
    public void ContinuingSessionSetupIsDisabledWhileBusy(
        FirstRunSessionSetupState session)
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);

        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.Ready,
            session,
            false,
            true));

        Assert.False(viewModel.SessionActionEnabled);
    }

    [Fact]
    public void RepairableStorageOffersRepairAndConnectedStateHidesCard()
    {
        var viewModel = new FirstRunSetupViewModel(LocalizationTests.English);
        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.NeedsRepair,
            FirstRunSessionSetupState.None,
            false,
            false));
        Assert.True(viewModel.StorageActionVisible);
        Assert.Equal(FirstRunSetupAction.Repair, viewModel.StorageAction);
        Assert.True(viewModel.IsVisible);
        Assert.False(viewModel.SessionActionEnabled);

        viewModel.Update(new(
            FirstRunPrerequisiteState.Ready,
            FirstRunStorageState.Ready,
            FirstRunSessionSetupState.Connected,
            true,
            false));
        Assert.False(viewModel.IsVisible);
        Assert.Equal(
            LocalizationTests.English.GetString("FirstRunConnected"),
            viewModel.ConnectedStatus);
    }

    private static FirstRunSetupProjection Project(
        FirstRunSessionSetupState session) =>
        FirstRunSetupViewModel.Project(
            new(
                FirstRunPrerequisiteState.Ready,
                FirstRunStorageState.Ready,
                session,
                false,
                false),
            LocalizationTests.English);
}
