using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class TitleBarLayoutTests
{
    [Theory]
    [InlineData(18, 207, 1.0, false, 18, 207)]
    [InlineData(18, 207, 1.5, false, 12, 138)]
    [InlineData(18, 207, 2.0, false, 9, 103.5)]
    [InlineData(18, 207, 1.0, true, 207, 18)]
    [InlineData(18, 207, 1.5, true, 138, 12)]
    [InlineData(18, 207, 2.0, true, 103.5, 9)]
    public void CorrectedInsetsUseDipScaleAndMirrorForRightToLeft(
        double leftPixels,
        double rightPixels,
        double scale,
        bool rightToLeft,
        double expectedLeft,
        double expectedRight)
    {
        var actual = TitleBarLayout.CorrectedInsets(leftPixels, rightPixels, scale, rightToLeft);

        Assert.Equal(expectedLeft, actual.Left, 6);
        Assert.Equal(expectedRight, actual.Right, 6);
    }

    [Theory]
    [InlineData(1139, 1.0, false)]
    [InlineData(1140, 1.0, true)]
    [InlineData(1200, 2.0, false)]
    [InlineData(2279, 2.0, false)]
    [InlineData(2280, 2.0, true)]
    [InlineData(1710, 1.5, true)]
    [InlineData(1709, 1.5, false)]
    [InlineData(1140, double.NaN, true)]
    [InlineData(1140, 0, true)]
    [InlineData(1140, -1, true)]
    [InlineData(2279, 3, false)]
    [InlineData(2280, 3, true)]
    public void SearchLabelUsesTheTextScaledResponsiveThreshold(
        double widthDip,
        double textScaleFactor,
        bool expected) =>
        Assert.Equal(expected, TitleBarLayout.ShowsSearchLabel(widthDip, textScaleFactor));

    [Theory]
    [InlineData(1280, 1, 280, 220)]
    [InlineData(1928, 2, 560, 500)]
    [InlineData(1200, 2, 420, 360)]
    [InlineData(900, 2, 315, 255)]
    [InlineData(900, 1, 280, 220)]
    [InlineData(double.NaN, 2, 280, 220)]
    public void SessionStatusWidthsPreserveTheScaleOneDefaultAndGrowWithAvailableSpace(
        double widthDip,
        double textScaleFactor,
        double expectedButtonWidth,
        double expectedTextWidth)
    {
        var actual = TitleBarLayout.SessionStatusWidths(widthDip, textScaleFactor);

        Assert.Equal((expectedButtonWidth, expectedTextWidth), actual);
    }

    [Theory]
    [InlineData(603, 843, 1184, false, 603, 843)]
    [InlineData(988, 1168, 1184, false, 988, 1168)]
    [InlineData(603, 843, 1184, true, 341, 581)]
    [InlineData(988, 1168, 1184, true, 16, 196)]
    public void PassthroughRegionEdgesMirrorForRightToLeft(
        int left,
        int right,
        int contentWidth,
        bool rightToLeft,
        int expectedLeft,
        int expectedRight) =>
        Assert.Equal((expectedLeft, expectedRight), TitleBarLayout.MirrorRegionEdges(
            left,
            right,
            contentWidth,
            rightToLeft));

    [Theory]
    [InlineData(100.2, 180.6, 1.25, 1001, 775, 876)]
    [InlineData(100.2, 180.6, 1.5, 1001, 730, 851)]
    [InlineData(100.2, 180.6, 2.0, 1001, 639, 801)]
    public void MirroredPhysicalRegionUsesBothRoundedEdges(
        double firstX,
        double secondX,
        double scale,
        int clientWidth,
        int expectedLeft,
        int expectedRight)
    {
        var actual = TitleBarLayout.PassthroughRegion(
            firstX,
            8.1,
            secondX,
            48.1,
            scale,
            clientWidth,
            101,
            rightToLeft: true);

        Assert.Equal(expectedLeft, actual.Left);
        Assert.Equal(expectedRight, actual.Left + actual.Width);
    }

    [Theory]
    [InlineData(24.2, 8.1, 264.2, 48.1, 1.0, 800, 100, false, 24, 8, 241, 41)]
    [InlineData(24.2, 8.1, 264.2, 48.1, 1.5, 800, 100, false, 36, 12, 361, 61)]
    [InlineData(24.2, 8.1, 264.2, 48.1, 1.5, 800, 100, true, 403, 12, 361, 61)]
    [InlineData(-20, -10, 820, 120, 1.0, 800, 100, false, 0, 0, 800, 100)]
    public void PassthroughRegionsUseExactPhysicalPixelBounds(
        double firstX,
        double firstY,
        double secondX,
        double secondY,
        double scale,
        int contentWidth,
        int contentHeight,
        bool rightToLeft,
        int expectedLeft,
        int expectedTop,
        int expectedWidth,
        int expectedHeight)
    {
        var actual = TitleBarLayout.PassthroughRegion(
            firstX,
            firstY,
            secondX,
            secondY,
            scale,
            contentWidth,
            contentHeight,
            rightToLeft);

        Assert.Equal((expectedLeft, expectedTop, expectedWidth, expectedHeight), actual);
    }

    [Fact]
    public void ClippedLayoutSlotWinsOverMaxWidthBackedActualSize()
    {
        var actual = TitleBarLayout.ClippedElementSize(
            actualWidth: 280,
            actualHeight: 44,
            layoutSlotWidth: 250,
            layoutSlotHeight: 44);

        Assert.Equal((250, 44), actual);
    }

    [Fact]
    public void SearchWidthsMatchTheSharedDesignTokens()
    {
        Assert.Equal(240, TitleBarLayout.SearchExpandedMinimumWidth);
        Assert.Equal(360, TitleBarLayout.SearchExpandedMaximumWidth);
        Assert.Equal(40, TitleBarLayout.SearchCompactWidth);
    }

    [Fact]
    public void CompactSearchUsesMinimumTargetSizeDesignResources()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        double Resource(string key) =>
            double.Parse(Assert.Single(resources.Descendants(), element =>
                element.Name.LocalName == "Double" &&
                (string?)element.Attribute(xaml + "Key") == key).Value,
                CultureInfo.InvariantCulture);

        Assert.True(Resource("PodWinTitleBarSearchCompactWidth") >= 32);
        Assert.True(Resource("PodWinTitleBarSearchCompactMinHeight") >= 32);

        var shell = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml"));
        var compact = Assert.Single(shell.Descendants(), element =>
            element.Name.LocalName == "VisualState" &&
            (string?)element.Attribute(xaml + "Name") == "CommandPaletteCompact");
        var setters = compact.Descendants()
            .Where(element => element.Name.LocalName == "Setter")
            .ToDictionary(
                element => (string)element.Attribute("Target")!,
                element => (string)element.Attribute("Value")!);

        Assert.Equal(
            "{StaticResource PodWinTitleBarSearchCompactWidth}",
            setters["CommandPaletteButton.MinWidth"]);
        Assert.Equal(
            "{StaticResource PodWinTitleBarSearchCompactMinHeight}",
            setters["CommandPaletteButton.MinHeight"]);

        var code = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains(
            "CommandPaletteButton.MinHeight = TitleBarLayout.SearchCompactWidth;",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "CommandPaletteButton.ClearValue(FrameworkElement.MinHeightProperty);",
            code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.8, 220)]
    [InlineData(1.0, 220)]
    [InlineData(1.25, 265)]
    [InlineData(1.5, 310)]
    [InlineData(2.0, 400)]
    [InlineData(3.0, 400)]
    public void NavigationPaneWidthPreservesBaseWidthAndGrowsForTextScale(
        double textScaleFactor,
        double expected) =>
        Assert.Equal(expected, NavigationPaneLayout.OpenPaneWidth(textScaleFactor, 220, 400), 6);

    [Fact]
    public void NavigationPaneWidthRejectsInvalidBoundsAndScale()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(1, 0, 400));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(1, 400, 220));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(double.NaN, 220, 400));
    }

    [Fact]
    public void HighContrastTitleContractKeepsSystemForegroundInsteadOfRequiringDimming()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.Contains(
            "if ($script:highContrast) {",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "if ([Math]::Abs($inactive - $active) -gt 0.08)",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "did not retain the system foreground contrast while inactive",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "high-contrast title text retained system foreground contrast while inactive",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public void HarnessWithholdsFailureExceptionMessages()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.DoesNotContain("Exception=$($failure.Exception.Message)", harness, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "InnerException=$($failure.Exception.InnerException.Message)",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "exception details were withheld.",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public void ReachabilityChecksUseTheEnumeratedElementIdentity()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var start = harness.IndexOf(
            "function Measure-Reachability(", StringComparison.Ordinal);
        var end = harness.IndexOf(
            "\nfunction Assert-ControlReachability", start, StringComparison.Ordinal);

        Assert.True(start >= 0 && end > start);
        var reachability = harness[start..end];
        Assert.Contains(
            "$current = $Element.Current",
            reachability, StringComparison.Ordinal);
        Assert.Contains(
            "$now = $Element.Current",
            reachability, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "By-Id",
            reachability, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Find-Element",
            reachability, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "FindFirst",
            reachability, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\$Element\s*=", reachability);
    }

    [Fact]
    public void NativeTitleBarGateUsesTwoSidedPhysicalPixelTolerance()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.Contains(
            "$nativeRegionTolerancePixels = 4",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "$nativeWidthDelta = [Math]::Abs($nativeMatches[0].Width - $rect.Width)",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "$nativeHeightDelta = [Math]::Abs($nativeMatches[0].Height - $rect.Height)",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "$nativeWidthDelta -gt $nativeRegionTolerancePixels -or " +
            "$nativeHeightDelta -gt $nativeRegionTolerancePixels",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyTitleBarLayoutPassesTextScaleAndAppliesSessionStatusWidths()
    {
        var method = ExtractMethodBody(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"),
            "private void ApplyTitleBarLayout()");

        Assert.True(
            Regex.IsMatch(
                method,
                @"TitleBarLayout\s*\.\s*ShowsSearchLabel\s*\(\s*windowWidthDip\s*,\s*" +
                @"uiSettings\s*\.\s*TextScaleFactor\s*\)"),
            "ApplyTitleBarLayout: missing ShowsSearchLabel call with uiSettings.TextScaleFactor.");
        Assert.True(
            Regex.IsMatch(
                method,
                @"TitleBarLayout\s*\.\s*SessionStatusWidths\s*\(\s*windowWidthDip\s*,\s*" +
                @"uiSettings\s*\.\s*TextScaleFactor\s*\)"),
            "ApplyTitleBarLayout: missing SessionStatusWidths call with uiSettings.TextScaleFactor.");
        Assert.True(
            Regex.IsMatch(
                method,
                @"SessionStatusButton\s*\.\s*MaxWidth\s*=\s*" +
                @"sessionStatusWidths\s*\.\s*ButtonMaxWidth\s*;"),
            "ApplyTitleBarLayout: missing SessionStatusButton.MaxWidth assignment from " +
            "SessionStatusWidths.");
        Assert.True(
            Regex.IsMatch(
                method,
                @"SessionStatusText\s*\.\s*MaxWidth\s*=\s*" +
                @"sessionStatusWidths\s*\.\s*TextMaxWidth\s*;"),
            "ApplyTitleBarLayout: missing SessionStatusText.MaxWidth assignment from " +
            "SessionStatusWidths.");
    }

    [Fact]
    public void TextScaleFactorChangedReappliesTitleBarLayoutWhileWindowIsOpen()
    {
        var method = ExtractMethodBody(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"),
            "private void TextScaleFactor_Changed");
        var openGuard = ExtractBracedBlock(method, "if (!closing)", "TextScaleFactor_Changed");

        Assert.True(
            Regex.IsMatch(openGuard, @"ApplyTitleBarLayout\s*\(\s*\)\s*;"),
            "TextScaleFactor_Changed: missing ApplyTitleBarLayout call inside " +
            "the if (!closing) block.");
    }

    [Fact]
    public void TitleBarPassthroughRegionsRefreshOnLayoutAffectingEvents()
    {
        var code = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "CommandPaletteButton.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "SessionStatusButton.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "ShellTitleBar.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "Root.ActualThemeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "ScheduleTitleBarPassthroughRefresh();\n            }\n        });",
            code, StringComparison.Ordinal);
        var timerStart = code.IndexOf(
            "titleBarPassthroughRefresh = DispatcherQueue.CreateTimer();",
            StringComparison.Ordinal);
        var timerEnd = code.IndexOf(
            "ShellTitleBar.Loaded += (_, _) => ScheduleTitleBarPassthroughRefresh();",
            timerStart,
            StringComparison.Ordinal);
        Assert.True(timerStart >= 0 && timerEnd > timerStart);
        var timerConstruction = code[timerStart..timerEnd];
        Assert.Contains(
            "titleBarPassthroughRefresh.IsRepeating = false;",
            timerConstruction,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "titleBarPassthroughRefresh.IsRepeating = true;",
            timerConstruction,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "SetInteractiveElements(",
            code, StringComparison.Ordinal);

        var correction = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Shell", "TitleBarInsetCorrection.cs"))
            .ReplaceLineEndings("\n");
        Assert.Contains("yield return content;", correction, StringComparison.Ordinal);
        Assert.Contains("yield return rightHeader;", correction, StringComparison.Ordinal);
        Assert.DoesNotContain("interactiveContent", correction, StringComparison.Ordinal);
        Assert.DoesNotContain("interactiveRightHeader", correction, StringComparison.Ordinal);
        Assert.Contains(
            "return new RectInt32(region.Left, region.Top, region.Width, region.Height);",
            correction,
            StringComparison.Ordinal);
        Assert.Contains(
            "regions.SequenceEqual(lastPassthroughRegions)",
            correction,
            StringComparison.Ordinal);
    }

    private static string ExtractMethodBody(string source, string signature)
    {
        var methodStart = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(methodStart >= 0, $"MainWindow source is missing method {signature}.");
        var openingBrace = source.IndexOf('{', methodStart);
        Assert.True(openingBrace >= 0, $"Method {signature} has no body.");
        var closingBrace = FindClosingBrace(source, openingBrace);
        return source[methodStart..(closingBrace + 1)];
    }

    private static string ExtractBracedBlock(string source, string signature, string methodName)
    {
        var blockStart = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(blockStart >= 0, $"{methodName}: missing {signature} block.");
        var openingBrace = source.IndexOf('{', blockStart);
        Assert.True(openingBrace >= 0, $"{methodName}: {signature} has no body.");
        var closingBrace = FindClosingBrace(source, openingBrace);
        return source[(openingBrace + 1)..closingBrace];
    }

    private static int FindClosingBrace(string source, int openingBrace)
    {
        var depth = 0;
        for (var index = openingBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return index;
        }

        throw new InvalidOperationException("C# block is missing its closing brace.");
    }
}
