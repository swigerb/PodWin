using PodWin.Core;
using PodWin.Presentation;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class EnvironmentActionsTests
{
    [Fact]
    public void DiscoverIsStableWhileConnectedAndOtherwiseMatchesTheSessionFlyout()
    {
        foreach (var input in Inputs())
        {
            var connected = input.ConnectedSessionName is not null;
            var discoverAvailable = SessionFlyoutActions.For(input).IsVisible(SessionFlyoutAction.Discover);
            foreach (var runtimeAvailable in new[] { false, true })
            {
                var actions = EnvironmentActions.For(input, runtimeAvailable);
                Assert.Equal(connected || discoverAvailable, actions.IsDiscoverVisible);
                Assert.Equal(!connected && discoverAvailable && runtimeAvailable, actions.IsDiscoverEnabled);
            }
        }
    }

    [Fact]
    public void PerSessionActionsFollowTheCurrentConnectionAndOwnedTarget()
    {
        var owner = new RuntimeSession(69, "PodWin-owned");
        var external = new RuntimeSession(71, "UI smoke");
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", [owner, external]));

        model.ApplySessionActions(Input(), "Discover", runtimeAvailable: true, owner);

        Assert.True(model.HasSessions);
        var disconnected = model.Sessions.ToArray();
        Assert.Single(disconnected);
        Assert.True(disconnected[0].IsConnectVisible);
        Assert.True(disconnected[0].IsConnectEnabled);
        Assert.False(disconnected[0].IsDisconnectVisible);
        Assert.Equal("ID 71", disconnected[0].IdText);
        Assert.Equal("Connect to UI smoke", disconnected[0].ConnectAccessibleName);

        var inventory = new Inventory([], [], DateTimeOffset.UnixEpoch);
        model.ApplyInventory(external, inventory, ContainerInventoryState.Ready);
        model.ApplySessionActions(
            Input(ConnectedSessionName: external.Name), "Retry discovery", runtimeAvailable: true, owner);

        var connected = model.Sessions.ToArray();
        Assert.Single(connected);
        Assert.False(connected[0].IsConnectVisible);
        Assert.True(connected[0].IsConnected);
        Assert.True(connected[0].IsDisconnectVisible);
        Assert.True(connected[0].IsDisconnectEnabled);
        Assert.Equal("Connected", connected[0].ConnectedText);
        Assert.Equal("Disconnect from UI smoke", connected[0].DisconnectAccessibleName);
        Assert.True(model.IsDiscoverVisible);
        Assert.False(model.IsDiscoverEnabled);
        Assert.Equal("Disconnect before re-running discovery", model.DiscoveryHelpText);

        model.ApplySessionActions(
            Input(ConnectedSessionName: external.Name, DiscoveryFailed: true),
            "Retry discovery", runtimeAvailable: true, owner);
        Assert.True(model.IsDiscoverVisible);
        Assert.False(model.IsDiscoverEnabled);
        Assert.Equal("Retry discovery", model.DiscoveryActionLabel);
    }

    [Theory]
    [InlineData("PodWin")]
    [InlineData("podwin")]
    [InlineData("PodWin-2")]
    public void SimilarlyNamedExternalSessionsRemainListed(string name)
    {
        var owner = new RuntimeSession(69, "PodWin");
        var external = new RuntimeSession(72, name);
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ApplyDiscovery(new RuntimeEnvironment("3.0.4", "3.0.4", [owner, external]));

        model.ApplySessionActions(Input(), "Retry discovery", runtimeAvailable: true, owner);

        var row = Assert.Single(model.Sessions);
        Assert.Equal(external, row.Session);
        Assert.Equal("ID 72", row.IdText);
    }

    [Fact]
    public void ConnectedDiscoveryCaptionIsLocalizedAndShellOwnsItsActionLabel()
    {
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ApplySessionActions(
            Input(ConnectedSessionName: "PodWin"), "Shell retry label",
            runtimeAvailable: true, ownedTarget: new(70, "PodWin"));

        Assert.Equal("Shell retry label", model.DiscoveryActionLabel);
        Assert.True(model.IsDiscoveryHelpVisible);

        var xaml = SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml");
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        var document = XDocument.Parse(xaml);
        var ui = document.Root!.Name.Namespace;
        var xamlNamespace = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var caption = Assert.Single(document.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute(xamlNamespace + "Uid") == "EnvironmentDiscoverConnectedCaption" &&
            (string?)element.Attribute("Opacity") == "0");
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)caption.Attribute("Style"));
        Assert.Equal("Raw", (string?)caption.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Null(caption.Attribute("IsTextSelectionEnabled"));

        var visibleCaption = Assert.Single(document.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute(xamlNamespace + "Name") == "EnvironmentDiscoverConnectedCaption");
        Assert.Equal(
            "{x:Bind local:EnvironmentPage.StatusVisibility(ViewModel.IsDiscoveryHelpVisible), Mode=OneWay}",
            (string?)visibleCaption.Attribute("Visibility"));
        Assert.Equal(
            "EnvironmentDiscoverConnectedCaption",
            (string?)visibleCaption.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("EnvironmentContent_SizeChanged",
            (string?)Assert.Single(document.Descendants(ui + "StackPanel"), element =>
                (string?)element.Attribute(xamlNamespace + "Name") == "EnvironmentContent")
                .Attribute("SizeChanged"));

        var code = SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml.cs");
        var sizeChanged = Method(code, "private void EnvironmentContent_SizeChanged");
        Assert.Contains("e.NewSize.Width, e.NewSize.Height", sizeChanged, StringComparison.Ordinal);
        Assert.Contains("contentHeight.TryGetReservedMinHeight(", sizeChanged, StringComparison.Ordinal);
        Assert.Contains("EnvironmentContent.MinHeight = minHeight;", sizeChanged, StringComparison.Ordinal);
        Assert.Contains("EnvironmentContent.ClearValue", sizeChanged, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;",
            code, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;",
            code, StringComparison.Ordinal);
        var reset = Method(code, "private void ResetContentHeight");
        Assert.Contains("contentHeight.Reset()", reset, StringComparison.Ordinal);
        Assert.Contains("EnvironmentContent.ClearValue", reset, StringComparison.Ordinal);
        Assert.Contains("name=\"EnvironmentDiscoverConnectedCaption.Text\"",
            resources, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowRoutesPageActionsThroughExistingConsentAndLocalDisconnectPaths()
    {
        var app = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var pages = SourceTree.Read(@"src\PodWin.App\ShellPages.cs");
        var page = SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml.cs");
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Contains("ConnectToSession = target => sessionFlyout.ConnectAsync(target)", app);
        Assert.Contains("DisconnectSession = () => sessionFlyout.DisconnectFromPage()", app);
        Assert.Contains("DiscoverAsync = DiscoverAsync", app);
        Assert.Contains("internal Func<RuntimeSession, Task> ConnectToSession", pages);

        var connect = Method(presenter, "public async Task ConnectAsync");
        Assert.Contains("sessionFlow.ResolveConnectionTarget(requested)", connect);
        Assert.Contains("Select(target == SessionPickerConnectionTarget.Owned ? null : requested);", connect);
        Assert.Contains("await callbacks.ConnectSelectedAsync();", connect);
        Assert.DoesNotContain("RunConnectAsync", connect);

        Assert.Contains(
            "if (disposed || isSelectingSession || parts.Picker.SelectedItem is not SessionPickerItem)",
            presenter);
        var disconnect = Method(app, "private void DisconnectSession()");
        Assert.Contains("ClearConnection();", disconnect);
        Assert.DoesNotContain("RunOperationAsync", disconnect);
        Assert.DoesNotContain("Confirm", disconnect);
        var pageDisconnect = Method(presenter, "public void DisconnectFromPage()");
        // The question, if a shell is open, is decided by DisconnectFlow; the disconnection itself stays local.
        Assert.Contains("DisconnectFlow.RunAsync(DisconnectQuestion(), Disconnect)", pageDisconnect);

        var navigation = Method(page, "protected override void OnNavigatedTo");
        Assert.DoesNotContain("Connect", navigation);
        Assert.DoesNotContain("Discover", navigation);
    }

    [Fact]
    public void EnvironmentResetWiringPinsNavigationTextScaleAndConnectedPredicate()
    {
        var code = SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml.cs");

        var navigatedTo = Method(code, "protected override void OnNavigatedTo");
        Assert.Contains("ResetContentHeight();", navigatedTo, StringComparison.Ordinal);

        var navigatedFrom = Method(code, "protected override void OnNavigatedFrom");
        Assert.Contains("ResetContentHeight();", navigatedFrom, StringComparison.Ordinal);

        var textScaleChanged = Method(code, "private void TextScaleFactor_Changed");
        Assert.Contains("DispatcherQueue.TryEnqueue(ResetContentHeight)", textScaleChanged, StringComparison.Ordinal);

        var sizeChanged = Method(code, "private void EnvironmentContent_SizeChanged");
        Assert.Contains("ViewModel is { IsSessionStateMeasured: true }", sizeChanged, StringComparison.Ordinal);

        var propertyChanged = Method(code, "private void ViewModel_PropertyChanged");
        Assert.Contains("e.PropertyName != nameof(EnvironmentViewModel.IsSessionStateMeasured)",
            propertyChanged, StringComparison.Ordinal);
        Assert.Contains("if (!ViewModel.IsSessionStateMeasured)", propertyChanged,
            StringComparison.Ordinal);
        Assert.Contains("DispatcherQueue.TryEnqueue", propertyChanged, StringComparison.Ordinal);
        Assert.Contains("contentHeight.OnSessionStateMeasured();", propertyChanged,
            StringComparison.Ordinal);
        Assert.Contains("EnvironmentContent.ClearValue(FrameworkElement.MinHeightProperty)",
            propertyChanged, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged += ViewModel_PropertyChanged;",
            navigatedTo, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= ViewModel_PropertyChanged;",
            navigatedFrom, StringComparison.Ordinal);
    }

    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing {signature}");
        var brace = source.IndexOf('{', start);
        var depth = 0;
        for (var index = brace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[start..(index + 1)];
        }
        throw new InvalidOperationException($"Unterminated {signature}");
    }

    private static SessionStatusInput Input(
        string? ConnectedSessionName = null,
        bool DiscoveryFailed = false) =>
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
            DiscoveryFailed,
            RuntimeReady: true,
            HasSuccessfulDiscovery: true,
            OwnedSessionsSupported: true);

    private static IEnumerable<SessionStatusInput> Inputs()
    {
        var inventories = Enum.GetValues<ContainerInventoryState>();
        var ownedStates = Enum.GetValues<SessionState>();
        var operations = Enum.GetValues<SessionStatusOperation>();
        var retained = Enum.GetValues<RetainedSessionProbeResult>();
        for (var bits = 0; bits < 1 << 11; bits++)
        {
            foreach (var inventory in inventories)
            foreach (var ownedState in ownedStates)
            foreach (var operation in operations)
            foreach (var retainedSession in retained)
            {
                yield return new SessionStatusInput(
                    Bit(bits, 0) ? "connected" : null,
                    Bit(bits, 1),
                    inventory,
                    Bit(bits, 2) ? "selected" : null,
                    Bit(bits, 3),
                    ownedState,
                    operation,
                    Bit(bits, 4),
                    Bit(bits, 5),
                    Bit(bits, 6),
                    Bit(bits, 7),
                    Bit(bits, 8),
                    Bit(bits, 9),
                    Bit(bits, 10),
                    retainedSession);
            }
        }
    }

    private static bool Bit(int bits, int index) => (bits & 1 << index) != 0;
}
