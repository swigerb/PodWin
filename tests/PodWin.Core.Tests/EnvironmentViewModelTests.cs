using PodWin.Core;
using PodWin.Presentation;
using System.Globalization;

namespace PodWin.Core.Tests;

public sealed class EnvironmentViewModelTests
{
    [Fact]
    public void UnreadValuesAreExplicitlyUnknownAndNeverInventZeroUsage()
    {
        var model = NewModel();
        var values = new[]
        {
            model.WslVersion, model.ClientVersion, model.ManagerVersion, model.SessionsText,
            model.SessionState, model.ContainerCount, model.ImageCount, model.UsageStatus
        };

        Assert.Equal(
            ["Not reported", "Not read yet", "Not read yet",
                "Not read yet", "Not connected", "Not read yet", "Not read yet",
                "Unknown; live CPU, memory, network, and disk statistics are not available."],
            values);
        Assert.Equal("Not read by the current inventory.", model.VolumeStatus);
        Assert.Equal("Not read by the current inventory.", model.NetworkStatus);
        Assert.DoesNotContain("0 containers", string.Join(" ", values));
    }

    [Fact]
    public void DiscoveryDisplaysOnlyVersionsAndSessionsItActuallyRead()
    {
        var model = NewModel();
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", [new(4, "private-session")]));

        Assert.Equal(["3.0.4", "3.0.4", "private-session (ID 4)"],
            [model.ClientVersion, model.ManagerVersion, model.SessionsText]);
        Assert.Contains("no session is connected", model.StatusMessage);

        model.ApplyDiscovery(new RuntimeEnvironment("", "", []));
        Assert.Equal(["Not reported", "Not reported", "No external WSLc sessions found."],
            [model.ClientVersion, model.ManagerVersion, model.SessionsText]);
    }

