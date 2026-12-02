using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ScrollRevealOffsetTests
{
    [Fact]
    public void AlreadyVisibleTargetNeedsNoScroll()
    {
        Assert.Null(ScrollRevealOffset.Calculate(120, 168, 100, 200, 1000));
    }

    [Theory]
    [InlineData(100, 200)]
    [InlineData(100, 300)]
    [InlineData(200, 300)]
    public void TargetTouchingViewportBoundaryNeedsNoScroll(double linkTop, double linkBottom)
    {
        Assert.Null(ScrollRevealOffset.Calculate(linkTop, linkBottom, 100, 200, 1000));
    }

    [Theory]
    [InlineData(99, 120, 99)]
    [InlineData(280, 301, 102)]
    public void TargetCrossingViewportBoundaryReturnsRevealOffset(
        double linkTop,
        double linkBottom,
        double expected)
    {
        Assert.Equal(expected, ScrollRevealOffset.Calculate(
            linkTop, linkBottom, 100, 200, 1000));
    }

    [Fact]
    public void TargetBelowViewportLeavesAOneDipVisibilityAllowance()
    {
        Assert.Equal(49, ScrollRevealOffset.Calculate(100, 248, 0, 200, 1000));
    }

    [Fact]
    public void TargetAboveViewportScrollsToItsTop()
    {
        Assert.Equal(80, ScrollRevealOffset.Calculate(80, 128, 100, 200, 1000));
    }

    [Theory]
    [InlineData(-20, 28, 0, 200, 100, 0)]
    [InlineData(400, 448, 0, 200, 100, 100)]
    public void TargetIsClampedToScrollableRange(
        double linkTop,
        double linkBottom,
        double viewportTop,
        double viewportHeight,
        double scrollableHeight,
        double expected)
    {
        Assert.Equal(expected, ScrollRevealOffset.Calculate(
            linkTop, linkBottom, viewportTop, viewportHeight, scrollableHeight));
    }
}
