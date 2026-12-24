using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Source contracts for shared design tokens and dialog conventions across src\PodWin.App XAML and C#.
// Scans source files directly; does not load WinUI or verify native rendering.
public sealed class XamlSharedStyleContractTests
{
    private const string designResourcesPath = "src/PodWin.App/Styles/DesignResources.xaml";
    private const string englishResourcesPath = "src/PodWin.App/Strings/en-US/Resources.resw";
    private static readonly XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] spacingAttributes = ["Spacing", "RowSpacing", "ColumnSpacing"];
    private static readonly string[] brushAttributes = ["Foreground", "Background", "BorderBrush", "Fill", "Stroke"];
    private static readonly double[] tokenSpacingValues = [4, 6, 8, 12, 16];
    private const string secondaryBrush = "{ThemeResource TextFillColorSecondaryBrush}";

    // Each entry is an exact, justified literal that is allowed to stay inline. Counts must match exactly.
    private static readonly (string File, string Attribute, string Value, int Count, string Reason)[] spacingAllowlist =
    [
        ("src/PodWin.App/ContainersPage.xaml", "RowSpacing", "0", 1,
            "Zero row gap so the wide command toolbar stays a single flush row; the narrow state sets PodWinSpaceSmall."),
    ];

    [Fact]
    public void SharedTokensExistWithExpectedValues()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), designResourcesPath)).Root!;
        var doubles = resources.Elements()
            .Where(e => e.Name.LocalName == "Double")
            .ToDictionary(e => (string)e.Attribute(xamlNs + "Key")!, e => double.Parse(e.Value, CultureInfo.InvariantCulture));
        var expectedDoubles = new Dictionary<string, double>
        {
            ["PodWinSpaceNone"] = 0,
            ["PodWinSpaceXSmall"] = 4,
            ["PodWinSpaceCompact"] = 6,
            ["PodWinSpaceSmall"] = 8,
            ["PodWinSpaceMedium"] = 12,
            ["PodWinSpaceLarge"] = 16,
            ["PodWinTitleBarSearchMinWidth"] = 240,
            ["PodWinTitleBarSearchMaxWidth"] = 360,
            ["PodWinTitleBarSearchCompactWidth"] = 40,
            ["PodWinDetailsListMinHeight"] = 140,
            ["PodWinDetailsListMaxHeight"] = 220,
            ["PodWinCommandPaletteResultsMaxHeight"] = 444,
            ["PodWinCommandPaletteHeaderMinHeight"] = 24,
            ["PodWinCommandPaletteIconSize"] = 16,
            ["PodWinCommandPaletteItemTextSpacing"] = 2,
            ["PodWinNavigationOpenPaneBaseWidth"] = 220,
            ["PodWinNavigationOpenPaneMaximumWidth"] = 400,
        };
        foreach (var (key, value) in expectedDoubles)
            Assert.True(doubles.TryGetValue(key, out var actual) && actual == value, $"{key} must be {value}.");

        var propertyLabelWidth = resources.Elements()
            .Single(e => e.Name.LocalName == "Double" &&
                (string?)e.Attribute(xamlNs + "Key") == "PodWinPropertyLabelMaxWidth");
        Assert.Equal("164", propertyLabelWidth.Value.Trim());
        var monospace = resources.Elements()
            .Single(e => e.Name.LocalName == "FontFamily" &&
                (string?)e.Attribute(xamlNs + "Key") == "PodWinMonospaceFont");
        Assert.Equal("Cascadia Mono, Consolas", monospace.Value.Trim());

        var thickness = resources.Elements()
            .Single(e => e.Name.LocalName == "Thickness" && (string?)e.Attribute(xamlNs + "Key") == "PodWinListRowPadding");
        Assert.Equal("4,10", thickness.Value.Trim());
        var compactCardPadding = resources.Elements()
            .Single(e => e.Name.LocalName == "Thickness" &&
                (string?)e.Attribute(xamlNs + "Key") == "PodWinCardPaddingCompact");
        Assert.Equal("16,8", compactCardPadding.Value.Trim());
        var paletteThickness = resources.Elements()
            .Where(e => e.Name.LocalName == "Thickness")
            .ToDictionary(e => (string)e.Attribute(xamlNs + "Key")!, e => e.Value.Trim());
        Assert.Equal("4,6", paletteThickness["PodWinCommandPaletteRowPadding"]);
        Assert.Equal("6,2", paletteThickness["PodWinCommandPaletteKeycapPadding"]);
        Assert.Equal("8,4", paletteThickness["PodWinCommandPaletteFooterPadding"]);
    }

    [Fact]
    public void SessionStatusUsesTheSharedSingleLineTitleBarPillStyle()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), designResourcesPath));
        var style = Assert.Single(resources.Descendants(), element =>
            (string?)element.Attribute(xamlNs + "Key") == "PodWinTitleBarPillTextStyle");
        var setters = style.Elements().ToDictionary(
            element => (string)element.Attribute("Property")!,
            element => (string)element.Attribute("Value")!);
        Assert.Equal("NoWrap", setters["TextWrapping"]);
        Assert.Equal("1", setters["MaxLines"]);
        Assert.Equal("CharacterEllipsis", setters["TextTrimming"]);

        var shell = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml"));
        var statusText = Assert.Single(shell.Descendants(), element =>
            (string?)element.Attribute(xamlNs + "Name") == "SessionStatusText");
        Assert.Equal("{StaticResource PodWinTitleBarPillTextStyle}", (string?)statusText.Attribute("Style"));
    }

    [Fact]
    public void ResourceUsageIdColumnShowsShortIdWithFullIdentityForTooltipAndAccessibility()
    {
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerResourceUsageDialog.xaml"));
        // The snapshot table and the live table each show the short ID.
        var ids = dialog.Descendants().Where(element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Grid.Column") == "1" &&
            element.Attribute("FontFamily") is not null).ToArray();

        Assert.Equal(2, ids.Length);
        Assert.All(ids, id =>
        {
            Assert.Equal("{x:Bind ShortId}", (string?)id.Attribute("Text"));
            Assert.Equal("{x:Bind Id}", (string?)id.Attribute("ToolTipService.ToolTip"));
            Assert.Equal("{x:Bind AccessibleName}", (string?)id.Ancestors()
                .First(ancestor => ancestor.Attribute("AutomationProperties.Name") is not null)
                .Attribute("AutomationProperties.Name"));
        });
    }

    [Fact]
    public void StaleContainerPillsHaveThemeAwareOpacityAndArePinned()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), designResourcesPath)).Root!;
        var themeDictionaries = Assert.Single(resources.Elements(), element =>
            element.Name.LocalName.EndsWith(".ThemeDictionaries", StringComparison.Ordinal));
        var themes = themeDictionaries.Elements().ToDictionary(
            element => (string)element.Attribute(xamlNs + "Key")!,
            element => Assert.Single(element.Elements(), child =>
                (string?)child.Attribute(xamlNs + "Key") == "PodWinStalePillOpacity").Value.Trim());
        Assert.Equal("0.7", themes["Default"]);
        Assert.Equal("0.7", themes["Light"]);
        Assert.Equal("1.0", themes["HighContrast"]);

        var style = Assert.Single(resources.Elements(), element =>
            (string?)element.Attribute(xamlNs + "Key") == "PodWinStaleContainerStatePillStyle");
        var setters = style.Elements().ToDictionary(
            element => (string)element.Attribute("Property")!,
            element => (string)element.Attribute("Value")!);
        Assert.Equal("{ThemeResource ControlFillColorSecondaryBrush}", setters["Background"]);
        Assert.Equal("{ThemeResource PodWinStalePillOpacity}", setters["Opacity"]);
        var staleDotStyle = Assert.Single(resources.Elements(), element =>
            (string?)element.Attribute(xamlNs + "Key") == "PodWinStaleContainerStateDotStyle");
        var staleDotSetters = staleDotStyle.Elements().ToDictionary(
            element => (string)element.Attribute("Property")!,
            element => (string)element.Attribute("Value")!);
        Assert.Equal("{ThemeResource SystemFillColorCautionBrush}", staleDotSetters["Fill"]);

        var page = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainersPage.xaml"));
        Assert.Equal(6, page.Descendants().Count(element =>
            (string?)element.Attribute("Tag") == "ContainerStatePill"));
        var countPanel = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerSelectionCount");
        Assert.Equal("{x:Bind ViewModel.IsMultiSelection, Mode=OneWay}",
            (string?)countPanel.Parent!.Attribute("Visibility"));
        var warning = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "ContainersStaleSnapshotWarning");
        Assert.Equal("{x:Bind ViewModel.IsStaleNoticeVisible, Mode=OneWay}",
            (string?)warning.Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.StaleSnapshotMessage, Mode=OneWay}",
            (string?)warning.Attribute("Message"));
        Assert.Equal("{x:Bind ViewModel.StaleSnapshotMessage, Mode=OneWay}",
            (string?)warning.Attribute("AutomationProperties.Name"));
        Assert.Equal("Polite", (string?)warning.Attribute("AutomationProperties.LiveSetting"));
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "if (e.PropertyName == nameof(ViewModel.IsSnapshotStale))\n" +
            "        {\n" +
            "            ApplyStatePillAppearances();\n" +
            "            UpdateRealizedRowAccessibility();\n" +
            "        }",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "if (!args.InRecycleQueue)\n" +
            "            ApplyStatePillAppearances(args.ItemContainer.ContentTemplateRoot);",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "if (root is Border { Tag: string tag } pill && ContainersViewModel.IsContainerStatePillTag(tag))",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)\n" +
            "            ApplyStatePillAppearances(VisualTreeHelper.GetChild(root, index));",
            source, StringComparison.Ordinal);
        var tagConstant = Regex.Match(source,
            @"internal const string ContainerStatePillTag = ""([^""]+)"";");
        Assert.True(tagConstant.Success);
        Assert.True(ContainersViewModel.IsContainerStatePillTag(tagConstant.Groups[1].Value));
        var taggedPills = page.Descendants().Where(element =>
            (string?)element.Attribute("Tag") == tagConstant.Groups[1].Value);
        Assert.Equal(6, taggedPills.Count());
        Assert.All(page.Descendants().Where(element =>
            element.Name.LocalName == "Border" &&
            element.Attribute("Style")?.Value.Contains("State", StringComparison.Ordinal) == true),
            element => Assert.Equal(tagConstant.Groups[1].Value, (string?)element.Attribute("Tag")));
        Assert.All(page.Descendants().Where(element =>
            element.Name.LocalName == "Ellipse" &&
            element.Attribute("Style")?.Value.Contains("State", StringComparison.Ordinal) == true),
            element => Assert.Equal("ContainerStateDot", (string?)element.Attribute("Tag")));
        Assert.Contains(
            "if (ViewModel.IsSnapshotStale && Resources.TryGetValue(\n" +
            "                    staleContainerStatePillStyle, out var staleStyle))",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "pill.Style = (Microsoft.UI.Xaml.Style)staleStyle;",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "if (root is Ellipse { Tag: ContainerStateDotTag } dot)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "dot.Style = (Microsoft.UI.Xaml.Style)staleStyle;",
            source, StringComparison.Ordinal);
        Assert.Contains("ScheduleStaleWarningAnnouncement();", source, StringComparison.Ordinal);
        Assert.Contains("UpdateRealizedRowAccessibility();", source, StringComparison.Ordinal);
        Assert.Contains(
            "ContainersViewModel.RowAccessibleName(item, pages.Strings, ViewModel.IsSnapshotStale)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "ContainersViewModel.RowAccessibleName(row, pages.Strings, ViewModel.IsSnapshotStale)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);",
            source, StringComparison.Ordinal);
        var navigatedTo = SourceTree.ReadCode(@"src\PodWin.App\ContainersPage.xaml.cs");
        var start = navigatedTo.IndexOf("protected override void OnNavigatedTo(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = navigatedTo.IndexOf("protected override void OnNavigatedFrom(", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var navigatedToBody = navigatedTo.Substring(start, end - start);
        Assert.Contains("UpdateRealizedRowAccessibility();", navigatedToBody, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationRailHasNoDockerDisclaimerButProductCopyRetainsIt()
    {
        var shell = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml"));
        var footer = Assert.Single(shell.Descendants(), element =>
            (string?)element.Attribute(xamlNs + "Name") == "PaneFooterContent");
        Assert.DoesNotContain(footer.DescendantsAndSelf(), element =>
            (element.Attribute(xamlNs + "Uid")?.Value ??
                element.Attribute("Text")?.Value ?? element.Value)
                .Contains("Docker", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(footer.DescendantsAndSelf(), element =>
            (string?)element.Attribute(xamlNs + "Uid") == "ShellPaneFooterRuntime");

        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), englishResourcesPath));
        var data = resources.Descendants().Where(element => element.Name.LocalName == "data");
        Assert.DoesNotContain(data, element =>
            (string?)element.Attribute("name") is "ShellPaneFooterRuntime.Text" or "ShellSnapshotText.Text");
        var about = Assert.Single(data, element =>
            (string?)element.Attribute("name") == "AboutNotesComposeBody.Text");
        Assert.Contains("not a Docker Engine client", about.Value, StringComparison.OrdinalIgnoreCase);

        var guide = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "docs", "user-guide.rst"));
        Assert.Contains("not a Docker Engine client", guide, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CappedPageLayoutsFillAStarColumnInsteadOfUsingLeftDesiredWidthAlignment()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), designResourcesPath)).Root!;
        foreach (var styleName in new[] { "PodWinPageLayoutStyle", "PodWinReadingLayoutStyle" })
        {
            var style = Assert.Single(resources.Elements(), element =>
                (string?)element.Attribute(xamlNs + "Key") == styleName);
            Assert.DoesNotContain(style.Elements(), setter =>
                (string?)setter.Attribute("Property") == "HorizontalAlignment"
                && (string?)setter.Attribute("Value") == "Left");
        }

        var mainWindow = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml"));
        var shellContent = Assert.Single(mainWindow.Descendants(), element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinPageLayoutStyle}");
        AssertStarCappedFill(shellContent, "{StaticResource PodWinShellMaxWidth}");

        foreach (var pageName in new[] { "Settings", "Environment", "AgentSandboxes" })
        {
            var page = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", $"{pageName}Page.xaml"));
            var readingContent = Assert.Single(page.Descendants(), element =>
                (string?)element.Attribute("Style") == "{StaticResource PodWinReadingLayoutStyle}");
            AssertStarCappedFill(readingContent, "{StaticResource PodWinReadingMaxWidth}");
        }
    }

    [Fact]
    public void MonospaceFontIsTheSharedTokenOnly()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), designResourcesPath)).Root!;
        var font = Assert.Single(resources.Elements(), e =>
            e.Name.LocalName == "FontFamily"
            && (string?)e.Attribute(xamlNs + "Key") == "PodWinMonospaceFont");
        Assert.Equal("Cascadia Mono, Consolas", font.Value.Trim());

        var errors = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            if (file == designResourcesPath) continue;
            foreach (var (element, attribute, value) in Attributes(document, ["FontFamily"]))
            {
                if (IsForbiddenMonospaceLiteral(value))
                    errors.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\" must use PodWinMonospaceFont.");
            }
            foreach (var setter in document.Descendants().Where(e => e.Name.LocalName == "Setter"))
            {
                var property = (string?)setter.Attribute("Property");
                var value = (string?)setter.Attribute("Value");
                if (property == "FontFamily" && value is not null && IsForbiddenMonospaceLiteral(value))
                    errors.Add($"{file}: Setter FontFamily=\"{value}\" must use PodWinMonospaceFont.");
            }
        }

        foreach (var (file, source) in AppSource())
        {
            foreach (Match match in Regex.Matches(source, @"new\s+FontFamily\s*\(\s*""(?<font>[^""]+)"""))
            {
                var value = match.Groups["font"].Value;
                if (IsForbiddenMonospaceLiteral(value))
                    errors.Add($"{file}: new FontFamily(\"{value}\") must use PodWinMonospaceFont.");
            }
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void ReadOnlyDialogsDoNotAccentTheirOnlyButton()
    {
        var resourceNames = XDocument.Load(Path.Combine(SourceTree.Root(), englishResourcesPath))
            .Descendants()
            .Where(e => e.Name.LocalName == "data")
            .Select(e => (string?)e.Attribute("name"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var readOnlyDialogs = new List<string>();
        var errors = new List<string>();

        foreach (var (file, document) in AppXaml())
        {
            var root = document.Root;
            var uid = (string?)root?.Attribute(xamlNs + "Uid");
            if (root?.Name.LocalName != "ContentDialog"
                || uid is null
                || !resourceNames.Contains($"{uid}.CloseButtonText"))
                continue;

            var hasPrimaryButton = resourceNames.Contains($"{uid}.PrimaryButtonText")
                || root.Attribute("PrimaryButtonText") is not null;
            var hasSecondaryButton = resourceNames.Contains($"{uid}.SecondaryButtonText")
                || root.Attribute("SecondaryButtonText") is not null;
            var hasHumanSandboxTrialStopAction = uid == "HumanSandboxTrialDialog"
                && document.Descendants().Any(element =>
                    element.Name.LocalName == "Button"
                    && (string?)element.Attribute(xamlNs + "Uid") == "HumanSandboxTrialStop"
                    && (string?)element.Attribute("Command") == "{x:Bind ViewModel.StopCommand}");
            if (hasPrimaryButton || hasSecondaryButton || hasHumanSandboxTrialStopAction) continue;

            readOnlyDialogs.Add(file);
            if (root.Attribute("DefaultButton") is not null)
                errors.Add($"{file}: a read-only, close-only dialog must not declare DefaultButton.");
        }

        foreach (var name in new[]
                 {
                     "ContainerDetailsDialog",
                     "ImageDetailsDialog",
                     "UserGuideDialog",
                     "VolumeDetailsDialog",
                 })
            Assert.Contains($"src/PodWin.App/{name}.xaml", readOnlyDialogs);

        var mainWindow = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var pullImageStart = mainWindow.IndexOf("private async Task PullImageAsync()", StringComparison.Ordinal);
        Assert.True(pullImageStart >= 0, "PullImageAsync is missing.");
        var pullImageEnd = mainWindow.IndexOf("\n    private ", pullImageStart + 1, StringComparison.Ordinal);
        var pullImage = mainWindow[pullImageStart..(pullImageEnd < 0 ? mainWindow.Length : pullImageEnd)];
        Assert.Contains("DefaultButton = ContentDialogButton.Close", pullImage);
        Assert.Empty(errors);
    }

    [Fact]
    public void SpacingLiteralsMatchingSharedTokensAreForbiddenOutsideDesignResources()
    {
        var errors = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            if (file == designResourcesPath) continue;
            foreach (var (element, attribute, value) in Attributes(document, spacingAttributes))
            {
                if (value.StartsWith('{')) continue;
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    errors.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\" is neither a token nor a number.");
                else if (tokenSpacingValues.Contains(number))
                    errors.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\" must use a PodWinSpace token.");
            }
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void SpacingLiteralAllowlistIsExactAndStillMatches()
    {
        var errors = new List<string>();
        foreach (var (file, attribute, value, count, reason) in spacingAllowlist)
        {
            if (string.IsNullOrWhiteSpace(reason)) errors.Add($"{file} {attribute}={value} needs a justification.");
            var actual = AppXaml().Where(f => f.File == file)
                .Sum(f => Attributes(f.Document, [attribute]).Count(a => a.Value == value));
            if (actual != count)
                errors.Add($"{file}: {attribute}=\"{value}\" expected {count} occurrence(s), found {actual}.");
        }

        var unlisted = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            if (file == designResourcesPath) continue;
            foreach (var (element, attribute, value) in Attributes(document, spacingAttributes))
            {
                if (IsBinding(value) || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) continue;
                if (!spacingAllowlist.Any(a => a.File == file && a.Attribute == attribute && a.Value == value))
                    unlisted.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\"");
            }
        }
        errors.AddRange(unlisted.Select(u => $"Unlisted spacing literal: {u}"));
        Assert.Empty(errors);
    }

    [Fact]
    public void ListRowPaddingLiteralIsOnlyTokenDefinition()
    {
        var errors = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            foreach (var (element, attribute, value) in Attributes(document, ["Padding"]))
            {
                if (value.Replace(" ", "") == "4,10")
                    errors.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\" must use PodWinListRowPadding.");
            }
            foreach (var setter in document.Descendants().Where(e => e.Name.LocalName == "Setter"))
            {
                if ((string?)setter.Attribute("Property") == "Padding" && (string?)setter.Attribute("Value") == "4,10")
                    errors.Add($"{file}: Setter Padding=\"4,10\" must use PodWinListRowPadding.");
            }
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void BrushesAreThemeResourceStaticResourceOrBindingOnly()
    {
        var errors = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            foreach (var (element, attribute, value) in Attributes(document, [.. brushAttributes]))
            {
                if (!IsThemeOrBinding(value))
                    errors.Add($"{file}: {element.Name.LocalName}.{attribute}=\"{value}\" must be a theme or binding brush.");
            }
            foreach (var setter in document.Descendants().Where(e => e.Name.LocalName == "Setter"))
            {
                var property = (string?)setter.Attribute("Property");
                var value = (string?)setter.Attribute("Value");
                if (property is not null && brushAttributes.Contains(property) && value is not null && !IsThemeOrBinding(value))
                    errors.Add($"{file}: Setter {property}=\"{value}\" must be a theme or binding brush.");
            }
            foreach (var element in document.Descendants().Where(e => e.Name.LocalName is "SolidColorBrush" or "Color"))
            {
                if (IsInsideThemeDictionary(element)) continue;
                var color = element.Name.LocalName == "Color" ? element.Value : (string?)element.Attribute("Color");
                if (color is not null && !IsThemeOrBinding(color.Trim()))
                    errors.Add($"{file}: literal {element.Name.LocalName} \"{color}\" outside a theme dictionary.");
            }
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void SecondaryForegroundStaysInDesignResourceStyles()
    {
        var errors = new List<string>();
        foreach (var (file, document) in AppXaml())
        {
            if (file == designResourcesPath) continue;
            foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "TextBlock"))
            {
                if ((string?)element.Attribute("Foreground") == secondaryBrush)
                    errors.Add($"{file}: TextBlock uses TextFillColorSecondaryBrush directly; use PodWinDescriptionStyle or PodWinCaptionStyle.");
            }
            foreach (var setter in document.Descendants().Where(e => e.Name.LocalName == "Setter"))
            {
                if ((string?)setter.Attribute("Property") == "Foreground" && (string?)setter.Attribute("Value") == secondaryBrush)
                    errors.Add($"{file}: Setter applies TextFillColorSecondaryBrush outside DesignResources.xaml.");
            }
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void TerminateUsesOneThemedCriticalForegroundResourceWithDefaultButtonChrome()
    {
        var shell = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml"));
        var button = shell.Descendants()
            .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "TerminateOwnedSessionButton");
        Assert.Null(button.Attribute("Style"));
        Assert.Null(button.Attribute("Foreground"));
        Assert.Contains(
            button.Descendants(),
            element => element.Name.LocalName == "ResourceDictionary" &&
                (string?)element.Attribute("Source") == "Styles/CriticalButtonResources.xaml");

        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "CriticalButtonResources.xaml"));
        foreach (var theme in new[] { "Default", "Light" })
        {
            var dictionary = resources.Descendants()
                .Single(element => element.Name.LocalName == "ResourceDictionary" &&
                    (string?)element.Attribute(xamlNs + "Key") == theme);
            Assert.Equal(
                ["ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed"],
                dictionary.Elements().Select(element => (string)element.Attribute(xamlNs + "Key")!).ToArray());
            Assert.All(dictionary.Elements(), element =>
                Assert.Equal("SystemFillColorCriticalBrush", (string?)element.Attribute("ResourceKey")));
        }
        var highContrast = resources.Descendants()
            .Single(element => element.Name.LocalName == "ResourceDictionary" &&
                (string?)element.Attribute(xamlNs + "Key") == "HighContrast");
        Assert.Equal(
            ["ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed"],
            highContrast.Elements().Select(element => (string)element.Attribute(xamlNs + "Key")!).ToArray());
        Assert.All(highContrast.Elements(), element =>
            Assert.NotEqual("SystemFillColorCriticalBrush", (string?)element.Attribute("ResourceKey")));
        Assert.DoesNotContain(resources.Descendants(),
            element => (string?)element.Attribute(xamlNs + "Key") == "ButtonForegroundDisabled");
    }

    [Fact]
    public void CriticalButtonStyleScopesThemeForegroundOverridesToDefaultButtonChrome()
    {
        var design = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        var style = design.Descendants().Single(element =>
            element.Name.LocalName == "Style" &&
            (string?)element.Attribute(xamlNs + "Key") == "PodWinCriticalButtonStyle");
        Assert.Equal("{StaticResource DefaultButtonStyle}", (string?)style.Attribute("BasedOn"));
        Assert.Contains(style.Descendants(), element =>
            element.Name.LocalName == "VisualState" &&
            (string?)element.Attribute(xamlNs + "Name") == "Disabled" &&
            element.Descendants().Any(frame =>
                (string?)frame.Attribute("Value") == "{ThemeResource ButtonForegroundDisabled}"));
        foreach (var theme in new[] { "Default", "Light" })
        {
            var dictionary = design.Root!.Descendants().Single(element =>
                element.Name.LocalName == "ResourceDictionary" &&
                (string?)element.Attribute(xamlNs + "Key") == theme);
            var overrides = dictionary.Elements().Where(element =>
                ((string?)element.Attribute(xamlNs + "Key"))?.StartsWith(
                    "PodWinCriticalButtonForeground", StringComparison.Ordinal) == true).ToArray();
            Assert.Equal(3, overrides.Length);
            Assert.All(overrides, element =>
                Assert.Equal("SystemFillColorCriticalBrush", (string?)element.Attribute("ResourceKey")));
        }
        var highContrast = design.Root!.Descendants().Single(element =>
            element.Name.LocalName == "ResourceDictionary" &&
            (string?)element.Attribute(xamlNs + "Key") == "HighContrast");
        var highContrastOverrides = highContrast.Elements().Where(element =>
            ((string?)element.Attribute(xamlNs + "Key"))?.StartsWith(
                "PodWinCriticalButtonForeground", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(3, highContrastOverrides.Length);
        Assert.All(highContrastOverrides, element =>
            Assert.NotEqual("SystemFillColorCriticalBrush", (string?)element.Attribute("ResourceKey")));
    }

    private static IEnumerable<(string File, XDocument Document)> AppXaml()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        foreach (var path in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin")) continue;
            var file = "src/PodWin.App/" + relative.Replace(Path.DirectorySeparatorChar, '/');
            yield return (file, XDocument.Load(path));
        }
    }

    private static IEnumerable<(string File, string Source)> AppSource()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin")) continue;
            var file = "src/PodWin.App/" + relative.Replace(Path.DirectorySeparatorChar, '/');
            yield return (file, File.ReadAllText(path));
        }
    }

    private static IEnumerable<(XElement Element, string Attribute, string Value)> Attributes(XDocument document, string[] names) =>
        document.Descendants().SelectMany(e => e.Attributes()
            .Where(a => a.Name.NamespaceName.Length == 0 && names.Contains(a.Name.LocalName))
            .Select(a => (e, a.Name.LocalName, a.Value.Trim())));

    private static bool IsBinding(string value) => value.StartsWith("{x:Bind", StringComparison.Ordinal)
        || value.StartsWith("{Binding", StringComparison.Ordinal);

    private static bool IsThemeOrBinding(string value) => value.StartsWith("{ThemeResource ", StringComparison.Ordinal)
        || value.StartsWith("{StaticResource ", StringComparison.Ordinal) || IsBinding(value);

    private static void AssertStarCappedFill(XElement content, string expectedMaxWidth)
    {
        var columnHost = Assert.IsType<XElement>(content.Parent);
        Assert.NotEqual("Left", (string?)columnHost.Attribute("HorizontalAlignment"));
        Assert.NotEqual("Left", (string?)content.Attribute("HorizontalAlignment"));
        var column = Assert.Single(Assert.Single(columnHost.Elements(),
            element => element.Name.LocalName == "Grid.ColumnDefinitions").Elements());
        Assert.Equal("*", (string?)column.Attribute("Width"));
        Assert.Equal(expectedMaxWidth, (string?)column.Attribute("MaxWidth"));
    }

    private static bool IsForbiddenMonospaceLiteral(string value) =>
        value.Contains("Consolas", StringComparison.OrdinalIgnoreCase)
        || value.Contains("Cascadia", StringComparison.OrdinalIgnoreCase)
        || value.Contains("Courier New", StringComparison.OrdinalIgnoreCase);

    private static bool IsInsideThemeDictionary(XElement element) =>
        element.Ancestors().Any(a => a.Name.LocalName == "ResourceDictionary.ThemeDictionaries");
}
