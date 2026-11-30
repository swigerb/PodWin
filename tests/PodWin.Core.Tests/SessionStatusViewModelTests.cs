using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionStatusViewModelTests
{
    private const string externalName = "External QA";

    public static IEnumerable<object[]> StateTable()
    {
        yield return [
            "nothing selected, discovery succeeded",
            Input(),
            "No active session",
            SessionStatusTone.Neutral,
            SessionStatusPrimaryAction.Create,
        ];
        yield return [
            "owned Running and not connected is detached with actionable Connect, never Not connected or Reconnect",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running),
            "Session running (detached)",
            SessionStatusTone.Caution,
            SessionStatusPrimaryAction.Connect,
        ];
        yield return [
            "owned Stopped and not connected",
            Input(hasOwnedTarget: true, ownedState: SessionState.Stopped),
            "Session stopped",
            SessionStatusTone.Neutral,
            SessionStatusPrimaryAction.None,
        ];
        yield return [
            "owned Unknown and not connected is state unknown, not No active session",
            Input(hasOwnedTarget: true, ownedState: SessionState.Unknown),
            "Session state unknown",
            SessionStatusTone.Caution,
            SessionStatusPrimaryAction.CheckState,
        ];
        yield return [
            "owned connected and ready",
            Input(connectedName: "PodWin session", connectedIsOwned: true, inventory: ContainerInventoryState.Ready, hasOwnedTarget: true, ownedState: SessionState.Running),
            "Connected · PodWin session",
            SessionStatusTone.Success,
            SessionStatusPrimaryAction.None,
        ];
        yield return [
            "external connected stays external regardless of owned Running",
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready, hasOwnedTarget: true, ownedState: SessionState.Running),
            "Connected · External QA",
            SessionStatusTone.Success,
            SessionStatusPrimaryAction.None,
        ];
        yield return [
            "external connected with stale inventory",
            Input(connectedName: externalName, inventory: ContainerInventoryState.Stale),
            "Connected · External QA (stale)",
            SessionStatusTone.Caution,
            SessionStatusPrimaryAction.None,
        ];
        yield return [
            "WSLc discovery failed",
            Input(discoveryFailed: true),
            "WSLc unavailable",
            SessionStatusTone.Critical,
            SessionStatusPrimaryAction.Discover,
        ];
        yield return [
            "no successful discovery yet",
            Input(hasSuccessfulDiscovery: false),
            "WSLc state unknown",
            SessionStatusTone.Neutral,
            SessionStatusPrimaryAction.Discover,
        ];
        yield return [
            "external session selected but not connected",
            Input(selectedSessionName: externalName),
            "Not connected",
            SessionStatusTone.Neutral,
            SessionStatusPrimaryAction.Connect,
        ];
        yield return [
            "nothing selected when owned sessions are unsupported",
            Input(ownedSessionsSupported: false),
            "No active session",
            SessionStatusTone.Neutral,
            SessionStatusPrimaryAction.Discover,
        ];
    }

    [Theory]
    [MemberData(nameof(StateTable))]
    public void CalculateMapsStateToSummary(
        string scenario,
        SessionStatusInput input,
        string expectedText,
        SessionStatusTone expectedTone,
        SessionStatusPrimaryAction expectedAction)
    {
        var summary = SessionStatusViewModel.Calculate(input, LocalizationTests.English);

        Assert.True(expectedText == summary.Text, $"{scenario}: text was '{summary.Text}'");
        Assert.True(expectedTone == summary.Tone, $"{scenario}: tone was {summary.Tone}");
        Assert.True(expectedAction == summary.PrimaryAction, $"{scenario}: action was {summary.PrimaryAction}");
    }

    [Fact]
    public void OwnedRunningWhileDisconnectedIsNeverReportedAsNotConnected()
    {
        var summary = SessionStatusViewModel.Calculate(
            Input(hasOwnedTarget: true, ownedState: SessionState.Running),
            LocalizationTests.English);

        Assert.NotEqual(LocalizationTests.English.GetString("ShellNotConnectedTitle"), summary.Text);
        Assert.NotEqual("Connected · PodWin session", summary.Text);
    }

    [Fact]
    public void ExternalConnectionIgnoresOwnedStateAndNeverShowsOwnedName()
    {
        var running = SessionStatusViewModel.Calculate(
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready, hasOwnedTarget: true, ownedState: SessionState.Running),
            LocalizationTests.English);
        var stopped = SessionStatusViewModel.Calculate(
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready, hasOwnedTarget: true, ownedState: SessionState.Stopped),
            LocalizationTests.English);

        Assert.Equal("Connected · External QA", running.Text);
        Assert.Equal(running.Text, stopped.Text);
    }

    [Fact]
    public void OwnedUnknownStateNeverYieldsNoActiveSession()
    {
        var summary = SessionStatusViewModel.Calculate(
            Input(hasOwnedTarget: true, ownedState: SessionState.Unknown),
            LocalizationTests.English);

        Assert.NotEqual(LocalizationTests.English.GetString("SessionStatusNone"), summary.Text);
    }

    [Fact]
    public void StartingOperationOverridesConnectionState()
    {
        var summary = SessionStatusViewModel.Calculate(
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready, operation: SessionStatusOperation.Starting),
            LocalizationTests.English);

        Assert.Equal(LocalizationTests.English.GetString("SessionStatusStarting"), summary.Text);
        Assert.Equal(SessionStatusTone.Neutral, summary.Tone);
    }

    private static SessionStatusInput Input(
        string? connectedName = null,
        bool connectedIsOwned = false,
        ContainerInventoryState inventory = ContainerInventoryState.Unknown,
        string? selectedSessionName = null,
        bool hasOwnedTarget = false,
        SessionState ownedState = SessionState.Unknown,
        SessionStatusOperation operation = SessionStatusOperation.None,
        bool ownedOutcomeUnknown = false,
        bool ownedFlowFailed = false,
        bool discoveryInProgress = false,
        bool discoveryFailed = false,
        bool runtimeReady = true,
        bool hasSuccessfulDiscovery = true,
        bool ownedSessionsSupported = true) =>
        new(
            connectedName,
            connectedIsOwned,
            inventory,
            selectedSessionName,
            hasOwnedTarget,
            ownedState,
            operation,
            ownedOutcomeUnknown,
            ownedFlowFailed,
            discoveryInProgress,
            discoveryFailed,
            runtimeReady,
            hasSuccessfulDiscovery,
            ownedSessionsSupported);
}
