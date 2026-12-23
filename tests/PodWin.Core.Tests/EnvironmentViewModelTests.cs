using PodWin.Core;
using PodWin.Presentation;
using System.Globalization;
using System.Xml.Linq;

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
    public void DisconnectReservesMetricLayoutWithoutExposingStaleText()
    {
        var model = NewModel();
        var session = new RuntimeSession(70, "PodWin");

        model.ApplyInventory(session, new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);
        Assert.Equal("Connected to PodWin", model.SessionStateLayoutText);
        Assert.Equal("0 containers", model.ContainerCountLayoutText);
        Assert.Equal("0 images", model.ImageCountLayoutText);

        model.ApplyInventory(null, null, ContainerInventoryState.Unknown);

        Assert.Equal("Not connected", model.SessionState);
        Assert.Equal("Not read yet", model.ContainerCount);
        Assert.Equal("Not read yet", model.ImageCount);
        Assert.Equal("Connected to PodWin", model.SessionStateLayoutText);
        Assert.Equal("0 containers", model.ContainerCountLayoutText);
        Assert.Equal("0 images", model.ImageCountLayoutText);

        var document = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml"));
        var ui = document.Root!.Name.Namespace;
        var slots = new[]
        {
            "ViewModel.SessionStateLayoutText",
            "ViewModel.ContainerCountLayoutText",
            "ViewModel.ImageCountLayoutText"
        };
        foreach (var binding in slots)
        {
            var slot = Assert.Single(document.Descendants(ui + "TextBlock"), element =>
                (string?)element.Attribute("Text") ==
                $"{{x:Bind {binding}, Mode=OneWay}}");
            Assert.Equal("{StaticResource EnvironmentMetricValueStyle}",
                (string?)slot.Attribute("Style"));
            Assert.Equal("0", (string?)slot.Attribute("Opacity"));
            Assert.Equal("Raw", (string?)slot.Attribute("AutomationProperties.AccessibilityView"));
        }
    }

    [Fact]
    public void ContentHeightReservationResetsWhenWidthChanges()
    {
        var guard = new EnvironmentContentHeightGuard();

        Assert.False(guard.TryGetReservedMinHeight(800, 600, connected: true, out _));
        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out var beforeResize));
        Assert.Equal(600, beforeResize);

        Assert.False(guard.TryGetReservedMinHeight(960, 600, connected: false, out _));
        Assert.False(guard.TryGetReservedMinHeight(960, 500, connected: false, out _));
    }

    [Fact]
    public void ContentHeightReservationUsesLatestConnectedHeightAcrossReconnect()
    {
        var guard = new EnvironmentContentHeightGuard();

        Assert.False(guard.TryGetReservedMinHeight(800, 600, connected: true, out var step1));
        Assert.Equal(0, step1);

        Assert.False(guard.TryGetReservedMinHeight(800, 700, connected: true, out var step2));
        Assert.Equal(0, step2);

        Assert.False(guard.TryGetReservedMinHeight(800, 560, connected: true, out var step3));
        Assert.Equal(0, step3);

        Assert.True(guard.TryGetReservedMinHeight(800, 500, connected: false, out var step4));
        Assert.Equal(560, step4);

        Assert.False(guard.TryGetReservedMinHeight(800, 580, connected: true, out var step5));
        Assert.Equal(0, step5);

        Assert.True(guard.TryGetReservedMinHeight(800, 500, connected: false, out var step6));
        Assert.Equal(580, step6);
    }

    [Fact]
    public void ContentHeightReservationCanBeClearedForTextScaleOrNavigation()
    {
        var guard = new EnvironmentContentHeightGuard();

        Assert.False(guard.TryGetReservedMinHeight(800, 600, connected: true, out _));
        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out _));

        guard.Reset();

        Assert.False(guard.TryGetReservedMinHeight(800, 420, connected: false, out _));
        Assert.False(guard.TryGetReservedMinHeight(800, 500, connected: true, out _));
        Assert.True(guard.TryGetReservedMinHeight(800, 450, connected: false, out var afterReconnect));
        Assert.Equal(500, afterReconnect);
    }

    [Fact]
    public void ContentHeightReservationSurvivesReconnectWithoutConnectedSizeChange()
    {
        var guard = new EnvironmentContentHeightGuard();

        Assert.False(guard.TryGetReservedMinHeight(800, 600, connected: true, out _));
        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out var firstDisconnect));
        Assert.Equal(600, firstDisconnect);

        // Reconnection clears the view's MinHeight without changing the guard's connected measurement.
        guard.OnSessionStateMeasured();

        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out var nextDisconnect));
        Assert.Equal(600, nextDisconnect);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContentHeightReservationRecordsGrowthAroundReconnectClear(bool sizeChangedFirst)
    {
        var guard = new EnvironmentContentHeightGuard();

        Assert.False(guard.TryGetReservedMinHeight(800, 600, connected: true, out _));
        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out _));

        if (sizeChangedFirst)
            Assert.False(guard.TryGetReservedMinHeight(800, 700, connected: true, out _));

        // The UI clears MinHeight here; that operation must not reset the guard.
        guard.OnSessionStateMeasured();

        if (!sizeChangedFirst)
            Assert.False(guard.TryGetReservedMinHeight(800, 700, connected: true, out _));

        Assert.True(guard.TryGetReservedMinHeight(800, 520, connected: false, out var reserved));
        Assert.Equal(700, reserved);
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

        const string unavailable = "Unavailable (unrecognized architecture)";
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
        bool HasSuccessfulDiscovery = true,
        SessionState OwnedState = SessionState.Running,
        SessionStatusOperation OwnedOperation = SessionStatusOperation.None) =>
        new(
            ConnectedSessionName,
            ConnectedIsOwned: ConnectedSessionName is not null,
            Inventory: ContainerInventoryState.Ready,
            SelectedSessionName: null,
            HasOwnedTarget: true,
            OwnedState,
            OwnedOperation,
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

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void Qualified304ObservationsProjectAllFiveActionsWithoutRuntimeCalls(RuntimeChannel channel)
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", channel,
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, channel));
        Assert.All(model.Capabilities, row =>
            Assert.Equal(EnvironmentCapabilityStatus.NotChecked, row.Summary.Status));

        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", []));
        model.ApplyNativeRuntime("3.0.4");

        Assert.Equal(5, model.Capabilities.Count);
        Assert.All(model.Capabilities.Where(row =>
                row.Summary.Action != EnvironmentCapabilityAction.OwnedImagePull),
            row => Assert.Equal(EnvironmentCapabilityStatus.Supported, row.Summary.Status));
        Assert.Equal(EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
            Capability(model, EnvironmentCapabilityAction.OwnedImagePull).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RediscoveryFailureClearsPreviouslySupportedCapabilities(bool failed)
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new("3.0.4", "3.0.4", []));
        Assert.Contains(model.Capabilities,
            row => row.Summary.Status == EnvironmentCapabilityStatus.Supported);

        model.ApplyDiscovery(failed ? null : new("", "", []), failed);

        Assert.All(model.Capabilities, row =>
            Assert.Equal(EnvironmentCapabilityStatus.NotChecked, row.Summary.Status));
    }

    [Theory]
    [InlineData(SessionState.Unknown, SessionStatusOperation.Starting)]
    [InlineData(SessionState.Stopped, SessionStatusOperation.None)]
    public void StartingOrStoppedConnectedOwnedSessionRequiresAConfirmedRunningOwner(
        SessionState ownerState, SessionStatusOperation operation)
    {
        var model = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        var owner = new RuntimeSession(70, "PodWin");
        model.ApplyDiscovery(new("3.0.4", "3.0.4", [owner]));
        model.ApplyNativeRuntime("3.0.4");
        model.ApplyInventory(owner, new Inventory([], [], DateTimeOffset.UnixEpoch),
            ContainerInventoryState.Ready);
        model.ApplySessionActions(
            Input(ConnectedSessionName: owner.Name, OwnedState: ownerState, OwnedOperation: operation),
            "Retry discovery", true, owner);

        Assert.Equal(EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
            Capability(model, EnvironmentCapabilityAction.OwnedImagePull).Status);
    }

    [Fact]
    public void InstalledRuntimeCapabilityUsesOnlyTheObservedNativeVersionForTheSandboxRow()
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(null, null, WslcSdk.PackageVersion, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct));

        model.ApplyDiscovery(new("3.0.5", "3.0.4", []));
        Assert.Equal(EnvironmentCapabilityStatus.NotChecked,
            Capability(model, EnvironmentCapabilityAction.AgentSandboxCreation).Status);

        model.ApplyNativeRuntime("3.0.5");
        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.AgentSandboxCreation).Status);
    }

    [Fact]
    public void UnknownArchitectureAndUnknownVersionsAreNeverPresentedAsSupported()
    {
        var arm64 = NewModel();
        arm64.ConfigureDiagnostics("1.2.3", RuntimeChannel.Store,
            new("3.0.5", "3.0.5", WslcSdk.PackageVersion, 26100, RuntimeArchitecture.Unknown, RuntimeChannel.Store));
        arm64.ApplyDiscovery(new("3.0.5", "3.0.5", []));
        Assert.All(arm64.Capabilities, row =>
            Assert.Equal(EnvironmentCapabilityStatus.NotQualified, row.Summary.Status));

        var unknown = NewModel();
        unknown.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        unknown.ApplyDiscovery(new("invalid", "", []));
        Assert.All(unknown.Capabilities, row =>
            Assert.NotEqual(EnvironmentCapabilityStatus.Supported, row.Summary.Status));
    }

    [Fact]
    public void Wslc305AdmitsReadsSandboxAndOrdinaryMutations()
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new("3.0.5", "3.0.5", []));
        model.ApplyNativeRuntime("3.0.5");

        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.DiscoveryInventory).Status);
        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.Logs).Status);
        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.OrdinaryContainerActions).Status);
        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.AgentSandboxCreation).Status);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void NewerClientVersionsProjectClientActionsAsSupported(RuntimeChannel channel)
    {
        foreach (var version in new[] { "3.0.6", "3.1.0" })
        {
            var model = NewModel();
            model.ConfigureDiagnostics("1.2.3", channel,
                new(version, version, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, channel));
            model.ApplyDiscovery(new(version, version, []));
            model.ApplyNativeRuntime(version);

            Assert.Equal(EnvironmentCapabilityStatus.Supported,
                Capability(model, EnvironmentCapabilityAction.DiscoveryInventory).Status);
            Assert.Equal(EnvironmentCapabilityStatus.Supported,
                Capability(model, EnvironmentCapabilityAction.OrdinaryContainerActions).Status);
        }

        var belowFloor = NewModel();
        belowFloor.ConfigureDiagnostics("1.2.3", channel,
            new("3.0.2", "3.0.2", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, channel));
        belowFloor.ApplyDiscovery(new("3.0.2", "3.0.2", []));
        belowFloor.ApplyNativeRuntime("3.0.2");
        Assert.All(belowFloor.Capabilities, row =>
            Assert.NotEqual(EnvironmentCapabilityStatus.Supported, row.Summary.Status));
    }

    [Theory]
    [InlineData("3.0.6", EnvironmentCapabilityStatus.Supported)]
    [InlineData("3.0.2", EnvironmentCapabilityStatus.NotQualified)]
    [InlineData("invalid", EnvironmentCapabilityStatus.NotChecked)]
    [InlineData("3.0.5-preview", EnvironmentCapabilityStatus.NotChecked)]
    public void AgentSandboxUsesTheReviewedSandboxClientGate(
        string clientVersion, EnvironmentCapabilityStatus expectedStatus)
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(clientVersion, "3.0.5", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new(clientVersion, "3.0.5", []));
        model.ApplyNativeRuntime("3.0.5");

        Assert.Equal(expectedStatus,
            Capability(model, EnvironmentCapabilityAction.AgentSandboxCreation).Status);
    }

    [Fact]
    public void CapabilityReasonsUseTypedHostAndVersionChecks()
    {
        var arm64 = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct));
        Assert.Equal(EnvironmentCapabilityReason.HostNotQualified,
            Capability(arm64, EnvironmentCapabilityAction.DiscoveryInventory).Reason);

        var oldWindows = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 22631, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        Assert.Equal(EnvironmentCapabilityReason.HostNotQualified,
            Capability(oldWindows, EnvironmentCapabilityAction.OrdinaryContainerActions).Reason);
        Assert.Equal(EnvironmentCapabilityReason.HostNotQualified,
            Capability(oldWindows, EnvironmentCapabilityAction.AgentSandboxCreation).Reason);

        var unreviewed = ProjectedModel(
            new("3.0.2", "3.0.2", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        Assert.Equal(EnvironmentCapabilityReason.VersionNotQualified,
            Capability(unreviewed, EnvironmentCapabilityAction.DiscoveryInventory).Reason);

        var missing = ProjectedModel(
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        Assert.Equal(EnvironmentCapabilityReason.RuntimeNotObserved,
            Capability(missing, EnvironmentCapabilityAction.DiscoveryInventory).Reason);
    }

    [Theory]
    [InlineData(26300)]
    [InlineData(28000)]
    [InlineData(28100)]
    public void Arm64ProjectsEveryEnvironmentCapabilityExactlyLikeX64(int build)
    {
        var arm64 = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, build, RuntimeArchitecture.Arm64, RuntimeChannel.Direct));
        var x64 = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, build, RuntimeArchitecture.X64, RuntimeChannel.Direct));

        Assert.Equal(
            x64.Capabilities.Select(row => (row.Summary.Status, row.Summary.Reason)),
            arm64.Capabilities.Select(row => (row.Summary.Status, row.Summary.Reason)));
        Assert.Contains(arm64.Capabilities, row => row.Summary.Status == EnvironmentCapabilityStatus.Supported);
        Assert.DoesNotContain(arm64.Capabilities,
            row => row.Summary.Reason == EnvironmentCapabilityReason.HostNotQualified);
    }

    [Theory]
    [InlineData(26100)]
    [InlineData(26200)]
    [InlineData(26300)]
    public void UnknownArchitectureProjectsEveryEnvironmentCapabilityAsHostNotQualified(int build)
    {
        var model = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, build, RuntimeArchitecture.Unknown, RuntimeChannel.Direct));

        Assert.All(model.Capabilities, row =>
        {
            Assert.Equal(EnvironmentCapabilityStatus.NotQualified, row.Summary.Status);
            Assert.Equal(EnvironmentCapabilityReason.HostNotQualified, row.Summary.Reason);
            Assert.StartsWith($"{row.ActionText}. Not qualified.", row.AutomationName,
                StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ExplicitlyUnknownSdkVersionRemainsUnknown()
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new("3.0.4", "3.0.4", null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new("3.0.4", "3.0.4", []));
        model.ApplyNativeRuntime("3.0.4");

        Assert.Equal(EnvironmentCapabilityStatus.NotChecked,
            Capability(model, EnvironmentCapabilityAction.OrdinaryContainerActions).Status);
    }

    [Fact]
    public void CapabilityAccessibleNamesIncludeStatus()
    {
        var model = ProjectedModel(
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));

        Assert.All(model.Capabilities, row =>
        {
            Assert.Contains(row.StatusText, row.AutomationName, StringComparison.Ordinal);
            Assert.StartsWith($"{row.ActionText}. {row.StatusText}.", row.AutomationName,
                StringComparison.Ordinal);
        });
    }

    [Fact]
    public void SwitchingAwayFromRunningOwnerInvalidatesOwnedAction()
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        var owner = new RuntimeSession(70, "PodWin");
        var external = new RuntimeSession(69, "external");
        model.ApplyDiscovery(new("3.0.4", "3.0.4", [owner, external]));
        model.ApplyNativeRuntime("3.0.4");
        model.ApplyInventory(owner, new Inventory([], [], DateTimeOffset.UnixEpoch), ContainerInventoryState.Ready);
        model.ApplySessionActions(
            Input(ConnectedSessionName: owner.Name), "Retry discovery", true, owner);
        Assert.Equal(EnvironmentCapabilityStatus.Supported,
            Capability(model, EnvironmentCapabilityAction.OwnedImagePull).Status);

        model.ApplyInventory(external, new Inventory([], [], DateTimeOffset.UnixEpoch), ContainerInventoryState.Ready);
        model.ApplySessionActions(
            Input(ConnectedSessionName: external.Name),
            "Retry discovery", true, owner);
        Assert.Equal(EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
            Capability(model, EnvironmentCapabilityAction.OwnedImagePull).Status);
    }

    [Fact]
    public void ReadingCapabilitiesAndDiagnosticsIsStableAcrossRepeatedCalls()
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", RuntimeChannel.Direct,
            new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.ApplyDiscovery(new("3.0.4", "3.0.4", []));
        var capabilities = model.Capabilities;
        var diagnostics = model.BuildDiagnosticsText();

        Assert.Same(capabilities, model.Capabilities);
        Assert.Equal(diagnostics, model.BuildDiagnosticsText());
    }

    [Fact]
    public void ViewModelHasNoRuntimeObservationSeamOrOpenHook()
    {
        var type = typeof(EnvironmentViewModel);
        Assert.All(type.GetFields(System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public),
            field => Assert.False(typeof(Delegate).IsAssignableFrom(field.FieldType)));
        Assert.DoesNotContain(type.GetConstructors(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public),
            constructor => constructor.GetParameters().Any(parameter =>
                typeof(Delegate).IsAssignableFrom(parameter.ParameterType)));
        Assert.Null(type.GetMethod("Open"));
    }

    private static EnvironmentViewModel ProjectedModel(RuntimeCapabilityContext context)
    {
        var model = NewModel();
        model.ConfigureDiagnostics("1.2.3", context.Channel, context);
        model.ApplyDiscovery(new(context.ClientVersion ?? "", context.InstalledRuntimeVersion ?? "", []));
        model.ApplyNativeRuntime(context.InstalledRuntimeVersion);
        return model;
    }

    private static EnvironmentCapabilitySummary Capability(
        EnvironmentViewModel model, EnvironmentCapabilityAction action) =>
        model.Capabilities.Single(row => row.Summary.Action == action).Summary;

    private static void AssertFlags(EnvironmentViewModel model, bool client, bool manager, bool sessions, bool state, bool inventory) =>
        Assert.Equal([client, manager, sessions, state, inventory],
            [model.IsClientVersionMeasured, model.IsManagerVersionMeasured, model.IsSessionListMeasured,
                model.IsSessionStateMeasured, model.IsInventoryMeasured]);
}
