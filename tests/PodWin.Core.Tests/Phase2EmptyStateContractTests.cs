using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class Phase2EmptyStateContractTests
{
    [Fact]
    public void OpenSessionFlyoutOnlyRevealsTheFlyout()
    {
        var body = MethodBody(SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"), "public void Open()");

        Assert.Equal("if(!callbacks.IsClosing())parts.Flyout.ShowAt(parts.Trigger);", Compact(body));
    }

    [Fact]
    public void ConnectOrOpenSessionOnlyRoutesToConnectOrFlyout()
    {
        var body = MethodBody(ShellSource("MainWindow.xaml.cs"), "private async void ConnectOrOpenSession()");
        var invoked = Regex.Matches(body, @"\b(?<name>\w+)\s*\(")
            .Select(match => match.Groups["name"].Value)
            .Where(name => name != "if")
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ConnectSessionAsync", "Open"], invoked);
    }

    [Theory]
    [InlineData("ContainersPage.xaml.cs")]
    [InlineData("ImagesPage.xaml.cs")]
    [InlineData("VolumesPage.xaml.cs")]
    [InlineData("NetworksPage.xaml.cs")]
    public void EmptyStateConnectHandlersDelegateToConnectOrOpenSession(string page)
    {
        var match = Regex.Match(ShellSource(page),
            @"private void EmptyStateConnect_Click\(object sender, RoutedEventArgs e\)\s*=>\s*(?<call>[^;]+);");

        Assert.True(match.Success, page);
        Assert.Equal("pages.ConnectOrOpenSession()", match.Groups["call"].Value.Trim());
    }

    [Fact]
    public void EveryFlyoutActionWrapsItsTextAndTheTwoButtonsOfARowKeepOneHeight()
    {
        XNamespace names = "http://schemas.microsoft.com/winfx/2006/xaml";
        var window = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", "MainWindow.xaml"));
        XElement Named(string name) => Assert.Single(window.Descendants(), e => (string?)e.Attribute(names + "Name") == name);
        var primary = Named("PrimaryActions").Elements().Where(e => e.Name.LocalName == "Button").ToArray();
        var secondary = Named("SecondaryActions").Elements().Where(e => e.Name.LocalName == "Button").ToArray();

        Assert.Equal((9, 2), (primary.Length, secondary.Length));
        Assert.All(primary.Concat(secondary), button => Assert.Equal(
            "{StaticResource PodWinWrappedButtonContentTemplate}", (string?)button.Attribute("ContentTemplate")));
        Assert.All(primary, button => Assert.Equal("Stretch", (string?)button.Attribute("VerticalAlignment")));
    }

    [Fact]
    public void TheRefreshOfAnEmptyImagesPageReadsOnceAndGivesTheFocusToTheRefreshButton()
    {
        var page = ShellSource("ImagesPage.xaml.cs");

        Assert.Contains("caseEmptyStateActionKind.Refresh:RefreshFromEmptyState();break;",
            Compact(MethodBody(page, "private void EmptyStateAction_Click(object sender, RoutedEventArgs e)")), StringComparison.Ordinal);
        Assert.Equal("awaitExecuteAsync();FocusRestorer.Return(emptyStateReadFocus,RefreshButton);",
            Compact(MethodBody(page, "private async void RefreshFromEmptyState()")));
    }

    [Fact]
    public void StartANewListStandsAboveThePillsAndWrapsItsText()
    {
        var dialog = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", "ImagePullDialog.xaml"));
        XNamespace names = "http://schemas.microsoft.com/winfx/2006/xaml";
        var order = dialog.Descendants().Select(e => (string?)e.Attribute(names + "Name") ?? "")
            .Where(name => name is "FilterBox" or "ListsNotice" or "PillList").ToArray();
        Assert.Equal(["FilterBox", "ListsNotice", "PillList"], order);
        var button = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "ImagePickerStartNewList");
        Assert.Equal("{StaticResource PodWinWrappedButtonContentTemplate}", (string?)button.Attribute("ContentTemplate"));
    }

    [Fact]
    public void ApplyFlyoutAccentNeverAccentsMoreThanOneButton()
    {
        var body = MethodBody(SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"),
            "public void ApplyAccent()");
        var calls = Regex.Matches(body, @"SetAccent\(parts\.(?<button>\w+),\s*(?<value>[^;]+)\);")
            .Select(match => (Button: match.Groups["button"].Value, Value: match.Groups["value"].Value.Trim()))
            .ToList();

        Assert.Equal(
            ["ConnectButton", "SwitchSessionButton", "CreateOwnedSessionButton", "RemoveEmptySessionRootButton", "DiscoverButton",
                "ReconnectOwnedSessionButton", "CheckAgainButton", "ObserveOwnedSessionButton"],
            calls.Select(call => call.Button).ToArray());
        Assert.Equal(["false", "false", "false"],
            calls.Where(call => call.Button is "DiscoverButton" or "CheckAgainButton" or "ObserveOwnedSessionButton")
                .Select(call => call.Value).ToArray());

        // The one summary primary action drives all accent-capable session actions.
        Assert.Contains("varprimary=sessionStatus.Summary.PrimaryAction;", Compact(body), StringComparison.Ordinal);
        Assert.Contains("primary==SessionStatusPrimaryAction.Connect", Compact(body), StringComparison.Ordinal);
        Assert.Contains("primary==SessionStatusPrimaryAction.Switch", Compact(body), StringComparison.Ordinal);
        Assert.Contains("primary==SessionStatusPrimaryAction.Create", Compact(body), StringComparison.Ordinal);
        Assert.Contains("primary==SessionStatusPrimaryAction.RemoveEmptyRoot", Compact(body), StringComparison.Ordinal);
        Assert.Contains("primary==SessionStatusPrimaryAction.Reconnect", Compact(body), StringComparison.Ordinal);
        Assert.Equal(["connectAccent", "switchAccent", "createAccent", "removeAccent", "reconnectAccent"],
            calls.Where(call => call.Button is "ConnectButton" or "SwitchSessionButton" or
                "CreateOwnedSessionButton" or "RemoveEmptySessionRootButton" or
                "ReconnectOwnedSessionButton").Select(call => call.Value).ToArray());
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.None, SessionFlyoutAction.Create)]
    [InlineData(RetainedSessionProbeResult.Reusable, SessionFlyoutAction.Reconnect)]
    [InlineData(RetainedSessionProbeResult.EmptyPrivateRoot, SessionFlyoutAction.RemoveEmptyRoot)]
    public void RetainedStateExposesOnlyItsApplicableOwnedSessionAction(
        RetainedSessionProbeResult retained,
        SessionFlyoutAction expected)
    {
        var input = new SessionStatusInput(
            null, false, ContainerInventoryState.Unknown, null, false,
            SessionState.Unknown, SessionStatusOperation.None, false, false,
            false, false, true, true, true, retained);
        var actions = SessionFlyoutActions.For(input);
        SessionFlyoutAction[] owned =
        [
            SessionFlyoutAction.Create,
            SessionFlyoutAction.RemoveEmptyRoot,
            SessionFlyoutAction.Reconnect
        ];

        Assert.Equal([expected], actions.Primary.Where(owned.Contains));
    }

    [Fact]
    public void ConnectActionIsVisibleOnlyWhenInventoryIsNotConnected()
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.True(model.IsConnectActionVisible);
        model.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;
        Assert.False(model.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.Unavailable, model.EmptyStateAction);
        Assert.Equal("Can't look for sessions yet", model.EmptyStateTitle);
        Assert.Equal("PodWin can't look for WSLc sessions until the prerequisites above are met.",
            model.EmptyStateSubtitle);
        model.RuntimeAvailability = RuntimeAvailability.Available;
        Assert.True(model.IsConnectActionVisible);

        model.Apply([]);
        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        Assert.False(model.IsConnectActionVisible);

        var containers = new ContainersViewModel(LocalizationTests.English);
        containers.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, containers.EmptyStateKind);
        Assert.True(containers.IsConnectActionVisible);
        containers.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;
        Assert.False(containers.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.Unavailable, containers.EmptyStateAction);
        Assert.Equal("Can't look for sessions yet", containers.EmptyStateTitle);
        containers.RuntimeAvailability = RuntimeAvailability.Available;
        Assert.True(containers.IsConnectActionVisible);

        containers.Apply([]);
        Assert.Equal(InventoryEmptyKind.NoItems, containers.EmptyStateKind);
        Assert.False(containers.IsConnectActionVisible);
    }

    [Fact]
    public void VolumeEmptyStateActionIsStateDrivenAndRoutesToConnectOrRead()
    {
        var document = LoadPage("VolumesPage.xaml");
        var host = Assert.Single(document.Descendants(), element => element.Name.LocalName == "EmptyStateView");

        Assert.Equal("{x:Bind ViewModel.IsEmptyStateActionVisible, Mode=OneWay}",
            (string?)host.Attribute("IsActionVisible"));
        Assert.Equal("{x:Bind ViewModel.EmptyStateActionText, Mode=OneWay}",
            (string?)host.Attribute("ActionText"));
        Assert.Equal(
            "{x:Bind local:VolumesPage.EmptyStateActionAutomationId(ViewModel.EmptyStateAction), Mode=OneWay}",
            (string?)host.Attribute("ActionAutomationId"));
        Assert.Equal("EmptyStateAction_Click", (string?)host.Attribute("ActionClick"));

        var code = ShellSource("VolumesPage.xaml.cs").ReplaceLineEndings("\n");
        var router = MethodBody(code, "private void EmptyStateAction_Click(object sender, RoutedEventArgs e)");
        Assert.Contains("EmptyStateConnect_Click(sender, e);", router);
        Assert.Contains("Refresh_Click(sender, e);", router);
        Assert.Contains("focusEmptyStateReadResult = true;", router);
    }

    [Theory]
    [InlineData("ContainersPage.xaml", "ContainersConnectSession")]
    [InlineData("ImagesPage.xaml", "ImagesConnectSession")]
    public void ConnectOnlyPagesUseStateDrivenEmptyStateActions(string page, string expectedActionId)
    {
        var host = Assert.Single(LoadPage(page).Descendants(),
            element => element.Name.LocalName == "EmptyStateView");

        Assert.Equal("{x:Bind ViewModel.IsEmptyStateActionVisible, Mode=OneWay}",
            (string?)host.Attribute("IsActionVisible"));
        Assert.Equal("{x:Bind ViewModel.EmptyStateActionText, Mode=OneWay}",
            (string?)host.Attribute("ActionText"));
        Assert.Contains("EmptyStateActionAutomationId(ViewModel.EmptyStateAction)",
            (string?)host.Attribute("ActionAutomationId"), StringComparison.Ordinal);
        Assert.Equal("EmptyStateAction_Click", (string?)host.Attribute("ActionClick"));
        var code = ShellSource(Path.GetFileNameWithoutExtension(page) + ".xaml.cs");
        Assert.Contains(expectedActionId, code, StringComparison.Ordinal);
        Assert.Contains("EmptyStateActionKind.Unavailable", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ContainersPage.xaml.cs", "ContainerFilter", "ContainersClearFilters")]
    [InlineData("ImagesPage.xaml.cs", "ImagesSearch", "ImagesClearFilters")]
    [InlineData("VolumesPage.xaml.cs", "VolumesSearch", "VolumesClearFilters")]
    [InlineData("NetworksPage.xaml.cs", "NetworksSearch", "NetworksClearFilters")]
    public void ClearFilterActionsAreInMemoryOnlyAndRestoreFilterFocus(
        string page, string filterControl, string automationId)
    {
        var code = ShellSource(page);
        var router = MethodBody(code, "private void EmptyStateAction_Click(object sender, RoutedEventArgs e)");

        Assert.Contains("EmptyStateActionKind.ClearFilters:", router, StringComparison.Ordinal);
        Assert.Contains("ViewModel.ClearFiltersCommand.Execute(null);", router, StringComparison.Ordinal);
        Assert.Contains("XamlRoot is not null", router, StringComparison.Ordinal);
        Assert.Contains($"{filterControl}.Focus(FocusState.Programmatic);", router, StringComparison.Ordinal);
        Assert.Contains(automationId, code, StringComparison.Ordinal);
        var clearCase = Regex.Match(router,
            @"(?s)case EmptyStateActionKind\.ClearFilters:(?<body>.*?)\s*break;");
        Assert.True(clearCase.Success);
        var calls = Regex.Matches(clearCase.Groups["body"].Value, @"\b(?<call>[\w.]+)\s*\(")
            .Select(match => match.Groups["call"].Value)
            .Where(call => call != "if")
            .ToArray();
        Assert.Equal(["ViewModel.ClearFiltersCommand.Execute", filterControl + ".Focus"], calls);
    }

    [Fact]
    public void RuntimeUnavailablePagesShowHonestCopyAndNoConnectAction()
    {
        var containers = new ContainersViewModel(LocalizationTests.English)
            { RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc };
        var images = new ImagesViewModel(LocalizationTests.English)
            { RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc };
        var volumes = new VolumesViewModel(LocalizationTests.English)
            { RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc };
        var networks = new NetworksViewModel(LocalizationTests.English)
            { RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc };
        var compose = new ComposeViewModel(LocalizationTests.English)
            { RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc };

        Assert.All([containers.EmptyStateAction, images.EmptyStateAction,
                volumes.EmptyStateAction, networks.EmptyStateAction],
            action => Assert.Equal(EmptyStateActionKind.Unavailable, action));
        Assert.All([containers.EmptyStateTitle, images.EmptyStateTitle,
                volumes.EmptyStateTitle, networks.EmptyStateTitle, compose.Title],
            title => Assert.Equal("Container features aren't available on this PC", title));
        Assert.All([containers.EmptyStateSubtitle, images.EmptyStateSubtitle,
                volumes.EmptyStateSubtitle, networks.EmptyStateSubtitle, compose.Message],
            subtitle => Assert.Equal(
                "PodWin could not recognize this PC's processor architecture, so WSLc runtime features are unavailable.",
                subtitle));
        Assert.All([containers.EmptyStateLinkText, images.EmptyStateLinkText,
                volumes.EmptyStateLinkText, networks.EmptyStateLinkText, compose.EmptyStateLinkText],
            Assert.Empty);
        Assert.All([containers.IsEmptyStateVisible, images.IsEmptyStateVisible,
                volumes.IsEmptyStateVisible, networks.IsEmptyStateVisible, compose.IsEmptyStateVisible],
            visible => Assert.False(visible));
    }

    [Theory]
    [InlineData("ContainersPage.xaml")]
    [InlineData("ImagesPage.xaml")]
    [InlineData("VolumesPage.xaml")]
    [InlineData("NetworksPage.xaml")]
    [InlineData("ComposePage.xaml")]
    public void RuntimeUnavailableGuidanceIsNotRepeatedInPageEmptyStates(string page)
    {
        var host = Assert.Single(LoadPage(page).Descendants(),
            element => element.Name.LocalName == "EmptyStateView");

        Assert.Null(host.Attribute("LinkText"));
        Assert.Null(host.Attribute("LinkAutomationId"));
        Assert.Null(host.Attribute("LinkClick"));
        var code = ShellSource(Path.GetFileNameWithoutExtension(page) + ".xaml.cs");
        Assert.DoesNotContain("RuntimeUnavailableGuide_Click", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("VolumesPage.xaml.cs")]
    public void UnsupportedEmptyStateConnectRoutesOnlyToConnectOrOpenSession(string page)
    {
        var match = Regex.Match(ShellSource(page),
            @"private void EmptyStateConnect_Click\(object sender, RoutedEventArgs e\)\s*=>\s*(?<call>[^;]+);");

        Assert.True(match.Success, page);
        Assert.Equal("pages.ConnectOrOpenSession()", match.Groups["call"].Value.Trim());
    }

    [Fact]
    public void ComposeEmptyStateOffersNoAction()
    {
        var host = Assert.Single(LoadPage("ComposePage.xaml").Descendants(),
            element => element.Name.LocalName == "EmptyStateView");

        Assert.DoesNotContain(host.Descendants(), element => element.Name.LocalName == "Button");
        Assert.All(
            ["IsActionVisible", "ActionText", "ActionAutomationId", "ActionClick", "ActionCommand"],
            name => Assert.Null(host.Attribute(name)));
        Assert.DoesNotContain("EmptyStateConnect_Click", ShellSource("ComposePage.xaml.cs"),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ComposeUnavailableMessage")]
    public void UnsupportedEmptyStateCopyDoesNotPromiseOperations(string key)
    {
        var value = ResourceValue(key);

        Assert.StartsWith("PodWin does not", value, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b(can|will|now|available|supports|starts|deploy)\b", value);
    }

    [Fact]
    public void ResourceStringsNeverExposeIssueReferences()
    {
        var offenders = XDocument.Load(LocalizationSource("Resources.resw")).Root!.Elements("data")
            .Where(data => Regex.IsMatch((string?)data.Element("value") ?? string.Empty, @"issue #\d|pending issue", RegexOptions.IgnoreCase))
            .Select(data => (string?)data.Attribute("name"))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void SharedEmptyStateOffersAnOptionalSecondaryLink()
    {
        var view = XDocument.Load(Path.Combine(AppContext.BaseDirectory,
            "AppSource", "Controls", "EmptyStateView.xaml"));
        var link = Assert.Single(view.Descendants(), element => element.Name.LocalName == "HyperlinkButton");
        Assert.Equal("EmptyStateLink", (string?)link.Attribute(XName.Get(
            "Name", "http://schemas.microsoft.com/winfx/2006/xaml")));
        Assert.Equal("Collapsed", (string?)link.Attribute("Visibility"));
        Assert.Equal("Link_Click", (string?)link.Attribute("Click"));
        Assert.Null(link.Attribute("Style"));
        var root = Assert.Single(view.Descendants(), element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "EmptyStateRoot");
        Assert.Same(root.Elements().Last(), link);

        var code = SourceTree.Read(@"src\PodWin.App\Controls\EmptyStateView.xaml.cs");
        Assert.Contains("LinkTextProperty", code, StringComparison.Ordinal);
        Assert.Contains("LinkAutomationIdProperty", code, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(view.EmptyStateLink, value)", code, StringComparison.Ordinal);
        Assert.Contains("LinkClick?.Invoke(sender, e)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSandboxesGuideLinkUsesTheLocalGatedDialogAndRestoresLinkFocus()
    {
        var handler = Regex.Match(
            ShellSource("AgentSandboxesPage.xaml.cs"),
            @"(?ms)^    private async void RuntimeUnavailableGuide_Click\(.*?^    \}").Value;

        Assert.NotEmpty(handler);
        Assert.Contains("OpenRuntimeUnavailableGuide", handler, StringComparison.Ordinal);
        Assert.Contains("UserGuideViewModel.AgentSandboxesSectionTitle", handler, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresenter.ShowAsync(dialog, token)", handler, StringComparison.Ordinal);
        Assert.Contains("sender is Control opener", handler, StringComparison.Ordinal);
        Assert.Contains("opener.Focus(FocusState.Programmatic)", handler, StringComparison.Ordinal);
        Assert.DoesNotMatch("Launcher|Process|https?:|DiscoverAsync|RunOperationAsync|EnableAsync|DisableAsync",
            handler);
    }

    private static string ShellSource(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", name));

    private static string LocalizationSource(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Localization", name);

    private static XDocument LoadPage(string page)
    {
        if (page == "ComposePage.xaml")
        {
            return XDocument.Load(LocalizationSource(page));
        }

        using var stream = typeof(Phase2EmptyStateContractTests).Assembly.GetManifestResourceStream("PodWin.UiSource." + page);
        Assert.NotNull(stream);
        return XDocument.Load(stream!);
    }

    private static string ResourceValue(string key) =>
        XDocument.Load(LocalizationSource("Resources.resw")).Root!.Elements("data")
            .Single(data => (string?)data.Attribute("name") == key)
            .Element("value")!.Value;

    private static string MethodBody(string source, string signature)
    {
        var match = Regex.Match(source, $@"(?ms)^    {Regex.Escape(signature)}\r?\n    \{{(?<body>.*?)^    \}}");
        Assert.True(match.Success, signature);
        return match.Groups["body"].Value;
    }

    private static string Compact(string body) =>
        Regex.Replace(Regex.Replace(body, @"//[^\r\n]*", string.Empty), @"\s+", string.Empty);
}
