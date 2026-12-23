using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DialogBodyLayoutTests
{
    [Theory]
    [InlineData(640, 1.0)]
    [InlineData(640, 2.0)]
    [InlineData(800, 2.0)]
    [InlineData(480, 2.0)]
    public void BoundsFitTheWindowAfterScaleAwareChrome(double rootHeight, double textScaleFactor)
    {
        var bounds = DialogBodyLayout.Bounds(rootHeight, textScaleFactor);
        var available = Math.Max(
            0,
            rootHeight - DialogBodyLayout.WindowMargin
            - DialogBodyLayout.ChromeAllowance(textScaleFactor));

        Assert.True(bounds.Min >= 0);
        Assert.True(bounds.Min <= bounds.Max);
        Assert.True(bounds.Max <= available);
        Assert.True(bounds.Max <= DialogBodyLayout.MaxBodyHeight);
    }

    [Theory]
    [InlineData(640, 1.0, 560, 396)]
    [InlineData(640, 2.0, 560, 316)]
    [InlineData(640, 0.5, 560, 396)]
    [InlineData(1000, 1.0, 560, 560)]
    [InlineData(1000, 2.0, 360, 360)]
    [InlineData(300, 2.0, 560, 160)]
    public void AFormBodyLeavesRoomForTheTitleTheChromeAndTheMarginAndNeverGetsTooSmall(
        double rootHeight, double textScaleFactor, double cap, double expected) =>
        Assert.Equal(expected, DialogBodyLayout.FormBodyMax(rootHeight, textScaleFactor, cap));

    [Fact]
    public void ADialogWithAFormBodyFitsEveryWindowThatHasRoomForTheLeastBody()
    {
        for (var rootHeight = 480; rootHeight <= 1200; rootHeight += 40)
        {
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0, 2.25 })
            {
                var body = DialogBodyLayout.FormBodyMax(rootHeight, scale, 560);
                var whole = body + DialogBodyLayout.FormTitleHeight * scale +
                    DialogBodyLayout.ChromeAllowance(scale) + DialogBodyLayout.WindowMargin;

                Assert.True(body >= DialogBodyLayout.MinFormBodyHeight);
                Assert.True(body <= 560);
                // Below the least body the window has no room to spare, and the fields scroll in what is left.
                Assert.True(body == DialogBodyLayout.MinFormBodyHeight || whole <= rootHeight,
                    $"Root {rootHeight}, text {scale}: the dialog would be {whole} tall.");
            }
        }
    }
}
