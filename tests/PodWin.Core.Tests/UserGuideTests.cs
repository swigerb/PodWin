using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class UserGuideTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Read(string folder, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, folder, file));

    [Theory]
    [InlineData(760, 1, 680, false)]
    [InlineData(680, 1, 680, false)]
    [InlineData(679.99, 1, 680, true)]
    [InlineData(760, 1.5, 680, true)]
    [InlineData(760, 2, 680, true)]
    [InlineData(760, 1.49, 680, false)]
    [InlineData(double.NaN, 2, 680, false)]
    [InlineData(0, 2, 680, false)]
    [InlineData(760, 0.5, 680, false)]
    [InlineData(760, double.NaN, 680, false)]
    public void UserGuideLayoutUsesCompactOnlyForNarrowContentOrLargeText(
        double width,
        double textScale,
        double threshold,
        bool expected)
    {
        Assert.Equal(expected, UserGuideLayout.UseCompactLayout(width, textScale, threshold));
    }

    [Theory]
    [InlineData(false, 0, 0, 200, 200, 200, 200, true)]
    [InlineData(false, 0, -0.5, 200, 200.5, 200, 200, true)]
    [InlineData(false, 0, 1, 200, 202, 200, 200, false)]
    [InlineData(true, 0, 0, 200, 200, 200, 200, true)]
    [InlineData(true, -0.5, 0, 200.5, 200, 200, 200, true)]
    [InlineData(true, 1, 0, 202, 200, 200, 200, false)]
    public void UserGuideSelectionVisibilityUsesTheActiveScrollAxis(
        bool compact,
        double left,
        double top,
        double right,
        double bottom,
        double width,
        double height,
        bool expected)
    {
        Assert.Equal(expected, UserGuideLayout.IsSelectedItemFullyVisible(
            compact, left, top, right, bottom, width, height));
    }

    [Fact]
    public void RowAccessibleNameMatchesVisibleSectionTitle()
    {
        var section = new UserGuideSection("Published ports", "Opening a published port.");

        var name = UserGuideViewModel.RowAccessibleName(section);

        Assert.Equal(section.Title, name);
        Assert.DoesNotContain(nameof(UserGuideSection), name, StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedSandboxDataSectionPinsShippedLabelsAndStates()
    {
        var source = Read("docs", "user-guide.rst");

        Assert.Contains("Retained sandbox data", source, StringComparison.Ordinal);
        Assert.Contains("is always shown", source, StringComparison.Ordinal);
        Assert.Contains("empty state", source, StringComparison.Ordinal);
        Assert.Contains("unavailable notice", source, StringComparison.Ordinal);
        Assert.Contains("Retained", source, StringComparison.Ordinal);
        Assert.Contains("Partially removed", source, StringComparison.Ordinal);
        Assert.Contains("In use", source, StringComparison.Ordinal);
        Assert.Contains("Can't verify", source, StringComparison.Ordinal);
        Assert.Contains("Couldn't read", source, StringComparison.Ordinal);
        Assert.Contains("unexpected content or another verification problem", source,
            StringComparison.Ordinal);
        Assert.Contains("Remove retained data", source, StringComparison.Ordinal);
        Assert.Contains("Remove permanently", source, StringComparison.Ordinal);
        Assert.Contains("Cancel", source, StringComparison.Ordinal);
        Assert.Contains("Checking…", source, StringComparison.Ordinal);
        Assert.Contains("Removing… This can't be canceled.", source, StringComparison.Ordinal);
        Assert.Contains("full sandbox ID", source, StringComparison.Ordinal);
        Assert.Contains("Recycle Bin", source, StringComparison.Ordinal);
        Assert.Contains("can't be undone", source, StringComparison.Ordinal);
        Assert.Contains("Agents can't request this action", source, StringComparison.Ordinal);
        Assert.Contains("no MCP tool removes retained data", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", source);
    }

    [Fact]
    public async Task GuideIsReadVerbatimWithoutRenderingOrLaunchingLinks()
    {
        var guide = Read("docs", "user-guide.rst");
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var model = new UserGuideViewModel(LocalizationTests.English, token =>
        {
            Assert.Equal(cancellation.Token, token);
            calls++;
            return Task.FromResult(guide);
        });
        await model.LoadAsync(cancellation.Token);
        Assert.Equal(1, calls);
        Assert.Equal(guide, model.Content);
        Assert.Equal(LocalizationTests.English.GetString("UserGuideReady"), model.Status);
    }

    [Fact]
    public async Task GuideSelectsTheRequestedSectionByExactTitle()
    {
        var model = new UserGuideViewModel(LocalizationTests.English,
            _ => Task.FromResult(Read("docs", "user-guide.rst")),
            UserGuideViewModel.AgentSandboxesSectionTitle);

        await model.LoadAsync(CancellationToken.None);

        Assert.NotNull(model.SelectedSection);
        Assert.Equal(UserGuideViewModel.AgentSandboxesSectionTitle, model.SelectedSection.Title);
        Assert.Same(model.VisibleSections[model.SelectedSectionIndex], model.SelectedSection);
        Assert.Same(model.Sections[model.SelectedSectionIndex], model.SelectedSection);
        Assert.True(model.SelectedSectionIndex > 0);
        Assert.Contains("MCP setup guide", model.SelectedSection.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuideFallsBackToTheFirstSectionForAnUnknownTitle()
    {
        var model = new UserGuideViewModel(LocalizationTests.English,
            _ => Task.FromResult(Read("docs", "user-guide.rst")), "Not a shipped section");

        await model.LoadAsync(CancellationToken.None);

        Assert.Equal(0, model.SelectedSectionIndex);
        Assert.Same(model.Sections[0], model.SelectedSection);
        Assert.Same(model.VisibleSections[0], model.SelectedSection);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("directory")]
    [InlineData("denied")]
    [InlineData("io")]
    [InlineData("empty")]
    [InlineData("whitespace")]
    public async Task UnavailableGuideShowsSafeExplicitErrorAndClearsPreviousContent(string failure)
    {
        var first = true;
        var model = new UserGuideViewModel(LocalizationTests.English, _ =>
        {
            if (first)
            {
                first = false;
                return Task.FromResult("Previous content");
            }
            return failure switch
            {
                "missing" => throw new FileNotFoundException("private path"),
                "directory" => throw new DirectoryNotFoundException("private path"),
                "denied" => throw new UnauthorizedAccessException("private path"),
                "io" => throw new IOException("private path"),
                "empty" => Task.FromResult(""),
                _ => Task.FromResult(" \r\n ")
            };
        });
        await model.LoadAsync(CancellationToken.None);
        await model.LoadAsync(CancellationToken.None);
        Assert.Empty(model.Content);
        Assert.Equal(LocalizationTests.English.GetString("UserGuideFailed"), model.Status);
        Assert.Contains("could not be read", model.Status);
        Assert.DoesNotContain("private path", model.Status);
    }

    [Fact]
    public async Task ClosingBeforeReadCompletesCannotApplyContent()
    {
        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource<string>();
        var model = new UserGuideViewModel(LocalizationTests.English, _ => pending.Task);
        var load = model.LoadAsync(cancellation.Token);
        cancellation.Cancel();
        pending.SetResult("Must not be applied");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.Empty(model.Content);
    }

    [Fact]
    public void AboutRoutesGuideToLocalDialogWithoutUsingDiscoveryOrAnExternalLauncher()
    {
        var about = XDocument.Parse(Read("Localization", "AboutSection.xaml"));
        var link = Assert.Single(about.Descendants(), e => (string?)e.Attribute(xaml + "Name") == "UserGuideButton");
        Assert.Equal("UserGuide_Click", (string?)link.Attribute("Click"));
        Assert.Null(link.Attribute("NavigateUri"));
        Assert.Equal("AboutUserGuideLink", (string?)link.Attribute(xaml + "Uid"));
        Assert.Equal("AboutUserGuideLink", (string?)link.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Open the offline PodWin user guide",
            LocalizationTests.English.GetString("AboutUserGuideLink.AutomationProperties.Name"));
        var handler = Regex.Match(SourceTree.Read("src\\PodWin.App\\AboutSection.xaml.cs"),
            @"(?ms)^    private async void UserGuide_Click\(.*?^    \}").Value;
        Assert.Contains("new UserGuideDialog(strings)", handler);
        Assert.Contains("XamlRoot = xamlRoot", handler);
        Assert.Contains("RequestedTheme = DialogTheme.Of(xamlRoot)", handler);
        Assert.Contains("await ContentDialogPresenter.ShowAsync(dialog, appLifetime);", handler);
        Assert.DoesNotMatch(
            "sessionFlyout\\.Dismiss|RunOperationAsync|DiscoverAsync|Launcher|Process|SetNotice|settings\\.",
            handler);
        var dialog = Read("ShellSource", "UserGuideDialog.xaml.cs");
        Assert.Contains("string? initialSectionTitle = null", dialog, StringComparison.Ordinal);
        Assert.Contains("), token), initialSectionTitle);", dialog, StringComparison.Ordinal);
        Assert.Contains("ViewModel = new(strings, token => File.ReadAllTextAsync(", dialog);
        Assert.Contains("Path.Combine(AppContext.BaseDirectory, \"docs\", \"user-guide.rst\"), token)", dialog);
        Assert.Contains("await ViewModel.LoadAsync(token)", dialog);
        Assert.Contains("lifetime.Cancel();", dialog);
        Assert.DoesNotMatch("Process|https?://", dialog);
        Assert.Contains("Launcher.LaunchUriAsync", dialog);
        Assert.Contains("UserGuideDocument.TryCreateSafeHttpsUri", dialog);
        Assert.Contains("Uri.UriSchemeHttps", Read("ShellSource", "UserGuideDocument.cs"));
        Assert.DoesNotMatch("Process|ms-settings:|javascript:|file:",
            Read("ShellSource", "UserGuideDocument.cs"));
    }

    [Fact]
    public void AboutGuideLinkHasNoAccessKeyAndNoShellGuideKeyRemains()
    {
        var about = XDocument.Parse(Read("Localization", "AboutSection.xaml"));
        var link = Assert.Single(about.Descendants(), e => (string?)e.Attribute(xaml + "Name") == "UserGuideButton");
        Assert.Null(link.Attribute("AccessKey"));
        Assert.Throws<InvalidOperationException>(() => LocalizationTests.English.GetString("UserGuideLink.AccessKey"));
        var shell = XDocument.Parse(Read("ShellSource", "MainWindow.xaml"));
        Assert.DoesNotContain(shell.Descendants(), e => (string?)e.Attribute(xaml + "Name") == "UserGuideLink");
    }

    [Fact]
    public void NativeGuideIsBoundedReadOnlyLocalizedAndKeyboardAccessible()
    {
        var dialog = XDocument.Parse(Read("AppSource", "UserGuideDialog.xaml"));
        Assert.Null(dialog.Root!.Attribute("DefaultButton"));
        Assert.Equal("UserGuideDialog", (string?)dialog.Root.Attribute(xaml + "Uid"));
        Assert.Equal("Dialog_Opened", (string?)dialog.Root.Attribute("Opened"));
        var contentHost = Assert.Single(dialog.Descendants(), e => e.Name.LocalName == "UserControl");
        Assert.Equal("{StaticResource PodWinUserGuideMaxHeight}", (string?)contentHost.Attribute("MaxHeight"));
        Assert.DoesNotContain(dialog.Descendants(), e => (string?)e.Attribute(xaml + "Key") == "ContentDialogMaxWidth");
        var filter = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideFilter");
        Assert.Equal("UserGuideFilter", (string?)filter.Attribute(xaml + "Uid"));
        Assert.Equal("{x:Bind ViewModel.Filter, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)filter.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.HasSections, Mode=OneWay}",
            (string?)filter.Attribute("Visibility"));
        var sections = Assert.Single(dialog.Descendants(), e => e.Name.LocalName == "ListView");
        Assert.Equal("UserGuideSections", (string?)sections.Attribute(xaml + "Uid"));
        Assert.Equal("UserGuideSections", (string?)sections.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Single", (string?)sections.Attribute("SelectionMode"));
        Assert.Equal("{x:Bind ViewModel.VisibleSections, Mode=OneWay}",
            (string?)sections.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind ViewModel.SelectedSection, Mode=TwoWay}",
            (string?)sections.Attribute("SelectedItem"));
        var text = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideText");
        Assert.Equal("RichTextBlock", text.Name.LocalName);
        Assert.Equal("True", (string?)text.Attribute("IsTextSelectionEnabled"));
        Assert.Equal("True", (string?)text.Attribute("IsTabStop"));
        Assert.Equal("Wrap", (string?)text.Attribute("TextWrapping"));
        Assert.Equal("{StaticResource PodWinUserGuideLineHeight}", (string?)text.Attribute("LineHeight"));
        Assert.Null(text.Attribute("Style"));
        Assert.Equal("{ThemeResource ContentControlThemeFontFamily}", (string?)text.Attribute("FontFamily"));
        Assert.Null(text.Attribute("Text"));
        Assert.Equal("UserGuideText", (string?)text.Attribute(xaml + "Uid"));
        var scroll = Assert.Single(dialog.Descendants(), e => e.Name.LocalName == "ScrollViewer"
            && e.Attribute("AutomationProperties.AutomationId") is null);
        Assert.Equal("False", (string?)scroll.Attribute("IsTabStop"));
        Assert.Equal("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)scroll.Attribute("FontFamily"));
        Assert.Equal("{x:Bind ViewModel.HasSections, Mode=OneWay}",
            (string?)scroll.Attribute("Visibility"));
        var status = Assert.Single(dialog.Descendants(), e => e.Name.LocalName == "TextBlock"
            && (string?)e.Attribute("Text") == "{x:Bind ViewModel.Status, Mode=OneWay}");
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        var statusPanel = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideStatus");
        Assert.Equal("UserGuideStatus", (string?)statusPanel.Attribute(xaml + "Uid"));
        var errorIcon = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideErrorIcon");
        Assert.Equal("\uEA39", (string?)errorIcon.Attribute("Glyph"));
        Assert.Equal("{x:Bind ViewModel.IsLoadFailed, Mode=OneWay}",
            (string?)errorIcon.Attribute("Visibility"));
        foreach (var key in new[] { "UserGuideDialog.Title", "UserGuideDialog.CloseButtonText", "UserGuideDefaultSectionTitle",
            "UserGuideDialog.AutomationProperties.Name", "UserGuideText.AutomationProperties.Name",
            "UserGuideSections.AutomationProperties.Name", "UserGuideFilter.PlaceholderText",
            "UserGuideFilter.AutomationProperties.Name", "UserGuideWarningLabel", "UserGuideNoTopicsMatch" })
            Assert.False(string.IsNullOrWhiteSpace(LocalizationTests.English.GetString(key)));
        var code = Read("ShellSource", "UserGuideDialog.xaml.cs");
        Assert.Contains("GuideText.Blocks.Clear()", code);
        Assert.Contains("UserGuideBlockKind.Paragraph", code);
        Assert.Contains("UserGuideBlockKind.Subheading", code);
        Assert.Contains("UserGuideBlockKind.Warning", code);
        Assert.Contains("UserGuideBlockKind.Literal", code);
        Assert.Contains("monospaceFont = GuideTextScroll.FontFamily", code);
        Assert.Contains("FontFamily = monospaceFont", code);
        Assert.Contains("AppendInlines", code);
        Assert.Contains("ViewModel.ExternalLinkAccessibleName(inline.Text)", code);
        Assert.Contains("ToolTipService.SetToolTip(hyperlink, uri.AbsoluteUri)", code);
        Assert.Contains("Text = \" \" + UserGuideViewModel.ExternalLinkGlyph", code);
        Assert.Contains("FontFamily = UserGuideErrorIcon.FontFamily", code);
        Assert.DoesNotContain("Foreground = UserGuideLinkBrush.Foreground", code,
            StringComparison.Ordinal);
        Assert.Equal("\uE8A7", UserGuideViewModel.ExternalLinkGlyph);
        Assert.DoesNotContain(LocalizationTests.resources.Keys,
            key => key == "UserGuideExternalLinkGlyph");
        Assert.Equal(2, Regex.Count(code, Regex.Escape("ReportExternalLinkFailure(safeUri)")));
        Assert.Contains("if (!await operation)", code);
        var append = Regex.Match(code,
            @"(?ms)^    private void AppendInlines\(.*?^    \}").Value;
        var launch = Regex.Match(code,
            @"(?ms)^    private async Task LaunchGuideLinkAsync\(.*?^    \}").Value;
        Assert.Contains("UserGuideDocument.TryCreateSafeHttpsUri(inline.Target, out var uri)", append);
        Assert.Contains("UserGuideDocument.TryCreateSafeHttpsUri(uri.AbsoluteUri, out var safeUri)", launch);
        Assert.Contains("AutomationProperties.SetAutomationId(hyperlink, \"UserGuideExternalLink\")", append);
        var xamlSource = Read("AppSource", "UserGuideDialog.xaml");
        Assert.DoesNotContain("x:Name=\"UserGuideLinkBrush\"", xamlSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Foreground=\"{ThemeResource AccentTextFillColorPrimaryBrush}\"",
            xamlSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Foreground =", append, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{ThemeResource SystemFillColorCriticalBrush}\"", xamlSource);
        Assert.Contains("InlineUIContainer", code);
        Assert.Contains("GuideTextScroll.ChangeView", code);
        Assert.Contains("SectionList.ScrollIntoView(ViewModel.SelectedSection)", code);
        Assert.Contains("item.TransformToVisual(SectionList)", code);
        Assert.Contains("item.StartBringIntoView(new BringIntoViewOptions", code);
        Assert.True(code.IndexOf("SectionList.ScrollIntoView(ViewModel.SelectedSection)",
            StringComparison.Ordinal) < code.IndexOf("item.Focus(FocusState.Programmatic)",
            StringComparison.Ordinal));
        Assert.True(code.IndexOf("item.StartBringIntoView", StringComparison.Ordinal)
            < code.IndexOf("item.Focus(FocusState.Programmatic)", StringComparison.Ordinal));
        Assert.True(code.IndexOf("item.Focus(FocusState.Programmatic)", StringComparison.Ordinal)
            < code.IndexOf("var fullyVisible", StringComparison.Ordinal));
        var design = XDocument.Parse(Read("AppSource", Path.Combine("Styles", "DesignResources.xaml")));
        var monospace = Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinMonospaceFont");
        Assert.Equal("Cascadia Mono, Consolas", monospace.Value);
        Assert.Equal("480", (string?)Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideMaxHeight"));
        Assert.Equal("200", (string?)Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideSectionPaneWidth"));
        Assert.Equal("22", (string?)Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideLineHeight"));
        Assert.Equal("680", (string?)Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactBelowWidth"));
        Assert.Equal("320", (string?)Assert.Single(design.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactTopicMaxWidth"));
    }

    [Fact]
    public void UserGuideCompactLayoutReflowsTheExistingListWithoutReplacingItsSemantics()
    {
        var dialog = XDocument.Parse(Read("AppSource", "UserGuideDialog.xaml"));
        var host = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Name") == "GuideHost");
        Assert.Equal("UserControl", host.Name.LocalName);
        Assert.Equal("False", (string?)host.Attribute("IsTabStop"));
        Assert.Equal("Raw", (string?)host.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Null(host.Attribute("AutomationProperties.AutomationId"));
        Assert.Null(host.Attribute("AutomationProperties.Name"));
        var guideLayout = Assert.Single(host.Elements(), e =>
            (string?)e.Attribute(xaml + "Name") == "GuideLayout");
        Assert.Equal("{StaticResource PodWinUserGuideCompactBelowWidth}",
            (string?)guideLayout.Attribute("Tag"));
        var sections = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideSections");
        Assert.Equal("ListView", sections.Name.LocalName);
        Assert.Equal("UserGuideSections", (string?)sections.Attribute(xaml + "Uid"));
        Assert.DoesNotContain(dialog.Descendants(), e =>
            e.Name.LocalName is "ComboBox" or "SelectorBar");
        Assert.Equal(1, dialog.Descendants().Count(e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideSections"));

        var compact = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Name") == "CompactUserGuide");
        var compactSetters = compact.Descendants().Where(e => e.Name.LocalName == "Setter").ToList();
        var expectedSetters = new Dictionary<string, string>
        {
            ["GuideSectionColumn.Width"] = "*",
            ["GuideContentColumn.Width"] = "0",
            ["GuideListRow.Height"] = "Auto",
            ["GuideContentRow.Height"] = "*",
            ["FilterRow.(Grid.ColumnSpan)"] = "2",
            ["TopicPosition.Visibility"] = "Visible",
            ["SectionList.(Grid.ColumnSpan)"] = "2",
            ["SectionList.ItemsPanel"] = "{StaticResource PodWinUserGuideCompactItemsPanel}",
            ["SectionList.ItemTemplate"] = "{StaticResource PodWinUserGuideCompactItemTemplate}",
            ["SectionList.ItemContainerStyle"] = "{StaticResource PodWinUserGuideCompactItemContainerStyle}",
            ["SectionList.(ScrollViewer.HorizontalScrollMode)"] = "Enabled",
            ["SectionList.(ScrollViewer.HorizontalScrollBarVisibility)"] = "Auto",
            ["SectionList.(ScrollViewer.VerticalScrollMode)"] = "Disabled",
            ["SectionList.(ScrollViewer.VerticalScrollBarVisibility)"] = "Disabled",
            ["GuideTextScroll.(Grid.Row)"] = "3",
            ["GuideTextScroll.(Grid.RowSpan)"] = "1",
            ["GuideTextScroll.(Grid.Column)"] = "0",
            ["GuideTextScroll.(Grid.ColumnSpan)"] = "2"
        };
        Assert.Equal(expectedSetters.Count, compactSetters.Count);
        foreach (var (target, value) in expectedSetters)
        {
            var setter = Assert.Single(compactSetters, e => (string?)e.Attribute("Target") == target);
            Assert.Equal(value, (string?)setter.Attribute("Value"));
        }

        var panel = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactItemsPanel");
        Assert.Equal("Horizontal", (string?)panel.Elements().Single().Attribute("Orientation"));
        var template = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactItemTemplate");
        Assert.Equal("Wrap", (string?)template.Descendants().Single().Attribute("TextWrapping"));

        var xamlSource = Read("AppSource", "UserGuideDialog.xaml");
        Assert.DoesNotContain("680", xamlSource, StringComparison.Ordinal);
        var code = Read("ShellSource", "UserGuideDialog.xaml.cs");
        Assert.DoesNotContain("680", code, StringComparison.Ordinal);
        Assert.Contains("(double)GuideLayout.Tag", code, StringComparison.Ordinal);
        var update = Regex.Match(code,
            @"(?ms)^    private void UpdateGuideLayout\(.*?^    \}").Value;
        Assert.NotEmpty(update);
        Assert.DoesNotContain("GoToState(\r\n            this,", update, StringComparison.Ordinal);
        Assert.Contains("var stateChanged = VisualStateManager.GoToState(\r\n            GuideHost,",
            update, StringComparison.Ordinal);
        Assert.Matches(@"if \(!stateChanged\)\s*return;\s*isCompactLayout = compact;", update);
    }

    [Fact]
    public void UserGuideCompactTopicTitlesWrapFullyWithinTheResponsiveStrip()
    {
        var dialog = XDocument.Parse(Read("AppSource", "UserGuideDialog.xaml"));
        var template = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactItemTemplate");
        var title = Assert.Single(template.Descendants());

        Assert.Equal("Wrap", (string?)title.Attribute("TextWrapping"));
        Assert.Null(title.Attribute("MaxLines"));
        Assert.Equal("{StaticResource PodWinUserGuideCompactTopicMaxWidth}",
            (string?)title.Attribute("MaxWidth"));
        Assert.Null(title.Attribute("TextTrimming"));
        Assert.DoesNotContain("ElementName=FilterBox",
            (string?)title.Attribute("MaxWidth"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStripSaysWhichTopicOfHowManyIsSelectedAndNothingWithoutOne()
    {
        const string guide = "First\n-----\n\nalpha\n\nSecond\n------\n\nbeta\n\nThird\n-----\n\nalpha beta\n";
        var model = new UserGuideViewModel(LocalizationTests.English, _ => Task.FromResult(guide));
        Assert.Equal("", model.TopicPosition);
        await model.LoadAsync(CancellationToken.None);
        Assert.Equal("Topic 1 of 3", model.TopicPosition);

        model.SelectedSection = model.VisibleSections[2];
        Assert.Equal("Topic 3 of 3", model.TopicPosition);

        model.Filter = "beta";
        Assert.Equal(("Third", "Topic 2 of 2"), (model.SelectedSection!.Title, model.TopicPosition));

        model.Filter = "no such words";
        Assert.Equal("", model.TopicPosition);
    }

    [Fact]
    public void TheSelectedTopicIsBroughtIntoViewOnEveryChoiceAndLayoutChangeWithoutTakingTheFocus()
    {
        var code = Read("ShellSource", "UserGuideDialog.xaml.cs");
        var changed = Regex.Match(code, @"(?ms)^    private void Sections_SelectionChanged\(.*?^    \}").Value;
        Assert.Contains("ScheduleSelectedTopicIntoView();", changed, StringComparison.Ordinal);
        var layout = Regex.Match(code, @"(?ms)^    private void UpdateGuideLayout\(.*?^    \}").Value;
        Assert.Contains("ScheduleSelectedTopicIntoView();", layout, StringComparison.Ordinal);
        var bring = Regex.Match(code, @"(?ms)^    private void BringSelectedTopicIntoView\(.*?^    \}").Value;
        Assert.Contains("HorizontalAlignmentRatio = 0.5", bring, StringComparison.Ordinal);
        Assert.DoesNotContain("Focus(", bring, StringComparison.Ordinal);
    }

    [Fact]
    public void UserGuideCompactFilterAndItemsUseTheAvailableWidth()
    {
        var dialog = XDocument.Parse(Read("AppSource", "UserGuideDialog.xaml"));
        var filter = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.AutomationId") == "UserGuideFilter");
        Assert.Equal("Stretch", (string?)filter.Attribute("HorizontalAlignment"));

        var compact = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Name") == "CompactUserGuide");
        var itemStyle = Assert.Single(compact.Descendants(), e =>
            (string?)e.Attribute("Target") == "SectionList.ItemContainerStyle");
        Assert.Equal("{StaticResource PodWinUserGuideCompactItemContainerStyle}",
            (string?)itemStyle.Attribute("Value"));

        var style = Assert.Single(dialog.Descendants(), e =>
            (string?)e.Attribute(xaml + "Key") == "PodWinUserGuideCompactItemContainerStyle");
        Assert.Equal("ListViewItem", (string?)style.Attribute("TargetType"));
        Assert.Equal("{StaticResource DefaultListViewItemStyle}",
            (string?)style.Attribute("BasedOn"));
        Assert.Contains(style.Descendants(), e =>
            (string?)e.Attribute("Property") == "Padding" &&
            (string?)e.Attribute("Value") == "{StaticResource PodWinUserGuideCompactTopicPadding}");
        Assert.Contains(style.Descendants(), e =>
            (string?)e.Attribute("Property") == "HorizontalContentAlignment" &&
            (string?)e.Attribute("Value") == "Stretch");
        Assert.Contains(style.Descendants(), e =>
            (string?)e.Attribute("Property") == "MaxWidth" &&
            (string?)e.Attribute("Value") == "{StaticResource PodWinUserGuideCompactTopicMaxWidth}");
    }

    [Fact]
    public void BothChannelsCopyTheSingleSourceGuideToThePathTheDialogReads()
    {
        var project = XDocument.Parse(Read("Contracts", "PodWin.App.csproj"));
        var guide = Assert.Single(project.Descendants("Content"),
            e => (string?)e.Attribute("Include") == @"..\..\docs\user-guide.rst");
        Assert.Null(guide.Attribute("Condition"));
        Assert.Null(guide.Parent!.Attribute("Condition"));
        Assert.Equal(@"docs\user-guide.rst", (string?)guide.Attribute("Link"));
        Assert.Equal(@"docs\user-guide.rst", (string?)guide.Attribute("TargetPath"));
        Assert.Equal("PreserveNewest", (string?)guide.Attribute("CopyToOutputDirectory"));
        Assert.Equal("PreserveNewest", (string?)guide.Attribute("CopyToPublishDirectory"));
        var publish = Assert.Single(project.Descendants("Target"),
            e => (string?)e.Attribute("Name") == "VerifyPodWinPublishResources");
        Assert.Contains(publish.Elements("Error"),
            e => (string?)e.Attribute("Condition") == @"!Exists('$(PublishDir)docs\user-guide.rst')");
    }

    [Fact]
    public void ParseOmitsTheDocsOnlyScreenshotsTopicAndFigures()
    {
        var source = Read("docs", "user-guide.rst");
        var sections = UserGuideDocument.Parse(source, "Untitled guide", "Warning");
        var intro = Assert.Single(sections, s => s.Title == "PodWin user guide");
        Assert.Contains("PodWin is not a Docker Engine client and does not provide Docker API, Kubernetes, or Compose compatibility. PodWin does not load or run Compose files.", intro.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Warning:", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"[0-9a-f]{40}", intro.Text);
        Assert.DoesNotContain(sections, s => s.Title == "Screenshots");
        var output = string.Join("\n", sections.Select(s => s.Text));
        Assert.DoesNotContain("Every screenshot in this guide is synthetic.", output, StringComparison.Ordinal);
        Assert.DoesNotContain("docs/images/synthetic", output, StringComparison.Ordinal);
        var figures = Regex.Matches(source, @"^\.\. figure:: (\S+)", RegexOptions.Multiline);
        Assert.NotEmpty(figures);
        foreach (Match figure in figures)
            Assert.DoesNotContain(figure.Groups[1].Value, output, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderedPackagedGuideDoesNotContainPreviewLanguage()
    {
        var sections = UserGuideDocument.Parse(
            Read("docs", "user-guide.rst"), "Untitled guide", "Warning");

        Assert.DoesNotContain(
            "preview",
            string.Join("\n", sections.Select(section => section.Text)),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuidePinsAgentSandboxOutputBudgetAndUsage()
    {
        var guide = Regex.Replace(
            Read("docs", "user-guide.rst"),
            @"\s+",
            " ");

        Assert.Contains("Sandbox output budget (MiB)", guide);
        Assert.Contains("whole-number values from 1 through 64 MiB", guide);
        Assert.Contains("defaults apply to new agent sandboxes only", guide);
        Assert.Contains("Cumulative output budget", guide);
        Assert.Contains("When the output budget is spent, later commands are refused; the sandbox keeps running until TTL, Kill Switch, or Destroy.", guide);
        Assert.Contains("Output 768 KB of 4 MB used", guide);
        Assert.Contains("Output usage unavailable; limit 4 MB", guide);
        Assert.Contains("Output 768 KB used; limit unavailable", guide);
        Assert.Contains("Output usage and limit unavailable", guide);
    }

    [Fact]
    public void GuideScreenshotAltTextMatchesTheCurrentTitleBar()
    {
        var source = Read("docs", "user-guide.rst");
        var altText = Regex.Matches(source, @"(?m)^   :alt: (.+)$")
            .Select(match => match.Groups[1].Value)
            .ToArray();

        Assert.NotEmpty(altText);
        Assert.DoesNotContain("Foundation preview", source);
        Assert.All(altText, alt => Assert.Contains("WSLc container manager", alt));
    }

    [Fact]
    public void GuideHasNoIssueOrDecisionHistory()
    {
        var source = Read("docs", "user-guide.rst");
        Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", source);
        foreach (var phrase in new[] { "first slice", "Remaining:", "not yet natively", "qualification" })
            Assert.DoesNotContain(phrase, source, StringComparison.Ordinal);

        // People start here. The first section starts with the Store, states the requirements in a few lines before
        // the first step, and leaves version rules to Compatibility.
        var start = Assert.Single(UserGuideDocument.Parse(source, "Untitled guide", "Warning"),
            section => section.Title == "Getting started").Text;
        Assert.True(start.Length <= 4000, $"Getting started has {start.Length} characters.");
        Assert.StartsWith("Install PodWin from the Microsoft Store.", start, StringComparison.Ordinal);
        string[] fragments =
        [
            "Install PodWin from the Microsoft Store.", "Windows 11 24H2 (build 26100) or later, on an x64 or Arm64 PC",
            "WSL 3.0.5 or later", "Compatibility lists the tested versions", "1. Open PodWin."
        ];
        var order = fragments.Select(fragment => start.IndexOf(fragment, StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order().ToArray(), order);
        Assert.DoesNotMatch(@"\b(?:SDK|CLI|channel|route|gate|malformed)\b", start);
        Assert.DoesNotMatch(@"\b(?:SDK-owner|CLI-route|owned-session SDK|channel-owned)\b", source);
    }

    [Fact]
    public void GuideBulletLabelsAreDistinct()
    {
        var duplicates = GuideBulletLabelDuplicates(
            Read("docs", "user-guide.rst"), out var labels);
        Assert.NotEmpty(labels);
        Assert.False(
            duplicates,
            "Guide bullet labels must be distinct using OrdinalIgnoreCase.");
    }

    [Theory]
    [InlineData("case-only duplicate", "* **Alpha**\n* **alpha**")]
    [InlineData("dash duplicate", "- **Alpha**\n- **ALPHA**")]
    [InlineData("mixed-marker duplicate", "* **Alpha**\n- **alpha**")]
    [InlineData("later case-only duplicate", "* **Alpha**\n* **Beta**\n- **ALPHA**")]
    public void SyntheticGuideBulletLabelMutantsAreRejected(string mutant, string source)
    {
        Assert.True(GuideBulletLabelDuplicates(source, out _), $"{mutant} must be rejected.");
    }

    private static bool GuideBulletLabelDuplicates(string source, out string[] labels)
    {
        labels = Regex.Matches(source, @"^[*-] \*\*(?<label>[^*\r\n]+?)\*\*", RegexOptions.Multiline)
            .Select(match => match.Groups["label"].Value)
            .ToArray();
        return labels.Length != labels.Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    [Fact]
    public void PackagedGuideKeepsTheRelatedResourcesSectionUsefulOffline()
    {
        var source = Read("docs", "user-guide.rst");
        Assert.DoesNotMatch(@"\bPodWin\s+1(?:\.\d+)*\b", source);
        var link = Regex.Match(source, @"`official WSLc setup guide\s+<(?<target>[^>\s]+)>`_");
        Assert.True(link.Success);
        var target = link.Groups["target"].Value;
        Assert.True(Uri.TryCreate(target, UriKind.Absolute, out var uri));
        Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
        Assert.Equal("learn.microsoft.com", uri.Host);
        Assert.Contains("`Official PodWin website <https://podwin.app>`_", source, StringComparison.Ordinal);
        Assert.Contains("`Microsoft Store listing <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_", source,
            StringComparison.Ordinal);
        var relatedSource = Regex.Match(source,
            @"(?ms)^Source and related guides\r?\n-+\r?\n(?<body>.*)\z").Groups["body"].Value;
        Assert.NotEmpty(relatedSource);
        Assert.DoesNotContain("every guide and reference shipped with PodWin",
            relatedSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Setup troubleshooting", relatedSource, StringComparison.Ordinal);
        Assert.Contains("Session troubleshooting", relatedSource, StringComparison.Ordinal);
        Assert.Contains("Support information", relatedSource, StringComparison.Ordinal);
        var relatedTargets = Regex.Matches(relatedSource, @"<(?<target>[^>\r\n]+)>")
            .Select(match => match.Groups["target"].Value)
            .ToArray();
        Assert.Equal(2, relatedTargets.Length);
        Assert.All(relatedTargets, target =>
        {
            Assert.True(UserGuideDocument.TryCreateSafeHttpsUri(target, out _), target);
            Assert.StartsWith("https://", target, StringComparison.Ordinal);
        });
        var sections = UserGuideDocument.Parse(source, "Untitled guide", "Warning");
        var related = Assert.Single(sections, s => s.Title == "Source and related guides").Text;
        Assert.Contains("Setup troubleshooting", related, StringComparison.Ordinal);
        Assert.Contains("Session troubleshooting", related, StringComparison.Ordinal);
        Assert.Contains("Support information", related, StringComparison.Ordinal);
        Assert.Contains("Official PodWin website", related, StringComparison.Ordinal);
        Assert.Contains("Microsoft Store listing", related, StringComparison.Ordinal);
        var gettingStarted = Assert.Single(sections, s => s.Title == "Getting started");
        Assert.Contains(gettingStarted.Blocks, block => block.Kind == UserGuideBlockKind.ListItem);
        var agentSandboxes = Assert.Single(sections, s => s.Title == "Agent Sandboxes and opt-in MCP");
        Assert.Contains(agentSandboxes.Blocks, block => block.Kind == UserGuideBlockKind.ListItem);
    }

    [Fact]
    public void PackagedGuideInventoriesOnlyExplicitExternalLinkHosts()
    {
        var guide = Read("docs", "user-guide.rst");
        var resources = Read("Localization", "Resources.resw");
        var targets = Regex.Matches(guide + resources, @"https://[^\s<>`""\\]+",
                RegexOptions.CultureInvariant)
            .Select(match => match.Value.TrimEnd('.', ',', ')', ';', '\''))
            .Select(value => AssertExternalLink(value))
            .Distinct(StringComparer.Ordinal)
            .Order()
            .ToArray();

        Assert.Equal(
        [
            "apps.microsoft.com",
            "learn.microsoft.com",
            "podwin.app"
        ], targets);
    }

    private static string AssertExternalLink(string target)
    {
        Assert.True(UserGuideDocument.TryCreateSafeHttpsUri(target, out var uri), target);
        return uri.Host;
    }

    [Fact]
    public void GuidePinsAccurateOfflineAndExternalLinkFailureCopy()
    {
        var guide = Read("docs", "user-guide.rst");
        Assert.Contains(
            "HTTPS links on ``podwin.app``, ``apps.microsoft.com``, and ``learn.microsoft.com`` open in your browser; " +
            "images are not shown in this view.",
            Regex.Replace(guide, @"\s+", " "), StringComparison.Ordinal);
        Assert.DoesNotContain("Links and images are not interactive", guide, StringComparison.Ordinal);
        Assert.Equal(
            "PodWin could not open {0} in your browser. The address is shown in the link tooltip.",
            LocalizationTests.English.GetString("UserGuideExternalLinkFailed"));
    }

    // The two removal procedures repeat a link in step 3. The duplicate link targets broke that step in a converted guide.
    [Theory]
    [InlineData("Stored data", "To remove your PodWin session's data:")]
    [InlineData("Agent Sandboxes and opt-in MCP", "If PodWin can't verify an item, you can remove its folder yourself:")]
    public void GuideKeepsTheFourRemovalStepsInOneNumberedList(string title, string lead)
    {
        var section = Assert.Single(
            UserGuideDocument.Parse(Read("docs", "user-guide.rst"), "Untitled guide", "Warning"),
            item => item.Title == title);
        var steps = section.Blocks
            .SkipWhile(block => block.Text != lead)
            .Skip(1)
            .TakeWhile(block => block.Kind == UserGuideBlockKind.ListItem)
            .ToArray();

        Assert.Equal(["1.", "2.", "3.", "4."], steps.Select(step => step.Text.Split(' ')[0]));
        var link = Assert.Single(steps[2].Inlines, inline => inline.Kind == UserGuideInlineKind.Hyperlink);
        Assert.Equal("ask for help", link.Text);
        Assert.Equal("https://podwin.app/privacy#support", link.Target);
        Assert.EndsWith("and ask for help. Keeping it costs only disk space.", steps[2].Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Getting started", "Troubleshooting explains each message.")]
    [InlineData("Containers", "how to go on (see Troubleshooting).")]
    [InlineData("Start at sign-in", "Troubleshooting explains each state.")]
    public void GuideShowsRepeatedTroubleshootingLinksAsTheirLabel(string title, string expected)
    {
        var section = Assert.Single(
            UserGuideDocument.Parse(Read("docs", "user-guide.rst"), "Untitled guide", "Warning"),
            item => item.Title == title);

        Assert.Contains(expected, section.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("`", section.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseKeepsSyntheticLiteralBlocksAndOrderedContinuedItemsReaderReadable()
    {
        const string source = """
            Literal Guide
            =============

            Paragraph that is
            hard-wrapped here.

            Section One
            -----------

            .. warning::

               Keep consent dialogs in place.

            Run the command::

                podwin --demo ``literal`` *KEY* :ref:`x`
                podwin --second-line

            1. Open the panel.
            2. Choose the
               section.

            * First bullet with
              a continuation.
            * Second bullet.
            """;
        var sections = UserGuideDocument.Parse(source, "Untitled guide", "Warning");
        var intro = Assert.Single(sections, s => s.Title == "Literal Guide");
        Assert.Contains("Paragraph that is hard-wrapped here.", intro.Text, StringComparison.Ordinal);
        var section = Assert.Single(sections, s => s.Title == "Section One");
        Assert.Equal(
        [
            UserGuideBlockKind.Warning,
            UserGuideBlockKind.Paragraph,
            UserGuideBlockKind.Literal,
            UserGuideBlockKind.ListItem,
            UserGuideBlockKind.ListItem,
            UserGuideBlockKind.ListItem,
            UserGuideBlockKind.ListItem
        ], section.Blocks.Select(block => block.Kind));
        Assert.Equal("Warning: Keep consent dialogs in place.", section.Blocks[0].Text);
        Assert.Equal("podwin --demo ``literal`` *KEY* :ref:`x`" + Environment.NewLine +
            "podwin --second-line", section.Blocks[2].Text);
        Assert.DoesNotContain("command::", section.Text, StringComparison.Ordinal);
        Assert.Matches(@"podwin --demo ``literal`` \*KEY\* :ref:`x`[\r\n]\s*podwin --second-line", section.Text);
        string[] fragments =
        [
            "Run the command:", "podwin --second-line", "1. Open the panel.", "2. Choose the section.",
            "\u2022 First bullet with a continuation.", "\u2022 Second bullet.",
        ];
        var positions = fragments.Select(f => section.Text.IndexOf(f, StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order().ToArray(), positions);
    }

    [Fact]
    public void ParsePreservesLiteralAndStrongInlineRuns()
    {
        var section = Assert.Single(UserGuideDocument.Parse(
            """
            Guide
            =====

            Run ``podwin sandbox create`` and choose **Continue**.
            """, "Guide", "Warning"));

        var block = Assert.Single(section.Blocks);
        Assert.Equal("Run podwin sandbox create and choose Continue.", block.Text);
        Assert.Collection(block.Inlines,
            inline => Assert.Equal(new(UserGuideInlineKind.Text, "Run "), inline),
            inline => Assert.Equal(new(UserGuideInlineKind.Literal, "podwin sandbox create"), inline),
            inline => Assert.Equal(new(UserGuideInlineKind.Text, " and choose "), inline),
            inline => Assert.Equal(new(UserGuideInlineKind.Strong, "Continue"), inline),
            inline => Assert.Equal(new(UserGuideInlineKind.Text, "."), inline));
    }

    [Fact]
    public void ParseRetainsOnlyAbsoluteHttpsHyperlinks()
    {
        var section = Assert.Single(UserGuideDocument.Parse(
            """
            Guide
            =====

            Read `Official site <https://podwin.app/guide>`_, `Plain HTTP <http://podwin.app>`_,
            `Local guide <../guide.rst>`_, and `Script <javascript:alert(1)>`_.
            """, "Guide", "Warning"));
        var inlines = Assert.Single(section.Blocks).Inlines;

        var hyperlink = Assert.Single(inlines, inline => inline.Kind == UserGuideInlineKind.Hyperlink);
        Assert.Equal("Official site", hyperlink.Text);
        Assert.Equal("https://podwin.app/guide", hyperlink.Target);
        Assert.All(inlines.Where(inline => inline.Target is not null),
            inline => Assert.StartsWith("https://", inline.Target, StringComparison.Ordinal));
        Assert.Contains(inlines, inline => inline.Kind == UserGuideInlineKind.Text && inline.Text == "Plain HTTP");
        Assert.Contains(inlines, inline => inline.Kind == UserGuideInlineKind.Text && inline.Text == "Local guide");
        Assert.Contains(inlines, inline => inline.Kind == UserGuideInlineKind.Text && inline.Text == "Script");
        Assert.Equal("Read Official site, Plain HTTP, Local guide, and Script.", section.Text);
    }

    [Theory]
    [InlineData("https://podwin.app/guide", true)]
    [InlineData("HTTPS://PODWIN.APP/guide", true)]
    [InlineData("https://podwin.app./guide", true)]
    [InlineData("https://LEARN.MICROSOFT.COM./windows/wsl/wsl-container", true)]
    [InlineData("https://apps.microsoft.com:443/detail/9P48Q1CXZ8KH", true)]
    [InlineData("http://podwin.app/guide", false)]
    [InlineData("https://a@podwin.app/guide", false)]
    [InlineData("https://user:pass@podwin.app/guide", false)]
    [InlineData("https://podwin.app.evil.com/guide", false)]
    [InlineData("https://evilpodwin.app/guide", false)]
    [InlineData("https://learn.microsoft.com.evil.com/guide", false)]
    [InlineData("https://localhost/guide", false)]
    [InlineData("https://podwin.app:0/guide", false)]
    [InlineData("https://podwin.app:444/guide", false)]
    [InlineData("https://xn--80ak6aa92e.com/guide", false)]
    [InlineData("https://пример.com/guide", false)]
    [InlineData(" https://podwin.app/guide", false)]
    [InlineData("https://podwin.app/guide ", false)]
    [InlineData("\thttps://podwin.app/guide", false)]
    [InlineData("https:\\evil.example/guide", false)]
    [InlineData("https://127.0.0.1/guide", false)]
    [InlineData("https://[::1]/guide", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/guide.txt", false)]
    [InlineData("ms-settings:network", false)]
    [InlineData("vscode://file/example", false)]
    [InlineData(@"\\server\share\guide.rst", false)]
    [InlineData("../guide.rst", false)]
    [InlineData("//podwin.app/guide", false)]
    [InlineData("https:podwin.app/guide", false)]
    [InlineData("https:///guide", false)]
    [InlineData("https://podwin_app.example/guide", false)]
    public void LinkGateAndParserAgreeOnStrictHttpsDnsTargets(string target, bool expected)
    {
        Assert.Equal(expected, UserGuideDocument.TryCreateSafeHttpsUri(target, out _));

        var section = Assert.Single(UserGuideDocument.Parse(
            $"Guide\n=====\n\nRead `Target <{target}>`_.", "Guide", "Warning"));
        var inline = Assert.Single(section.Blocks[0].Inlines, inline => inline.Text == "Target");
        Assert.Equal(expected
            ? UserGuideInlineKind.Hyperlink
            : UserGuideInlineKind.Text, inline.Kind);
        Assert.Equal(expected ? target : null, inline.Target);
    }

    [Theory]
    [InlineData("**bold ``code`` bold**", "bold code bold")]
    [InlineData("*emphasized ``code`` text*", "emphasized code text")]
    [InlineData("a ** b ** c", "a ** b ** c")]
    [InlineData("**a **b** c**", "**a **b** c**")]
    public void NestedAndMalformedInlineMarkersDoNotLeak(string sourceText, string expected)
    {
        var inlines = UserGuideDocument.ParseInlines(sourceText);

        Assert.Equal(expected, string.Concat(inlines.Select(inline => inline.Text)));
        Assert.DoesNotContain("``", string.Concat(inlines.Select(inline => inline.Text)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyInlineTextUsesTheWholeTextFallback()
    {
        var inline = Assert.Single(UserGuideDocument.ParseInlines(""));

        Assert.Equal(UserGuideInlineKind.Text, inline.Kind);
        Assert.Equal("", inline.Text);
    }

    [Fact]
    public void ExternalLinkFeedbackIsLocalizedAndAccessible()
    {
        var model = new UserGuideViewModel(
            LocalizationTests.English, _ => Task.FromResult("Guide\n=====\n\nBody."));

        Assert.Equal("Official site, opens in your browser",
            model.ExternalLinkAccessibleName("Official site"));

        var uri = new Uri("https://podwin.app/guide");
        model.ReportExternalLinkFailure(uri);
        Assert.Contains(uri.AbsoluteUri, model.Status, StringComparison.Ordinal);
        Assert.Contains("could not open", model.Status, StringComparison.OrdinalIgnoreCase);
        Assert.False(model.IsLoadFailed);
    }

    [Theory]
    [InlineData("Before ``unterminated")]
    [InlineData("Before **unterminated")]
    [InlineData("Before *unterminated")]
    [InlineData("Before `link <https://podwin.app>")]
    public void MalformedInlineMarkupDegradesToUnchangedText(string sourceText)
    {
        var section = Assert.Single(UserGuideDocument.Parse(
            $"Guide\n=====\n\n{sourceText}", "Guide", "Warning"));

        var block = Assert.Single(section.Blocks);
        Assert.Equal(sourceText, block.Text);
        var inline = Assert.Single(block.Inlines);
        Assert.Equal(UserGuideInlineKind.Text, inline.Kind);
        Assert.Equal(sourceText, inline.Text);
    }

    [Fact]
    public void RealGuideSectionsAreOrderedAndStartWithReadableIntroAndPaletteText()
    {
        var sections = UserGuideDocument.Parse(Read("docs", "user-guide.rst"), "Untitled guide", "Warning");
        var titles = sections.Select(s => s.Title).ToArray();
        Assert.Equal("PodWin user guide", titles[0]);
        Assert.Equal("Getting started", titles[1]);
        Assert.DoesNotContain("Screenshots", titles);
        Assert.Contains("PodWin is not a Docker Engine client and does not provide Docker API, Kubernetes, or Compose compatibility. PodWin does not load or run Compose files.", sections[0].Text, StringComparison.Ordinal);
        string[] expected =
        [
            "Getting started", "Stored data", "Sessions", "Containers", "Images", "Agent Sandboxes and opt-in MCP",
            "Command palette", "Start at sign-in", "Compatibility", "Limits"
        ];
        var positions = expected.Select(title => Array.IndexOf(titles, title)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order().ToArray(), positions);
        var palette = Assert.Single(sections, s => s.Title == "Command palette");
        Assert.StartsWith("Press Ctrl+K to open the command palette. Type to search", palette.Text, StringComparison.Ordinal);
        Assert.Contains("Pages, Actions, Containers, and Images", palette.Text, StringComparison.Ordinal);
        Assert.Contains("Open session controls", palette.Text, StringComparison.Ordinal);
        Assert.Contains("Open user guide", palette.Text, StringComparison.Ordinal);
        Assert.Contains(
            "Not connected. Showing pages only. Connect to a WSLc session to search containers and images.",
            palette.Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RealGuideTextHasNoUnrenderedMarkupDirectivesOrRuleLines()
    {
        var source = Read("docs", "user-guide.rst");
        var sections = UserGuideDocument.Parse(source, "Untitled guide", "Warning");
        var allText = string.Join("\n", sections.Select(s => s.Text));
        string[] forbidden =
        [
            "``", "**", @"`_", ":alt:",
        ];
        foreach (var token in forbidden)
            Assert.DoesNotContain(token, allText, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<!\w)\*[A-Za-z][^*\r\n]*\*(?!\w)", allText);
        Assert.DoesNotMatch(@"(?m)^\s*\.\.\s+\w+::", allText);
        Assert.DoesNotMatch(@"(?m)^\s*[=\-~]+\s*$", allText);
        Assert.DoesNotContain("docs/images/synthetic", allText, StringComparison.Ordinal);
        Assert.DoesNotContain("Every screenshot in this guide is synthetic.", allText, StringComparison.Ordinal);

        var targets = Regex.Matches(source, @"(?m)^\s*\.\.\s+(?:figure|image)::\s*(\S+)")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.NotEmpty(targets);
        foreach (var target in targets)
            Assert.DoesNotContain(target, allText, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseDropsASectionThatContainsOnlyADirective()
    {
        const string source = """
            Guide
            =====

            Intro text.

            Images
            ------

            .. figure:: images/example.png
               :alt: Example

            Next
            ----

            Next text.
            """;

        var sections = UserGuideDocument.Parse(source, "Untitled guide", "Warning");

        Assert.Equal(["Guide", "Next"], sections.Select(section => section.Title));
        Assert.All(sections, section => Assert.False(string.IsNullOrWhiteSpace(section.Text)));
    }

    [Fact]
    public void SubheadingWithTildeUnderlineBecomesItsOwnParagraph()
    {
        const string source = """
            Guide
            =====

            Section
            -------

            Lead paragraph.

            Sub heading
            ~~~~~~~~~~~

            Subsection paragraph.
            """;
        var section = Assert.Single(UserGuideDocument.Parse(source, "Untitled guide", "Warning"), s => s.Title == "Section");
        Assert.Matches(@"Lead paragraph\.(\r?\n){2}Sub heading(\r?\n){2}Subsection paragraph\.", section.Text);
        Assert.Equal(
        [
            UserGuideBlockKind.Paragraph,
            UserGuideBlockKind.Subheading,
            UserGuideBlockKind.Paragraph
        ], section.Blocks.Select(block => block.Kind));
        Assert.Equal("Sub heading", section.Blocks[1].Text);
    }

    [Fact]
    public async Task ViewModelSelectsFirstSectionOnSuccessAndClearsSectionsOnFailure()
    {
        const string guide = """
            Guide
            =====

            Intro text.

            Second
            ------

            Second text.
            """;
        var fail = false;
        var model = new UserGuideViewModel(LocalizationTests.English, _ =>
            fail ? throw new IOException("private path") : Task.FromResult(guide));
        Assert.False(model.HasSections);

        await model.LoadAsync(CancellationToken.None);
        Assert.True(model.HasSections);
        Assert.NotEmpty(model.Sections);
        Assert.Same(model.Sections[0], model.SelectedSection);
        Assert.Equal(model.Sections[0].Text, model.SelectedSectionText);
        Assert.Contains("Intro text.", model.SelectedSectionText, StringComparison.Ordinal);

        model.SelectedSection = model.Sections[1];
        Assert.Equal(model.Sections[1].Text, model.SelectedSectionText);
        Assert.Equal(1, model.SelectedSectionIndex);

        fail = true;
        await model.LoadAsync(CancellationToken.None);
        Assert.Empty(model.Sections);
        Assert.False(model.HasSections);
        Assert.Null(model.SelectedSection);
        Assert.Equal(0, model.SelectedSectionIndex);
        Assert.Equal("", model.SelectedSectionText);
        Assert.True(model.IsLoadFailed);
    }

    [Fact]
    public async Task ViewModelFiltersTopicsByTitleOrTextAndPreservesSelectionWhenCleared()
    {
        const string guide = """
            Guide
            =====

            Intro text.

            Command palette
            ---------------

            Search available actions.

            Keyboard guide
            --------------

            The palette accepts keyboard navigation.
            """;
        var model = new UserGuideViewModel(LocalizationTests.English, _ => Task.FromResult(guide));
        await model.LoadAsync(CancellationToken.None);
        var original = model.Sections.ToArray();

        model.SelectedSection = model.Sections[2];
        model.Filter = "palette";
        Assert.Equal(2, model.VisibleSections.Count);
        Assert.Equal("Command palette", model.SelectedSection?.Title);

        model.Filter = "cOmMaNd";
        var titleMatch = Assert.Single(model.VisibleSections);
        Assert.Equal("Command palette", titleMatch.Title);
        Assert.Same(titleMatch, model.SelectedSection);
        Assert.Equal(0, model.SelectedSectionIndex);

        model.Filter = "keyboard navigation";
        var textMatch = Assert.Single(model.VisibleSections);
        Assert.Equal("Keyboard guide", textMatch.Title);
        Assert.Same(textMatch, model.SelectedSection);
        Assert.Equal(0, model.SelectedSectionIndex);

        model.Filter = "not present";
        Assert.Empty(model.VisibleSections);
        Assert.Null(model.SelectedSection);
        Assert.Equal(0, model.SelectedSectionIndex);
        Assert.Equal("", model.SelectedSectionText);
        Assert.Equal(
            string.Format(System.Globalization.CultureInfo.CurrentCulture,
                LocalizationTests.English.GetString("UserGuideNoTopicsMatch"), "not present"),
            model.Status);

        model.Filter = "";
        Assert.Equal(original, model.VisibleSections);
        Assert.Same(textMatch, model.SelectedSection);
        Assert.Same(model.VisibleSections[model.SelectedSectionIndex], model.SelectedSection);
        Assert.Equal(LocalizationTests.English.GetString("UserGuideReady"), model.Status);
    }

    [Fact]
    public async Task FilteringKeepsARequestedSectionAndTracksItsVisibleIndex()
    {
        const string guide = """
            Guide
            =====

            Intro text.

            First topic
            -----------

            Unrelated text.

            Agent Sandboxes and opt-in MCP
            ------------------------------

            MCP setup guidance.
            """;
        var model = new UserGuideViewModel(LocalizationTests.English, _ => Task.FromResult(guide),
            UserGuideViewModel.AgentSandboxesSectionTitle);
        await model.LoadAsync(CancellationToken.None);
        var requested = model.SelectedSection;

        Assert.Equal(UserGuideViewModel.AgentSandboxesSectionTitle, requested?.Title);
        Assert.Equal(2, model.SelectedSectionIndex);
        Assert.Same(model.VisibleSections[model.SelectedSectionIndex], requested);

        model.Filter = "opt-in";

        Assert.Single(model.VisibleSections);
        Assert.Same(requested, model.SelectedSection);
        Assert.Equal(0, model.SelectedSectionIndex);
        Assert.Same(model.VisibleSections[0], model.SelectedSection);

        model.Filter = "";

        Assert.Equal(3, model.VisibleSections.Count);
        Assert.Same(requested, model.SelectedSection);
        Assert.Equal(2, model.SelectedSectionIndex);
        Assert.Same(model.VisibleSections[2], model.SelectedSection);
    }

    [Fact]
    public void DialogOpenedMovesFocusToSectionListOnlyWhenSectionsLoaded()
    {
        var dialog = Read("ShellSource", "UserGuideDialog.xaml.cs");
        var opened = Regex.Match(dialog,
            @"(?ms)^    private async void Dialog_Opened\(.*?^    \}").Value;
        Assert.NotEmpty(opened);
        Assert.Contains("SectionList.SelectedIndex = selectedSectionFocusIndex;", opened, StringComparison.Ordinal);
        Assert.Contains("SectionList.UpdateLayout();", opened, StringComparison.Ordinal);
        Assert.Contains("ContainerFromIndex(selectedSectionFocusIndex) as ListViewItem", dialog, StringComparison.Ordinal);
        Assert.Contains("item.Focus(FocusState.Programmatic)", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("SectionList.Focus(", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("GuideText.Focus(", dialog, StringComparison.Ordinal);
        Assert.Contains("SectionList.LayoutUpdated +=", dialog, StringComparison.Ordinal);
        Assert.Contains("args.ItemIndex == selectedSectionFocusIndex", dialog, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(focusedElement, this)", dialog, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(focusedElement, SectionList)", dialog, StringComparison.Ordinal);
        Assert.Contains("SectionList.LayoutUpdated -=", dialog, StringComparison.Ordinal);
        Assert.Contains("selectedSectionFocusRetryPending = true", dialog, StringComparison.Ordinal);
        var retry = Regex.Match(dialog,
            @"(?ms)^    private void RetrySelectedSectionFocus\(.*?^    \}").Value;
        Assert.NotEmpty(retry);
        Assert.Contains("selectedSectionFocusRetryRunning", retry, StringComparison.Ordinal);
        Assert.Contains("finally", retry, StringComparison.Ordinal);
        Assert.Contains("GetTemplateChild(\"CloseButton\")", opened, StringComparison.Ordinal);
        Assert.Contains("Dialog_Closed", dialog, StringComparison.Ordinal);
        Assert.Contains("lifetime.Cancel()", Regex.Match(dialog,
            @"(?ms)^    private void Dialog_Closed\(.*?^    \}").Value, StringComparison.Ordinal);
    }

    [Fact]
    public void UserGuideDispatcherFocusRetriesStayOutOfLayoutCallbacks()
    {
        var dialog = Read("ShellSource", "UserGuideDialog.xaml.cs");
        var contentChanging = Regex.Match(dialog,
            @"(?ms)^    private void SectionList_ContainerContentChanging\(.*?^    \}").Value;
        var layoutUpdated = Regex.Match(dialog,
            @"(?ms)^    private void SectionList_LayoutUpdated.*?;\r?$").Value;
        var schedule = Regex.Match(dialog,
            @"(?ms)^    private void ScheduleSelectedSectionFocusRetry\(.*?^    \}").Value;
        var textScale = Regex.Match(dialog,
            @"(?ms)^    private void TextScaleFactor_Changed\(.*?^        \}\);").Value;
        var opened = Regex.Match(dialog,
            @"(?ms)^    private async void Dialog_Opened\(.*?^    \}").Value;
        var focus = Regex.Match(dialog,
            @"(?ms)^    private bool TryFocusSelectedSectionItem\(.*?^    \}").Value;

        Assert.NotEmpty(contentChanging);
        Assert.NotEmpty(layoutUpdated);
        Assert.NotEmpty(schedule);
        Assert.NotEmpty(textScale);
        Assert.NotEmpty(opened);
        Assert.NotEmpty(focus);
        foreach (var handler in new[] { contentChanging, layoutUpdated })
        {
            Assert.DoesNotContain("RetrySelectedSectionFocus();", handler, StringComparison.Ordinal);
            Assert.DoesNotContain("UpdateLayout();", handler, StringComparison.Ordinal);
            Assert.DoesNotContain("ScrollIntoView(", handler, StringComparison.Ordinal);
            Assert.Contains("ScheduleSelectedSectionFocusRetry();", handler, StringComparison.Ordinal);
        }

        Assert.Contains("selectedSectionFocusRetryEnqueued", schedule, StringComparison.Ordinal);
        Assert.Contains("if (!selectedSectionFocusRetryPending || selectedSectionFocusRetryEnqueued ||",
            schedule, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueue.TryEnqueue", schedule, StringComparison.Ordinal);
        Assert.Contains("ex is COMException or ArgumentException or InvalidOperationException",
            schedule, StringComparison.Ordinal);
        Assert.Contains("ex is COMException or ArgumentException or InvalidOperationException",
            textScale, StringComparison.Ordinal);
        Assert.Contains("ex is COMException or ArgumentException or InvalidOperationException",
            opened, StringComparison.Ordinal);
        Assert.Contains("CancelSelectedSectionFocusRetry();", opened, StringComparison.Ordinal);
        Assert.Contains("ArmSelectedSectionFocusRetry();", opened, StringComparison.Ordinal);
        Assert.Contains("ScheduleSelectedSectionFocusRetry();", opened, StringComparison.Ordinal);

        var attachedGuard = "ItemsControl.ItemsControlFromItemContainer(item) != SectionList";
        Assert.Contains(attachedGuard, focus, StringComparison.Ordinal);
        Assert.True(focus.IndexOf(attachedGuard, StringComparison.Ordinal) <
            focus.IndexOf("item.StartBringIntoView", StringComparison.Ordinal));
        Assert.True(focus.IndexOf(attachedGuard, StringComparison.Ordinal) <
            focus.IndexOf("item.Focus(", StringComparison.Ordinal));
        Assert.True(focus.IndexOf(attachedGuard, StringComparison.Ordinal) <
            focus.IndexOf("item.TransformToVisual(SectionList)", StringComparison.Ordinal));
    }

    [Fact]
    public void UserGuideFocusRetriesStopAfterBoundedAttempts()
    {
        var dialog = Read("ShellSource", "UserGuideDialog.xaml.cs");
        var retry = Regex.Match(dialog,
            @"(?ms)^    private void RetrySelectedSectionFocus\(.*?^    \}").Value;
        var arm = Regex.Match(dialog,
            @"(?ms)^    private void ArmSelectedSectionFocusRetry\(.*?^    \}").Value;
        var cap = Regex.Match(dialog,
            @"private const int maxSelectedSectionFocusRetryAttempts = (\d+);");

        Assert.NotEmpty(retry);
        Assert.NotEmpty(arm);
        Assert.True(cap.Success, "The focus retry attempt cap constant is missing.");
        Assert.InRange(int.Parse(cap.Groups[1].Value, CultureInfo.InvariantCulture), 5, 50);

        var capCheck = retry.IndexOf(
            "++selectedSectionFocusRetryAttempts > maxSelectedSectionFocusRetryAttempts", StringComparison.Ordinal);
        var cancel = capCheck < 0
            ? -1
            : retry.IndexOf("CancelSelectedSectionFocusRetry();", capCheck, StringComparison.Ordinal);
        var focus = retry.IndexOf("TryFocusSelectedSectionItem()", StringComparison.Ordinal);
        Assert.True(capCheck >= 0, "RetrySelectedSectionFocus must count attempts against the cap.");
        Assert.True(cancel > capCheck && cancel < focus,
            "Reaching the cap must cancel the retry before another focus attempt.");

        Assert.Contains("selectedSectionFocusRetryAttempts = 0;", arm, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(dialog, @"selectedSectionFocusRetryAttempts = 0;"));
        Assert.Contains("selectedSectionFocusRetryPending = true;", arm, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(dialog, @"selectedSectionFocusRetryPending = true;"));
        Assert.Equal(3, Regex.Count(dialog, @"ArmSelectedSectionFocusRetry\(\);"));
    }

    [Fact]
    public void RealGuideDocumentsTheHiddenComposeDestinationAndStableShortcutGap()
    {
        var guide = Read("docs", "user-guide.rst");

        Assert.Contains("**Ctrl+K** opens the command palette.", guide, StringComparison.Ordinal);
        Assert.Contains("title-bar **Search or jump to** button", guide, StringComparison.Ordinal);
        Assert.Contains("At 100% text size, below 1140 effective pixels, the button becomes icon-only", guide,
            StringComparison.Ordinal);
        Assert.Contains("J for switching after another session is picked",
            Regex.Replace(guide, @"\s+", " "), StringComparison.Ordinal);
        Assert.DoesNotContain("**Compose** shows", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("compose-light.png", guide, StringComparison.Ordinal);
        Assert.Contains(
            "**Ctrl+1** through **Ctrl+6** select Containers, Images, Volumes, Networks,",
            guide,
            StringComparison.Ordinal);
        Assert.Contains(
            "**Ctrl+,** opens Settings. **Ctrl+7** and **Ctrl+8**",
            guide,
            StringComparison.Ordinal);
        var flattened = Regex.Replace(guide, @"\s+", " ");
        Assert.Contains(
            "**Compose files** note says that PodWin does not load or run Compose files",
            flattened,
            StringComparison.Ordinal);
    }
}
