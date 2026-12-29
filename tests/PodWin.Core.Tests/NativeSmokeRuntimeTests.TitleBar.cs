using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public void TitleBarJourneyProvesInactiveDimmingAndRightToLeftMirroring()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER TitleBar", source, StringComparison.Ordinal);
        Assert.Contains("if ($TitleBar) {\n        $phase = 'title bar dimming and right-to-left'\n" +
            "        Assert-TitleBarJourney\n        return", source, StringComparison.Ordinal);

        var dimming = FunctionBody(source, "function Assert-TitleBarDimming {");
        Assert.Contains("Restore-PodWinForeground", dimming, StringComparison.Ordinal);
        Assert.DoesNotContain("ForegroundUnavailable", dimming, StringComparison.Ordinal);
        Assert.DoesNotContain("if (-not (Restore-PodWinForeground", dimming, StringComparison.Ordinal);
        Assert.Contains("-not ($inactive -le $active * 0.85 -and $inactive -le $active - 0.08)", dimming,
            StringComparison.Ordinal);
        Assert.Contains("if ([Math]::Abs($restored - $active) -gt 0.08) {", dimming, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-TitleBarJourney {");
        var dimmingCall = journey.IndexOf("Assert-TitleBarDimming", StringComparison.Ordinal);
        var ltrClose = journey.IndexOf("Close-CleanlyAndAssert 'the left-to-right run'", StringComparison.Ordinal);
        var rtlLaunch = journey.IndexOf("$info.Arguments = '--native-smoke-rtl'", StringComparison.Ordinal);
        Assert.True(dimmingCall >= 0 && ltrClose > dimmingCall && rtlLaunch > ltrClose,
            "The LTR clean close must run after dimming and before the right-to-left launch.");

        var rtl = FunctionBody(source, "function Assert-TitleBarRightToLeft($Ltr) {");
        Assert.Contains("$overlap = @($parts | Where-Object { $r[$_].Right -gt $caption })", rtl, StringComparison.Ordinal);
        Assert.Contains("if ($overlap) {", rtl, StringComparison.Ordinal);
        Assert.Contains("$Ltr.Session.Left -gt $Ltr.Search.Left -and $r.Session.Left -lt $r.Search.Left",
            rtl, StringComparison.Ordinal);
        Assert.Contains("$r.Session.IntersectsWith($r.Search)", rtl, StringComparison.Ordinal);
        Assert.Contains("$ltrOrdered = $Ltr.Back.Left -lt $Ltr.Toggle.Left -and $Ltr.Toggle.Left -lt $Ltr.Icon.Left -and " +
            "$Ltr.Icon.Left -lt $Ltr.Title.Left", rtl, StringComparison.Ordinal);
        Assert.Contains("$mirrored = $r.Back.Left -gt $r.Toggle.Left -and $r.Toggle.Left -gt $r.Icon.Left -and " +
            "$r.Icon.Left -gt $r.Title.Left", rtl, StringComparison.Ordinal);
        Assert.Contains("if (-not $ltrOrdered -or -not $mirrored) {", rtl, StringComparison.Ordinal);
        Assert.Contains("Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'",
            source, StringComparison.Ordinal);
        Assert.Contains("session trailing edge is $captionGapDip DIP from caption buttons", source,
            StringComparison.Ordinal);
        var alignment = FunctionBody(source,
            "function Assert-TitleBarCaptionAlignment([string] $Label) {");
        Assert.Contains(
            "$nativeMatches[0].Width - $rect.Width",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$nativeWidthDelta -gt $nativeRegionTolerancePixels", alignment,
            StringComparison.Ordinal);
        Assert.Contains("$nativeHeightDelta -gt $nativeRegionTolerancePixels", alignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "$nativePartRegions.Search.IntersectsWith($nativePartRegions.Session)",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$sessionDip = $r.Session.Height / $scale.Rasterization", alignment,
            StringComparison.Ordinal);
        Assert.Contains("$oneLineMax = (16 * $scale.Text) + 22", alignment, StringComparison.Ordinal);
        Assert.Contains("if ($sessionDip -gt $oneLineMax) {", alignment, StringComparison.Ordinal);
        Assert.Contains("session status pill is", alignment, StringComparison.Ordinal);
        Assert.Contains("session status pill is $sessionDip DIP tall; one-line maximum is $oneLineMax DIP",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("$r.Session.Height -gt $r.Search.Height + 2", alignment,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$r.Session.Height -gt $r.Bar.Height", alignment, StringComparison.Ordinal);

        Assert.Equal("--native-smoke-rtl", NativeSmokeRuntime.RightToLeftArgument);
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs")).ReplaceLineEndings("\n");
        Assert.Contains("InputNonClientPointerSource.GetForWindowId(AppWindow.Id)", window);
        Assert.Contains("NonClientRegionKind.Passthrough", window);
        Assert.Contains("NonClientRegionKind.Caption", window);
        var flow = window.IndexOf("Root.FlowDirection = FlowDirection.RightToLeft;", StringComparison.Ordinal);
        Assert.True(flow >= 0, "MainWindow must set FlowDirection.RightToLeft for the smoke argument.");
        var smokeOpen = window.LastIndexOf("#if PODWIN_UI_SMOKE", flow, StringComparison.Ordinal);
        var smokeClose = window.IndexOf("#endif", flow, StringComparison.Ordinal);
        Assert.True(smokeOpen >= 0 && smokeOpen < flow && flow < smokeClose,
            "FlowDirection.RightToLeft must be set only inside the PODWIN_UI_SMOKE block.");

        var text = File.ReadAllText(RepoFile("docs", "development.rst")).ReplaceLineEndings("\n");
        Assert.Contains("``-TitleBar``", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarCompactHarnessAllowsOnlyTheExpectedCollapsedTitle()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var parts = FunctionBody(source, "function Get-TitleBarParts([switch] $AllowHiddenBack) {");
        Assert.Contains(
            "$allowedHidden = ($AllowHiddenBack -and $name -eq 'Back') -or $name -eq 'Title'",
            parts, StringComparison.Ordinal);

        var alignment = FunctionBody(source, "function Assert-TitleBarCaptionAlignment([string] $Label) {");
        // A part that is missing while the window changes its size gets five seconds, and then the failure names it.
        Assert.Contains("$partsDeadline = [DateTime]::UtcNow.AddSeconds(5)", alignment, StringComparison.Ordinal);
        Assert.Contains("[DateTime]::UtcNow -ge $partsDeadline) { throw }", alignment, StringComparison.Ordinal);
        var width = alignment.IndexOf("$titleBarDipWidth = $r.Bar.Width / $scale.Rasterization",
            StringComparison.Ordinal);
        var hidden = alignment.IndexOf(
            "$hiddenByCompactState = $part -eq 'Title' -and $titleBarDipWidth -lt 1000",
            StringComparison.Ordinal);
        var missing = alignment.IndexOf(
            "if ($part -ne 'Back' -and -not $hiddenByCompactState)",
            StringComparison.Ordinal);
        var search = alignment.IndexOf("foreach ($part in 'Search', 'Session')",
            StringComparison.Ordinal);
        var gap = alignment.IndexOf("[Math]::Abs($captionGapDip - 16) -gt 2",
            StringComparison.Ordinal);
        Assert.True(width >= 0 && hidden > width && missing > hidden &&
            search > missing && gap > 0 && gap < search, alignment);
        Assert.Contains("Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'",
            parts, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarActivationRestoresItsVisibleTemplateStates()
    {
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        Assert.Contains("Activated += Window_Activated;", window, StringComparison.Ordinal);
        Assert.Contains(
            "titleBarInsets.ApplyActivationState(\n" +
            "            args.WindowActivationState != WindowActivationState.Deactivated);",
            window, StringComparison.Ordinal);
        Assert.Contains("titleBarInsets.Apply();\n" +
            "                ScheduleTitleBarPassthroughRefresh();", window,
            StringComparison.Ordinal);
        Assert.Contains("titleBarActivationRefresh.Interval = TimeSpan.FromMilliseconds(100);",
            window, StringComparison.Ordinal);
        Assert.Contains("titleBarActivationRefresh.IsRepeating = true;",
            window, StringComparison.Ordinal);
        Assert.Contains("Tick += (_, _) => titleBarInsets.RefreshActivationState();",
            window, StringComparison.Ordinal);
        Assert.Contains("ScheduleTitleBarPassthroughRefresh();", window,
            StringComparison.Ordinal);
        Assert.Contains("ShellTitleBar.InvalidateMeasure();", window, StringComparison.Ordinal);

        Assert.Contains(
            "titleBarInsets = new(\n" +
            "            ShellTitleBar,\n" +
            "            AppWindow.TitleBar,\n" +
            "            AppWindow.Id,\n" +
            "            WinRT.Interop.WindowNative.GetWindowHandle(this));",
            window, StringComparison.Ordinal);

        var host = File.ReadAllText(RepoFile(
            "src", "PodWin.App", "Shell", "TitleBarInsetCorrection.cs")).ReplaceLineEndings("\n");
        foreach (var state in new[]
        {
            "BackButtonVisible", "PaneToggleButtonVisible", "LeftHeaderVisible", "IconVisible",
            "TitleTextVisible", "SubtitleTextVisible", "ContentVisible", "RightHeaderVisible",
            "BackButtonDeactivated", "PaneToggleButtonDeactivated", "LeftHeaderDeactivated",
            "IconDeactivated", "TitleTextDeactivated", "SubtitleTextDeactivated",
            "ContentDeactivated", "RightHeaderDeactivated"
        })
        {
            Assert.Contains($"\"{state}\"", host, StringComparison.Ordinal);
        }
        Assert.Contains("VisualStateManager.GoToState(titleBar, state, useTransitions: false)",
            host, StringComparison.Ordinal);
        Assert.Contains("RefreshActivationState() =>", host, StringComparison.Ordinal);
        Assert.Contains("GetForegroundWindow() == windowHandle", host, StringComparison.Ordinal);
        Assert.Contains("ApplyActivationState(bool active)", host, StringComparison.Ordinal);
        Assert.DoesNotContain("bool? isActive", host, StringComparison.Ordinal);
        Assert.Contains(
            "SetRegionRects(NonClientRegionKind.Passthrough, regions)",
            host, StringComparison.Ordinal);
        Assert.Contains("XamlRoot is not { Content: UIElement coordinateRoot } root",
            host, StringComparison.Ordinal);
        Assert.Contains("element.TransformToVisual(coordinateRoot)",
            host, StringComparison.Ordinal);
        Assert.Contains("TitleBarLayout.PassthroughRegion(", host, StringComparison.Ordinal);
        Assert.Contains("titleBarPassthroughRefresh.Interval = TimeSpan.FromMilliseconds(100);",
            window, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeTitleBarRegionsAreReadAfterASettledLoadedLayout()
    {
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        var timerStart = window.IndexOf("var titleBarRegionRefresh = DispatcherQueue.CreateTimer();",
            StringComparison.Ordinal);
        var reportStart = window.IndexOf("void ReportSmokeState()", timerStart, StringComparison.Ordinal);
        var reportEnd = window.IndexOf("NativeSmokeRuntime.Instance.Changed", reportStart,
            StringComparison.Ordinal);
        Assert.True(timerStart >= 0 && reportStart > timerStart && reportEnd > reportStart);
        var timer = window[timerStart..reportStart];
        var report = window[reportStart..reportEnd];

        Assert.Contains("titleBarRegionRefresh.Interval = TimeSpan.FromMilliseconds(250);",
            timer, StringComparison.Ordinal);
        Assert.Contains(
            "if (closing || !ShellTitleBar.IsLoaded || ShellTitleBar.XamlRoot is null)",
            timer, StringComparison.Ordinal);
        Assert.Contains("InputNonClientPointerSource.GetForWindowId(AppWindow.Id)",
            timer, StringComparison.Ordinal);
        Assert.Contains("GetRegionRects(NonClientRegionKind.Passthrough)",
            timer, StringComparison.Ordinal);
        Assert.Contains("GetRegionRects(NonClientRegionKind.Caption)",
            timer, StringComparison.Ordinal);
        Assert.DoesNotContain("InputNonClientPointerSource", report, StringComparison.Ordinal);
        Assert.Contains(
            "ShellTitleBar.LayoutUpdated += (_, _) => ScheduleTitleBarRegionRefresh();",
            window, StringComparison.Ordinal);

        var harness = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)",
            FunctionBody(harness, "function Get-NativeTitleBarRegions {"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeAssertsCompactTitleBarSearchMinimumTargetInBothNarrowScenarios()
    {
        var harness = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var alignment = FunctionBody(harness, "function Assert-TitleBarCaptionAlignment(");

        Assert.Contains("$searchDipWidth = $r.Search.Width / $scale.Rasterization",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$searchDipHeight = $r.Search.Height / $scale.Rasterization",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$searchDipWidth -lt 32 -or $searchDipHeight -lt 32",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "native Passthrough size differs by $nativeWidthDelta by $nativeHeightDelta px",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$Label native passthrough regions to contain the interactive title-bar controls",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$barHeightExcess = $close.Height - $r.Bar.Height", alignment,
            StringComparison.Ordinal);
        Assert.Contains("if ($barHeightExcess -gt 2)", alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("if ([Math]::Abs($barHeightExcess) -gt 2", alignment,
            StringComparison.Ordinal);

        var titleBarJourney = FunctionBody(harness, "function Assert-TitleBarJourney {");
        Assert.Contains("Assert-TitleBarCaptionAlignment 'left-to-right'",
            titleBarJourney,
            StringComparison.Ordinal);
        Assert.Contains("Set-MinimumWindow",
            titleBarJourney,
            StringComparison.Ordinal);
        Assert.Contains("Assert-TitleBarCaptionAlignment 'minimum size'",
            FunctionBody(harness, "function Set-MinimumWindow {"),
            StringComparison.Ordinal);
        Assert.Contains("if ($RightToLeft -and -not $TitleBar) {", harness,
            StringComparison.Ordinal);
        Assert.Contains(
            "NOTE: -RightToLeft is combined with -TitleBar; TitleBar runs its own right-to-left phase.",
            harness,
            StringComparison.Ordinal);
    }
}
