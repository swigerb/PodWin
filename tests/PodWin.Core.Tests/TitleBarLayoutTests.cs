using System.Globalization;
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
    [InlineData(899.9, false)]
    [InlineData(1139.9, false)]
    [InlineData(1140, true)]
    [InlineData(3840, true)]
    public void SearchLabelUsesTheElevenFortyDipResponsiveThreshold(double widthDip, bool expected) =>
        Assert.Equal(expected, TitleBarLayout.ShowsSearchLabel(widthDip));

    [Theory]
    [InlineData(603, 240, 1184, false, 603)]
    [InlineData(988, 180, 1184, false, 988)]
    [InlineData(603, 240, 1184, true, 341)]
    [InlineData(988, 180, 1184, true, 16)]
    public void PassthroughRegionLeftMirrorsForRightToLeft(
        int left,
        int width,
        int contentWidth,
        bool rightToLeft,
        int expected) =>
        Assert.Equal(expected, TitleBarLayout.MirrorRegionLeft(
            left,
            width,
            contentWidth,
            rightToLeft));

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
    [InlineData(1.25, 235)]
    [InlineData(1.5, 250)]
    [InlineData(2.0, 280)]
    [InlineData(3.0, 280)]
    public void NavigationPaneWidthPreservesBaseWidthAndGrowsForTextScale(
        double textScaleFactor,
        double expected) =>
        Assert.Equal(expected, NavigationPaneLayout.OpenPaneWidth(textScaleFactor, 220, 280), 6);

    [Fact]
    public void NavigationPaneWidthRejectsInvalidBoundsAndScale()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(1, 0, 280));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(1, 280, 220));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavigationPaneLayout.OpenPaneWidth(double.NaN, 220, 280));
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
    public void HarnessReportsTheFailureExceptionMessage()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.Contains(
            "Exception=$($failure.Exception.Message)",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "InnerException=$($failure.Exception.InnerException.Message)",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public void ReachabilityChecksReacquireNamedControlsAndRequireStableAboutBounds()
    {
        var harness = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.Contains(
            "$refreshed = Wait-ForUiOptional { By-Id $automationId } 500",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "if ($stable.Count -ge 3) { $candidate }",
            harness, StringComparison.Ordinal);
        Assert.Contains(
            "$picker = Wait-InViewport { By-Id 'SettingsAppearancePicker' } 'appearance picker'",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarPassthroughRegionsRefreshAfterInteractiveControlResizing()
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
            "titleBarPassthroughRefresh.IsRepeating = true;",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "titleBarPassthroughRefresh.Start();",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "titleBarInsets.SetInteractiveElements(CommandPaletteButton, SessionStatusButton);",
            code.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        var correction = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Shell", "TitleBarInsetCorrection.cs"))
            .ReplaceLineEndings("\n");
        Assert.Contains("yield return interactiveContent;", correction, StringComparison.Ordinal);
        Assert.Contains("yield return interactiveRightHeader;", correction, StringComparison.Ordinal);
    }
}
