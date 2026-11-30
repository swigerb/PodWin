using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace PodWin.Core.Tests;

// Repo-wide automation contract for production XAML, checked from markup and en-US resources rather than a native UIA tree.
public sealed class InteractiveControlAutomationContractTests(ITestOutputHelper output)
{
    private delegate (int Candidates, List<string> Failures) Rule(
        string file, XDocument document, IReadOnlyDictionary<string, string> values);

    private sealed record Case(Rule Rule, string Violation, string Compliant, string Diagnostic);

    private const string shortNameKey = ".AutomationProperties.Name";
    private const string longNameKey = ".[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";
    private const string longAutomationIdKey = "AutomationProperties.AutomationId";
    private const string shortToolTipKey = ".ToolTipService.ToolTip";
    private const string longToolTipKey = ".[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly IReadOnlyDictionary<string, string> noResources = new Dictionary<string, string>();
    private static readonly HashSet<string> buttonBase = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "AppBarButton", "AppBarToggleButton", "HyperlinkButton",
        "RepeatButton", "DropDownButton", "SplitButton", "ToggleSplitButton"
    };
    private static readonly HashSet<string> interactive = new(buttonBase, StringComparer.Ordinal)
    {
        "TextBox", "PasswordBox", "AutoSuggestBox", "ComboBox", "CheckBox", "RadioButton", "ToggleSwitch",
        "Slider", "NumberBox", "ListView", "GridView", "TreeView", "TabView", "TabViewItem", "SelectorBar",
        "SelectorBarItem", "Expander",
        "NavigationViewItem", "MenuFlyoutItem"
    };
    // Matches {x:Bind Member}, {x:Bind Type.Member(Arg)} with item arguments, and optional Mode= suffixes.
    private static readonly Regex itemBindingPattern = new(
        @"^\{x:Bind\s+(?:(?:[\w:]+\.)?\w+\(\s*\w+(?:\s*,\s*\w+)*\s*\)|\w+)(?:\s*,\s*\w+=\w+)*\s*\}$",
        RegexOptions.CultureInvariant);

    [Fact]
    public void IconOnlyButtonsHaveAccessibleNameAutomationIdAndTooltip()
    {
        var (candidates, failures) = ScanAppXaml(CheckIconOnlyButtons);

        output.WriteLine($"Icon-only button candidates: {candidates}");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryInteractiveControlHasAnAutomationId()
    {
        var (candidates, failures) = ScanAppXaml(CheckInteractiveAutomationIds);

        output.WriteLine($"Interactive control candidates: {candidates}");
        Assert.True(candidates > 0, "No interactive controls were scanned.");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TabViewItemsSetIsClosableFalseWhenTheirTabViewCannotClose()
    {
        var (candidates, failures) = ScanAppXaml(CheckTabViewItemClosability);

        output.WriteLine($"TabViewItem candidates: {candidates}");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void DetailDialogSectionBarsExposeIdentifiedAndNamedItems()
    {
        var sources = LabelInNameContractTests.LoadSources();
        var values = LocalizationTests.resources;
        var expected = new (string Dialog, string Bar, string[] Items)[]
        {
            ("ContainerDetailsDialog.xaml", "ContainerDetailsTabs",
                ["ContainerDetailsOverviewTab", "ContainerDetailsInspectTab", "ContainerDetailsLogsTab"]),
            ("ImageDetailsDialog.xaml", "ImageDetailsTabs",
                ["ImageDetailsOverviewTab", "ImageDetailsConfigurationTab", "ImageDetailsEnvironmentTab",
                 "ImageDetailsLayersTab", "ImageDetailsUsedByTab"]),
        };

        var failures = new List<string>();
        foreach (var (dialog, bar, items) in expected)
        {
            var document = sources.Single(pair => pair.Key.EndsWith(dialog, StringComparison.Ordinal)).Value;
            failures.AddRange(FindTabControlFailures(dialog, document));

            var selector = document.Descendants().SingleOrDefault(e => e.Name.LocalName == "SelectorBar");
            if (selector is null)
            {
                failures.Add($"{dialog}: has no SelectorBar");
                continue;
            }

            if ((string?)selector.Attribute(longAutomationIdKey) != bar)
            {
                failures.Add($"{dialog}: SelectorBar must have AutomationId {bar}");
            }

            var barItems = selector.Descendants().Where(e => e.Name.LocalName == "SelectorBarItem").ToList();
            if (barItems.Count != items.Length)
            {
                failures.Add($"{dialog}: expected {items.Length} SelectorBarItems but found {barItems.Count}");
            }
            var actualItemIds = barItems
                .Select(element => (string?)element.Attribute(longAutomationIdKey) ?? "")
                .ToArray();
            if (!actualItemIds.SequenceEqual(items, StringComparer.Ordinal))
            {
                failures.Add($"{dialog}: expected SelectorBarItems [{string.Join(", ", items)}] in order, " +
                    $"but found [{string.Join(", ", actualItemIds)}]");
            }

            foreach (var id in items)
            {
                var item = barItems.SingleOrDefault(e => (string?)e.Attribute(longAutomationIdKey) == id);
                if (item is null)
                {
                    failures.Add($"{dialog}: missing SelectorBarItem with AutomationId {id}");
                    continue;
                }

                if (string.IsNullOrEmpty((string?)item.Attribute(xaml + "Name")))
                {
                    failures.Add($"{dialog}: SelectorBarItem {id} must have x:Name");
                }

                if ((string?)item.Attribute(xaml + "Uid") != id)
                {
                    failures.Add($"{dialog}: SelectorBarItem {id} must have x:Uid {id}");
                }

                if (!HasResource(values, id, ".Text"))
                {
                    failures.Add($"{dialog}: SelectorBarItem {id} has no {id}.Text resource");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RepeatedRowActionsUseItemDependentAutomationIds()
    {
        var sources = LabelInNameContractTests.LoadSources();
        var expected = new (string File, string DataType, int MinActions, string[] Uids)[]
        {
            ("ContainersPage.xaml", "core:ContainerSummary", 4,
                ["ContainerRowDetails", "ContainerRowActions", "ContainerCopyIdAction", "ContainerLogsAction"]),
            ("VolumesPage.xaml", "presentation:VolumeListItem", 1, ["VolumesRowDetails"]),
            ("ImagesPage.xaml", "presentation:ImageListItem", 5,
                ["ImageDetailsAction", "ImageCopyIdAction", "ImageCopyReferenceAction", "ImageUsedByAction"]),
            ("NetworksPage.xaml", "presentation:NetworkListItem", 1, ["NetworksCopyId"]),
            ("AgentSandboxesPage.xaml", "presentation:AgentSandboxItemViewModel", 2, ["AgentSandboxKill"]),
        };

        var failures = new List<string>();
        foreach (var (file, dataType, minActions, uids) in expected)
        {
            var matches = sources.Where(pair => Path.GetFileName(pair.Key) == file).ToList();
            if (matches.Count != 1)
            {
                failures.Add($"{file}: expected one App XAML source but found {matches.Count}");
                continue;
            }

            var document = matches[0].Value;

            var templates = document.Descendants()
                .Where(e => e.Name.LocalName == "DataTemplate" && (string?)e.Attribute(xaml + "DataType") == dataType)
                .ToList();
            if (templates.Count != 1)
            {
                failures.Add($"{file}: expected one DataTemplate with x:DataType {dataType} but found {templates.Count}");
                continue;
            }

            var template = templates[0];
            var where = $"{file}:{((IXmlLineInfo)template).LineNumber}: <DataTemplate {dataType}>";
            foreach (var uid in uids)
            {
                if (!template.Descendants().Any(e => Uid(e) == uid && interactive.Contains(e.Name.LocalName)))
                {
                    failures.Add($"{where} has no interactive action with x:Uid {uid}");
                }
            }

            // Counts the unnamed actions too, which a x:Uid check alone cannot see.
            var actions = template.Descendants().Where(e => interactive.Contains(e.Name.LocalName)).ToList();
            if (actions.Count < minActions)
            {
                failures.Add($"{where} has {actions.Count} interactive actions, expected at least {minActions}");
            }

            foreach (var action in actions)
            {
                var value = ItemAutomationIdValue(action);
                if (!IsItemDependentBinding(value))
                {
                    var found = value is null ? "no AutomationId" : $"\"{value}\"";
                    failures.Add(Diagnostic(file, action, $"must bind AutomationId to item data, found {found}"));
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IEnumerable<string> FindTabControlFailures(string dialog, XDocument document) =>
        document.Descendants()
            .Where(e => e.Name.LocalName is "TabView" or "TabViewItem")
            .Select(e => $"{dialog}: must not contain {e.Name.LocalName} (use SelectorBar)");

    [Theory]
    [InlineData("icon-without-name")]
    [InlineData("icon-without-tooltip")]
    [InlineData("combo-without-id")]
    [InlineData("closable-tab")]
    public void RulesReportViolationsAndPassCompliantMarkup(string mutation)
    {
        var item = Mutant(mutation);

        var violations = item.Rule("Mutant.xaml", Parse(item.Violation), noResources).Failures;
        var single = Assert.Single(violations);
        Assert.True(Regex.IsMatch(single, @"^Mutant\.xaml:\d+: "), single);
        Assert.Contains(item.Diagnostic, single);

        Assert.Empty(item.Rule("Mutant.xaml", Parse(item.Compliant), noResources).Failures);
    }

    private static Case Mutant(string mutation) => mutation switch
    {
        "icon-without-name" => new Case(
            CheckIconOnlyButtons,
            """<Button x:Name="UnnamedIcon" ToolTipService.ToolTip="Open"><FontIcon Glyph="&#xE700;" /></Button>""",
            """<Button x:Name="UnnamedIcon" AutomationProperties.Name="Open" ToolTipService.ToolTip="Open"><FontIcon Glyph="&#xE700;" /></Button>""",
            "<Button UnnamedIcon> is an icon-only button without an accessible name"),
        "icon-without-tooltip" => new Case(
            CheckIconOnlyButtons,
            """<Button x:Name="UntooltippedIcon" AutomationProperties.Name="Open"><FontIcon Glyph="&#xE700;" /></Button>""",
            """<Button x:Name="UntooltippedIcon" AutomationProperties.Name="Open" ToolTipService.ToolTip="Open"><FontIcon Glyph="&#xE700;" /></Button>""",
            "<Button UntooltippedIcon> is an icon-only button without a tooltip"),
        "combo-without-id" => new Case(
            CheckInteractiveAutomationIds,
            """<ComboBox x:Uid="PickerCombo" />""",
            """<ComboBox x:Uid="PickerCombo" x:Name="PickerCombo" />""",
            "<ComboBox PickerCombo> is interactive without an AutomationId"),
        "closable-tab" => new Case(
            CheckTabViewItemClosability,
            """<TabView><TabViewItem x:Name="ClosableTab" Header="Logs" /></TabView>""",
            """<TabView><TabViewItem x:Name="ClosableTab" Header="Logs" IsClosable="False" /></TabView>""",
            "<TabViewItem ClosableTab> must set IsClosable=\"False\""),
        _ => throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null),
    };

    private static XDocument Parse(string body) => XDocument.Parse(
        "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
        "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" + body + "</Page>",
        LoadOptions.SetLineInfo);

    internal static (int Candidates, List<string> Failures) CheckIconOnlyButtons(
        string file, XDocument document, IReadOnlyDictionary<string, string> values)
    {
        var candidates = 0;
        var failures = new List<string>();
        foreach (var element in document.Descendants().Where(element => buttonBase.Contains(element.Name.LocalName)))
        {
            if (!IsIconOnly(element, values))
            {
                continue;
            }

            candidates++;
            if (!HasName(element, values))
            {
                failures.Add(Diagnostic(file, element, "is an icon-only button without an accessible name"));
            }

            if (!HasAutomationId(element))
            {
                failures.Add(Diagnostic(file, element, "is an icon-only button without an AutomationId"));
            }

            if (!HasToolTip(element, values))
            {
                failures.Add(Diagnostic(file, element, "is an icon-only button without a tooltip"));
            }
        }

        return (candidates, failures);
    }

    internal static (int Candidates, List<string> Failures) CheckInteractiveAutomationIds(
        string file, XDocument document, IReadOnlyDictionary<string, string> values)
    {
        var candidates = 0;
        var failures = new List<string>();
        foreach (var element in document.Descendants().Where(element => interactive.Contains(element.Name.LocalName)))
        {
            candidates++;
            if (!HasAutomationId(element))
            {
                failures.Add(Diagnostic(file, element, "is interactive without an AutomationId"));
            }
        }

        return (candidates, failures);
    }

    internal static (int Candidates, List<string> Failures) CheckTabViewItemClosability(
        string file, XDocument document, IReadOnlyDictionary<string, string> values)
    {
        var candidates = 0;
        var failures = new List<string>();
        foreach (var element in document.Descendants().Where(element => element.Name.LocalName == "TabViewItem"))
        {
            candidates++;
            var tabView = element.Ancestors().FirstOrDefault(ancestor => ancestor.Name.LocalName == "TabView");
            var closable = tabView?.Attribute("TabCloseRequested") is not null;
            if (!closable && (string?)element.Attribute("IsClosable") != "False")
            {
                failures.Add(Diagnostic(file, element,
                    "must set IsClosable=\"False\" because its TabView does not handle TabCloseRequested"));
            }
        }

        return (candidates, failures);
    }

    private static (int Candidates, List<string> Failures) ScanAppXaml(Rule rule)
    {
        var sources = LabelInNameContractTests.LoadSources();
        Assert.NotEmpty(sources);

        var values = LocalizationTests.resources;
        var candidates = 0;
        var failures = new List<string>();
        foreach (var (file, document) in sources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var (fileCandidates, fileFailures) = rule(file, document, values);
            candidates += fileCandidates;
            failures.AddRange(fileFailures);
        }

        return (candidates, failures);
    }

    private static bool IsIconOnly(XElement element, IReadOnlyDictionary<string, string> values)
    {
        if (HasValue((string?)element.Attribute("Content")) || HasValue((string?)element.Attribute("Label")) ||
            HasPropertyElement(element, ".Content") || HasPropertyElement(element, ".Label"))
        {
            return false;
        }

        var uid = Uid(element);
        if (uid is not null && (HasResource(values, uid, ".Content") || HasResource(values, uid, ".Label")))
        {
            return false;
        }

        if (element.Descendants().Any(descendant =>
            descendant.Name.LocalName == "TextBlock" && !IsInsideFlyout(descendant, element)))
        {
            return false;
        }

        return !element.Nodes().OfType<XText>().Any(text => HasValue(text.Value));
    }

    private static bool HasName(XElement element, IReadOnlyDictionary<string, string> values)
    {
        var uid = Uid(element);
        return HasValue((string?)element.Attribute("AutomationProperties.Name")) ||
            HasPropertyElement(element, ".AutomationProperties.Name") ||
            (uid is not null && (HasResource(values, uid, shortNameKey) || HasResource(values, uid, longNameKey)));
    }

    private static bool IsInsideFlyout(XElement child, XElement host) =>
        child.Ancestors().TakeWhile(ancestor => ancestor != host)
            .Any(ancestor => ancestor.Name.LocalName.EndsWith("Flyout", StringComparison.Ordinal));

    private static bool HasToolTip(XElement element, IReadOnlyDictionary<string, string> values)
    {
        var uid = Uid(element);
        return HasValue((string?)element.Attribute("ToolTipService.ToolTip")) ||
            HasPropertyElement(element, shortToolTipKey) ||
            (uid is not null && (HasResource(values, uid, shortToolTipKey) || HasResource(values, uid, longToolTipKey)));
    }

    private static string? ItemAutomationIdValue(XElement element) =>
        (string?)element.Attribute(longAutomationIdKey) ??
        element.Elements()
            .FirstOrDefault(child => child.Name.LocalName.EndsWith(".AutomationProperties.AutomationId", StringComparison.Ordinal))
            ?.Value;

    private static bool IsItemDependentBinding(string? value) =>
        value is not null && itemBindingPattern.IsMatch(value.Trim());

    private static bool HasAutomationId(XElement element) =>
        HasValue((string?)element.Attribute("AutomationProperties.AutomationId")) ||
        HasValue((string?)element.Attribute(xaml + "Name")) ||
        HasPropertyElement(element, ".AutomationProperties.AutomationId");

    private static bool HasPropertyElement(XElement element, string suffix) =>
        element.Elements().Any(child => child.Name.LocalName.EndsWith(suffix, StringComparison.Ordinal));

    private static bool HasResource(IReadOnlyDictionary<string, string> values, string uid, string suffix) =>
        values.TryGetValue(uid + suffix, out var value) && HasValue(value);

    private static bool HasValue(string? text) => !string.IsNullOrWhiteSpace(text);

    private static string? Uid(XElement element) => (string?)element.Attribute(xaml + "Uid");

    private static string Diagnostic(string file, XElement element, string problem)
    {
        var line = ((IXmlLineInfo)element).LineNumber;
        var id = Uid(element) ?? (string?)element.Attribute(xaml + "Name") ?? "(no x:Uid or x:Name)";
        return $"{file}:{line}: <{element.Name.LocalName} {id}> {problem}";
    }
}
