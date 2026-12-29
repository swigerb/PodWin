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

    // What fits leaves the content as high as the body allows, so only the table scrolls. What does not fit makes the content
    // higher than its viewport, by exactly the room of one whole row, so the person scrolls to a row that is whole.
    [Theory]
    [InlineData(532, 60, 200, 90, 472)]
    [InlineData(372, 60, 300, 90, 391)]
    [InlineData(372, 60, 300.4, 90.3, 392)]
    [InlineData(372, 60, 300, 0, 312)]
    [InlineData(372, 60, 500, 0, 500)]
    [InlineData(double.PositiveInfinity, 60, 200, 90, 760)]
    [InlineData(double.NaN, 0, 200, 90, 820)]
    [InlineData(372, double.NaN, double.NaN, 90, 372)]
    public void TheContentAboveATableAlwaysLeavesOneWholeRow(
        double bodyMax, double below, double aroundRow, double row, double expected)
    {
        var content = DialogBodyLayout.ContentWithRowRoom(bodyMax, below, aroundRow, row);

        Assert.Equal(expected, content);
        Assert.True(row <= 0 || !double.IsFinite(aroundRow) || content - aroundRow >= row);
    }

    // A dialog with its buttons in its body has no row of buttons in the template, so the body takes that room.
    [Theory]
    [InlineData(1.0, 96)]
    [InlineData(2.0, 125)]
    public void ADialogWithoutDialogButtonsGivesTheirRoomToItsBody(double textScaleFactor, double chrome)
    {
        Assert.Equal(chrome, DialogBodyLayout.ChromeAllowance(textScaleFactor, hasDialogButtons: false));
        Assert.Equal(
            632 - DialogBodyLayout.WindowMargin - chrome,
            DialogBodyLayout.Clamp(DialogBodyLayout.MaxBodyHeight, 632, textScaleFactor, hasDialogButtons: false).Max);
        // The title at this text size and the space around the content still fit.
        Assert.True(chrome >= 24 + 28 * textScaleFactor + 12 + 24);
    }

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
