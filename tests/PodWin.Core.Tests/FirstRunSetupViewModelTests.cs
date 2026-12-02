using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class FirstRunSetupViewModelTests
{
    [Fact]
    public void UnknownRetainedProbeOffersNoCreateAction()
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
    public void InFlightRetainedProbeShowsCheckingWithoutAction()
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

        Assert.Equal(FirstRunSetupAction.CheckAgain, projection.PrerequisiteAction);
        Assert.Equal(FirstRunSetupAction.None, projection.StorageAction);
        Assert.Equal(FirstRunSetupAction.Create, projection.SessionAction);
        Assert.True(projection.IsVisible);
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect)]
    [InlineData(FirstRunSessionSetupState.EmptyPrivateRoot, FirstRunSetupAction.RemoveEmptyRoot)]
    [InlineData(FirstRunSessionSetupState.Unusable, FirstRunSetupAction.Guide)]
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
        Assert.Equal("RemoveEmptySessionRoot", viewModel.SessionActionAutomationId);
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
