using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NetworksViewModelTests
{
    private static readonly RuntimeCapabilityContext context = new(
        "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeSession target = new(51, "owned synthetic");

    [Theory]
    [InlineData(RuntimeAvailability.PrerequisitesBlocked)]
    [InlineData(RuntimeAvailability.UnavailableOnThisPc)]
    public void InventoryToolbarVisibilityFollowsConnectionAndRuntimeAvailability(
        RuntimeAvailability unavailable)
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader());

        Assert.False(model.IsInventoryToolbarVisible);
        model.UpdateAvailability();
        Assert.True(model.IsInventoryToolbarVisible);

        model.RuntimeAvailability = unavailable;
        Assert.False(model.IsInventoryToolbarVisible);
    }

    [Fact]
    public async Task ClearFiltersRestoresNetworkSnapshotWithoutRuntimeDispatch()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        model.SearchText = "missing";

        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.Equal("Clear filters", model.EmptyStateActionText);

        model.ClearFiltersCommand.Execute(null);

        Assert.Equal(1, source.Calls);
        Assert.Equal("", model.SearchText);
        Assert.Single(model.Items);
        Assert.False(model.IsEmptyStateActionVisible);

        source.OnRead = () => throw new IOException();
        await model.RefreshAsync(context, new Consent(true), default);
        model.SearchText = "still-missing";
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        source.OnRead = null;
        source.Rows = [];
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
    }

    [Fact]
    public async Task NavigationAndUnavailableOwnerNeverReadOrAskForConsent()
    {
        var source = new Reader { Target = null };
        var consent = new Consent(true);
        var model = new NetworksViewModel(LocalizationTests.English, source);
        model.UpdateAvailability();
        await model.RefreshAsync(context, consent, default);
        Assert.False(model.CanRead);
        Assert.Empty(model.Items);
        Assert.True(model.IsEmpty);
        Assert.False(model.HasInventory);
        Assert.Equal(EmptyStateActionKind.Connect, model.EmptyStateAction);
        Assert.True(model.IsEmptyStateActionVisible);
        Assert.Equal(0, consent.Calls);
        Assert.Equal(0, source.Calls);
        Assert.Contains("Connect a running PodWin session", model.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactTargetConsentPrecedesReadAndUnknownEvidenceIsVisible(bool accept)
    {
        var source = new Reader();
        var consent = new Consent(accept);
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.True(model.IsEmpty);
        Assert.Equal(0, source.Calls);
        await model.RefreshAsync(context, consent, default);
        Assert.Equal(target, consent.Target);
        Assert.Equal(accept ? 1 : 0, source.Calls);
        Assert.False(model.IsBusy);
        if (accept)
        {
            var row = Assert.Single(model.Items);
            Assert.Equal(("synthetic-network", "synthetic-network-id", "bridge / local"),
                (row.Name, row.Id, row.Kind));
            Assert.False(model.IsEmpty);
            Assert.Equal(NetworkInventoryState.Ready, model.State);
            Assert.Equal(EmptyStateActionKind.None, model.EmptyStateAction);
            Assert.Contains(nameof(model.IsEmpty), changes);
            var endpoint = Assert.Single(row.Endpoints);
            Assert.Equal(("fixture-container", "synthetic-container"), (endpoint.Name, endpoint.Id));
            Assert.StartsWith("Snapshot · 1 of 1 network · ", model.Status, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(model.Items);
            Assert.Equal(NetworkInventoryState.Canceled, model.State);
            Assert.Equal(EmptyStateActionKind.Read, model.EmptyStateAction);
        }
    }

    [Fact]
    public async Task RuntimeAndOwnerChangesFailClosedWithoutLeakingPayloads()
    {
        var source = new Reader();
        var consent = new Consent(true);
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context with { ClientVersion = "3.0.2" }, consent, default);
        Assert.Equal(0, consent.Calls);
        Assert.Equal(0, source.Calls);
        consent.OnConfirm = () => source.Target = new(52, "replacement");
        await model.RefreshAsync(context, consent, default);
        Assert.Equal(0, source.Calls);
        Assert.Empty(model.Items);
        source.Target = target;
        consent.OnConfirm = null;
        source.OnRead = () => throw new IOException("private runtime payload");
        await model.RefreshAsync(context, consent, default);
        Assert.Empty(model.Items);
        Assert.Contains("failed", model.Status);
        Assert.DoesNotContain("private runtime payload", model.Status);
        source.OnRead = () => source.Target = null;
        await model.RefreshAsync(context, consent, default);
        Assert.Empty(model.Items);
        Assert.False(model.CanRead);
    }

    [Fact]
    public async Task FailureAndCancellationClearPreviousRowsAndCannotBecomeEmptySuccess()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var consent = new Consent(true);
        await model.RefreshAsync(context, consent, default);
        Assert.Single(model.Items);
        source.OnRead = () => throw new FormatException("private runtime payload");
        await model.RefreshAsync(context, consent, default);
        Assert.Empty(model.Items);
        Assert.Contains("failed", model.Status);
        using var cancellation = new CancellationTokenSource();
        consent.OnConfirm = cancellation.Cancel;
        await model.RefreshAsync(context, consent, cancellation.Token);
        Assert.Empty(model.Items);
        Assert.Contains("canceled", model.Status);
        Assert.False(model.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilteredOutRefreshRestoresReadActionAfterDeclineOrFailure(bool failRead)
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        model.SearchText = "does-not-match";
        Assert.Empty(model.Items);
        Assert.Equal("Refresh", model.ReadActionText);
        var readActionTextChanges = new List<string>();
        var readActionNameChanges = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ReadActionText))
                readActionTextChanges.Add(model.ReadActionText);
            if (e.PropertyName == nameof(model.ReadActionName))
                readActionNameChanges.Add(model.ReadActionName);
        };

        if (failRead)
            source.OnRead = () => throw new IOException("private runtime payload");
        await model.RefreshAsync(context, new Consent(failRead), default);

        Assert.Empty(model.Items);
        Assert.False(model.HasInventory);
        Assert.Equal("Read networks", model.ReadActionText);
        Assert.Equal("Read networks of the PodWin session", model.ReadActionName);
        Assert.NotEmpty(readActionTextChanges);
        Assert.NotEmpty(readActionNameChanges);
        Assert.Equal("Read networks", readActionTextChanges[^1]);
        Assert.Equal("Read networks of the PodWin session", readActionNameChanges[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilteringBeforeFirstReadStillShowsRefreshAfterPopulatedRead(bool mutationPath)
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        if (mutationPath)
            model.SetSessionConnected(target);
        model.UpdateAvailability();
        model.SearchText = "does-not-match";
        Assert.Equal("Read networks", model.ReadActionText);
        var readActionTextChanges = new List<string>();
        var readActionNameChanges = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ReadActionText))
                readActionTextChanges.Add(model.ReadActionText);
            if (e.PropertyName == nameof(model.ReadActionName))
                readActionNameChanges.Add(model.ReadActionName);
        };

        if (mutationPath)
        {
            await model.RefreshAsync(
                context, new Consent(true),
                (_, _, _) => Task.FromResult(DeleteInventory()),
                default);
        }
        else
        {
            await model.RefreshAsync(context, new Consent(true), default);
        }

        Assert.True(model.HasInventory);
        Assert.Empty(model.Items);
        Assert.Equal("Refresh", model.ReadActionText);
        Assert.Equal("Refresh networks of the PodWin session", model.ReadActionName);
        Assert.NotEmpty(readActionTextChanges);
        Assert.NotEmpty(readActionNameChanges);
        Assert.Equal("Refresh", readActionTextChanges[^1]);
        Assert.Equal("Refresh networks of the PodWin session", readActionNameChanges[^1]);
        Assert.Equal(mutationPath ? 0 : 1, source.Calls);
    }

    [Fact]
    public async Task ConcurrentRefreshIsRejectedAndEmptyObservationsNeverClaimUnused()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consent = new Consent(true) { Pending = release.Task, OnConfirm = () => entered.SetResult() };
        var refresh = model.RefreshAsync(context, consent, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(model.IsBusy);
        Assert.False(model.CanRead);
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.Equal(0, source.Calls);
        release.SetResult(true);
        await refresh.WaitAsync(TimeSpan.FromSeconds(10));
        source.Rows = [];
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.Empty(model.Items);
        Assert.True(model.IsEmpty);
        Assert.True(model.HasInventory);
        Assert.Equal("Read networks", model.ReadActionText);
        Assert.Equal("Read networks of the PodWin session", model.ReadActionName);
        Assert.StartsWith("Snapshot · 0 of 0 networks · ", model.Status, StringComparison.Ordinal);
        source.Rows = [Detail()];
        source.Rows[0].Containers.Clear();
        await model.RefreshAsync(context, new Consent(true), default);
        var row = Assert.Single(model.Items);
        Assert.Empty(row.Endpoints);
        Assert.Equal("0 endpoints", row.EndpointsBadge);
    }

    [Fact]
    public void ExternalSessionWithoutOwnedTargetRequiresOwnedSessionAndOffersNoConnectAction()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => true);
        model.UpdateAvailability();

        Assert.Equal(NetworkInventoryState.ExternalSession, model.State);
        Assert.Equal("PodWin session required", model.EmptyStateTitle);
        Assert.False(model.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.OpenSessionControls, model.EmptyStateAction);
        Assert.Equal("Open session controls", model.EmptyStateActionText);
        Assert.True(model.IsEmptyStateActionVisible);
        Assert.False(model.CanRead);
    }

    [Fact]
    public void ExternalSessionOffersTheSwitchOnlyWhileTheShellOffersIt()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => true);
        model.UpdateAvailability();
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        model.IsSwitchOffered = true;

        Assert.Equal(EmptyStateActionKind.SwitchToPodWinSession, model.EmptyStateAction);
        Assert.Equal("Switch to PodWin session", model.EmptyStateActionText);
        Assert.True(model.IsEmptyStateActionVisible);
        Assert.Contains(nameof(NetworksViewModel.EmptyStateAction), changes);
        Assert.DoesNotContain("disconnect", model.EmptyStateSubtitle, StringComparison.OrdinalIgnoreCase);

        model.IsSwitchOffered = false;

        Assert.Equal(EmptyStateActionKind.OpenSessionControls, model.EmptyStateAction);
        Assert.Equal("Open session controls", model.EmptyStateActionText);
    }

    [Fact]
    public void ExternalSessionPromisesASwitchOnlyWhileTheSwitchIsOffered()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => true);
        model.UpdateAvailability();
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        model.IsSwitchOffered = true;
        Assert.Contains("keeps running when you switch to the PodWin session", model.EmptyStateSubtitle,
            StringComparison.Ordinal);
        Assert.Contains(nameof(NetworksViewModel.EmptyStateSubtitle), changes);

        // Only the session controls are offered, so the text sends the person there and promises nothing else.
        changes.Clear();
        model.IsSwitchOffered = false;
        Assert.Equal(
            "Network reads need a running PodWin session. Open the session controls in the title bar to see how to get one.",
            model.EmptyStateSubtitle);
        Assert.DoesNotContain("switch", model.EmptyStateSubtitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(nameof(NetworksViewModel.EmptyStateSubtitle), changes);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void WhileTheSwitchRunsTheEmptyStateWaitsAndOffersNoAction(bool connected, bool switchOffered)
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => connected);
        model.UpdateAvailability();
        model.IsSwitchOffered = switchOffered;
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        model.IsSwitching = true;

        Assert.Equal(EmptyStateActionKind.None, model.EmptyStateAction);
        Assert.False(model.IsEmptyStateActionVisible);
        Assert.False(model.IsConnectActionVisible);
        Assert.Equal("", model.EmptyStateActionText);
        Assert.Equal("PodWin is switching to its session. Network reads are available when it finishes.",
            model.EmptyStateSubtitle);
        foreach (var property in new[]
            {
                nameof(NetworksViewModel.EmptyStateAction), nameof(NetworksViewModel.EmptyStateSubtitle),
                nameof(NetworksViewModel.IsEmptyStateActionVisible), nameof(NetworksViewModel.EmptyStateActionText)
            })
            Assert.Contains(property, changes);

        model.IsSwitching = false;
        Assert.NotEqual(EmptyStateActionKind.None, model.EmptyStateAction);
        Assert.NotEqual("", model.EmptyStateActionText);
    }

    [Fact]
    public void ReadActionIsVisibleOnlyWithAnOwnedTarget()
    {
        var withoutTarget = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => true);
        withoutTarget.UpdateAvailability();
        Assert.False(withoutTarget.IsReadVisible);

        var withTarget = new NetworksViewModel(LocalizationTests.English, new Reader { Target = target }, () => true);
        withTarget.UpdateAvailability();
        Assert.True(withTarget.IsReadVisible);

        var noReader = new NetworksViewModel(LocalizationTests.English);
        Assert.False(noReader.IsReadVisible);
    }

    [Fact]
    public void ReadActionVisibilityFollowsTargetRemoval()
    {
        var source = new Reader { Target = target };
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        model.UpdateAvailability();
        Assert.True(model.IsReadVisible);

        source.Target = null;
        model.UpdateAvailability();
        Assert.False(model.IsReadVisible);
        Assert.Contains(nameof(model.IsReadVisible), changes);
    }

    [Fact]
    public void DisconnectedWithoutOwnedTargetOffersConnectAction()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => false);
        model.UpdateAvailability();

        Assert.Equal(NetworkInventoryState.NotConnected, model.State);
        Assert.Equal("Connect a WSLc session", model.EmptyStateTitle);
        Assert.True(model.IsConnectActionVisible);
    }

    [Fact]
    public void OpenSessionControlsAppearOnlyForExternalSessionAndNotifyOnTransition()
    {
        var connected = false;
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Target = null }, () => connected);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        model.UpdateAvailability();
        Assert.Equal(NetworkInventoryState.NotConnected, model.State);
        Assert.False(model.IsOpenSessionControlsVisible);
        Assert.Equal(EmptyStateActionKind.Connect, model.EmptyStateAction);

        connected = true;
        model.UpdateAvailability();
        Assert.Equal(NetworkInventoryState.ExternalSession, model.State);
        Assert.True(model.IsOpenSessionControlsVisible);
        Assert.Equal(EmptyStateActionKind.OpenSessionControls, model.EmptyStateAction);
        Assert.Contains(nameof(model.IsOpenSessionControlsVisible), changes);
        Assert.Contains(nameof(model.EmptyStateAction), changes);

        changes.Clear();
        connected = false;
        model.UpdateAvailability();
        Assert.False(model.IsOpenSessionControlsVisible);
        Assert.Equal(EmptyStateActionKind.Connect, model.EmptyStateAction);
        Assert.Contains(nameof(model.IsOpenSessionControlsVisible), changes);
    }

    [Fact]
    public async Task OpenSessionControlsStayHiddenForOwnedNotReadReadyAndFailedStates()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        model.UpdateAvailability();
        Assert.Equal(NetworkInventoryState.NotRead, model.State);
        Assert.False(model.IsOpenSessionControlsVisible);

        await model.RefreshAsync(context, new Consent(true), default);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.False(model.IsOpenSessionControlsVisible);

        source.OnRead = () => throw new IOException("private runtime payload");
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.False(model.IsOpenSessionControlsVisible);
    }

    [Fact]
    public void OwnedTargetNotReadShowsNotReadTitleWithoutConnectActionOrStatus()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader(), () => true);
        model.UpdateAvailability();

        Assert.Equal(NetworkInventoryState.NotRead, model.State);
        Assert.Equal("Networks not read yet", model.EmptyStateTitle);
        Assert.False(model.IsConnectActionVisible);
        Assert.False(model.IsStatusVisible);
        Assert.True(model.CanRead);
        Assert.Equal(EmptyStateActionKind.Read, model.EmptyStateAction);
        Assert.Equal("Read networks", model.EmptyStateActionText);
    }

    [Fact]
    public async Task ConfirmedReadWithZeroNetworksShowsNoNetworksFound()
    {
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Rows = [] }, () => true);
        model.UpdateAvailability();
        await model.RefreshAsync(context, new Consent(true), default);

        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.Equal("No networks found", model.EmptyStateTitle);
        Assert.True(model.IsEmpty);
        Assert.False(model.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.Read, model.EmptyStateAction);
    }

    [Fact]
    public async Task FilteringAndSortingUseTheObservedSnapshotWithoutReadingAgain()
    {
        var source = new Reader
        {
            Rows =
            [
                Network("id-alpha", "alpha", "overlay", "global", 4),
                Network("id-beta", "beta", "bridge", "local", 3),
                Network("id-gamma", "gamma", "host", "local", 2),
            ]
        };
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);

        Assert.True(model.HasInventory);
        Assert.Equal(["alpha", "beta", "gamma"], model.Items.Select(row => row.Name));
        foreach (var (query, expected) in new[]
        {
            ("ALPHA", "alpha"),
            ("bridge", "beta"),
            ("global", "alpha"),
            ("id-beta", "beta"),
        })
        {
            model.SearchText = query;
            Assert.Equal(expected, Assert.Single(model.Items).Name);
        }
        model.SearchText = "";
        model.SortIndex = 1;
        Assert.Equal(["gamma", "beta", "alpha"], model.Items.Select(row => row.Name));
        model.SortIndex = 2;
        Assert.Equal(["beta", "gamma", "alpha"], model.Items.Select(row => row.Name));
        model.SortIndex = 3;
        Assert.Equal(["alpha", "beta", "gamma"], model.Items.Select(row => row.Name));
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task FilteredRowsAreNotTreatableAsObservedEmptyOrCopyable()
    {
        var source = new Reader
        {
            Rows =
            [
                Network("id-alpha", "alpha", "bridge", "local", 0),
                Network("id-beta", "beta", "overlay", "global", 1),
            ]
        };
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        var hidden = model.Items.Single(row => row.Name == "beta");
        var clipboard = new RecordingClipboard();

        model.SearchText = "alpha";
        model.CopyId(hidden, clipboard);

        Assert.True(model.HasInventory);
        Assert.True(model.IsEmpty is false);
        Assert.Equal("alpha", Assert.Single(model.Items).Name);
        Assert.Equal("That network is no longer in the current list. No ID was copied; read networks again.",
            model.CopyStatus);
        Assert.Empty(clipboard.Writes);
        model.SearchText = "missing";
        Assert.True(model.IsEmpty);
        Assert.Equal("No matching networks", model.EmptyStateTitle);
        Assert.Equal("Change or clear the network filter.", model.EmptyStateSubtitle);
        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task HasInventoryOnlySurvivesSuccessfulReadsIncludingZeroRows()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        Assert.False(model.HasInventory);

        await model.RefreshAsync(context, new Consent(true), default);
        Assert.True(model.HasInventory);
        source.Rows = [];
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.True(model.HasInventory);
        source.OnRead = () => throw new IOException("private runtime payload");
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.False(model.HasInventory);
    }

    [Theory]
    [InlineData(NetworkInventoryState.NotConnected, true, true, EmptyStateActionKind.Connect)]
    [InlineData(NetworkInventoryState.ExternalSession, true, true, EmptyStateActionKind.OpenSessionControls)]
    [InlineData(NetworkInventoryState.NotRead, true, true, EmptyStateActionKind.Read)]
    [InlineData(NetworkInventoryState.NotRead, true, false, EmptyStateActionKind.None)]
    [InlineData(NetworkInventoryState.Confirming, true, true, EmptyStateActionKind.None)]
    [InlineData(NetworkInventoryState.Reading, true, true, EmptyStateActionKind.None)]
    [InlineData(NetworkInventoryState.Ready, true, true, EmptyStateActionKind.Read)]
    [InlineData(NetworkInventoryState.Ready, false, true, EmptyStateActionKind.None)]
    [InlineData(NetworkInventoryState.Canceled, true, true, EmptyStateActionKind.Read)]
    [InlineData(NetworkInventoryState.Failed, true, true, EmptyStateActionKind.Read)]
    public void EmptyStateActionFollowsEveryNetworkState(
        NetworkInventoryState state, bool isEmpty, bool canRead, EmptyStateActionKind expected) =>
        Assert.Equal(expected, NetworksViewModel.ResolveEmptyStateAction(state, isEmpty, canRead));

    [Fact]
    public void NetworksPageHasNoAvailabilityInfoBarAndKeepsReadyHeading()
    {
        var page = XElement.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", "NetworksPage.xaml"));

        Assert.DoesNotContain(page.Descendants(), e => e.Name.LocalName == "InfoBar");
        Assert.Contains(page.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "NetworksPageReady");
    }

    [Fact]
    public void ActualNetworkXamlLocalizesControlsAndKeepsMutationsDisabled()
    {
        var page = XElement.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", "NetworksPage.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var resources = XElement.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
        foreach (var control in page.Descendants().Where(e => e.Name.LocalName is "Button" or "ListView"))
        {
            var uid = (string)control.Attribute(xaml + "Uid")!;
            if (uid == "NetworksCopyId")
            {
                Assert.Equal("CopyId_Click", (string?)control.Attribute("Click"));
                Assert.Equal("{x:Bind CopyAccessibleName}", (string?)control.Attribute("AutomationProperties.Name"));
                Assert.Null(control.Attribute("IsEnabled"));
                Assert.False(string.IsNullOrWhiteSpace(resources["NetworksCopyId.Content"]));
                Assert.False(string.IsNullOrWhiteSpace(resources["NetworksCopyIdName"]));
                continue;
            }
            if (uid == "NetworksCreate")
            {
                // The one button that creates something. It is on only when the form may open (see NetworkCreateViewModelTests).
                Assert.Equal("{x:Bind ViewModel.CanCreate, Mode=OneWay}", (string?)control.Attribute("IsEnabled"));
                Assert.Equal("CreateNetwork_Click", (string?)control.Attribute("Click"));
                Assert.False(string.IsNullOrWhiteSpace(resources["NetworksCreate.AutomationProperties.Name"]));
                continue;
            }
            if (uid == "NetworksRowActions")
            {
                Assert.False(string.IsNullOrWhiteSpace(
                    resources["NetworksRowActions.AutomationProperties.Name"]));
                continue;
            }
            if (uid == "NetworksEndpointCopyId")
            {
                Assert.Equal("CopyEndpointId_Click", (string?)control.Attribute("Click"));
                Assert.Equal("{x:Bind CopyAccessibleName}",
                    (string?)control.Attribute("AutomationProperties.Name"));
                Assert.False(string.IsNullOrWhiteSpace(
                    resources["NetworksEndpointCopyId.AutomationProperties.Name"]));
                continue;
            }
            if (uid == "NetworksEndpointDisconnect")
            {
                // The name says which container and network. The button is on only for a container that PodWin can
                // disconnect, and only while the window is idle (see NetworkAttachmentViewModelTests).
                Assert.Equal("DisconnectEndpoint_Click", (string?)control.Attribute("Click"));
                Assert.Equal("{x:Bind DisconnectAccessibleName}", (string?)control.Attribute("AutomationProperties.Name"));
                Assert.Equal("{x:Bind local:NetworksPage.BothOn(CanDisconnect, Gate.IsClear), Mode=OneWay}",
                    (string?)control.Attribute("IsEnabled"));
                Assert.False(string.IsNullOrWhiteSpace(resources["NetworksEndpointDisconnect.Content"]));
                Assert.False(string.IsNullOrWhiteSpace(resources["NetworksEndpointDisconnectName"]));
                continue;
            }
            if (control.Name.LocalName == "Button" &&
                (string?)control.Attribute(xaml + "Name") == "NetworksRead")
            {
                Assert.Equal("{x:Bind ViewModel.ReadActionText, Mode=OneWay}",
                    (string?)control.Attribute("Content"));
                Assert.Equal("{x:Bind ViewModel.ReadActionName, Mode=OneWay}",
                    (string?)control.Attribute("AutomationProperties.Name"));
                continue;
            }
            Assert.False(string.IsNullOrWhiteSpace(resources[uid + ".AutomationProperties.Name"]));
            if (uid is "NetworksRead" or "NetworksOpenSessionControls" || control.Name.LocalName != "Button")
                continue;
            Assert.Equal("False", (string?)control.Attribute("IsEnabled"));
        }
        Assert.DoesNotContain(page.Descendants(), e =>
            (string?)e.Attribute(xaml + "Uid") == "NetworksOpenSessionControls");
        Assert.False(string.IsNullOrWhiteSpace(resources["NetworksOpenSessionControls.Content"]));
        Assert.False(string.IsNullOrWhiteSpace(resources["NetworksOpenSessionControls.AutomationProperties.Name"]));
        Assert.Contains(page.Descendants(), e => LiveRegionSource.Announces(e) == "Polite");
        Assert.Contains("running PodWin session", resources["NetworksOwnerRequired"]);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonForBuiltInNetwork()
    {
        var row = await DeleteRowAsync(name: "bridge");

        Assert.False(row.CanDelete);
        Assert.Equal("Delete is unavailable because built-in networks cannot be deleted.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonForAttachedNetwork()
    {
        var row = await DeleteRowAsync(attached: 2);

        Assert.False(row.CanDelete);
        Assert.Equal("Delete is unavailable because 2 container(s) are attached to this network.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonWhenAttachmentsAreUnknown()
    {
        var row = await DeleteRowAsync(attached: null);

        Assert.False(row.CanDelete);
        Assert.Equal("Delete is unavailable because network attachment state could not be verified.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonWhenCapabilityIsUnavailable()
    {
        var row = await DeleteRowAsync(capabilities: context with { ClientVersion = "3.0.2" });

        Assert.False(row.CanDelete);
        Assert.Equal("Delete is unavailable for the current device or WSLc capability.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteIsAvailableOnArm64LikeX64()
    {
        var arm64 = await DeleteRowAsync(
            capabilities: context with { Architecture = RuntimeArchitecture.Arm64 });
        var x64 = await DeleteRowAsync(capabilities: context);

        Assert.True(arm64.CanDelete);
        Assert.Equal(x64.CanDelete, arm64.CanDelete);
        Assert.Equal(x64.DeleteUnavailableReason, arm64.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonWhenTheArchitectureIsUnrecognized()
    {
        var row = await DeleteRowAsync(
            capabilities: context with { Architecture = RuntimeArchitecture.Unknown });

        Assert.False(row.CanDelete);
        Assert.Equal("Delete is unavailable for the current device or WSLc capability.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteDisabledWithExactReasonWhenDisconnected()
    {
        var (model, row) = await DeleteModelAsync(connected: false);

        Assert.False(model.CanDelete(row));
        Assert.Equal("Connect to the exact session before deleting this network.",
            row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DeleteEnabledForDetachedUserNetworkOnCapableContext()
    {
        var (model, row) = await DeleteModelAsync();

        Assert.True(model.CanDelete(row));
        Assert.Equal("", row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task RefreshThroughNetworkInventoryReaderEnablesDelete()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        model.SetSessionConnected(target);
        model.UpdateAvailability();

        await model.RefreshAsync(
            context, new Consent(true),
            (_, _, _) => Task.FromResult(DeleteInventory()),
            default);

        var row = Assert.Single(model.Items);
        Assert.True(row.CanDelete);
        Assert.True(model.CanDelete(row));
        Assert.Equal("", row.DeleteUnavailableReason);
        Assert.Equal(0, source.Calls);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
    }

    [Fact]
    public async Task NetworkInventoryReaderFailureClearsDeleteAuthority()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        model.SetSessionConnected(target);
        model.UpdateAvailability();
        await model.RefreshAsync(
            context, new Consent(true),
            (_, _, _) => Task.FromResult(DeleteInventory()),
            default);
        var staleRow = Assert.Single(model.Items);

        await model.RefreshAsync(
            context, new Consent(true),
            (_, _, _) => throw new IOException("private mutation inventory failure"),
            default);

        Assert.Empty(model.Items);
        Assert.False(model.CanDelete(staleRow));
        Assert.False(model.HasInventory);
        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.Equal(
            "Network read failed or is unavailable. No current network inventory is available; " +
            "confirm the owner state and runtime capabilities before retrying.",
            model.Status);
        Assert.DoesNotContain("private mutation inventory failure", model.Status);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task ConsentNamesNetworkShortIdDriverAndExactSession()
    {
        var (model, row) = await DeleteModelAsync();
        ConsentContent? shown = null;

        await model.DeleteAsync(
            row, (content, _) =>
            {
                shown = content;
                return Task.FromResult(false);
            },
            (_, _, _) => throw new InvalidOperationException("Mutation must not run."),
            _ => throw new InvalidOperationException("Refresh must not run."),
            context, default);

        var content = Assert.IsType<ConsentContent>(shown);
        Assert.Equal("Delete network prod-net?", content.Title);
        Assert.Contains(content.Fields, field => field.Label == "Network" && field.Value == "prod-net");
        Assert.Contains(content.Fields, field => field.Label == "Short ID" && field.Value == longId[..12]);
        Assert.Contains(content.Fields, field => field.Label == "Driver" && field.Value == "bridge");
        Assert.Contains(content.Fields, field => field.Label == "Session" && field.Value == target.Name);
        Assert.Equal("Delete network prod-net (" + longId[..12] +
            ")? This permanently removes it from the exact session and cannot be undone.",
            content.Explanation);
        Assert.Equal("Delete network", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Fact]
    public async Task DecliningNetworkDeleteRecordsNoMutation()
    {
        var (model, row) = await DeleteModelAsync();
        var mutations = 0;

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(false),
            (_, _, _) =>
            {
                mutations++;
                return Task.FromResult(new NetworkMutationExecutionResult(
                    NetworkMutationStatus.Succeeded, false, ""));
            },
            _ => throw new InvalidOperationException("Refresh must not run."),
            context, default);

        Assert.False(deleted);
        Assert.Equal(0, mutations);
    }

    [Theory]
    [InlineData(NetworkMutationStatus.Failed, OutcomeSeverity.Error, "Network not deleted")]
    [InlineData(NetworkMutationStatus.Unknown, OutcomeSeverity.Warning, "Result unknown")]
    public async Task NetworkDeleteFailureOutcomesRemainHonest(
        NetworkMutationStatus result, OutcomeSeverity severity, string title)
    {
        var (model, row) = await DeleteModelAsync();
        var reads = 0;

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(result, false, "")),
            _ =>
            {
                reads++;
                return Task.FromResult(DeleteInventory());
            },
            context, default);

        Assert.False(deleted);
        Assert.Equal(1, reads);
        Assert.Equal(severity, model.Outcome.Severity);
        Assert.Equal(title, model.Outcome.Title);
    }

    [Theory]
    [InlineData(CommandNotStartedReason.Connection,
        "PodWin ran no command, because the connection to the session changed. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Session,
        "PodWin ran no command, because the session changed or is gone. Nothing was changed. Choose Discover and connect to the exact session again.")]
    [InlineData(CommandNotStartedReason.Requirements,
        "PodWin ran no command, because this PC or WSLc no longer meets a requirement. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Unchecked,
        "PodWin ran no command, because it couldn't check the session first. Nothing was changed.")]
    public async Task ACheckThatStopsTheDeleteBeforeItsCommandSaysThatNothingRanAndWhyAndReadsNothing(
        CommandNotStartedReason reason, string message)
    {
        var (model, row) = await DeleteModelAsync();
        var reads = 0;

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => throw new CommandNotStartedException(reason, new IOException()),
            _ =>
            {
                reads++;
                return Task.FromResult(DeleteInventory());
            },
            context, default);

        Assert.False(deleted);
        Assert.Equal(0, reads);
        Assert.Equal(new(OutcomeSeverity.Informational, "Network not deleted", message, false), model.Outcome.Current);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.Equal("prod-net", Assert.Single(model.Items).Name);
    }

    [Fact]
    public async Task NetworkDeleteExecutorExceptionLeavesOutcomeUnknownAfterRefresh()
    {
        var (model, row) = await DeleteModelAsync();
        var reads = 0;

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => throw new InvalidOperationException("executor failed"),
            _ =>
            {
                reads++;
                return Task.FromResult(DeleteInventory());
            },
            context, default);

        Assert.False(deleted);
        Assert.Equal(1, reads);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.DoesNotContain("executor failed", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulNetworkDeleteRereadsInventory()
    {
        var (model, row) = await DeleteModelAsync();
        var reads = 0;

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(
                NetworkMutationStatus.Succeeded, false, "")),
            _ =>
            {
                reads++;
                return Task.FromResult(new NetworkMutationInventory(target, []));
            },
            context, default);

        Assert.True(deleted);
        Assert.Equal(1, reads);
        Assert.Empty(model.Items);
        Assert.Equal(new(OutcomeSeverity.Success, "Network deleted", "Inventory refreshed.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task SuccessfulNetworkDeleteWithFailedRefreshNamesBothResults()
    {
        var (model, row) = await DeleteModelAsync();

        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(
                NetworkMutationStatus.Succeeded, false, "")),
            _ => throw new IOException("refresh failed"),
            context, default);

        Assert.False(deleted);
        var warning = new OutcomePresentation(OutcomeSeverity.Warning, "Network deleted. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true);
        Assert.Equal(warning, model.Outcome.Current);

        // Refresh inventory can fail again, and people who listen need to hear that it did.
        var announced = 0;
        model.Outcome.OpenResultChanged += (_, _) => announced++;
        await model.RefreshAsync(context, new Consent(true), (_, _, _) => throw new IOException("refresh failed"), default);
        Assert.Equal(1, announced);
        Assert.Equal(warning, model.Outcome.Current);

        await model.RefreshAsync(context, new Consent(true), (_, _, _) => Task.FromResult(DeleteInventory()), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Network deleted", "Inventory refreshed.", false), model.Outcome.Current);
        Assert.Equal(2, announced);
    }

    [Fact]
    public async Task AReadOfAnotherSessionDoesNotConfirmAResultOfTheFirst()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        model.SetSessionConnected(target);
        model.UpdateAvailability();
        model.Apply(DeleteInventory(), context);
        var row = Assert.Single(model.Items);

        // WSLc doesn't answer and the list can't be read, so nobody knows what happened to the network.
        var deleted = await model.DeleteAsync(
            row, (_, _) => Task.FromResult(true),
            (_, _, _) => throw new InvalidOperationException("executor failed"),
            _ => throw new IOException("refresh failed"),
            context, default);
        Assert.False(deleted);
        Assert.Equal("Result unknown", model.Outcome.Title);

        // The person disconnects, and PodWin's session is replaced by a new one with the same name.
        var replacement = new RuntimeSession(target.Id + 1, target.Name);
        model.SetSessionConnected(null);
        source.Target = replacement;
        source.ExpectedTarget = replacement;
        model.UpdateAvailability();
        var unknown = model.Outcome.Current;
        Assert.True(model.Outcome.OffersRefresh);

        // Its list says nothing about the network that was deleted in the first session.
        await model.RefreshAsync(context, new Consent(true), default);
        Assert.Equal(NetworkInventoryState.Ready, model.State);
        Assert.Equal(unknown, model.Outcome.Current);

        // The first session's own list does.
        source.Target = target;
        source.ExpectedTarget = target;
        model.SetSessionConnected(target);
        model.UpdateAvailability();
        await model.RefreshAsync(context, new Consent(true), (_, _, _) => Task.FromResult(DeleteInventory()), default);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.False(model.Outcome.OffersRefresh);
        Assert.EndsWith("Inventory refreshed.", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionChangeBetweenConfirmAndDispatchRecordsNoMutation()
    {
        var (model, row) = await DeleteModelAsync();
        var mutations = 0;

        var deleted = await model.DeleteAsync(
            row,
            (_, _) =>
            {
                model.SetSessionConnected(new(52, "replacement"));
                return Task.FromResult(true);
            },
            (_, _, _) =>
            {
                mutations++;
                return Task.FromResult(new NetworkMutationExecutionResult(
                    NetworkMutationStatus.Succeeded, false, ""));
            },
            _ => Task.FromResult(DeleteInventory()),
            context, default);

        Assert.False(deleted);
        Assert.Equal(0, mutations);
        Assert.Equal("Connect to the exact session before deleting this network.",
            model.DeleteStatus);
    }

    private static readonly string longId = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    private static async Task<NetworkListItem> DeleteRowAsync(
        string name = "prod-net",
        int? attached = 0,
        RuntimeCapabilityContext? capabilities = null)
    {
        var (_, row) = await DeleteModelAsync(name, attached, true, capabilities);
        return row;
    }

    private static Task<(NetworksViewModel Model, NetworkListItem Row)> DeleteModelAsync(
        string name = "prod-net",
        int? attached = 0,
        bool connected = true,
        RuntimeCapabilityContext? capabilities = null)
    {
        var model = new NetworksViewModel(
            LocalizationTests.English, new Reader(), () => connected);
        model.SetSessionConnected(connected ? target : null);
        model.UpdateAvailability();
        var capability = capabilities ?? context;
        model.Apply(DeleteInventory(name, attached), capability);
        return Task.FromResult((model, Assert.Single(model.Items)));
    }

    private static NetworkMutationInventory DeleteInventory(
        string name = "prod-net", int? attached = 0) =>
        new(target, [new(WithId(longId, name), attached)]);

    [Fact]
    public async Task CopyIdWritesOnlyTheFullIdPrivatelyWithoutReadingRuntime()
    {
        var source = new Reader { Rows = [WithId(longId, "prod-net")] };
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        var row = Assert.Single(model.Items);
        var clipboard = new RecordingClipboard();

        model.CopyId(row, clipboard);

        Assert.Equal((longId, ClipboardWriteOptions.Private), Assert.Single(clipboard.Writes));
        Assert.Equal(1, source.Calls);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("NetworksCopyIdCopied"), "prod-net"), model.CopyStatus);
        Assert.DoesNotContain(longId, model.CopyStatus);
    }

    [Fact]
    public async Task StaleRowsAndClearedFeedbackNeverWriteOrReportSuccess()
    {
        var source = new Reader { Rows = [WithId(longId, "old-net")] };
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var consent = new Consent(true);
        await model.RefreshAsync(context, consent, default);
        var oldRow = Assert.Single(model.Items);
        var clipboard = new RecordingClipboard();
        model.CopyId(oldRow, clipboard);
        Assert.True(model.IsCopyStatusVisible);

        source.Rows = [WithId(longId[..12] + new string('f', 52), "new-net")];
        await model.RefreshAsync(context, consent, default);
        Assert.Equal("", model.CopyStatus);
        model.CopyId(oldRow, clipboard);

        Assert.Single(clipboard.Writes);
        Assert.Equal(LocalizationTests.English.GetString("NetworksCopyIdStale"), model.CopyStatus);
        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task ClipboardRejectionOrExceptionReportsFailureWithoutFullId()
    {
        var source = new Reader { Rows = [WithId(longId, "net")] };
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        var row = Assert.Single(model.Items);
        var failed = LocalizationTests.English.GetString("NetworksCopyIdFailed");

        model.CopyId(row, new RecordingClipboard { Accept = false });
        Assert.Equal(failed, model.CopyStatus);
        model.CopyId(row, new RecordingClipboard { Throw = new UnauthorizedAccessException("clipboard busy") });
        Assert.Equal(failed, model.CopyStatus);
        Assert.DoesNotContain(longId, model.CopyStatus);
    }

    [Fact]
    public async Task ReadActionCaptionAndEndpointIdentityFollowSnapshotState()
    {
        var captured = new DateTimeOffset(2026, 6, 7, 18, 5, 0, TimeSpan.Zero);
        var source = new Reader
        {
            Rows = [WithId("network-id-a", "alpha"), WithId("network-id-b", "beta")]
        };
        var model = new NetworksViewModel(LocalizationTests.English, source, utcNow: () => captured);

        Assert.Equal("Read networks", model.ReadActionText);
        await model.RefreshAsync(context, new Consent(true), default);

        var expectedTime = captured.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        Assert.Equal("Refresh", model.ReadActionText);
        Assert.Equal($"Snapshot · 2 of 2 networks · {expectedTime}", model.Status);
        model.SearchText = "alpha";
        Assert.Equal($"Snapshot · 1 of 2 networks · {expectedTime}", model.Status);
        model.SearchText = "";
        var endpoint = model.Items.Single(row => row.Name == "alpha").Endpoints.Single();
        Assert.Equal(12, endpoint.ShortId.Length);
        Assert.Equal(endpoint.Id[..12], endpoint.ShortId);
        Assert.Contains(endpoint.Id, endpoint.FullIdAccessibleName, StringComparison.Ordinal);
        Assert.Contains(endpoint.Id, endpoint.CopyAccessibleName, StringComparison.Ordinal);
        Assert.Contains(endpoint.Id, endpoint.ViewContainerAccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EndpointCopyWritesTheFullContainerIdWithoutRuntimeDispatch()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        var endpoint = Assert.Single(Assert.Single(model.Items).Endpoints);
        var clipboard = new RecordingClipboard();

        model.CopyEndpointId(endpoint, clipboard);

        Assert.Equal(("synthetic-container", ClipboardWriteOptions.Private), Assert.Single(clipboard.Writes));
        Assert.Equal(1, source.Calls);
        Assert.Contains("fixture-container", model.CopyStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-container", model.CopyStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleEndpointCopyWritesNothingAndReportsTheEndpointGuard()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        await model.RefreshAsync(context, new Consent(true), default);
        var stale = Assert.Single(Assert.Single(model.Items).Endpoints);
        source.Rows = [Network("replacement-network", "replacement", "bridge", "local", 1)];
        await model.RefreshAsync(context, new Consent(true), default);
        var clipboard = new RecordingClipboard();

        model.CopyEndpointId(stale, clipboard);

        Assert.Empty(clipboard.Writes);
        Assert.Equal(LocalizationTests.English.GetString("NetworksEndpointCopyIdStale"), model.CopyStatus);
    }

    [Fact]
    public async Task EndpointNavigationUsesMemorySnapshotAndDispatchesNoRuntimeCall()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var targetContainer = new ContainerSummary(
            "synthetic-container", "fixture-container", "example:latest", "running", "Up", "");
        model.UpdateContainerInventory([targetContainer]);
        await model.RefreshAsync(context, new Consent(true), default);
        var endpoint = Assert.Single(Assert.Single(model.Items).Endpoints);
        ContainerSummary? shown = null;

        var navigated = model.ViewEndpointInContainers(endpoint, container => shown = container);

        Assert.True(navigated);
        Assert.Same(targetContainer, shown);
        Assert.Same(targetContainer, model.ResolveEndpointContainer(endpoint));
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task MissingEndpointContainerDisablesNavigationAndNeverReads()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        model.UpdateContainerInventory([]);
        await model.RefreshAsync(context, new Consent(true), default);
        var endpoint = Assert.Single(Assert.Single(model.Items).Endpoints);
        var navigationCalls = 0;

        var navigated = model.ViewEndpointInContainers(endpoint, _ => navigationCalls++);

        Assert.False(endpoint.CanViewContainer);
        Assert.False(navigated);
        Assert.Equal(0, navigationCalls);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task DuplicateEndpointContainerIdsDisableNavigationAndNeverChooseArbitrarily()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source);
        var duplicate = new ContainerSummary(
            "synthetic-container", "fixture-container", "example:latest", "running", "Up", "");
        model.UpdateContainerInventory([duplicate, duplicate with { Name = "second-container" }]);
        await model.RefreshAsync(context, new Consent(true), default);
        var endpoint = Assert.Single(Assert.Single(model.Items).Endpoints);
        var navigationCalls = 0;

        var navigated = model.ViewEndpointInContainers(endpoint, _ => navigationCalls++);

        Assert.Null(model.ResolveEndpointContainer(endpoint));
        Assert.False(endpoint.CanViewContainer);
        Assert.False(navigated);
        Assert.Equal(0, navigationCalls);
        Assert.Equal(1, source.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task EndpointBadgeCountsObservedEndpointsOnly(int observed)
    {
        var inspect = WithId(longId, "net");
        inspect.Containers.Clear();
        for (var i = 0; i < observed; i++)
            inspect.Containers[$"c{i}"] = new NetworkContainer
            {
                Name = $"c{i}", EndpointID = $"e{i}", MacAddress = "", IPv4Address = "", IPv6Address = ""
            };
        var model = new NetworksViewModel(LocalizationTests.English, new Reader { Rows = [inspect] });
        await model.RefreshAsync(context, new Consent(true), default);

        var row = Assert.Single(model.Items);
        var key = observed switch
        {
            0 => "NetworksEndpointCountZero",
            1 => "NetworksEndpointCountSingular",
            _ => "NetworksEndpointCountPlural"
        };
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, LocalizationTests.English.GetString(key), observed),
            row.EndpointsBadge);
        Assert.StartsWith(row.EndpointsBadge, row.EndpointsAccessibleName, StringComparison.Ordinal);
        Assert.Contains("on network net", row.EndpointsAccessibleName, StringComparison.Ordinal);
        Assert.Equal("Endpoints observed on net", row.EndpointsTitle);
        Assert.Equal(LocalizationTests.English.GetString("NetworksEndpointsHelp"), row.EndpointsHelp);
        Assert.DoesNotContain("fixture", row.EndpointsHelp, StringComparison.Ordinal);
        Assert.Equal(observed > 0, row.HasEndpoints);
        Assert.Equal(observed == 0, row.HasNoEndpoints);
        Assert.Equal(observed, row.Endpoints.Count);
        for (var index = 0; index < observed; index++)
        {
            var endpoint = row.Endpoints[index];
            Assert.Equal(($"c{index}", $"c{index}"), (endpoint.Name, endpoint.Id));
            Assert.Equal($"c{index}", endpoint.ShortId);
        }
        Assert.Equal(LocalizationTests.English.GetString("NetworksEndpointsNone"), row.EndpointsNone);
    }

    [Fact]
    public async Task RowsSharingTheShortIdPrefixKeepDistinctCopyTargets()
    {
        string[] ids = [longId, longId[..12] + new string('f', 52), longId[..12] + new string('e', 52)];
        var model = new NetworksViewModel(LocalizationTests.English,
            new Reader { Rows = ids.Select(id => WithId(id, "n-" + id[^4..])).ToArray() });
        await model.RefreshAsync(context, new Consent(true), default);

        Assert.Equal(3, model.Items.Count);
        Assert.All(model.Items, item => Assert.Equal(longId[..12], item.ShortId));
        Assert.Equal(3, model.Items.Select(item => item.CopyAutomationId).Distinct().Count());
        Assert.Equal(3, model.Items.Select(item => item.EndpointsAutomationId).Distinct().Count());
        Assert.All(model.Items, item => Assert.StartsWith("NetworkEndpoints_", item.EndpointsAutomationId));
        // Each row's two controls share one collision-free suffix, so they stay paired.
        Assert.All(model.Items, item =>
        {
            Assert.StartsWith("NetworkCopyId_", item.CopyAutomationId, StringComparison.Ordinal);
            Assert.Equal(item.CopyAutomationId["NetworkCopyId_".Length..],
                item.EndpointsAutomationId["NetworkEndpoints_".Length..]);
        });
        var clipboard = new RecordingClipboard();
        foreach (var item in model.Items)
            model.CopyId(item, clipboard);
        Assert.Equal(ids.Order(StringComparer.Ordinal),
            clipboard.Writes.Select(write => write.Text).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EndpointAutomationIdsUseExactNetworkAndCollisionSafeContainerSegments()
    {
        var firstNetworkId = longId;
        var secondNetworkId = longId[..12] + new string('f', 52);
        var firstEndpointId = "aaaaaaaaaaaa111111111111";
        var secondEndpointId = "bbbbbbbbbbbb111111111111";
        var secondEndpointCollision = "bbbbbbbbbbbb222222222222";
        var first = Network(firstNetworkId, "alpha", "bridge", "local", 0);
        first.Containers[firstEndpointId] = new NetworkContainer
        {
            Name = "first-container", EndpointID = "", MacAddress = "", IPv4Address = "", IPv6Address = ""
        };
        var second = Network(secondNetworkId, "beta", "bridge", "local", 0);
        second.Containers[secondEndpointId] = new NetworkContainer
        {
            Name = "second-container", EndpointID = "", MacAddress = "", IPv4Address = "", IPv6Address = ""
        };
        second.Containers[secondEndpointCollision] = new NetworkContainer
        {
            Name = "second-collision", EndpointID = "", MacAddress = "", IPv4Address = "", IPv6Address = ""
        };
        var model = new NetworksViewModel(
            LocalizationTests.English, new Reader { Rows = [first, second] });

        await model.RefreshAsync(context, new Consent(true), default);

        var alphaEndpoint = Assert.Single(model.Items.Single(row => row.Name == "alpha").Endpoints);
        Assert.Equal("NetworkEndpointCopyId_0123456789ab_aaaaaaaaaaaa",
            alphaEndpoint.CopyAutomationId);
        Assert.Equal("NetworkEndpointViewContainer_0123456789ab_aaaaaaaaaaaa",
            alphaEndpoint.ViewContainerAutomationId);
        var betaEndpoints = model.Items.Single(row => row.Name == "beta").Endpoints;
        Assert.Equal(
            ["NetworkEndpointCopyId_0123456789ab_2_bbbbbbbbbbbb",
             "NetworkEndpointCopyId_0123456789ab_2_bbbbbbbbbbbb_2"],
            betaEndpoints.Select(endpoint => endpoint.CopyAutomationId));
        Assert.Equal(
            ["NetworkEndpointViewContainer_0123456789ab_2_bbbbbbbbbbbb",
             "NetworkEndpointViewContainer_0123456789ab_2_bbbbbbbbbbbb_2"],
            betaEndpoints.Select(endpoint => endpoint.ViewContainerAutomationId));
    }

    [Fact]
    public void ShortIdNeverSplitsASurrogatePair()
    {
        var id = new string('a', 11) + "\uD83D\uDE00" + "bbbb";
        Assert.Equal(new string('a', 11), new NetworkListItem("n", id, "k", []).ShortId);
        Assert.Equal(longId[..12], new NetworkListItem("n", longId, "k", []).ShortId);
    }

    private static NetworkInspect WithId(string id, string name)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")))!;
        var network = (root as JsonArray)?[0] ?? root;
        network["Id"] = id;
        network["Name"] = name;
        return WslcJson.ParseNetworkInspect($"[{network.ToJsonString()}]");
    }

    private static NetworkInspect Network(
        string id, string name, string driver, string scope, int endpointCount)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")))!;
        var network = (root as JsonArray)![0]!;
        network["Id"] = id;
        network["Name"] = name;
        network["Driver"] = driver;
        network["Scope"] = scope;
        var containers = new JsonObject();
        for (var index = 0; index < endpointCount; index++)
            containers[$"container-{index}"] = new JsonObject
            {
                ["Name"] = $"container-{index}",
                ["EndpointID"] = $"endpoint-{index}",
                ["MacAddress"] = "",
                ["IPv4Address"] = "",
                ["IPv6Address"] = ""
            };
        network["Containers"] = containers;
        return WslcJson.ParseNetworkInspect($"[{network.ToJsonString()}]");
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public List<(string Text, ClipboardWriteOptions Options)> Writes { get; } = [];
        public bool Accept { get; init; } = true;
        public Exception? Throw { get; init; }
        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            if (Throw is not null)
                throw Throw;
            Writes.Add((text, options));
            return Accept;
        }
    }

    private static NetworkInspect Detail() => WslcJson.ParseNetworkInspect(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")));

    [Fact]
    public void NetworkRowAccessibleNameIsNameThenKind()
    {
        var item = new NetworkListItem("podwin-smoke", "net-id", "bridge / local", []);
        Assert.Equal("podwin-smoke, bridge / local", NetworksViewModel.RowAccessibleName(item, LocalizationTests.English));
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target { get; set; } = target;
        public RuntimeSession ExpectedTarget { get; set; } = target;
        public NetworkInspect[] Rows { get; set; } = [Detail()];
        public int Calls { get; private set; }
        public Action? OnRead { get; set; }
        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token)
        {
            Assert.Equal(ExpectedTarget, confirmedTarget);
            Assert.Equal(context, capability);
            Calls++;
            OnRead?.Invoke();
            return Task.FromResult<IReadOnlyList<NetworkInspect>>(Rows);
        }
    }

    private sealed class Consent(bool accept) : INetworkReadConsent
    {
        public int Calls { get; private set; }
        public RuntimeSession? Target { get; private set; }
        public Action? OnConfirm { get; set; }
        public Task<bool>? Pending { get; init; }
        public Task<bool> ConfirmAsync(RuntimeSession exactTarget, CancellationToken token)
        {
            Calls++;
            Target = exactTarget;
            OnConfirm?.Invoke();
            return Pending ?? Task.FromResult(accept);
        }
    }
}