    [Fact]
    public void ConnectedOwnedSessionDoesNotContradictAnEmptyExternalInventory()
    {
        var model = NewModel();
        var owner = new RuntimeSession(70, "PodWin");
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", [owner]));
        model.ApplyInventory(owner, new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);
        model.ApplySessionActions(Input(ConnectedSessionName: owner.Name), "Retry discovery",
            runtimeAvailable: true, owner);

        Assert.False(model.HasSessions);
        Assert.Empty(model.Sessions);
        Assert.Equal(
            "No external WSLc sessions found. PodWin's managed session is shown above.",
            model.SessionsText);
        Assert.True(model.IsDiscoverVisible);
        Assert.False(model.IsDiscoverEnabled);
        Assert.Equal("Retry discovery", model.DiscoveryActionLabel);
        Assert.Equal("Disconnect before re-running discovery", model.DiscoveryHelpText);
        Assert.DoesNotContain("No existing sessions", model.SessionsText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisconnectedDiscoveryStaysVisibleAndEnabledAsRetry()
    {
        var model = NewModel();
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", []));
        model.ApplySessionActions(Input(), "Retry discovery", runtimeAvailable: true, ownedTarget: null);

        Assert.Equal("No external WSLc sessions found.", model.SessionsText);
        Assert.True(model.IsDiscoverVisible);
        Assert.True(model.IsDiscoverEnabled);
        Assert.Equal("Retry discovery", model.DiscoveryActionLabel);
        Assert.False(model.IsDiscoveryHelpVisible);
        Assert.Null(model.DiscoveryHelpText);
    }

    [Fact]
    public void SuccessfulEmptyInventoryCanReportMeasuredZeroCounts()
    {
        var model = NewModel();
        model.ApplyInventory(new RuntimeSession(4, "private-session"), new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);

        Assert.Equal(["0 containers", "0 images"],
            [model.ContainerCount, model.ImageCount]);
        Assert.Equal("Connected to private-session", model.SessionState);
        Assert.Contains("live CPU, memory, network, and disk statistics are not available", model.UsageStatus);
    }

    [Fact]
    public void FailedDiscoveryAndInventoryRemainUnknownRatherThanEmptySuccess()
    {
        var model = NewModel();
        model.ApplyDiscovery(null, failed: true);
        model.ApplyInventory(null, null, ContainerInventoryState.Failed);

        Assert.All([model.ClientVersion, model.ManagerVersion, model.SessionsText, model.ContainerCount, model.ImageCount],
            value => Assert.Contains("Unknown", value));
        Assert.Contains("failed or was canceled", model.StatusMessage);
        Assert.Contains("Not connected", model.SessionState);
    }

    [Fact]
    public void UnsupportedArchitectureIsAnHonestUnavailableStateInsteadOfADiscoveryFailure()
    {
        var model = NewModel();

        model.ApplyDiscovery(null, failed: true, [PrerequisiteFailure.UnsupportedArchitecture]);
        model.ApplyInventory(null, null, ContainerInventoryState.Unknown);

        const string unavailable = "Unavailable (Arm64)";
        Assert.Equal(unavailable, model.WslVersion);
        Assert.Equal(unavailable, model.ClientVersion);
        Assert.Equal(unavailable, model.ManagerVersion);
        Assert.Equal(unavailable, model.SessionsText);
        Assert.Equal(unavailable, model.SessionState);
        Assert.Equal(unavailable, model.ContainerCount);
        Assert.Equal(unavailable, model.ImageCount);
        Assert.Equal(unavailable, model.VolumeStatus);
        Assert.Equal(unavailable, model.NetworkStatus);
        model.ApplySessionActions(Input(RuntimeReady: false, HasSuccessfulDiscovery: false),
            "Discover", runtimeAvailable: false, ownedTarget: null);
        Assert.True(model.IsDiscoverVisible);
        Assert.False(model.IsDiscoverEnabled);
        Assert.False(model.IsStatusVisible);
        Assert.DoesNotContain("failed", model.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StaleInventoryLabelsCountsAsLastKnownAndCurrentCountsUnknown()
    {
        var model = NewModel();
        var inventory = new Inventory([new("id", "web", "nginx", "running", "Up", "")], [], DateTimeOffset.UnixEpoch);
        model.ApplyInventory(new RuntimeSession(4, "private-session"), inventory, ContainerInventoryState.Stale);

        Assert.Contains("Last known: 1 container", model.ContainerCount);
        Assert.Contains("current count is unknown", model.ContainerCount);
        Assert.Contains("current counts are unknown", model.StatusMessage);
    }

    private static EnvironmentViewModel NewModel() => new(LocalizationTests.English);

    private static SessionStatusInput Input(
        string? ConnectedSessionName = null,
        bool RuntimeReady = true,
        bool HasSuccessfulDiscovery = true) =>
        new(
            ConnectedSessionName,
            ConnectedIsOwned: ConnectedSessionName is not null,
            Inventory: ContainerInventoryState.Ready,
            SelectedSessionName: null,
            HasOwnedTarget: true,
            OwnedState: SessionState.Running,
            OwnedOperation: SessionStatusOperation.None,
            OwnedOutcomeUnknown: false,
            OwnedFlowFailed: false,
            DiscoveryInProgress: false,
            DiscoveryFailed: false,
            RuntimeReady,
            HasSuccessfulDiscovery,
            OwnedSessionsSupported: true);

    [Fact]
    public void InitialAndFailedDiscoveryHaveNoMeasuredValues()
    {
        var model = NewModel();
        AssertFlags(model, false, false, false, false, false);

        model.ApplyDiscovery(null, failed: true);
        model.ApplyInventory(null, null, ContainerInventoryState.Failed);
        AssertFlags(model, false, false, false, false, false);
    }

    [Theory]
    [InlineData("1.0", "2.0", true, true)]
    [InlineData("1.0", "", true, false)]
    [InlineData(" ", "2.0", false, true)]
    public void MeasuredFlagsSeparateUnknownFromMeasuredValues(string client, string manager, bool clientMeasured, bool managerMeasured)
    {
        var model = NewModel();
        model.ApplyDiscovery(new RuntimeEnvironment(client, manager, []));

        AssertFlags(model, clientMeasured, managerMeasured, true, false, false);
    }

    [Theory]
    [InlineData(ContainerInventoryState.Ready, true)]
    [InlineData(ContainerInventoryState.Stale, false)]
    [InlineData(ContainerInventoryState.Loading, false)]
    public void InventoryIsMeasuredOnlyWhenReady(ContainerInventoryState state, bool measured)
    {
        var model = NewModel();
        model.ApplyInventory(new RuntimeSession(4, "private-session"), new Inventory([], [], DateTimeOffset.UnixEpoch), state);

        AssertFlags(model, false, false, false, true, measured);
        if (!measured)
            Assert.StartsWith("Last known", model.ContainerCount);
    }

    [Fact]
    public void MeasurementFlagsAndTextFollowReadyLoadingStaleReady()
    {
        var model = NewModel();
        var session = new RuntimeSession(4, "private-session");
        var inventory = new Inventory([new("id", "web", "nginx", "running", "Up", "")], [], DateTimeOffset.UnixEpoch);
        const string measuredText = "1 container";

        foreach (var (state, measured) in new[]
        {
            (ContainerInventoryState.Ready, true), (ContainerInventoryState.Loading, false),
            (ContainerInventoryState.Stale, false), (ContainerInventoryState.Ready, true)
        })
        {
            model.ApplyInventory(session, inventory, state);
            Assert.Equal(measured, model.IsInventoryMeasured);
            Assert.Equal(measured ? measuredText : $"Last known: {measuredText}. The current count is unknown.",
                model.ContainerCount);
        }
    }

    [Theory]
    [InlineData(0, "0 containers", "0 images")]
    [InlineData(1, "1 container", "1 image")]
    [InlineData(2, "2 containers", "2 images")]
    [InlineData(1000, "1,000 containers", "1,000 images")]
    public void ReadyCountsUsePluralizationAndThousandsSeparators(
        int count, string expectedContainers, string expectedImages)
    {
        var model = NewModel();
        var containers = Enumerable.Range(0, count)
            .Select(index => new ContainerSummary(index.ToString(CultureInfo.InvariantCulture),
                $"container-{index.ToString(CultureInfo.InvariantCulture)}", "image", "running", "Up", ""))
            .ToArray();
        var images = Enumerable.Range(0, count)
            .Select(index => new ImageSummary(index.ToString(CultureInfo.InvariantCulture),
                $"image-{index.ToString(CultureInfo.InvariantCulture)}", "latest", "1 KB"))
            .ToArray();

        model.ApplyInventory(new RuntimeSession(4, "private-session"),
            new Inventory(containers, images, DateTimeOffset.UnixEpoch), ContainerInventoryState.Ready);

        Assert.Equal(expectedContainers, model.ContainerCount);
        Assert.Equal(expectedImages, model.ImageCount);
    }

    [Fact]
    public void CopyDiagnosticsResultIsLocalizedAndVisible()
    {
        var model = NewModel();

        model.ReportDiagnosticsCopy(true);
        Assert.True(model.IsCopyDiagnosticsStatusVisible);
        Assert.Contains("excluded from clipboard history", model.CopyDiagnosticsStatus);

        model.ReportDiagnosticsCopy(false);
        Assert.Contains("could not be copied", model.CopyDiagnosticsStatus);
    }

    [Fact]
    public void ErrorBannerIsQuietAfterSuccessWarnsOnStaleOrFailureAndClearsOnRecovery()
    {
        var model = NewModel();
        var session = new RuntimeSession(4, "private-session");
        var inventory = new Inventory([], [], DateTimeOffset.UnixEpoch);

        model.ApplyDiscovery(new RuntimeEnvironment("1.0", "2.0", []));
        model.ApplyInventory(session, inventory, ContainerInventoryState.Ready);
        Assert.False(model.IsStatusVisible);

        model.ApplyInventory(session, inventory, ContainerInventoryState.Stale);
        Assert.True(model.IsStatusVisible);

        model.ApplyInventory(session, inventory, ContainerInventoryState.Ready);
        Assert.False(model.IsStatusVisible);

        model.ApplyDiscovery(null, failed: true);
        Assert.True(model.IsStatusVisible);

        model.ApplyDiscovery(new RuntimeEnvironment("1.0", "2.0", []));
        model.ApplyInventory(session, inventory, ContainerInventoryState.Ready);
        Assert.False(model.IsStatusVisible);
    }

    private static void AssertFlags(EnvironmentViewModel model, bool client, bool manager, bool sessions, bool state, bool inventory) =>
        Assert.Equal([client, manager, sessions, state, inventory],
            [model.IsClientVersionMeasured, model.IsManagerVersionMeasured, model.IsSessionListMeasured,
                model.IsSessionStateMeasured, model.IsInventoryMeasured]);
}
