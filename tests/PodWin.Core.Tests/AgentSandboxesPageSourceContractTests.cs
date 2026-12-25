using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class AgentSandboxesPageSourceContractTests
{
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void McpStateInfoBarWrapsTheLiveStatusAndBindsSeverity()
    {
        var page = Load();
        var infoBar = page.Descendants(ui + "InfoBar").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpState");

        Assert.Equal("{x:Bind ViewModel.McpStateTitle, Mode=OneWay}", (string?)infoBar.Attribute("Title"));
        Assert.Equal("{x:Bind ViewModel.HostStatus, Mode=OneWay}", (string?)infoBar.Attribute("Message"));
        Assert.Empty(infoBar.Descendants(ui + "TextBlock"));
        Assert.Null(infoBar.Attribute("Height"));
        Assert.Null(infoBar.Attribute("Padding"));
        Assert.Null(infoBar.Attribute("Margin"));
        Assert.Equal("{x:Bind local:AgentSandboxesPage.McpSeverity(ViewModel.McpState, ViewModel.RuntimeAvailability), Mode=OneWay}",
            (string?)infoBar.Attribute("Severity"));
        Assert.Equal("{x:Bind ViewModel.IsStatusInfoVisible, Mode=OneWay}", (string?)infoBar.Attribute("IsOpen"));
    }

    // The status beside the heading is never cut: it has no line limit and no ellipsis, and it wraps when the row it stands in
    // is narrower than it is. (It used to be trimmed to one line, and it read "MCP..." next to a heading at large text.)
    [Fact]
    public void McpBadgeNeverTrimsItsTextAndWrapsWhenTheRowIsNarrowerThanIt()
    {
        var page = Load();
        var badge = Assert.Single(page.Descendants(ui + "TextBlock"), element =>
        (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpBadge");

        Assert.Equal("Wrap", (string?)badge.Attribute("TextWrapping"));
        Assert.Null(badge.Attribute("MaxLines"));
        Assert.Null(badge.Attribute("TextTrimming"));
        Assert.Equal("{x:Bind ViewModel.McpBadgeText, Mode=OneWay}", (string?)badge.Attribute("Text"));
    }

    // The heading, the status and the action of the connection card stand in one WrapRow, as the toolbars of the pages do. Each
    // keeps its natural width, whatever the text size or the language, and what doesn't fit moves to the next line, so the
    // heading is not squeezed into a few letters per line and the status is not cut. The action stays at the end of the row
    // when it shares it. No Grid column, no horizontal StackPanel around the status and no visual state decides how wide any of
    // them may be. (Visual states that once moved the action never applied: they were declared on a Grid inside the page's
    // ScrollViewer, and a page looks for its states on the root of its content, which is the ScrollViewer.)
    [Fact]
    public void TheHeadingTheMcpStatusAndTheActionShareOneWrapRowSoNoneIsSqueezedByAnother()
    {
        var page = Load();
        var header = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "AgentConnectionHeader");
        var badgeContainer = Assert.Single(header.Descendants(ui + "Border"), element =>
            (string?)element.Attribute(xaml + "Name") == "AgentMcpBadgeContainer");
        var badge = Assert.Single(badgeContainer.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpBadge");

        Assert.Equal("WrapRow", header.Name.LocalName);
        Assert.Equal(
            ["AgentSandboxesConnectionHeading", "AgentMcpBadgeContainer", "AgentConnectionActions"],
            header.Elements().Select(child =>
                (string?)child.Attribute(xaml + "Uid") ?? (string?)child.Attribute(xaml + "Name")));
        Assert.Null(header.Attribute("ColumnDefinitions"));
        Assert.All(header.Elements(), child => Assert.DoesNotContain(
            child.Attributes(), attribute => attribute.Name.LocalName.StartsWith("Grid.", StringComparison.Ordinal)));
        Assert.DoesNotContain(
            badge.Ancestors().TakeWhile(ancestor => ancestor != header),
            ancestor => ancestor.Name.LocalName == "Grid" ||
                string.Equals((string?)ancestor.Attribute("Orientation"), "Horizontal", StringComparison.Ordinal));
        Assert.Equal("{StaticResource PodWinPillStyle}", (string?)badgeContainer.Attribute("Style"));

        // Only the action asks for the end of the row.
        var atEnd = Assert.Single(page.Descendants(), element =>
            element.Attributes().Any(attribute => attribute.Name.LocalName == "WrapRow.AlignEnd"));
        Assert.Equal("AgentConnectionActions", (string?)atEnd.Attribute(xaml + "Name"));
        Assert.Equal("True", atEnd.Attributes().Single(attribute => attribute.Name.LocalName == "WrapRow.AlignEnd").Value);
        Assert.Same(atEnd, header.Elements().Last());

        // The page has no visual state for the card and no code that lays it out: the row does.
        Assert.DoesNotContain(
            page.Descendants(), element => element.Name.LocalName.StartsWith("VisualState", StringComparison.Ordinal));
        var code = SourceTree.ReadCode(@"src\PodWin.App\AgentSandboxesPage.xaml.cs");
        foreach (var layoutCode in new[] { "GoToState", "UISettings", "TextScaleFactor" })
            Assert.DoesNotContain(layoutCode, code, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionActionsShareTheHeadingRowAndTheScopeUsesOneCaption()
    {
        var page = Load();
        var header = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "AgentConnectionHeader");
        Assert.Equal("WrapRow", header.Name.LocalName);
        var actions = Assert.Single(header.Elements(ui + "StackPanel"), element =>
            (string?)element.Attribute(xaml + "Name") == "AgentConnectionActions");
        Assert.Contains(actions.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpEnable");
        Assert.Contains(actions.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpDisable");
        Assert.DoesNotContain(actions.Descendants(), element =>
            ((string?)element.Attribute("AutomationProperties.AutomationId") ?? "").StartsWith("AgentMcpCopy", StringComparison.Ordinal));
        Assert.DoesNotContain(page.Descendants(ui + "InfoBar"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesScopeInfo");
        var qualifier = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesPolicyQualifier");
        Assert.Null(qualifier.Attribute("Visibility"));
        var help = Assert.Single(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesScopeHelp");
        Assert.Single(help.Descendants(ui + "Flyout"));
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpStatus");
    }

    [Fact]
    public void LastActionUsesAnErrorInfoBarWithCollapsibleDetails()
    {
        var page = Load();
        var infoBar = Assert.Single(page.Descendants(ui + "InfoBar"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesLastAction");

        Assert.Equal("{x:Bind ViewModel.HasLastAction, Mode=OneWay}", (string?)infoBar.Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.LastAction, Mode=OneWay}", (string?)infoBar.Attribute("Message"));
        Assert.Equal("{x:Bind local:AgentSandboxesPage.ActionSeverity(ViewModel.HasLastActionError), Mode=OneWay}",
            (string?)infoBar.Attribute("Severity"));
        Assert.Null(infoBar.Attribute("AutomationProperties.ItemStatus"));
        var detail = Assert.Single(infoBar.Descendants(ui + "Expander"));
        Assert.Equal("{x:Bind ViewModel.HasLastActionError, Mode=OneWay}",
            (string?)detail.Attribute("Visibility"));
        Assert.Contains(detail.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind ViewModel.LastActionErrorDetail, Mode=OneWay}");
        var detailText = Assert.Single(detail.Descendants(ui + "TextBlock"));
        Assert.Equal("{StaticResource BodyTextBlockStyle}", (string?)detailText.Attribute("Style"));
        Assert.Null(detailText.Attribute("FontFamily"));
        var code = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "public static InfoBarSeverity ActionSeverity(bool hasError) =>\n" +
            "        hasError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;",
            code, StringComparison.Ordinal);
        Assert.Contains("#if PODWIN_UI_SMOKE", code, StringComparison.Ordinal);
        Assert.Contains(
            "AutomationProperties.SetItemStatus(\n" +
            "            AgentSandboxesLastAction, ActionSeverity(ViewModel.HasLastActionError).ToString());",
            code, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyStateKeepsTheGuideWithoutAConnectAction()
    {
        var page = Load();
        var emptyState = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesEmptyState");

        Assert.Null(emptyState.Attribute("ActionAutomationId"));
        Assert.Equal("AgentSandboxesEmptyStateTitle", (string?)emptyState.Attribute("TitleAutomationId"));
        Assert.Equal("False",
            (string?)emptyState.Attribute("IsActionVisible"));
        Assert.Equal("{x:Bind ViewModel.EmptyStateSubtitle, Mode=OneWay}",
            (string?)emptyState.Attribute("Subtitle"));
        Assert.Equal("{x:Bind ViewModel.EmptyStateLinkText, Mode=OneWay}",
            (string?)emptyState.Attribute("LinkText"));
        Assert.Equal("AgentSandboxesMcpSetupGuideLink",
            (string?)emptyState.Attribute("LinkAutomationId"));
        Assert.Equal("RuntimeUnavailableGuide_Click", (string?)emptyState.Attribute("LinkClick"));
        Assert.DoesNotContain("AgentMcpConnectSession",
            SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpConnectSession");
    }

    [Fact]
    public void EmptyStateStaysAheadOfSecondarySectionsAndFirstRunActionsRemainReachable()
    {
        var page = Load();
        var ordered = page.Descendants().ToList();
        var emptyState = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesEmptyState");
        var registry = page.Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Uid") == "AgentSandboxesRegistryHeading");
        var refresh = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesRefresh");
        var scope = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesPolicyQualifier");
        var retained = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesRetainedHeading");

        Assert.True(ordered.IndexOf(registry) < ordered.IndexOf(emptyState));
        Assert.True(ordered.IndexOf(refresh) < ordered.IndexOf(emptyState));
        Assert.True(ordered.IndexOf(emptyState) < ordered.IndexOf(scope));
        Assert.True(ordered.IndexOf(emptyState) < ordered.IndexOf(retained));

        var shell = Load("MainWindow.xaml");
        var setupCard = shell.Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Name") == "FirstRunSetupCard");
        var setupScroll = Assert.Single(setupCard.Descendants(ui + "ScrollViewer"));
        Assert.Equal("True", (string?)setupScroll.Attribute("BringIntoViewOnFocusChange"));
        Assert.All(
            ["FirstRunCheckAgain", "FirstRunStorageAction", "FirstRunSessionAction"],
            automationId => Assert.Single(setupScroll.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == automationId));
    }

    [Fact]
    public void ConnectSessionIsNotInsideTheMcpCard()
    {
        var page = Load();
        var card = page.Descendants(ui + "Border").Single(element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinCardStyle}" &&
            element.Descendants().Any(child =>
                (string?)child.Attribute("AutomationProperties.AutomationId") == "AgentMcpEnable"));

        Assert.DoesNotContain(card.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpConnectSession");
    }

    [Fact]
    public void EnableIsAlwaysAccentAndClientConfigurationKeepsTheWholeEndpointReadable()
    {
        var page = Load();
        var enable = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpEnable");
        var endpoint = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpEndpoint");

        Assert.Equal("{StaticResource AccentButtonStyle}", (string?)enable.Attribute("Style"));
        Assert.Equal("{x:Bind ViewModel.McpEndpointPreview, Mode=OneWay}", (string?)endpoint.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.HasMcpEndpointPreview, Mode=OneWay}", (string?)endpoint.Attribute("Visibility"));
        Assert.Equal("Wrap", (string?)endpoint.Attribute("TextWrapping"));
        Assert.Null(endpoint.Attribute("TextTrimming"));
        Assert.Equal(
            "{x:Bind ViewModel.McpEndpointPreview, Mode=OneWay}",
            (string?)endpoint.Attribute("ToolTipService.ToolTip"));
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpCopyConfig");
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpRawConfiguration");
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpClientConfiguration");
    }

    [Fact]
    public void SandboxCardsLabelIdsAndKeepSemanticPillsAndKillControls()
    {
        var page = Load();
        foreach (var (uid, text) in new[]
        {
            ("AgentSandboxIdLabel", "Sandbox"),
            ("AgentSandboxContainerIdLabel", "Container")
        })
        {
            var label = Assert.Single(page.Descendants(ui + "TextBlock"), element =>
                (string?)element.Attribute(xaml + "Uid") == uid);
            Assert.Equal("Raw", (string?)label.Attribute("AutomationProperties.AccessibilityView"));
            Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)label.Attribute("Style"));
            Assert.Equal(text, LocalizationTests.English.GetString(uid + ".Text"));
        }

        var list = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesList");
        var ids = list.Descendants(ui + "TextBlock").Where(element =>
            (string?)element.Attribute("AutomationProperties.Name") is "{x:Bind IdName}" or
            "{x:Bind ContainerIdName}").ToArray();
        Assert.Equal(2, ids.Length);
        Assert.All(ids, id => Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)id.Attribute("FontFamily")));
        var copySandbox = Assert.Single(list.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Click") == "CopyId_Click");
        var copyContainer = Assert.Single(list.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Click") == "CopyContainerId_Click");
        Assert.Equal("{x:Bind ShortIdText}", (string?)copySandbox.ElementsBeforeSelf().Last().Attribute("Text"));
        Assert.Equal("{x:Bind ContainerShortId}", (string?)copyContainer.ElementsBeforeSelf().Last().Attribute("Text"));

        foreach (var style in new[]
        {
            "PodWinStateRunningPillStyle",
            "PodWinStateAttentionPillStyle",
            "PodWinPillStyle"
        })
            Assert.Contains(page.Descendants(ui + "Border"), element =>
                (string?)element.Attribute("Style") == $"{{StaticResource {style}}}");

        var kill = Assert.Single(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Command") == "{x:Bind KillCommand}");
        Assert.Equal("{StaticResource PodWinStopOnlyButtonStyle}", (string?)kill.Attribute("Style"));
        Assert.Equal("KillButton_Loading", (string?)kill.Attribute("Loading"));
        Assert.Equal("{x:Bind local:AgentSandboxesPage.CanKillSandbox(IsStopPending, KillCommand.IsRunning), Mode=OneWay}",
            (string?)kill.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind KillHelp, Mode=OneWay}",
            (string?)kill.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("{x:Bind KillHelp, Mode=OneWay}",
            (string?)kill.Attribute("ToolTipService.ToolTip"));
        var order = list.Descendants().ToList();
        Assert.True(order.IndexOf(copySandbox) < order.IndexOf(copyContainer) &&
            order.IndexOf(copyContainer) < order.IndexOf(kill));
        var urgentTtl = Assert.Single(page.Descendants(ui + "Border"), element =>
            (string?)element.Attribute("Visibility") == "{x:Bind IsTtlUrgent, Mode=OneWay}");
        Assert.Equal("{StaticResource PodWinStateAttentionPillStyle}", (string?)urgentTtl.Attribute("Style"));
        var neutralTtl = Assert.Single(page.Descendants(ui + "Border"), element =>
            (string?)element.Attribute("Visibility") == "{x:Bind IsTtlNeutral, Mode=OneWay}");
        Assert.Equal("{StaticResource PodWinPillStyle}", (string?)neutralTtl.Attribute("Style"));
        Assert.Contains(kill.Descendants(ui + "ProgressRing"), element =>
            (string?)element.Attribute("IsActive") == "{x:Bind KillCommand.IsRunning, Mode=OneWay}" &&
            (string?)element.Attribute("Visibility") == "{x:Bind KillCommand.IsRunning, Mode=OneWay}");
        Assert.DoesNotContain(kill.Descendants(), element =>
            element.Name.LocalName == "ResourceDictionary" &&
            (string?)element.Attribute("Source") is not null);
        Assert.Contains(kill.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute(xaml + "Uid") == "AgentSandboxKillStoppingLabel");
        var logs = Assert.Single(list.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Click") == "Logs_Click");
        Assert.Equal("{x:Bind local:AgentSandboxesPage.LogsAutomationId(Id)}",
            (string?)logs.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("AgentSandboxLogs", (string?)logs.Attribute(xaml + "Uid"));
        Assert.Equal("Collapsed", (string?)logs.Attribute("Visibility"));
        Assert.Equal("LogsButton_Loaded", (string?)logs.Attribute("Loaded"));
        var code = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs");
        Assert.Contains("CriticalButtonResources", code, StringComparison.Ordinal);
        Assert.Contains("ms-appx:///Styles/CriticalButtonResources.xaml", code,
            StringComparison.Ordinal);
        Assert.Contains("await AgentSandboxLogsNavigation.OpenAsync(", code, StringComparison.Ordinal);
        Assert.Contains("pages.AppLifetimeToken", code, StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedSectionBindsAccessibleConsentActionsWithoutAccentOrLiteralText()
    {
        var page = Load();
        var retained = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesRetainedList");
        Assert.Equal("{x:Bind ViewModel.RetainedStorage.HasItems, Mode=OneWay}",
            (string?)retained.Attribute("Visibility"));
        var remove = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Command") == "{x:Bind RemoveCommand}");
        Assert.Equal("{x:Bind RemoveName}", (string?)remove.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind presentation:RetainedSandboxStorageItemViewModel.RemoveAutomationId(Id)}",
            (string?)remove.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{StaticResource PodWinCriticalButtonStyle}", (string?)remove.Attribute("Style"));
        Assert.Null(remove.Attribute("Loading"));
        var cancel = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Command") == "{x:Bind CancelCommand}");
        Assert.Equal("{x:Bind IsCancelable, Mode=OneWay}", (string?)cancel.Attribute("Visibility"));
        // The notice is the InfoBar's own message, so it is read when the bar opens. The bar says nothing until its
        // automation peer exists, so the page prepares the bar when it is built, as it does for the action result.
        var notice = Assert.Single(page.Descendants(ui + "InfoBar"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesRetainedNotice");
        Assert.Equal("{x:Bind ViewModel.RetainedStorage.Notice, Mode=OneWay}", (string?)notice.Attribute("Message"));
        Assert.Null(notice.Attribute("Title"));
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesRetainedNoticeText");
        var pageCode = SourceTree.ReadCode(@"src\PodWin.App\AgentSandboxesPage.xaml.cs");
        Assert.Contains("InfoBarVoice.Prepare(RetainedNotice)", pageCode, StringComparison.Ordinal);
        Assert.Contains("InfoBarVoice.Prepare(AgentSandboxesLastAction)", pageCode, StringComparison.Ordinal);
        var copyPath = Assert.Single(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("Click") == "CopyRetainedPath_Click");
        Assert.Equal("{x:Bind presentation:RetainedSandboxStorageItemViewModel.CopyPathAutomationId(Id)}",
            (string?)copyPath.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind CopyPathName}", (string?)copyPath.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void RemovalConfirmationScrollsThroughTheSharedConsentLayout()
    {
        var page = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs");
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var layout = SourceTree.Read(@"src\PodWin.App\ConsentLayout.cs");

        Assert.Contains("ContentDialogPresenter.ConfirmAsync", page, StringComparison.Ordinal);
        Assert.Contains("Content = ConsentLayout.Build(content)", presenter, StringComparison.Ordinal);
        Assert.Contains("DefaultButton = ContentDialogButton.Close", presenter, StringComparison.Ordinal);
        Assert.Contains("new ConsentLayoutView", layout, StringComparison.Ordinal);

        var view = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml"));
        Assert.Single(view.Descendants(ui + "ScrollViewer"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ConsentContentScroll");
    }

    private static XDocument Load(string fileName = "AgentSandboxesPage.xaml")
    {
        using var stream = typeof(AgentSandboxesPageSourceContractTests).Assembly
            .GetManifestResourceStream($"PodWin.UiSource.{fileName}")
            ?? throw new InvalidOperationException($"Missing embedded source: {fileName}");
        return XDocument.Load(stream);
    }

    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
}
