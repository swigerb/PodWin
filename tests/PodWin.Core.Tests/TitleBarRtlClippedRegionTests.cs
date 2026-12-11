using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class TitleBarRtlClippedRegionTests
{
    [Fact]
    public void ToPhysicalRectFeedsClippedSlotIntoMirroredPhysicalRegion()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\TitleBarInsetCorrection.cs");

        Assert.Contains("var slot = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(element);",
            source, StringComparison.Ordinal);
        Assert.Contains("TitleBarLayout.ClippedElementSize(", source, StringComparison.Ordinal);
        Assert.Contains("var visibleSize = TitleBarLayout.ClippedElementSize(", source, StringComparison.Ordinal);
        Assert.Contains("visibleSize.Width,", source, StringComparison.Ordinal);
        Assert.Contains("visibleSize.Height));", source, StringComparison.Ordinal);
        Assert.DoesNotContain("TransformPoint(new Point(\n            element.ActualWidth,", source,
            StringComparison.Ordinal);

        var clipped = TitleBarLayout.ClippedElementSize(
            actualWidth: 280,
            actualHeight: 44,
            layoutSlotWidth: 250,
            layoutSlotHeight: 44);

        Assert.Equal((250, 44), clipped);

        var region = TitleBarLayout.PassthroughRegion(
            firstX: 100,
            firstY: 10,
            secondX: 100 + clipped.Width,
            secondY: 54,
            rasterizationScale: 2,
            contentWidth: 800,
            contentHeight: 100,
            rightToLeft: true);

        Assert.Equal((100, 20, 500, 80), region);
    }
}
