using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class UiSourceContractTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static string NormalizeWhitespace(string value) =>
        Regex.Replace(value, @"\s+", " ").Trim();
    private static readonly string[] destinations =
        ["Containers", "Images", "Volumes", "Networks", "Compose", "Environment", "Settings", "AgentSandboxes"];
    private static readonly string[] autoRows = ["Auto", "Auto"];
    private static readonly Dictionary<string, string> localizedResources =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    [Fact]
    public void ContainersPageRestoresContainerActionStatusAfterInventoryChanges()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var handler = Assert.Single(
            Regex.Matches(
                source,
                @"private void Inventory_PropertyChanged\(.*?(?=\n    private )",
                RegexOptions.Singleline).Cast<Match>());

        Assert.Matches(
            @"if \(e\.PropertyName == nameof\(ViewModel\.ContainerActionStatus\)\)\s*" +
            @"SetActionStatus\(ViewModel\.ContainerActionStatus\);",
            handler.Value);
    }

    [Fact]
    public void MainWindowNamesEachInputToFirstRunSessionMapping()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");

        var apply = Assert.Single(
            Regex.Matches(source, @"private void ApplyFirstRunSetup\(\).*?(?=\n    private )", RegexOptions.Singleline)
                .Cast<Match>());
        Assert.Contains("FirstRunSetupViewModel.SessionStateFrom(", apply.Value, StringComparison.Ordinal);
        Assert.Contains(
            "IsAwaitingConsent = sessionFlow.IsAwaitingConsent,", apply.Value,
            StringComparison.Ordinal);
        Assert.Contains("viewModel.Discovery.CanRetryPrerequisites", apply.Value, StringComparison.Ordinal);
        Assert.Contains("IsBusy = sessionFlow.IsBusy,", apply.Value, StringComparison.Ordinal);
        Assert.Matches(
            @"IsLaunchingOrObserving\s*=\s*sessionFlow\.FlowState\s+is\s+" +
            @"SessionLaunchFlowState\.Launching\s+or\s+SessionLaunchFlowState\.Observing\s*,",
            apply.Value);
        Assert.Matches(
            @"HasFailedOrUnknownOutcome\s*=\s*sessionFlow\.FlowState\s+is\s+" +
            @"SessionLaunchFlowState\.Failed\s+or\s+SessionLaunchFlowState\.OutcomeUnknown\s*,",
            apply.Value);
        Assert.DoesNotContain("sessionFlow.FlowState == SessionLaunchFlowState.AwaitingConsent",
            apply.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowKeepsFrameUsableBelowScrollableBoundedFirstRunCard()
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var host = Named(shell, "PageContentHost")!;
        var card = host.Descendants()
            .Single(element => (string?)element.Attribute(xaml + "Name") == "FirstRunSetupCard");
        var frame = host.Descendants()
            .Single(element => (string?)element.Attribute(xaml + "Name") == "ContentFrame");
        var scroll = Assert.Single(card.Descendants(presentation + "ScrollViewer"));
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Equal("2", (string?)host.Attribute("Grid.Row"));
        Assert.Equal("FirstRunSetupScrollViewer", (string?)scroll.Attribute(xaml + "Name"));
        Assert.Equal("Visible", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("True", (string?)scroll.Attribute("BringIntoViewOnFocusChange"));
        Assert.NotEqual("2", (string?)card.Attribute("Grid.Row"));
        Assert.NotEqual("2", (string?)frame.Attribute("Grid.Row"));
        Assert.Contains(
            "FirstRunSetupCard.MaxHeight = FirstRunCardLayout.MaxCardHeight(PageContentHost.ActualHeight);",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "? FirstRunSetupCard.ActualHeight",
            source,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PrerequisiteActionVisible", "FirstRunPrerequisiteStep", "FirstRunPrerequisiteButton", "FirstRunCheckAgain")]
    [InlineData("StorageActionVisible", "FirstRunStorageStep", "FirstRunStorageButton", "FirstRunStorageAction")]
    [InlineData("SessionActionVisible", "FirstRunSessionStep", "FirstRunSessionButton", "FirstRunSessionAction")]
    public void TheSetupCardKeepsEachStepWithItsButtonInView(
        string visible, string step, string button, string automationId)
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Equal(Named(shell, step)!.Parent, Named(shell, button)!.Parent);
        Assert.Equal((string?)Named(shell, step)!.Attribute("Grid.Row"), (string?)Named(shell, button)!.Attribute("Grid.Row"));
        Assert.Equal(automationId, (string?)Named(shell, button)!.Attribute("AutomationProperties.AutomationId"));
        Assert.Contains($"{{ {visible}: true }} => ({step}, {button}),", source, StringComparison.Ordinal);
        Assert.Equal("FirstRunSetupContent_SizeChanged", (string?)Named(shell, "FirstRunSetupContent")!.Attribute("SizeChanged"));
        Assert.Contains("focused != button && VisualTree.IsWithin(focused, FirstRunSetupContent))", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowBoundsActionNoticesWhilePreservingThePageViewport()
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var notices = Named(shell, "ShellActionNotices")!;
        var notice = Named(shell, "Notice")!;
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var visibility = SourceTree.Read(@"src\PodWin.App\ShellNoticeVisibility.cs");

        Assert.Equal(presentation + "ScrollViewer", notices.Name);
        Assert.Equal("1", (string?)notices.Attribute("Grid.Row"));
        Assert.Equal("ShellActionNotices",
            (string?)notices.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal(
            "{x:Bind local:ShellNoticeVisibility.For(settings.HasNotice, Notice.IsOpen, viewModel.IsRuntimeVersionNoticeOpen), Mode=OneWay}",
            (string?)notices.Attribute("Visibility"));
        Assert.Equal("True", (string?)notices.Attribute("IsTabStop"));
        Assert.Equal("Auto", (string?)notices.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)notices.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("True", (string?)notices.Attribute("BringIntoViewOnFocusChange"));
        Assert.Null(notices.Attribute("MaxHeight"));
        Assert.Empty(notice.Descendants(presentation + "ScrollViewer"));
        Assert.Contains("hasSettingsNotice || hasActionNotice || hasRuntimeVersionNotice ?",
            visibility, StringComparison.Ordinal);
        Assert.Contains(
            "hasSettingsNotice || hasActionNotice || hasRuntimeVersionNotice ? Visibility.Visible : Visibility.Collapsed",
            NormalizeWhitespace(visibility),
            StringComparison.Ordinal);
        Assert.Contains("ShellActionNotices.MaxHeight =", source, StringComparison.Ordinal);
        Assert.Contains("ShellNoticeLayout.MaximumHeight(PageLayoutGrid.ActualHeight, reservedHeight)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "ShellActionNotices.MaxHeight = ShellNoticeLayout.MaximumHeight(PageLayoutGrid.ActualHeight, reservedHeight);",
            NormalizeWhitespace(source),
            StringComparison.Ordinal);
        Assert.Contains("PageHeader.ActualHeight + PageCommandLayout.ActualHeight", source,
            StringComparison.Ordinal);
        foreach (var elementName in new[] { "PageLayoutGrid", "PageHeader", "PageCommandLayout" })
            Assert.Equal("ShellNoticeLayout_SizeChanged",
                (string?)Named(shell, elementName)!.Attribute("SizeChanged"));
    }

    [Theory]
    [InlineData(600, 180, 240)]
    [InlineData(400, 220, 80)]
    [InlineData(240, 200, 48)]
    [InlineData(600, 600, 48)]
    [InlineData(0, 0, 48)]
    [InlineData(double.NaN, 0, 48)]
    [InlineData(600, double.NaN, 48)]
    [InlineData(double.PositiveInfinity, 0, 48)]
    public void ShellNoticeLayoutReservesContentHeight(
        double pageHeight, double reservedHeight, double expected)
    {
        Assert.Equal(expected,
            ShellNoticeLayout.MaximumHeight(pageHeight, reservedHeight), 3);
    }

    [Fact]
    public void EmbeddedProductionXamlPreservesSmokePrerequisites()
    {
        Assert.Equal(destinations, Enum.GetNames<NavigationDestination>());
        Assert.Empty(CheckContracts(LoadSources()));
    }

    [Theory]
    [InlineData("menu", "MainWindow.xaml: navigation menu order, tags, and labels")]
    [InlineData("settings", "MainWindow.xaml: built-in Settings entry")]
    [InlineData("history", "MainWindow.xaml: single navigation history")]
    [InlineData("shortcut", "MainWindow.xaml: Ctrl+1 through Ctrl+6")]
    [InlineData("page", "SettingsPage.xaml: page class")]
    [InlineData("name", "ContainersPage.xaml: filter accessible name")]
    [InlineData("images-name", "ImagesPage.xaml: inventory accessible name")]
    [InlineData("locator", "MainWindow.xaml: ConnectButton automation ID")]
    [InlineData("theme", "MainWindow.xaml: description theme brush")]
    [InlineData("resources", "App.xaml: WinUI control resources")]
    [InlineData("appearance", "SettingsPage.xaml: system/light/dark choices")]
    [InlineData("about-name", "AboutSection.xaml: button accessible name")]
    [InlineData("about-id", "AboutSection.xaml: button automation ID")]
    [InlineData("about-access-key", "AboutSection.xaml: button access key")]
    [InlineData("about-command", "AboutSection.xaml: keyboard-operable command")]
    [InlineData("status-header", "MainWindow.xaml: SessionStatusButton is in TitleBar RightHeader with access key Q")]
    [InlineData("status-access-key", "MainWindow.xaml: SessionStatusButton is in TitleBar RightHeader with access key Q")]
    [InlineData("palette-content", "MainWindow.xaml: CommandPaletteButton is in TitleBar Content with access key O")]
    [InlineData("palette-id", "MainWindow.xaml: CommandPaletteButton has stable keyboard and automation contracts")]
    [InlineData("caption-offset", "MainWindow.xaml: TitleBar caption gap is tokenized at 16 DIP")]
    [InlineData("status-flyout", "MainWindow.xaml: SessionFlyout is the content of SessionStatusFlyout")]
    [InlineData("status-glyph", "MainWindow.xaml: status glyphs are unthemed FontIcons")]
    [InlineData("page-fourth-row", "MainWindow.xaml: page rows are header, notices, content, command layout")]
    [InlineData("frame-row", "MainWindow.xaml: ContentFrame is page row 2")]
    [InlineData("notice-outside", "MainWindow.xaml: ShellActionNotices holds the notice and settings InfoBars in page row 1")]
    public void MutatingProductionXamlReportsTheBrokenContract(string mutation, string diagnostic)
    {
        var sources = LoadSources();
        var resources = localizedResources.ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.Empty(CheckContracts(sources));
        var shell = sources["MainWindow.xaml"];
        switch (mutation)
        {
            case "menu":
                shell.Descendants(presentation + "NavigationViewItem").First().SetAttributeValue("Tag", "missing");
                break;
            case "settings":
                Named(shell, "Navigation")!.SetAttributeValue("IsSettingsVisible", "False");
                break;
            case "history":
                Named(shell, "ContentFrame")!.SetAttributeValue("IsNavigationStackEnabled", "True");
                break;
            case "shortcut":
                shell.Descendants(presentation + "KeyboardAccelerator").First().Remove();
                break;
            case "page":
                sources["SettingsPage.xaml"].Root!.SetAttributeValue(xaml + "Class", "PodWin.App.ImagesPage");
                break;
            case "name":
                sources["ContainersPage.xaml"].Descendants(presentation + "AutoSuggestBox").Single()
                    .Attribute(xaml + "Uid")!.Remove();
                break;
            case "images-name":
                var imagesList = sources["ImagesPage.xaml"].Descendants(presentation + "ListView").Single();
                imagesList.SetAttributeValue("AutomationProperties.Name", null);
                imagesList.SetAttributeValue(xaml + "Uid", "ContainerList");
                break;
            case "locator":
                Named(shell, "ConnectButton")!.Attribute("AutomationProperties.AutomationId")!.Remove();
                break;
            case "theme":
                Named(shell, "PageDescription")!.SetAttributeValue("Foreground", "#808080");
                break;
            case "resources":
                sources["App.xaml"].Descendants(XName.Get("XamlControlsResources", "using:Microsoft.UI.Xaml.Controls"))
                    .Single().Remove();
                break;
            case "appearance":
                Named(sources["SettingsPage.xaml"], "ThemePicker")!.Elements().Last().Remove();
                break;
            case "about-name":
                Named(sources["AboutSection.xaml"], "LicenseButton")!.Attribute("AutomationProperties.Name")!.Remove();
                break;
            case "about-id":
                Named(sources["AboutSection.xaml"], "LicenseButton")!.Attribute("AutomationProperties.AutomationId")!.Remove();
                break;
            case "about-access-key":
                Named(sources["AboutSection.xaml"], "LicenseButton")!.Attribute("AccessKey")!.Remove();
                break;
            case "about-command":
                Named(sources["AboutSection.xaml"], "LicenseButton")!.Attribute("Command")!.Remove();
                break;
            case "status-header":
                var statusButton = Named(shell, "SessionStatusButton")!;
                statusButton.Remove();
                Named(shell, "PageHeader")!.AddBeforeSelf(statusButton);
                break;
            case "status-access-key":
                Named(shell, "SessionStatusButton")!.Attribute("AccessKey")!.Remove();
                break;
            case "palette-content":
                var paletteButton = Named(shell, "CommandPaletteButton")!;
                paletteButton.Remove();
                Named(shell, "SessionStatusButton")!.AddBeforeSelf(paletteButton);
                break;
            case "palette-id":
                Named(shell, "CommandPaletteButton")!.Attribute("AutomationProperties.AutomationId")!.Remove();
                break;
            case "caption-offset":
                Named(shell, "SessionStatusButton")!.SetAttributeValue("Margin", "0,0,117,0");
                break;
            case "status-flyout":
                FlyoutPresenterSetter(shell)!.Attribute("Value")!.Remove();
                break;
            case "status-glyph":
                Named(shell, "SessionStatusSuccessGlyph")!.SetAttributeValue("Foreground", "#00AA00");
                break;
            case "page-fourth-row":
                Named(shell, "PageContentHost")!.Parent!.Element(presentation + "Grid.RowDefinitions")!
                    .Add(new XElement(presentation + "RowDefinition", new XAttribute("Height", "Auto")));
                break;
            case "frame-row":
                Named(shell, "ContentFrame")!.SetAttributeValue("Grid.Row", "1");
                break;
            case "notice-outside":
                var notice = Named(shell, "Notice")!;
                notice.Remove();
                Named(shell, "ContentFrame")!.AddBeforeSelf(notice);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        Assert.Contains(diagnostic, CheckContracts(sources, resources));
    }

    [Fact]
    public void ContainerRowsAreVirtualizedAndTheirActionsHaveKeyboardAndAutomationPaths()
    {
        var page = LoadSources()["ContainersPage.xaml"];
        var list = Named(page, "ContainerList")!;
        Assert.Equal("Multiple", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("ContainerList", (string?)list.Attribute(xaml + "Uid"));
        var itemsPanel = list.Element(presentation + "ListView.ItemsPanel")!
            .Element(presentation + "ItemsPanelTemplate")!.Elements().Single();
        Assert.Equal(presentation + "ItemsStackPanel", itemsPanel.Name);
        Assert.DoesNotContain(list.Ancestors(), element => element.Name == presentation + "StackPanel");
        Assert.DoesNotContain(list.Ancestors(presentation + "ScrollViewer"), element =>
            (string?)element.Attribute(xaml + "Name") != "ContainersPageViewport");

        Assert.Null(list.Attribute("MinWidth"));
        Assert.Null(list.Element(presentation + "ListView.Header"));
        Assert.Null(list.Attribute("ScrollViewer.HorizontalScrollBarVisibility"));

        var template = list.Element(presentation + "ListView.ItemTemplate")!
            .Element(presentation + "DataTemplate")!;
        var rowGrid = template.Element(presentation + "Grid")!;
        Assert.Equal(
        [
            "{StaticResource PodWinContainerNameColumnWidth}",
            "{StaticResource PodWinContainerStateColumnWidth}",
            "{StaticResource PodWinContainerPortsColumnWidth}",
            "{StaticResource PodWinContainerActionsColumnWidth}"
        ],
            rowGrid.Element(presentation + "Grid.ColumnDefinitions")!.Elements(presentation + "ColumnDefinition")
                .Select(column => (string?)column.Attribute("Width")));
        Assert.Equal(
        [
            "3*", "1.5*", "2*", "Auto"
        ], page.Descendants(presentation + "Page.Resources").Elements(presentation + "GridLength")
            .Select(resource => resource.Value));

        var dots = template.Descendants(presentation + "Ellipse").ToArray();
        Assert.Equal(
        [
            ("{StaticResource PodWinStateRunningDotStyle}", "{x:Bind local:ContainerStateVisibility.Running(State)}"),
            ("{StaticResource PodWinStateAttentionDotStyle}", "{x:Bind local:ContainerStateVisibility.Attention(State)}"),
            ("{StaticResource PodWinStateNeutralDotStyle}", "{x:Bind local:ContainerStateVisibility.Neutral(State)}")
        ], dots.Select(dot => ((string?)dot.Attribute("Style"), (string?)dot.Attribute("Visibility"))));
        Assert.All(dots, dot =>
        {
            Assert.Equal("0", (string?)dot.Attribute("Grid.Column"));
            Assert.Equal("Raw", (string?)dot.Attribute("AutomationProperties.AccessibilityView"));
        });
        Assert.Equal(
        [
            "{StaticResource PodWinStateRunningPillStyle}",
            "{StaticResource PodWinStateAttentionPillStyle}",
            "{StaticResource PodWinStateNeutralPillStyle}"
        ], template.Descendants(presentation + "Border").Select(border => (string?)border.Attribute("Style")));
        var icons = template.Descendants(presentation + "FontIcon").ToArray();
        var moreIcon = Assert.Single(icons, icon => (string?)icon.Attribute("Glyph") == "\uE712");
        Assert.Equal("Segoe Fluent Icons", (string?)moreIcon.Attribute("FontFamily"));
        Assert.Equal("Raw", (string?)moreIcon.Attribute("AutomationProperties.AccessibilityView"));
        // Health is an icon and a word, never a color alone. Each icon has its own theme color and its own state.
        Assert.Equal(
        [
            ("\uE930", "{ThemeResource SystemFillColorSuccessBrush}", "{x:Bind local:ContainerStateVisibility.Healthy(State, Status)}"),
            ("\uEA39", "{ThemeResource SystemFillColorCriticalBrush}", "{x:Bind local:ContainerStateVisibility.Unhealthy(State, Status)}"),
            ("\uE823", "{ThemeResource SystemFillColorCautionBrush}", "{x:Bind local:ContainerStateVisibility.Starting(State, Status)}")
        ], icons.Where(icon => icon != moreIcon).Select(icon => (
            (string?)icon.Attribute("Glyph"), (string?)icon.Attribute("Foreground"), (string?)icon.Attribute("Visibility"))));
        Assert.All(icons.Where(icon => icon != moreIcon), icon =>
        {
            Assert.Equal("Segoe Fluent Icons", (string?)icon.Attribute("FontFamily"));
            Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
        });

        Assert.Equal(
        [
            "{x:Bind local:ContainerRowText.Display(Name)}", "{x:Bind local:ContainerRowText.Display(Image)}",
            "{x:Bind local:ContainerRowText.StateLabel(State)}",
            "{x:Bind local:ContainerRowText.StateLabel(State)}",
            "{x:Bind local:ContainerRowText.StateLabel(State)}",
            "{x:Bind local:ContainerRowText.StateStatus(State, Status)}",
            "{x:Bind local:ContainerRowText.HealthLabel(State, Status)}",
            "{x:Bind local:ContainerRowText.Display(Ports)}"
        ], template.Descendants(presentation + "TextBlock").Select(text => (string?)text.Attribute("Text")));

        var buttons = template.Descendants(presentation + "Button").ToArray();
        Assert.Equal(["ContainerRowDetails", "ContainerRowActions"],
            buttons.Select(button => (string?)button.Attribute(xaml + "Uid")));
        Assert.Equal(["{x:Bind local:ContainerRowText.DetailsId(Id)}", "{x:Bind local:ContainerRowText.ActionsId(Id)}"],
            buttons.Select(button => (string?)button.Attribute("AutomationProperties.AutomationId")));
        Assert.Equal(["{x:Bind local:ContainerRowText.DetailsName(Name, Id)}", "{x:Bind local:ContainerRowText.ActionName(Name, Id)}"],
            buttons.Select(button => (string?)button.Attribute("AutomationProperties.Name")));
        Assert.All(buttons, button => Assert.Equal("RowActions_Loading", (string?)button.Attribute("Loading")));
        Assert.Contains(
            "internal static string ItemId(string? id)",
            SourceTree.Read(@"src\PodWin.App\ContainerRowText.cs"),
            StringComparison.Ordinal);
        Assert.Equal("Details_Click", (string?)buttons[0].Attribute("Click"));
        Assert.Equal("{x:Bind local:ContainerRowText.ActionName(Name, Id)}",
            (string?)buttons[1].Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{StaticResource SubtleButtonStyle}", (string?)buttons[1].Attribute("Style"));
        Assert.Null(list.Attribute("ItemsSource"));
        Assert.Matches(@"pages = \(ShellPages\)e\.Parameter;\s*ContainerRowText\.Use\(pages\.Strings\);",
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "ContainersPage.xaml.cs")));
        var menu = buttons[1].Element(presentation + "Button.Flyout")!.Element(presentation + "MenuFlyout")!;
        Assert.Equal("RowActions_Opening", (string?)menu.Attribute("Opening"));
        var actions = menu.Elements(presentation + "MenuFlyoutItem").ToArray();
        Assert.Equal(["CopyRowId_Click", "RowLogs_Click", "RowCopyFrom_Click", "RowCopyTo_Click", "RowShell_Click", null,
                "Start_Click", "Stop_Click",
                "Restart_Click", "Delete_Click", null],
            actions.Select(action => (string?)action.Attribute("Click")));
        Assert.Equal([
                "{x:Bind local:ContainerRowText.CopyIdActionId(Id)}",
                "{x:Bind local:ContainerRowText.LogsActionId(Id)}",
                "{x:Bind local:ContainerRowText.CopyFromActionId(Id)}",
                "{x:Bind local:ContainerRowText.CopyToActionId(Id)}",
                "{x:Bind local:ContainerRowText.ShellActionId(Id)}",
                "{x:Bind local:ContainerRowText.ShellReasonId(Id)}",
                "{x:Bind local:ContainerRowText.StartActionId(Id)}",
                "{x:Bind local:ContainerRowText.StopActionId(Id)}",
                "{x:Bind local:ContainerRowText.RestartActionId(Id)}",
                "{x:Bind local:ContainerRowText.DeleteActionId(Id)}",
                "{x:Bind local:ContainerRowText.ActionReasonId(Id)}"
            ],
            actions.Select(action => (string?)action.Attribute("AutomationProperties.AutomationId")));
        Assert.All(actions, action => Assert.False(string.IsNullOrWhiteSpace(
            (string?)action.Attribute(xaml + "Uid"))));
    }

    [Fact]
    public void ContainerInspectorLoadHintIsNotAnnouncedAsLiveRegion()
    {
        var page = LoadSources()["ContainersPage.xaml"];
        var hint = page.Descendants(presentation + "TextBlock").Single(text =>
            (string?)text.Attribute("AutomationProperties.AutomationId") == "ContainerInspectorLoadHint");
        Assert.Null(hint.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void ContainerSelectionInspectorHasACompactHeaderAndStructuredProperties()
    {
        var page = LoadSources()["ContainersPage.xaml"];
        var actions = Named(page, "ContainerSelectionActions")!;
        Assert.Equal(presentation + "Grid", actions.Name);
        var clearButtons = actions.Descendants(presentation + "Button").Where(
            button => (string?)button.Attribute("AutomationProperties.AutomationId") == "ContainerClearSelection");
        Assert.Equal(2, clearButtons.Count());
        Assert.All(clearButtons, clear =>
        {
            Assert.Equal("{StaticResource SubtleButtonStyle}", (string?)clear.Attribute("Style"));
            Assert.Single(clear.Elements(presentation + "FontIcon"));
            Assert.NotNull(clear.Attribute("Visibility") ??
                clear.Parent?.Attribute("Visibility"));
        });

        var inspector = Named(page, "ContainerInspector")!;
        Assert.Equal("{x:Bind ViewModel.HasSingleSelection, Mode=OneWay}", (string?)inspector.Attribute("Visibility"));
        foreach (var id in new[] {
                     "ContainerInspectorId", "ContainerInspectorImage", "ContainerInspectorState",
                     "ContainerInspectorPorts", "ContainerInspectorCommand", "ContainerInspectorMounts",
                     "ContainerInspectorLoadHint" })
            Assert.Single(inspector.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == id);
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)inspector.Descendants().Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerInspectorId")
                .Attribute("FontFamily"));

        var multiCopy = Assert.Single(actions.Descendants(presentation + "Button"),
            button => (string?)button.Attribute("AutomationProperties.AutomationId") == "ContainerCopyIds");
        Assert.Contains(actions.Descendants(), element =>
            element == multiCopy && element.Parent?.Attribute("Visibility")?.Value ==
            "{x:Bind ViewModel.IsMultiSelection, Mode=OneWay}");
    }

    [Fact]
    public void ContainerRowTemplateAutomationIdsAreBoundPerItem()
    {
        var page = LoadSources()["ContainersPage.xaml"];
        var templates = page.Descendants(presentation + "DataTemplate").ToArray();
        Assert.NotEmpty(templates);

        var ids = templates.SelectMany(template => template.DescendantsAndSelf())
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .Where(id => id is not null)
            .ToArray();
        Assert.Equal(18, ids.Length);
        Assert.All(ids, id => Assert.StartsWith("{x:Bind ", id));
        Assert.Contains("{x:Bind local:ContainerRowText.HealthCellId(Id)}", ids);
    }

    [Fact]
    public void PublishedPortOverviewBindsSelectionAndAccessibleBrowserAction()
    {
        var dialog = LoadSources()["ContainerDetailsDialog.xaml"];
        var picker = Assert.Single(dialog.Descendants(presentation + "ComboBox"),
            element => (string?)element.Attribute(xaml + "Uid") == "PublishedPortSchemePicker");
        Assert.Equal("{x:Bind PortLinks.SelectedSchemeIndex, Mode=TwoWay}",
            (string?)picker.Attribute("SelectedIndex"));
        var candidates = Assert.Single(dialog.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute(xaml + "Uid") == "PublishedPortCandidates");
        Assert.Equal("{x:Bind PortLinks.Candidates, Mode=OneWay}", (string?)candidates.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind PortLinks.SelectedCandidate, Mode=TwoWay}",
            (string?)candidates.Attribute("SelectedItem"));
        var open = Assert.Single(dialog.Descendants(presentation + "Button"),
            element => (string?)element.Attribute(xaml + "Uid") == "PublishedPortOpen");
        Assert.Equal("{x:Bind PortLinks.CanOpenInBrowser, Mode=OneWay}",
            (string?)open.Attribute("IsEnabled"));
        Assert.Equal("OpenPublishedPort_Click", (string?)open.Attribute("Click"));
        Assert.Equal("PublishedPortOpen", (string?)open.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Open in browser: the selected published port",
            localizedResources["PublishedPortOpen.AutomationProperties.Name"]);
        Assert.Equal("B", localizedResources["PublishedPortOpen.AccessKey"]);
        Assert.Equal("P", localizedResources["PublishedPortSchemePicker.AccessKey"]);
        Assert.Contains(dialog.Descendants(presentation + "FontIcon"), icon =>
            (string?)icon.Attribute("Glyph") == "\uE774");
    }

    [Fact]
    public void ContainerDetailsActionsMenuPinsVisibleUnavailableReasonItem()
    {
        var dialog = LoadSources()["ContainerDetailsDialog.xaml"];
        var reason = Assert.Single(dialog.Descendants(presentation + "MenuFlyoutItem"),
            item => (string?)item.Attribute(xaml + "Name") == "ActionReasonItem");
        Assert.Equal("ContainerActionUnavailableReason", (string?)reason.Attribute(xaml + "Uid"));
        Assert.Equal("False", (string?)reason.Attribute("IsEnabled"));
        Assert.Equal("Collapsed", (string?)reason.Attribute("Visibility"));
        Assert.Equal("ContainerDetailsActionReason",
            (string?)reason.Attribute("AutomationProperties.AutomationId"));

        var code = SourceTree.Read(@"src\PodWin.App\ContainerDetailsDialog.xaml.cs")
            .ReplaceLineEndings("\n");
        var opening = Assert.Single(Regex.Matches(code,
            @"private void Actions_Opening\([^)]*\).*?(?=\n    private )", RegexOptions.Singleline))
            .Value;
        Assert.Contains("containers.MutationUnavailableReasonText(row)", opening,
            StringComparison.Ordinal);
        Assert.Contains("ActionReasonItem.Text = combinedReason", opening, StringComparison.Ordinal);
        Assert.Contains("ActionReasonItem.Visibility = combinedReason.Length > 0", opening,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerRowActionsMenuPinsVisibleUnavailableReasonItem()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var opening = Assert.Single(Regex.Matches(code,
            @"private void RowActions_Opening\([^)]*\).*?(?=\n    private )", RegexOptions.Singleline))
            .Value;

        Assert.Contains("ViewModel.MutationUnavailableReasonText(row)", opening,
            StringComparison.Ordinal);
        Assert.Contains("reasonItem.Text = reason", opening, StringComparison.Ordinal);
        Assert.Contains("reasonItem.Visibility = reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed",
            opening, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowContainerMutationReturnsViewModelSuccess()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        var shell = SourceTree.Read(@"src\PodWin.App\ShellPages.cs")
            .ReplaceLineEndings("\n");
        var mutation = Assert.Single(Regex.Matches(source,
            @"private async Task<bool> MutateContainerAsync\(.*?(?=\n    private )",
            RegexOptions.Singleline)).Value;

        Assert.Contains("var success = false;", mutation, StringComparison.Ordinal);
        Assert.Contains("success = await viewModel.Containers.MutateAsync(", mutation,
            StringComparison.Ordinal);
        Assert.Contains("return success;", mutation, StringComparison.Ordinal);
        Assert.Contains(
            "Func<ContainerSummary, ContainerMutationAction, XamlRoot?, Task<bool>>",
            shell,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerMutationRefreshAppliesFullInventoryInMainWindow()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        var viewModel = SourceTree.Read(
            @"src\PodWin.Presentation\ContainersViewModel.Mutations.cs")
            .ReplaceLineEndings("\n");
        var mutation = Assert.Single(Regex.Matches(source,
            @"private async Task<bool> MutateContainerAsync\(.*?(?=\n    private )",
            RegexOptions.Singleline)).Value;
        var apply = Assert.Single(Regex.Matches(source,
            @"private void ApplyContainerMutationInventory\(.*?(?=\n    private )",
            RegexOptions.Singleline)).Value;

        Assert.Contains("var session = connectedSession;", mutation, StringComparison.Ordinal);
        Assert.Contains("refreshed =>", mutation, StringComparison.Ordinal);
        Assert.Contains("if (connectedSession == session)", mutation, StringComparison.Ordinal);
        Assert.Contains("ApplyContainerMutationInventory(refreshed);", mutation, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyInventory(refreshed)", mutation, StringComparison.Ordinal);
        Assert.Contains("inventory = snapshot;", apply, StringComparison.Ordinal);
        Assert.Contains("viewModel.Images.Apply(", apply, StringComparison.Ordinal);
        Assert.Contains("viewModel.EnvironmentPage.ApplyInventory(", apply, StringComparison.Ordinal);
        Assert.Contains("ApplySessionStatus();", apply, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(apply, @"ScheduleSnapshotAnnouncement\(", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("viewModel.Containers.Apply(", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("SetNotice(", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("ShellConnected", apply, StringComparison.Ordinal);
        Assert.Contains(
            "if (mutationSession != session || inventorySession != session)\n" +
            "                throw new InvalidOperationException(\"The connected session changed during refresh.\");\n" +
            "            publishRefreshedInventory?.Invoke(refreshed);",
            viewModel,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PageDescriptionWrapsUnderTheTitleInThePageHeader()
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var title = Named(shell, "PageTitle")!;
        var description = Named(shell, "PageDescription")!;
        var header = title.Parent!;
        Assert.Equal(presentation + "Grid", header.Name);
        Assert.Equal("PageHeader", (string?)header.Attribute(xaml + "Name"));
        Assert.Equal("{StaticResource PodWinSpaceSmall}", (string?)header.Attribute("RowSpacing"));
        Assert.Equal(autoRows,
            header.Element(presentation + "Grid.RowDefinitions")!.Elements().Select(row => (string?)row.Attribute("Height")));
        Assert.Equal(new[] { title, description },
            header.Elements().Where(element => !element.Name.LocalName.Contains('.')).ToArray());
        Assert.True((string?)title.Attribute("Grid.Row") is null or "0");
        Assert.Equal("1", (string?)description.Attribute("Grid.Row"));

        Assert.Equal("Wrap", (string?)description.Attribute("TextWrapping"));
        Assert.Null(description.Attribute("MaxLines"));
        Assert.Null(description.Attribute("TextTrimming"));
        Assert.Equal("PageDescription", (string?)description.Attribute("AutomationProperties.AutomationId"));
        Assert.Null(description.Attribute("AutomationProperties.Name"));

        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        Assert.Matches(@"PageDescription\.Text = page switch\n\s*\{[\s\S]*?\n\s*\};\n", code);
        Assert.DoesNotContain("ToolTipService.SetToolTip(PageDescription", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionStatusButtonSitsInTitleBarAndSurfacesStatusWithThemedGlyphs()
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var button = Named(shell, "SessionStatusButton")!;
        Assert.Equal(presentation + "DropDownButton", button.Name);
        Assert.Equal(presentation + "TitleBar.RightHeader", button.Parent!.Name);
        Assert.Equal("Q", (string?)button.Attribute("AccessKey"));
        Assert.Equal("SessionStatusButton", (string?)button.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("ShellSessionStatusButton", (string?)button.Attribute(xaml + "Uid"));
        Assert.Equal("Q", localizedResources.GetValueOrDefault("ShellSessionStatusButton.AccessKey"));
        Assert.Equal("False", (string?)button.Attribute("TitleBar.IsDragRegion"));
        Assert.Equal(1, shell.Descendants().Count(element => (string?)element.Attribute("AccessKey") == "Q"));

        var flyout = Named(shell, "SessionStatusFlyout")!;
        Assert.Equal(presentation + "Flyout", flyout.Name);
        Assert.Equal("ScrollViewer", flyout.Elements().Single(element => element.Name.LocalName == "ScrollViewer").Name.LocalName);
        Assert.Contains(Named(shell, "SessionFlyout"), flyout.Descendants());
        Assert.Equal("SessionFlyout", (string?)FlyoutPresenterSetter(shell)?.Attribute("Value"));
        Assert.Contains(button, Named(shell, "SessionStatusText")!.Ancestors());
        foreach (var control in new[]
        {
            "SessionPicker", "DiscoverButton", "ConnectButton", "SwitchSessionButton", "CreateOwnedSessionButton",
            "ReconnectOwnedSessionButton", "ObserveOwnedSessionButton", "TerminateOwnedSessionButton",
            "SessionCapabilityText", "SessionFlyoutGuidance", "OwnedSessionStatusText", "RuntimeText"
        })
        {
            var element = Named(shell, control)!;
            Assert.Contains(flyout, element.Ancestors());
        }

        var glyphs = button.Descendants(presentation + "FontIcon")
            .Select(icon => (string?)icon.Attribute(xaml + "Name"))
            .Where(name => name is not null)
            .ToArray();
        var expectedGlyphs = new[]
        {
            "SessionStatusNeutralGlyph", "SessionStatusSuccessGlyph", "SessionStatusCautionGlyph", "SessionStatusCriticalGlyph",
            "FlyoutBadgeNeutralGlyph", "FlyoutBadgeSuccessGlyph", "FlyoutBadgeCautionGlyph", "FlyoutBadgeCriticalGlyph",
        };
        Assert.Equal(expectedGlyphs, glyphs);
        Assert.DoesNotContain(button.DescendantsAndSelf(), element =>
            element.Attributes().Any(attribute => attribute.Value.Contains('#', StringComparison.Ordinal)));
        var statusText = Named(shell, "SessionStatusText");
        Assert.NotNull(statusText);
        Assert.Equal("{StaticResource PodWinTitleBarPillTextStyle}", (string?)statusText.Attribute("Style"));

        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        Assert.Matches(@"private void UpdateControls\(\)\n\s*\{[\s\S]*?\n\s*ApplySessionStatus\(\);\n\s*\}", code);
        Assert.Contains("SessionStatusRetainedUnusableCompact", code);
        Assert.Contains("ToolTipService.SetToolTip(SessionStatusButton, status.AutomationName)", code);
        Assert.Contains("viewModel.Containers.PropertyChanged += Containers_PropertyChanged;", code);
        Assert.Contains("viewModel.Containers.PropertyChanged -= Containers_PropertyChanged;", code);
        Assert.Contains("parts.Flyout.Hide()",
            SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"));
        Assert.DoesNotContain("Application.Current.Resources", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionFlyoutContentIsCappedAtTheMinimumWindowWidthInsideItsScrollViewer()
    {
        var shell = LoadSources()["MainWindow.xaml"];
        var scroll = Named(shell, "SessionFlyoutScroll");
        Assert.NotNull(scroll);
        Assert.Equal("ScrollViewer", scroll!.Name.LocalName);
        var flyout = Named(shell, "SessionFlyout")!;
        Assert.Equal("420", (string?)flyout.Attribute("MaxWidth"));
        Assert.Contains(flyout, scroll.Descendants());
    }

    [Fact]
    public void TitleBarSearchAndInsetCorrectionUseExtractedShellHosts()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var correction = SourceTree.Read(@"src\PodWin.App\Shell\TitleBarInsetCorrection.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "titleBarInsets = new(\n" +
            "            ShellTitleBar,\n" +
            "            AppWindow.TitleBar,\n" +
            "            AppWindow.Id,\n" +
            "            WinRT.Interop.WindowNative.GetWindowHandle(this));",
            window);
        Assert.Contains("SizeChanged=\"Root_SizeChanged\"", SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        Assert.Contains("VisualStateManager.GoToState(CommandPaletteButton, state, false);", window);
        Assert.Contains(
            "private async void CommandPaletteButton_Click(object sender, RoutedEventArgs e) =>\n" +
            "        await paletteHost.ShowAsync();",
            window);
        Assert.DoesNotContain("new CommandPaletteDialog", window);
        Assert.Contains("TitleBarLayout.CorrectedInsets(", correction);
        Assert.Contains("GridLength(widthDip, GridUnitType.Pixel)", correction);
        Assert.Contains("microsoft/microsoft-ui-xaml#10344", correction);
        Assert.Contains("SetRegionRects(NonClientRegionKind.Passthrough, regions)", correction);
    }

    private static Dictionary<string, XDocument> LoadSources()
    {
        const string prefix = "PodWin.UiSource.";
        var assembly = typeof(UiSourceContractTests).Assembly;
        var sources = new Dictionary<string, XDocument>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing embedded UI source: {name}");
            sources.Add(name[prefix.Length..], XDocument.Load(stream));
        }
        return sources;
    }

    private static List<string> CheckContracts(
        Dictionary<string, XDocument> sources,
        Dictionary<string, string>? resources = null)
    {
        var errors = new List<string>();
        resources ??= localizedResources;
        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        foreach (var destination in destinations)
        {
            var file = $"{destination}Page.xaml";
            var root = sources.GetValueOrDefault(file)?.Root;
            Require(root?.Name == presentation + "Page" &&
                (string?)root.Attribute(xaml + "Class") == $"PodWin.App.{destination}Page", $"{file}: page class");
        }

        if (!sources.TryGetValue("MainWindow.xaml", out var shell))
        {
            errors.Add("MainWindow.xaml: missing embedded source");
            return errors;
        }
        Require(shell.Root?.Name == presentation + "Window" &&
            (string?)shell.Root.Attribute(xaml + "Class") == "PodWin.App.MainWindow", "MainWindow.xaml: shell class");
        var navigation = Named(shell, "Navigation");
        var menu = navigation?.Element(presentation + "NavigationView.MenuItems")
            ?.Elements(presentation + "NavigationViewItem")
            .Select(item =>
            {
                var uid = (string?)item.Attribute(xaml + "Uid");
                var content = uid is null ? null : resources.GetValueOrDefault($"{uid}.Content");
                return $"{(string?)item.Attribute("Tag")}:{content}";
            }) ?? [];
        Require(menu.SequenceEqual(destinations.Take(6).Select(name => $"{name.ToLowerInvariant()}:{name}")
            .Append("agentsandboxes:Agent Sandboxes")),
            "MainWindow.xaml: navigation menu order, tags, and labels");
        Require((string?)navigation?.Attribute("IsSettingsVisible") == "True", "MainWindow.xaml: built-in Settings entry");
        Require((string?)Named(shell, "ContentFrame")?.Attribute("IsNavigationStackEnabled") == "False",
            "MainWindow.xaml: single navigation history");
        var frame = Named(shell, "ContentFrame");
        var pageGrid = Named(shell, "PageHeader")?.Parent;
        var notices = Named(shell, "ShellActionNotices");
        Require(pageGrid?.Name == presentation + "Grid" && RowHeights(pageGrid).SequenceEqual(["Auto", "Auto", "*", "Auto"]),
            "MainWindow.xaml: page rows are header, notices, content, command layout");
        Require(Named(shell, "PageTitle")?.Parent == Named(shell, "PageHeader") &&
            (string?)Named(shell, "PageDescription")?.Attribute("Grid.Row") == "1" &&
            Named(shell, "PageDescription")?.Ancestors().Contains(Named(shell, "PageHeader")) == true,
            "MainWindow.xaml: PageDescription wraps under the title in PageHeader");
        Require(notices?.Parent == pageGrid && (string?)notices?.Attribute("Grid.Row") == "1" &&
            Named(shell, "Notice")?.Ancestors().Contains(notices) == true &&
            notices.Descendants(presentation + "InfoBar")
                .Any(bar => (string?)bar.Attribute(xaml + "Uid") == "ShellSettingsNotice"),
            "MainWindow.xaml: ShellActionNotices holds the notice and settings InfoBars in page row 1");
        var runtimeVersionNotice = Named(shell, "RuntimeVersionNotice");
        Require(runtimeVersionNotice?.Ancestors().Contains(notices) == true &&
            runtimeVersionNotice.ElementsBeforeSelf().Contains(Named(shell, "Notice")),
            "MainWindow.xaml: RuntimeVersionNotice follows the action notice");
        Require((string?)runtimeVersionNotice?.Attribute("Severity") == "Informational" &&
            (string?)runtimeVersionNotice.Attribute("IsClosable") == "True" &&
            (string?)runtimeVersionNotice.Attribute("AutomationProperties.LiveSetting") == "Polite" &&
            (string?)runtimeVersionNotice.Attribute(xaml + "Uid") == "RuntimeVersionNotice" &&
            (string?)runtimeVersionNotice.Attribute("IsOpen") ==
                "{x:Bind viewModel.IsRuntimeVersionNoticeOpen, Mode=TwoWay}",
            "MainWindow.xaml: RuntimeVersionNotice is accessible, closable, and informational");
        var contentHost = Named(shell, "PageContentHost");
        Require(contentHost?.Parent == pageGrid &&
                (string?)contentHost?.Attribute("Grid.Row") == "2" &&
                frame?.Parent == contentHost &&
                (string?)frame?.Attribute("Grid.Row") is null or "0",
            "MainWindow.xaml: ContentFrame is page row 2");
        Require(pageGrid!.Elements(presentation + "Grid")
                .Any(grid => (string?)grid.Attribute("Style") == "{StaticResource PodWinCommandLayoutStyle}" &&
                    (string?)grid.Attribute("Grid.Row") == "3"),
            "MainWindow.xaml: command layout is page row 3");
        var statusButton = Named(shell, "SessionStatusButton");
        var statusFlyout = Named(shell, "SessionStatusFlyout");
        var flyoutRoot = Named(shell, "SessionFlyout");
        var paletteButton = Named(shell, "CommandPaletteButton");
        Require(paletteButton?.Name == presentation + "Button" &&
            paletteButton.Parent?.Name == presentation + "TitleBar.Content" &&
            paletteButton.Ancestors(presentation + "TitleBar").Any() &&
            (string?)paletteButton.Attribute("AccessKey") == "O",
            "MainWindow.xaml: CommandPaletteButton is in TitleBar Content with access key O");
        Require((string?)paletteButton?.Attribute("AutomationProperties.AutomationId") == "CommandPaletteButton" &&
            (string?)paletteButton.Attribute("AutomationProperties.AcceleratorKey") == "Control+K" &&
            (string?)paletteButton.Attribute("Click") == "CommandPaletteButton_Click" &&
            (string?)paletteButton.Attribute("TitleBar.IsDragRegion") == "False",
            "MainWindow.xaml: CommandPaletteButton has stable keyboard and automation contracts");
        Require(statusButton?.Name == presentation + "DropDownButton" &&
            (string?)statusButton.Attribute("AccessKey") == "Q" &&
            statusButton.Parent?.Name == presentation + "TitleBar.RightHeader" &&
            statusButton.Ancestors(presentation + "TitleBar").Any(),
            "MainWindow.xaml: SessionStatusButton is in TitleBar RightHeader with access key Q");
        Require(statusFlyout?.Ancestors().Contains(statusButton) == true &&
            flyoutRoot?.Ancestors().Contains(statusFlyout) == true &&
            (string?)FlyoutPresenterSetter(shell)?.Attribute("Value") == "SessionFlyout",
            "MainWindow.xaml: SessionFlyout is the content of SessionStatusFlyout");
        bool InFlyout(string name) => Named(shell, name)?.Ancestors().Contains(flyoutRoot) == true;
        string[] flyoutControls = ["SessionPicker", "DiscoverButton", "ConnectButton", "SwitchSessionButton",
                "SessionCapabilityText", "SessionFlyoutGuidance", "TerminateOwnedSessionButton",
                "OwnedSessionStatusText", "RuntimeText"];
        Require(flyoutControls.All(InFlyout),
            "MainWindow.xaml: session controls live inside SessionFlyout");
        Require(statusButton?.Descendants(presentation + "FontIcon")
                .All(icon => !icon.Attributes().Any(attribute => attribute.Value.Contains('#', StringComparison.Ordinal))) == true,
            "MainWindow.xaml: status glyphs are unthemed FontIcons");
        var captionGap = sources.GetValueOrDefault("DesignResources.xaml")?.Root?.Elements()
            .SingleOrDefault(element =>
                (string?)element.Attribute(xaml + "Key") == "TitleBarMinDragRegionWidth");
        Require(statusButton?.Attribute("Margin") is null &&
            captionGap?.Name.LocalName == "StaticResource" &&
            (string?)captionGap.Attribute("ResourceKey") == "PodWinSpaceLarge",
            "MainWindow.xaml: TitleBar caption gap is tokenized at 16 DIP");
        var shortcuts = shell.Descendants(presentation + "KeyboardAccelerator").ToArray();
        Require(shortcuts.Where(key => (string?)key.Attribute("Modifiers") == "Control" &&
                ((string?)key.Attribute("Key"))?.StartsWith("Number", StringComparison.Ordinal) == true)
            .Select(key => (string?)key.Attribute("Key")).SequenceEqual(Enumerable.Range(1, 6).Select(i => $"Number{i}")),
            "MainWindow.xaml: Ctrl+1 through Ctrl+6");
        Require(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"))
                .Contains("(VirtualKey)188", StringComparison.Ordinal),
            "MainWindow.xaml.cs: Ctrl+, uses VirtualKey 188");
        Require(shortcuts.Any(key => (string?)key.Attribute("Key") == "K" &&
            (string?)key.Attribute("Modifiers") == "Control"),
            "MainWindow.xaml: Ctrl+K command palette");
        Require(shortcuts.Any(key => (string?)key.Attribute("Key") == "Left" &&
            (string?)key.Attribute("Modifiers") == "Menu"), "MainWindow.xaml: Alt+Left");

        foreach (var name in new[] { "SessionPicker", "DiscoverButton", "ConnectButton", "SwitchSessionButton",
                 "SessionCapabilityText", "SessionFlyoutGuidance" })
            Require((string?)Named(shell, name)?.Attribute("AutomationProperties.AutomationId") == name,
                $"MainWindow.xaml: {name} automation ID");
        var busy = Named(shell, "BusyRing");
        Require((string?)busy?.Attribute(xaml + "Uid") == "ShellBusyRing" &&
            busy?.Attribute("AutomationProperties.Name") is null &&
            resources.GetValueOrDefault("ShellBusyRing.AutomationProperties.Name") == "WSLc operation in progress",
            "MainWindow.xaml: busy accessible name");
        var description = Named(shell, "PageDescription");
        var foreground = (string?)description?.Attribute("Foreground");
        if (foreground is null &&
            (string?)description?.Attribute("Style") == "{StaticResource PodWinDescriptionStyle}" &&
            sources.TryGetValue("DesignResources.xaml", out var design))
        {
            foreground = (string?)design.Descendants(presentation + "Style")
                .SingleOrDefault(style => (string?)style.Attribute(xaml + "Key") == "PodWinDescriptionStyle")
                ?.Elements(presentation + "Setter")
                .SingleOrDefault(setter => (string?)setter.Attribute("Property") == "Foreground")?.Attribute("Value");
        }
        Require(foreground ==
            "{ThemeResource TextFillColorSecondaryBrush}", "MainWindow.xaml: description theme brush");

        Require(sources.TryGetValue("ContainersPage.xaml", out var containers) &&
            containers.Descendants(presentation + "AutoSuggestBox").Any(control =>
                (string?)control.Attribute(xaml + "Uid") == "ContainerFilter"),
            "ContainersPage.xaml: filter accessible name");
        foreach (var destination in new[] { "Containers", "Images", "Volumes" })
        {
            var file = $"{destination}Page.xaml";
            Require(sources.TryGetValue(file, out var page) &&
                page.Descendants(presentation + "ListView").Any(control =>
                    (string?)control.Attribute("AutomationProperties.Name") == $"WSLc {destination.ToLowerInvariant()}" ||
                    (destination == "Containers" &&
                        (string?)control.Attribute(xaml + "Uid") == "ContainerList") ||
                    (destination == "Images" && (string?)control.Attribute(xaml + "Uid") == "ImagesList") ||
                    (destination == "Volumes" && (string?)control.Attribute(xaml + "Uid") == "VolumesList")),
                $"{file}: inventory accessible name");
        }

        Require(sources.TryGetValue("App.xaml", out var app) &&
            app.Descendants(presentation + "ResourceDictionary.MergedDictionaries")
                .Elements(XName.Get("XamlControlsResources", "using:Microsoft.UI.Xaml.Controls")).Any(),
            "App.xaml: WinUI control resources");
        var themePicker = sources.TryGetValue("SettingsPage.xaml", out var settings) ? Named(settings, "ThemePicker") : null;
        var themePickerUid = (string?)themePicker?.Attribute(xaml + "Uid");
        Require(themePickerUid == "SettingsAppearancePicker" &&
            localizedResources.GetValueOrDefault(themePickerUid + ".AutomationProperties.Name") == "Appearance",
            "SettingsPage.xaml: appearance accessible name");
        Require(themePicker?.Elements(presentation + "ComboBoxItem")
            .Select(item => (string?)item.Attribute(xaml + "Uid"))
            .Select(uid => uid is not null ? localizedResources.GetValueOrDefault(uid + ".Content") : null)
            .SequenceEqual(["Use Windows setting", "Light", "Dark"]) == true,
            "SettingsPage.xaml: system/light/dark choices");

        if (!sources.TryGetValue("AboutSection.xaml", out var about) ||
            about.Root?.Name != presentation + "UserControl" ||
            (string?)about.Root.Attribute(xaml + "Class") != "PodWin.App.AboutSection")
        {
            errors.Add("AboutSection.xaml: user control class");
            return errors;
        }
        foreach (var (name, automationId) in new[]
        {
            ("LicenseButton", "AboutLicenseButton"),
            ("NoticeButton", "AboutNoticeButton"),
            ("ThirdPartyNoticesButton", "AboutThirdPartyNoticesButton")
        })
        {
            var button = Named(about, name);
            Require(button?.Name == presentation + "HyperlinkButton",
                $"AboutSection.xaml: {name} is a hyperlink button");
            Require(((string?)button?.Attribute("AutomationProperties.Name"))?.StartsWith(
                    "{x:Bind ViewModel.", StringComparison.Ordinal) == true,
                "AboutSection.xaml: button accessible name");
            Require((string?)button?.Attribute("AutomationProperties.AutomationId") == automationId,
                "AboutSection.xaml: button automation ID");
            Require(((string?)button?.Attribute("AccessKey"))?.StartsWith(
                    "{x:Bind ViewModel.", StringComparison.Ordinal) == true,
                "AboutSection.xaml: button access key");
            Require(((string?)button?.Attribute("Command"))?.StartsWith(
                    "{x:Bind ViewModel.", StringComparison.Ordinal) == true &&
                (string?)button?.Attribute("IsTabStop") != "False",
                "AboutSection.xaml: keyboard-operable command");
        }
        return errors;
    }

    private static IEnumerable<string?> RowHeights(XElement? grid) =>
        grid?.Element(presentation + "Grid.RowDefinitions")?.Elements().Select(row => (string?)row.Attribute("Height"))
        ?? [];

    // The flyout presenter carries the UIA id via a Style setter because the flyout's inner Grid is not the UIA peer.
    private static XElement? FlyoutPresenterSetter(XDocument shell) =>
        Named(shell, "SessionStatusFlyout")?.Descendants(presentation + "Setter")
            .SingleOrDefault(setter => (string?)setter.Attribute("Property") == "AutomationProperties.AutomationId");

    private static XElement? Named(XDocument document, string name) =>
        document.Descendants().SingleOrDefault(element => (string?)element.Attribute(xaml + "Name") == name);
}
