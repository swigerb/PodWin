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
}
