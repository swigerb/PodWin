using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class CrashDialogLayoutTests
{
    [Fact]
    public void TwoTimesTextScaleKeepsAWideButtonFromClippingItsMeasuredText()
    {
        const int measuredTextWidth = 154;
        const int originalButtonWidth = 156;

        var normalWidth = CrashDialogLayout.ButtonWidth(
            measuredTextWidth, originalButtonWidth, dpi: 96, textScale: 1.0);
        var scaledWidth = CrashDialogLayout.ButtonWidth(
            measuredTextWidth, originalButtonWidth, dpi: 96, textScale: 2.0);

        Assert.True(
            scaledWidth >= measuredTextWidth + 8,
            $"The scaled button was {scaledWidth}px wide for 154px of text.");
        Assert.True(
            scaledWidth > normalWidth,
            $"The 2.0 text-scale button ({scaledWidth}px) did not grow beyond 1.0 ({normalWidth}px).");
    }

    [Theory]
    [InlineData(96u, 1.0)]
    [InlineData(96u, 2.0)]
    [InlineData(144u, 1.0)]
    [InlineData(144u, 2.0)]
    [InlineData(192u, 1.0)]
    [InlineData(192u, 2.0)]
    public void ButtonWidthRetainsPaddingAtDpiAndTextScaleCombinations(
        uint dpi, double textScale)
    {
        const int measuredTextWidth = 154;
        const int minimumWidth = 156;

        var width = CrashDialogLayout.ButtonWidth(
            measuredTextWidth, minimumWidth, dpi, textScale);

        Assert.True(
            width >= measuredTextWidth + 8,
            $"A {dpi} DPI, {textScale:0.0} text-scale button was only {width}px wide.");
    }

    [Fact]
    public void ScaledDialogIsLargerButASmallWorkAreaStillClampsBothDimensions()
    {
        var normal = CrashDialogLayout.Metrics(dpi: 96, textScale: 1.0);
        var scaled = CrashDialogLayout.Metrics(dpi: 96, textScale: 2.0);

        Assert.True(scaled.PreferredClientWidth > normal.PreferredClientWidth);
        Assert.True(scaled.Margin > normal.Margin);

        var fitted = CrashDialogLayout.FitClientArea(
            preferredWidth: 2000,
            preferredHeight: 1800,
            workWidth: 500,
            workHeight: 300,
            chromeWidth: 20,
            chromeHeight: 30);

        Assert.True(fitted.Width <= 480);
        Assert.True(fitted.Height <= 270);
        Assert.True(fitted.Width > 0);
        Assert.True(fitted.Height > 0);
    }
}
