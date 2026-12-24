using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerLogsUiContractTests
{
    private static readonly XNamespace xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void TestStartupLogAccessibleNamesLinkToResourcesAndUtcSinceMutationTurnsRed()
    {
        string harness = HarnessSource.ReadSource();
        var resources = XDocument.Load(FindSourceFile(
                "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!,
                StringComparer.Ordinal);

        Assert.Empty(CheckLogAccessibleNameContract(harness, resources));

        var mutated = new Dictionary<string, string>(resources, StringComparer.Ordinal)
        {
            ["ContainerLogsSince.AutomationProperties.Name"] = "Since"
        };
        var failures = CheckLogAccessibleNameContract(harness, mutated);

        Assert.Contains(failures,
            failure => failure.Contains("ContainerLogsSince.AutomationProperties.Name",
                StringComparison.Ordinal));
        Assert.Contains(failures,
            failure => failure.Contains("Since (UTC)",
                StringComparison.Ordinal));
    }

    private static List<string> CheckLogAccessibleNameContract(
        string harness,
        Dictionary<string, string> resources)
    {
        (string AutomationId, string ResourceKey, string Literal, string HarnessFragment)[] controls =
        [
            ("ContainerLogsFollowPrompt", "ContainerLogsFollowPrompt.AutomationProperties.Name",
                "Start following logs for this container",
                "$followPrompt.Current.Name -ne 'Start following logs for this container'"),
            ("ContainerLogsTail", "ContainerLogsTail.AutomationProperties.Name", "Tail",
                "$tail.Current.Name -ne 'Tail'"),
            ("ContainerLogsTimestamps", "ContainerLogsTimestamps.AutomationProperties.Name", "Timestamps",
                "$timestamps.Current.Name -ne 'Timestamps'"),
            ("ContainerLogsSince", "ContainerLogsSince.AutomationProperties.Name", "Since (UTC)",
                "$since.Current.Name -ne 'Since (UTC)'"),
        ];
        var failures = new List<string>();
        foreach (var control in controls)
        {
            if (!harness.Contains(control.HarnessFragment, StringComparison.Ordinal))
            {
                failures.Add($"{control.AutomationId}: Test-Startup.ps1 is missing exact accessible-name contract '{control.HarnessFragment}'.");
                continue;
            }

            if (!resources.TryGetValue(control.ResourceKey, out var resourceLiteral))
            {
                failures.Add($"{control.ResourceKey}: missing Resources.resw accessible name.");
                continue;
            }

            if (!string.Equals(resourceLiteral, control.Literal, StringComparison.Ordinal))
                failures.Add($"{control.ResourceKey}: expected '{control.Literal}', found '{resourceLiteral}'.");
        }
        return failures;
    }

    [Fact]
    public void DetailsDialogRetainsBothLogsAndPublishedPortsWithUniqueAccessKeys()
    {
        var dialog = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var logs = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var resources = XDocument.Load(FindSourceFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

        Assert.Equal("using:PodWin.Core", dialog.Root!.GetNamespaceOfPrefix("core")?.NamespaceName);
        Assert.Equal("using:PodWin.App", dialog.Root.GetNamespaceOfPrefix("local")?.NamespaceName);
        Assert.Single(dialog.Descendants(XName.Get("ContainerLogsView", "using:PodWin.App")));
        Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xamlNamespace + "Uid") == "PublishedPortOpen");

        var keys = dialog.Descendants().Concat(logs.Descendants())
            .Select(element =>
            {
                string? literal = (string?)element.Attribute("AccessKey");
                string? localized = resources.GetValueOrDefault(
                    (string?)element.Attribute(xamlNamespace + "Uid") + ".AccessKey");
                if (literal is not null && localized is not null)
                    Assert.Equal(literal, localized);
                return localized ?? literal;
            })
            .OfType<string>().ToArray();
        Assert.Contains("S", keys);
        Assert.Contains("B", keys);
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void IdlePromptUsesTheOnlyFollowDispatchAndExportsGuideFocusToAcknowledgment()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var prompt = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerLogsFollowPrompt");
        Assert.Equal("Follow_Click", (string?)prompt.Attribute("Click"));
        Assert.Equal("{StaticResource AccentButtonStyle}", (string?)prompt.Attribute("Style"));
        Assert.Null(prompt.Attribute("AccessKey"));
        var topBarFollow = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerLogsFollow");
        Assert.Equal("{x:Bind ViewModel.ShowsTopBarFollow, Mode=OneWay}",
            (string?)topBarFollow.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.HasLines, Mode=OneWay}",
            (string?)FindNamed(xaml, "SearchInput").Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.HasLines, Mode=OneWay}",
            (string?)FindNamed(xaml, "CopyLogsButton").Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.HasLines, Mode=OneWay}",
            (string?)FindNamed(xaml, "SaveLogsButton").Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.NeedsPolling, Mode=OneWay}",
            (string?)FindNamed(xaml, "StopButton").Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.ShowsTopBarStop, Mode=OneWay}",
            (string?)FindNamed(xaml, "StopButton").Attribute("Visibility"));
        var code = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        Assert.DoesNotContain("Application.Current.Resources", code, StringComparison.Ordinal);
        var acknowledgment = MethodBody(
            code, "private bool RequireSecretsAcknowledgment()", "private void SetActionStatus");
        Assert.Contains("SecretsAcknowledgment.Focus(FocusState.Programmatic);", acknowledgment);
        Assert.Contains("ContainerLogsAcknowledgeWarning", acknowledgment);
        Assert.Contains(", true);", acknowledgment);
        Assert.DoesNotContain("SecretsAcknowledgment_CheckedChanged", code);
        Assert.Matches(
            @"if \(args\.PropertyName == nameof\(ViewModel\.SecretsAcknowledged\)\)\s*" +
            @"UpdateExportTooltips\(\);",
            MethodBody(code, "private void ViewModel_PropertyChanged", "private void RefreshOutput"));
        Assert.Contains("UpdateExportTooltips();", MethodBody(
            code, "public void Initialize(", "private void ViewModel_PropertyChanged"));
        Assert.Contains("ToolTipService.SetToolTip(CopyLogsButton, tooltip);", code);
        Assert.Contains("ToolTipService.SetToolTip(SaveLogsButton, tooltip);", code);
        Assert.Contains("x:Name=\"FollowButton\"", xaml.ToString());
        Assert.Contains("x:Name=\"StopButton\"", xaml.ToString());
        Assert.Contains("x:Name=\"FollowPromptButton\"", xaml.ToString());
        string changed = MethodBody(code, "private void ViewModel_PropertyChanged", "private void RefreshOutput");
        Assert.Matches(
            @"if \(StopButton\.FocusState != FocusState\.Unfocused\)\s*\{\s*" +
            @"DispatcherQueue\.TryEnqueue\(Microsoft\.UI\.Dispatching\.DispatcherQueuePriority\.Low, \(\) =>\s*\{\s*" +
            @"if \(!ViewModel\.NeedsPolling && FollowButton\.IsEnabled &&\s*" +
            @"FollowButton\.Visibility == Visibility\.Visible\)\s*" +
            @"FocusAndReveal\(FollowButton, StateRow\);",
            changed);
        string follow = MethodBody(code, "private async void Follow_Click", "private async void Stop_Click");
        Assert.Contains("ReferenceEquals(sender, FollowPromptButton)", follow);
        Assert.Contains("startedFromPrompt && ViewModel.State != ContainerLogsState.Idle", follow);
        Assert.Matches(
            @"Button target = StopButton\.IsEnabled && StopButton\.Visibility == Visibility\.Visible\s*" +
            @"\? StopButton\s*:\s*FollowButton;",
            follow);
        Assert.Contains("FocusAndReveal(target, StateRow);", follow);

        var resources = XDocument.Load(FindSourceFile(
                "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);
        Assert.Equal(
            "Select the acknowledgment to export",
            resources["ContainerLogsCopy.ToolTipService.ToolTip"]);
        Assert.Equal(
            resources["ContainerLogsCopy.ToolTipService.ToolTip"],
            resources["ContainerLogsSave.ToolTipService.ToolTip"]);
    }

    [Fact]
    public void MatchCountUsesSingularPluralAndDisappearsForAnEmptySearch()
    {
        Assert.Equal(
            "",
            ContainerLogsViewModel.FormatMatchCount("", 0, LocalizationTests.English));
        Assert.Equal(
            "1 match",
            ContainerLogsViewModel.FormatMatchCount("needle", 1, LocalizationTests.English));
        Assert.Equal(
            "2 matches",
            ContainerLogsViewModel.FormatMatchCount("needle", 2, LocalizationTests.English));

        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var count = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute(xamlNamespace + "Uid") == "ContainerLogsMatchCountLabel");
        Assert.Equal("{x:Bind MatchCountVisibility, Mode=OneWay}", (string?)count.Attribute("Visibility"));
    }

    [Fact]
    public void LogRenderingUsesThemeBrushElementsMonospaceAndAThemeReset()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        Assert.Equal(
            "{ThemeResource TextFillColorSecondaryBrush}",
            FindNamed(xaml, "StdoutPrefixBrush").Attribute("Foreground")?.Value);
        Assert.Equal(
            "{ThemeResource SystemFillColorCriticalBrush}",
            FindNamed(xaml, "StderrPrefixBrush").Attribute("Foreground")?.Value);
        Assert.Equal(
            "{ThemeResource AccentTextFillColorPrimaryBrush}",
            FindNamed(xaml, "SearchMatchBrush").Attribute("Foreground")?.Value);
        Assert.Equal(
            "{StaticResource PodWinMonospaceFont}",
            FindNamed(xaml, "Output").Attribute("FontFamily")?.Value);
        Assert.NotNull(Assert.Single(xaml.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerLogsSecretsCaution").Attribute("Background"));

        var code = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        Assert.Contains("LogLineSegments.Create(", code);
        Assert.Contains("ActualThemeChanged += (_, _) => RefreshOutputForTheme();", code);
        Assert.Contains("renderedSearch = ViewModel.Search + \"\\0\";", code);
        Assert.Contains("Foreground = StdoutPrefixBrush.Foreground", code);
        Assert.Contains("Foreground = StderrPrefixBrush.Foreground", code);
        Assert.Contains("Foreground = SearchMatchBrush.Foreground", code);
        Assert.DoesNotContain("new Underline", code);
    }

    [Fact]
    public void DetailsDialogDiscardsInspectAndPortLinksEvenIfLogDisposalThrows()
    {
        string source = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerDetailsDialog.xaml.cs"));
        string closed = MethodBody(source, "public async ValueTask DisposeAsync()", "private async void DetailsTabs_SelectionChanged");
        Assert.Matches(@"try\s*\{\s*await LogsView\.DisposeAsync\(\);\s*\}\s*" +
            @"finally\s*\{\s*Dispose\(\);\s*\}", closed);
        string dispose = MethodBody(source, "private void Dispose()", "private void Reveal_Click");
        AssertBefore(dispose, "lifetime.Cancel();", "ViewModel.Discard();");
        AssertBefore(dispose, "ViewModel.Discard();", "PortLinks.Discard();");
        AssertBefore(dispose, "PortLinks.Discard();", "lifetime.Dispose();");
        string logs = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string logsDispose = MethodBody(logs, "public async ValueTask DisposeAsync()", "private void OnPropertyChanged");
        AssertBefore(logsDispose, "refreshTimer.Stop();", "await ViewModel.DisposeAsync();");
        Assert.Contains("lifetime?.Dispose();", logsDispose);
        var dialog = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        Assert.Null(dialog.Root!.Attribute("Closed"));
    }

    [Fact]
    public void SelectingTheLogsSectionNeverStartsReadingUntilFollow()
    {
        string dialog = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerDetailsDialog.xaml.cs"));
        Assert.DoesNotContain("StartAsync", dialog);
        string logs = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        int start = logs.IndexOf("ViewModel.StartAsync(", StringComparison.Ordinal);
        Assert.True(start > 0);
        int owner = logs.LastIndexOf("private async void Follow_Click", start, StringComparison.Ordinal);
        Assert.True(owner >= 0, "The only StartAsync call must be inside Follow_Click.");
        Assert.DoesNotContain("private ", logs.Substring(owner + 1, start - owner - 1));
    }

    [Fact]
    public void LogsRefreshTimerRunsOnlyWhileTheViewModelNeedsPolling()
    {
        string logs = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string constructor = MethodBody(logs, "public ContainerLogsView()", "public ContainerLogsViewModel ViewModel");
        string changed = MethodBody(logs, "private void ViewModel_PropertyChanged", "private void RefreshOutput");

        Assert.DoesNotContain("refreshTimer.Start();", constructor);
        Assert.Matches(
            @"if \(args\.PropertyName == nameof\(ViewModel\.NeedsPolling\)\)\s*\{\s*" +
            @"if \(ViewModel\.NeedsPolling\)\s*refreshTimer\.Start\(\);\s*" +
            @"else\s*\{\s*refreshTimer\.Stop\(\);",
            changed);
    }

    [Fact]
    public void LogsControlExposesAccessibleLocalizedControlsAndRequiredActions()
    {
        var xamlPath = FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml");
        var xaml = XDocument.Load(xamlPath);
        string source = File.ReadAllText(FindSourceFile(
            "src", "PodWin.App", "ContainerDetailsDialog.xaml.cs"));
        string codeBehind = File.ReadAllText(FindSourceFile(
            "src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string mainWindow = File.ReadAllText(FindSourceFile(
            "src", "PodWin.App", "MainWindow.xaml.cs"));
        var resources = XDocument.Load(FindSourceFile(
            "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        var resourceNames = resources.Root!.Elements("data")
            .Select(element => (string?)element.Attribute("name"))
            .Where(name => name is not null)
            .ToHashSet(StringComparer.Ordinal);
        var controls = xaml.Descendants().Where(element => element.Attribute(xamlNamespace + "Uid") is not null).ToArray();

        Assert.Contains(xaml.Descendants().Select(element => (string?)element.Attribute("Click")),
            value => value == "Follow_Click");
        Assert.Contains(xaml.Descendants().Select(element => (string?)element.Attribute("Click")),
            value => value == "Stop_Click");
        Assert.Contains(xaml.Descendants().Select(element => (string?)element.Attribute("Click")),
            value => value == "Copy_Click");
        Assert.Contains(xaml.Descendants().Select(element => (string?)element.Attribute("Click")),
            value => value == "Save_Click");
        string copyHandler = MethodBody(codeBehind, "private void Copy_Click", "private async void Save_Click");
        string saveHandler = MethodBody(codeBehind, "private async void Save_Click", "private bool RequireSecretsAcknowledgment");
        AssertBefore(copyHandler, "if (!RequireSecretsAcknowledgment())", "ViewModel.BuildCopyText(true)");
        AssertBefore(saveHandler, "if (!RequireSecretsAcknowledgment())", "ViewModel.BuildSaveText(true)");
        Assert.Contains("ContainerLogsStdoutLabel", codeBehind);
        Assert.Contains("ContainerLogsStderrLabel", codeBehind);
        Assert.Contains("await LogsView.DisposeAsync();", source);
        Assert.Contains("await LogsView.ViewModel.StopForLifecycleAsync();", source);
        Assert.Contains("connection.CreateLogSourceAsync", mainWindow);
        Assert.Contains("dialog => dialog.SelectLogsTab()", mainWindow);
        Assert.Contains("lifetime.Cancel();", mainWindow);
        Assert.Contains("AutomationProperties.AutomationId", xaml.ToString());
        Assert.Contains("x:Uid", xaml.ToString());
        Assert.Contains("x:Bind", xaml.ToString());
        Assert.All(controls, element =>
        {
            string uid = (string)element.Attribute(xamlNamespace + "Uid")!;
            Assert.Contains(resourceNames, name => name!.StartsWith(uid + ".", StringComparison.Ordinal));
        });
        Assert.True(controls.Length >= 10);
    }

    [Fact]
    public void LogsControlKeepsOneConstructorOwnedViewModel()
    {
        string logs = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        Assert.Contains("public ContainerLogsViewModel ViewModel { get; }", logs);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(logs, @"ViewModel\s*=\s*new"));
        string initialize = MethodBody(logs, "public void Initialize(", "private void ViewModel_PropertyChanged");
        Assert.DoesNotContain("ViewModel =", initialize);
        Assert.DoesNotContain("PropertyChanged -=", initialize);
        Assert.Contains("throw new InvalidOperationException(\"The logs view is already initialized.\")", initialize);
    }

    [Fact]
    public void LogsOutputRendersOnlyChangedParagraphsUnlessThePlanResets()
    {
        string logs = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string refresh = MethodBody(logs, "private void RefreshOutput()", "private async void Follow_Click");
        Assert.Contains("LogRenderPlan.Create(renderedLines, renderedSearch, lines, search)", refresh);
        AssertBefore(refresh, "if (plan.IsEmpty)", "plan.ApplyTo(Output.Blocks, lines, CreateParagraph);");
        AssertBefore(refresh, "plan.ApplyTo(Output.Blocks, lines, CreateParagraph);", "OutputScroll.UpdateLayout();");
        Assert.Contains("plan.ApplyTo(Output.Blocks, lines, CreateParagraph);", refresh);
        Assert.DoesNotContain("Output.Blocks.Clear()", refresh);
        Assert.DoesNotContain("Output.Blocks.RemoveAt(", refresh);
        Assert.DoesNotContain("foreach (var item in lines)", refresh);
    }

    [Fact]
    public void OptionsExpanderIsCollapsedByDefaultWithAccessKeyOAndHoldsReadOptions()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var resources = XDocument.Load(FindSourceFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        XElement expander = FindNamed(xaml, "OptionsExpander");

        Assert.Equal("Expander", expander.Name.LocalName);
        Assert.Equal("ContainerLogsOptions", (string?)expander.Attribute(xamlNamespace + "Uid"));
        Assert.Equal("ContainerLogsOptions", (string?)expander.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("False", (string?)expander.Attribute("IsExpanded") ?? "False");
        Assert.Equal("O", resources["ContainerLogsOptions.AccessKey"]);

        string[] expanderIds = expander.Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>().ToArray();
        Assert.Contains("ContainerLogsTail", expanderIds);
        Assert.Contains("ContainerLogsTimestamps", expanderIds);
        Assert.Contains("ContainerLogsSince", expanderIds);
        Assert.Contains("ContainerLogsWrap", expanderIds);
        Assert.Contains("ContainerLogsPauseAutoScroll", expanderIds);

        XElement tail = expander.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerLogsTail");
        XElement since = expander.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerLogsSince");
        XElement timestamps = expander.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerLogsTimestamps");
        Assert.Same(tail.Parent, since.Parent);
        Assert.Same(tail.Parent, timestamps.Parent);
        Assert.Null(tail.Attribute("Grid.Column"));
        Assert.Equal("1", (string?)since.Attribute("Grid.Column"));
        Assert.Equal("2", (string?)timestamps.Attribute("Grid.Column"));

        XElement wrapPause = expander.Descendants().Single(element =>
            (string?)element.Descendants().FirstOrDefault()?.Attribute("AutomationProperties.AutomationId") ==
                "ContainerLogsWrap" &&
            element.Descendants().Any(child =>
                (string?)child.Attribute("AutomationProperties.AutomationId") ==
                "ContainerLogsPauseAutoScroll"));
        Assert.Same(tail.Parent!.Parent, wrapPause.Parent);
        Assert.True(
            wrapPause.Parent!.Elements().ToList().IndexOf(wrapPause) >
            wrapPause.Parent.Elements().ToList().IndexOf(tail.Parent),
            "Wrap and Pause must follow the Tail/Since/Timestamps Grid.");

        var caption = expander.Descendants().Single(element =>
            (string?)element.Attribute(xamlNamespace + "Uid") ==
            "ContainerLogsReadOptionsNextFollowNote");
        var expanderChildren = FindNamed(xaml, "OptionsExpander").Descendants()
            .ToList();
        Assert.True(expanderChildren.IndexOf(caption) > expanderChildren.IndexOf(
            expander.Descendants().Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "ContainerLogsPauseAutoScroll")));
        Assert.Equal("Tail, Since (UTC), and Timestamps apply on the next Follow.",
            resources["ContainerLogsReadOptionsNextFollowNote.Text"]);
    }

    [Fact]
    public void StreamFindAndExportActionsStayOutsideOptionsExpander()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        string[] expanderIds = FindNamed(xaml, "OptionsExpander").Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>().ToArray();
        string[] outsideIds =
        [
            "ContainerLogsFollow", "ContainerLogsStop", "ContainerLogsSearch", "ContainerLogsCopy", "ContainerLogsSave",
        ];
        Assert.Empty(outsideIds.Intersect(expanderIds));
        foreach (string id in outsideIds)
            Assert.Single(xaml.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == id);
    }

    [Fact]
    public void LogsExportControlsStayInsideTheVerticalLogsScrollHost()
    {
        var dialog = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        XElement logsSection = FindNamed(dialog, "LogsSection");

        Assert.Equal("ScrollViewer", logsSection.Name.LocalName);
        Assert.NotEqual("Disabled",
            (string?)logsSection.Attribute("VerticalScrollBarVisibility"),
            StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual("Disabled",
            (string?)logsSection.Attribute("VerticalScrollMode"),
            StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual("False",
            (string?)logsSection.Attribute("BringIntoViewOnFocusChange"),
            StringComparer.OrdinalIgnoreCase);
        AssertNoFixedHeight(logsSection);
        Assert.Contains(logsSection.Descendants(),
            element => (string?)element.Attribute(xamlNamespace + "Name") == "LogsView");

        var logs = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        XElement logsRoot = Assert.Single(logs.Root!.Elements(),
            element => element.Name.LocalName == "Grid");
        AssertNoFixedHeight(logsRoot);
        XElement exportGroup = FindNamed(logs, "ExportGroup");
        Assert.Contains(exportGroup.Ancestors(), element => element == logsRoot);
        foreach (string name in
                 new[] { "SecretsAcknowledgment", "CopyLogsButton", "SaveLogsButton" })
        {
            XElement control = FindNamed(logs, name);
            Assert.Contains(control.Ancestors(), element => element == exportGroup);
        }
    }

    [Fact]
    public void BlockedSecretsAcknowledgmentKeepsWarningFocusesAndBringsItIntoView()
    {
        string code = File.ReadAllText(FindSourceFile(
            "src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string method = MethodBody(
            code, "private bool RequireSecretsAcknowledgment()", "private void SetActionStatus");

        Assert.Matches(
            @"if \(ViewModel\.SecretsAcknowledged\)\s*" +
            @"return true;\s*" +
            @"SetActionStatus\(Strings\.GetString\(""ContainerLogsAcknowledgeWarning""\), true\);\s*" +
            @"SecretsAcknowledgment\.Focus\(FocusState\.Programmatic\);\s*" +
            @"SecretsAcknowledgment\.StartBringIntoView\(\);\s*" +
            @"return false;",
            method);
    }

    [Fact]
    public void LogsOutputScrollKeepsTheCompactHeightCap()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        XElement outputScroll = FindNamed(xaml, "OutputScroll");
        string? maxHeight = (string?)outputScroll.Attribute("MaxHeight");

        Assert.False(string.IsNullOrWhiteSpace(maxHeight));
        Assert.True(double.TryParse(
            maxHeight,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out double height),
            "OutputScroll.MaxHeight must be numeric.");
        Assert.True(double.IsFinite(height));
        // Pins the #50 compaction that keeps export close to the fold at 900x640.
        // Reachability is guaranteed by the LogsSection scroll-host test and native checks.
        Assert.True(height > 0 && height <= 280,
            "OutputScroll.MaxHeight must be a positive finite value <= 280 DIPs.");

        XElement root = Assert.Single(xaml.Root!.Elements(),
            element => element.Name.LocalName == "Grid");
        Assert.Equal("{StaticResource PodWinSpaceXSmall}",
            (string?)root.Attribute("RowSpacing"));
        XElement caution = Assert.Single(xaml.Descendants(),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerLogsSecretsCaution");
        Assert.Equal("{StaticResource PodWinCardPaddingCompact}",
            (string?)caution.Attribute("Padding"));
    }

    [Fact]
    public void ExportGroupReflowsCautionAndActionsAtNarrowTextScaledWidths()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        XElement contentRoot = Assert.Single(xaml.Root!.Elements(),
            element => element.Name.LocalName == "Grid");
        var stateGroups = Assert.Single(contentRoot.Elements(),
            element => element.Name.LocalName == "VisualStateManager.VisualStateGroups");
        Assert.DoesNotContain(xaml.Root.Elements(),
            element => element.Name.LocalName == "VisualStateManager.VisualStateGroups");
        var exportStates = Assert.Single(stateGroups.Elements(),
            element => (string?)element.Attribute(xamlNamespace + "Name")
                == "ContainerLogsExportLayoutStates");
        var narrow = exportStates.Elements()
            .Single(element => (string?)element.Attribute(xamlNamespace + "Name") == "NarrowContainerLogsExport");
        var setters = narrow.Descendants()
            .Where(element => element.Name.LocalName == "Setter")
            .ToDictionary(
                element => (string?)element.Attribute("Target") ?? "",
                element => (string?)element.Attribute("Value") ?? "");

        Assert.Equal("0", setters["ExportContent.(Grid.Row)"]);
        Assert.Equal("0", setters["ExportContent.(Grid.Column)"]);
        Assert.Equal("3", setters["ExportContent.(Grid.ColumnSpan)"]);
        Assert.Equal("1", setters["CopyLogsButton.(Grid.Row)"]);
        Assert.Equal("1", setters["SaveLogsButton.(Grid.Row)"]);
        Assert.Equal("1", setters["CopyLogsButton.(Grid.Column)"]);
        Assert.Equal("2", setters["SaveLogsButton.(Grid.Column)"]);

        Assert.False(ContainerLogsExportLayout.UseWideActions(1052, 2.0, containerLogsViewExportWidthForTest));
        Assert.True(ContainerLogsExportLayout.UseWideActions(1052, 1.0, containerLogsViewExportWidthForTest));
        Assert.False(ContainerLogsExportLayout.UseWideActions(679, 1.0, containerLogsViewExportWidthForTest));

        var code = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        Assert.Contains("ContainerLogsExportLayout.UseWideActions", code, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactor", code, StringComparison.Ordinal);
        Assert.Contains("VisualStateManager.GoToState(this,", code, StringComparison.Ordinal);
        Assert.Matches(
            @"var stateChanged = VisualStateManager\.GoToState\(this,[\s\S]*?" +
            @"ContainerLogsExportLayout\.WideStateName[\s\S]*?" +
            @"ContainerLogsExportLayout\.NarrowStateName[\s\S]*?\);\s*Debug\.Assert\(stateChanged\);",
            code);
        var stateNames = exportStates.Elements()
            .Select(element => (string?)element.Attribute(xamlNamespace + "Name"))
            .OfType<string>();
        Assert.Contains(ContainerLogsExportLayout.NarrowStateName, stateNames);
        Assert.Contains(ContainerLogsExportLayout.WideStateName, stateNames);
    }

    private const double containerLogsViewExportWidthForTest = 680;

    [Fact]
    public void ExportGroupReadsHeadingThenWarningThenAcknowledgmentThenCopyAndSave()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        XElement exportGroup = FindNamed(xaml, "ExportGroup");
        List<XElement> elements = exportGroup.Descendants().ToList();
        List<string> uids = elements
            .Select(element => (string?)element.Attribute(xamlNamespace + "Uid"))
            .OfType<string>().ToList();

        Assert.Equal("ContainerLogsExportHeading", uids[0]);
        XElement heading = exportGroup.Descendants()
            .Single(element => (string?)element.Attribute(xamlNamespace + "Uid") == "ContainerLogsExportHeading");
        Assert.Equal("Level3", (string?)heading.Attribute("AutomationProperties.HeadingLevel"));

        int IndexOfUid(string uid) =>
            elements.FindIndex(element => (string?)element.Attribute(xamlNamespace + "Uid") == uid);

        int warning = IndexOfUid("ContainerLogsSecretsWarning");
        int acknowledgment = IndexOfUid("ContainerLogsSecretsAcknowledgment");
        // The status has no x:Uid, because a fixed accessible name would be read in place of its text.
        int status = elements.FindIndex(element =>
            (string?)element.Attribute(xamlNamespace + "Name") == "ActionStatus");
        int copy = IndexOfUid("ContainerLogsCopy");
        int save = IndexOfUid("ContainerLogsSave");
        Assert.True(warning > 0 && acknowledgment > warning, "The warning must be read before the acknowledgment.");
        Assert.True(status > acknowledgment && copy > status && save > copy,
            "The action status and then Copy and Save must follow the acknowledgment.");
        Assert.Contains(FindNamed(xaml, "ActionStatus").Ancestors(), element => element == exportGroup);
    }

    [Fact]
    public void FollowExpandsOptionsBeforeReportingInvalidTailOrSince()
    {
        string codeBehind = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string follow = MethodBody(codeBehind, "private async void Follow_Click", "        try");

        Assert.Matches(@"OptionsExpander\.IsExpanded = true;\s*SetOptionsStatus\(Strings\.GetString\(""ContainerLogsInvalidTail""\), TailInput\);\s*" +
            @"TailInput\.Focus\(FocusState\.Programmatic\);", follow);
        Assert.Matches(@"OptionsExpander\.IsExpanded = true;\s*SetOptionsStatus\(Strings\.GetString\(""ContainerLogsInvalidSince""\), SinceInput\);\s*" +
            @"SinceInput\.Focus\(FocusState\.Programmatic\);", follow);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(follow, @"OptionsExpander\.IsExpanded = true;"));
    }

    // The state line is the one voice that reports a Follow. After a failure the same failure can come back as soon as the
    // check fails again, and a line is read only when it says something that was not read before, so the start asks the line to
    // confirm what becomes of it for as long as it lasts (LiveText.Confirming). The one start is the one that is confirmed.
    [Fact]
    public void FollowAsksTheAnnouncingStateLineToConfirmItsResult()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var announces = Assert.Single(
            FindNamed(xaml, "StateLabel").Attributes(), attribute => attribute.Name.LocalName == "LiveText.Announces");
        Assert.Equal("Polite", announces.Value);
        string code = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        string follow = MethodBody(code, "private async void Follow_Click", "private async void Stop_Click");
        Assert.Matches(
            @"await LiveText\.Confirming\(\s*\(\)\s*=>\s*ViewModel\.StartAsync\(lifetime\?\.Token \?\? CancellationToken\.None\),\s*" +
            @"StateLabel\);",
            follow);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(code, @"ViewModel\.StartAsync\("));
    }

    [Fact]
    public void LogsStatusesStayWithOptionsAndExportAndAnnounceAfterLayout()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        var root = Assert.Single(xaml.Descendants(presentation + "Grid"),
            element => element.Parent == xaml.Root);
        var rows = root.Elements(presentation + "Grid.RowDefinitions")
            .Elements(presentation + "RowDefinition")
            .Select(row => (string?)row.Attribute("Height") ?? "*")
            .ToArray();
        Assert.Equal(["Auto", "Auto", "Auto", "*", "Auto"], rows);

        var optionsStatus = FindNamed(xaml, "OptionsStatus");
        Assert.Contains(optionsStatus.Ancestors(), element => element == FindNamed(xaml, "OptionsExpander"));
        Assert.Equal("Collapsed", (string?)optionsStatus.Attribute("Visibility"));
        var status = FindNamed(xaml, "ActionStatus");
        Assert.Equal("Collapsed", (string?)status.Attribute("Visibility"));
        var output = FindNamed(xaml, "OutputGroup");
        Assert.Equal("3", (string?)output.Attribute("Grid.Row"));
        var export = FindNamed(xaml, "ExportGroup");
        Assert.Equal("4", (string?)export.Attribute("Grid.Row"));
        Assert.Contains(status.Ancestors(), element => element == export);
        Assert.DoesNotContain(status.Ancestors(), element => element == output);

        var codeBehind = File.ReadAllText(FindSourceFile(
            "src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        Assert.Contains("SetOptionsStatus(Strings.GetString(\"ContainerLogsInvalidSince\"), SinceInput);", codeBehind);
        Assert.Contains("SetStatus(OptionsStatus, focused is null ? OptionsStatus : OptionsContent, text, focused);", codeBehind);
        Assert.Contains("SetStatus(ActionStatus, ExportGroup, ViewModel.ExportErrorMessage);", codeBehind);
        var setStatus = MethodBody(
            codeBehind, "private void SetStatus", "public async ValueTask DisposeAsync");
        Assert.Contains("status.Visibility", setStatus);
        Assert.Contains("bringTarget.UpdateLayout();", setStatus);
        Assert.Contains("status.UpdateLayout();", setStatus);
        Assert.Contains("bringTarget.StartBringIntoView();", setStatus);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);", setStatus);
        Assert.True(setStatus.IndexOf("UpdateLayout();", StringComparison.Ordinal) <
            setStatus.IndexOf("StartBringIntoView();", StringComparison.Ordinal));
    }

    // WinUI does not scroll a dialog to a focus that code sets. A person who pressed Stop found the dialog scrolled to another
    // part, with neither the focused Follow button nor the state line in view (hosted run of 6fb7d79a at 200% text). The
    // decision is FocusReveal's and is tested there. Here: the state line sits in the row of the buttons it belongs to, and
    // every move of the focus by code in this view asks to be shown.
    [Fact]
    public void EveryFocusMoveByCodeInTheLogsViewIsShownAndTheStateLineSitsInTheRowOfFollowAndStop()
    {
        var xaml = XDocument.Load(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml"));
        // One row holds Follow, Stop and the state line, so one request shows the focused button and the line together.
        var row = FindNamed(xaml, "StateRow");
        Assert.Equal("Horizontal", (string?)row.Attribute("Orientation"));
        foreach (var name in new[] { "FollowButton", "StopButton", "StateLabel" })
            Assert.Contains(FindNamed(xaml, name).Ancestors(), element => element == row);
        // The note about the options and the inputs that it is about are one region too.
        var options = FindNamed(xaml, "OptionsContent");
        foreach (var name in new[] { "TailInput", "SinceInput", "OptionsStatus" })
            Assert.Contains(FindNamed(xaml, name).Ancestors(), element => element == options);
        Assert.Contains(options.Ancestors(), element => element == FindNamed(xaml, "OptionsExpander"));

        var code = File.ReadAllText(FindSourceFile("src", "PodWin.App", "ContainerLogsView.xaml.cs"));
        // The focus moves by code in four places: the helper, the two invalid options and the export note. The note brings the
        // acknowledgment into view itself. A fifth place is a new move that has to decide how it is shown.
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Count(code, @"\.Focus\(FocusState\.Programmatic\)"));
        var helper = MethodBody(code, "private static void FocusAndReveal(", "private static void RevealFocus(");
        Assert.Contains("focus.Focus(FocusState.Programmatic)", helper);
        Assert.Contains("RevealFocus(focus, region);", helper);
        var reveal = MethodBody(code, "private static void RevealFocus(", "private static double ViewportHeightOf(");
        Assert.Contains("FocusReveal.Choose(region.ActualHeight, ViewportHeightOf(region))", reveal);
        Assert.Contains("target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });", reveal);
        // A callback that was queued can run after the dialog or the window is gone.
        Assert.Contains("AppShutdown.HasBegun || focus.XamlRoot is null || region.XamlRoot is null", reveal);
        // The status of an invalid option is the only request for its two controls: it shows the control and the note together.
        var setStatus = MethodBody(code, "private void SetStatus", "private static void FocusAndReveal(");
        Assert.Matches(
            @"if \(focused is null\)\s*bringTarget\.StartBringIntoView\(\);\s*else\s*RevealFocus\(focused, bringTarget\);",
            setStatus);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(setStatus, @"StartBringIntoView\("));
    }

    private static XElement FindNamed(XDocument xaml, string name) =>
        xaml.Descendants().Single(element => (string?)element.Attribute(xamlNamespace + "Name") == name);

    private static void AssertNoFixedHeight(XElement element)
    {
        Assert.Null(element.Attribute("Height"));
        Assert.Null(element.Attribute("MaxHeight"));
    }

    private static string MethodBody(string source, string start, string end)
    {
        int startIndex = source.IndexOf(start, StringComparison.Ordinal);
        int endIndex = source.IndexOf(end, startIndex + start.Length, StringComparison.Ordinal);
        Assert.True(startIndex >= 0 && endIndex > startIndex, $"Could not locate {start}.");
        return source[startIndex..endIndex];
    }

    private static void AssertBefore(string source, string required, string later)
    {
        int requiredIndex = source.IndexOf(required, StringComparison.Ordinal);
        int laterIndex = source.IndexOf(later, StringComparison.Ordinal);
        Assert.True(requiredIndex >= 0 && laterIndex > requiredIndex,
            $"Expected {required} before {later}.");
    }

    private static string FindSourceFile(params string[] parts)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine([directory.FullName, .. parts]);
            if (File.Exists(path))
                return path;
        }
        throw new FileNotFoundException($"Could not locate source file {Path.Combine(parts)}.");
    }
}
