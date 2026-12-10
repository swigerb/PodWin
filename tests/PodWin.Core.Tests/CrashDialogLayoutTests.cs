using PodWin.Presentation;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class CrashDialogLayoutTests
{
    [Fact]
    public void MetricsScaleWithBothDpiAndTextScale()
    {
        var normal = CrashDialogLayout.Metrics(dpi: 96, textScale: 1.0);
        var textScaled = CrashDialogLayout.Metrics(dpi: 96, textScale: 2.0);
        var dpiScaled = CrashDialogLayout.Metrics(dpi: 192, textScale: 1.0);
        var combined = CrashDialogLayout.Metrics(dpi: 192, textScale: 2.0);

        Assert.Equal(1.0, normal.Scale);
        Assert.Equal(2.0, textScaled.Scale);
        Assert.Equal(2.0, dpiScaled.Scale);
        Assert.Equal(4.0, combined.Scale);
        Assert.True(textScaled.PreferredClientWidth > normal.PreferredClientWidth);
        Assert.True(dpiScaled.PreferredClientWidth > normal.PreferredClientWidth);
        Assert.True(combined.PreferredClientWidth > dpiScaled.PreferredClientWidth);
        Assert.True(combined.Margin > normal.Margin);
    }

    [Fact]
    public void FitClientAreaClampsToAvailableWorkArea()
    {
        var area = CrashDialogLayout.FitClientArea(
            preferredWidth: 2000,
            preferredHeight: 1800,
            workWidth: 500,
            workHeight: 300,
            chromeWidth: 20,
            chromeHeight: 30);

        Assert.Equal(480, area.Width);
        Assert.Equal(270, area.Height);
        Assert.True(area.Width <= 500 - 20);
        Assert.True(area.Height <= 300 - 30);
    }

    [Fact]
    public void FitClientAreaGrowsToPreferredSizeWhenRoomAllows()
    {
        var area = CrashDialogLayout.FitClientArea(
            preferredWidth: 640,
            preferredHeight: 480,
            workWidth: 800,
            workHeight: 600,
            chromeWidth: 20,
            chromeHeight: 30);

        Assert.Equal(640, area.Width);
        Assert.Equal(480, area.Height);
    }

    [Fact]
    public void ButtonWidthKeepsHarnessMarginForMeasuredText()
    {
        const int measuredTextWidth = 154;
        var width = CrashDialogLayout.ButtonWidth(
            measuredTextWidth, minimumWidth: 156, dpi: 96, textScale: 1.0);

        Assert.True(
            width >= measuredTextWidth + 8,
            $"The button was {width}px wide for {measuredTextWidth}px of measured text.");
    }

    [Fact]
    public void DialogAssignsScaledFontAndLayoutBeforeShowWindow()
    {
        var source = SourceTree.Read("src/PodWin.App/DarkCrashDialog.cs").ReplaceLineEndings("\n");
        var layout = source.IndexOf("ApplyMessageFontAndLayout(window);", StringComparison.Ordinal);
        var show = source.IndexOf("ShowWindow(window, SW_SHOWNORMAL);", StringComparison.Ordinal);

        Assert.True(layout >= 0, "The dialog must apply its font and layout.");
        Assert.True(show >= 0, "The dialog must show the window.");
        Assert.True(layout < show, "Font and layout must be applied before the window is shown.");
    }

    [Fact]
    public void DialogOwnerDrawsBothButtonsWithDefaultAndFocusCues()
    {
        var source = SourceTree.Read("src/PodWin.App/DarkCrashDialog.cs").ReplaceLineEndings("\n");

        Assert.Equal(
            2,
            Regex.Count(source, @"WS_CHILD \| WS_VISIBLE \| WS_TABSTOP \| BS_OWNERDRAW"));
        Assert.Matches(
            new Regex(
                @"var border = hasFocus \|\| item\.ControlId == closeControlId.*?" +
                @"if \(hasFocus\).*?InflateRect\(ref inner, -1, -1\).*?" +
                @"FrameRect\(item\.DeviceContext, ref inner, borderBrush\)",
                RegexOptions.Singleline),
            source);
    }
}
