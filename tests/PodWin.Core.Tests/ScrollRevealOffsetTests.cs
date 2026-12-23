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

    // The failed pull at 200% text: a 256-high result starting 111.5 down the controls, in a viewport of 276
    // (light, wave1c-t200) or 283 (High Contrast, wave1c-hct200, whose extent was 435).
    [Theory]
    [InlineData(0, 276, 224, 91.5)]
    [InlineData(75, 276, 224, 91.5)]
    [InlineData(0, 283, 152, 84.5)]
    public void AResultThatIsCutOffAtTheBottomScrollsUntilItsBottomEdgeShows(
        double offset, double viewportHeight, double scrollableHeight, double expected)
    {
        Assert.Equal(expected, ScrollRevealOffset.CalculateWhole(111.5, 367.5, offset, viewportHeight, scrollableHeight));
    }

    // The result is whole on screen from the offset that shows its bottom edge up to the one that shows its top edge.
    [Theory]
    [InlineData(84.5, 283)]
    [InlineData(100, 276)]
    [InlineData(111.5, 276)]
    [InlineData(91.2, 276)]
    public void AResultThatIsWholeOnScreenDoesNotMoveSoTheViewIsNeverPulledBack(double offset, double viewportHeight)
    {
        Assert.Null(ScrollRevealOffset.CalculateWhole(111.5, 367.5, offset, viewportHeight, 400));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(200)]
    public void AResultThatCannotFitStartsAtTheTopOfTheViewport(double offset)
    {
        Assert.Equal(111.5, ScrollRevealOffset.CalculateWhole(111.5, 441.5, offset, 276, 400));
    }

    [Fact]
    public void AResultThatCannotFitStaysAtTheTopOnceItIsThere()
    {
        Assert.Null(ScrollRevealOffset.CalculateWhole(111.5, 441.5, 111.5, 276, 400));
    }

    [Fact]
    public void TheScrollStopsAtTheEndOfWhatCanBeScrolledSoTheNextCheckFollowsTheLayout()
    {
        Assert.Equal(50, ScrollRevealOffset.CalculateWhole(111.5, 367.5, 0, 276, 50));
        Assert.Null(ScrollRevealOffset.CalculateWhole(111.5, 367.5, 0, 276, 0));
    }

    [Theory]
    [InlineData(double.NaN, 367.5, 0, 276, 224)]
    [InlineData(111.5, double.PositiveInfinity, 0, 276, 224)]
    [InlineData(111.5, 367.5, double.NaN, 276, 224)]
    [InlineData(111.5, 367.5, 0, 0, 224)]
    [InlineData(111.5, 367.5, 0, -5, 224)]
    [InlineData(111.5, 367.5, 0, 276, double.NaN)]
    [InlineData(367.5, 111.5, 0, 276, 224)]
    [InlineData(111.5, 111.5, 0, 276, 224)]
    public void AnUnmeasuredResultOrViewportMovesNothing(
        double top, double bottom, double offset, double viewportHeight, double scrollableHeight)
    {
        Assert.Null(ScrollRevealOffset.CalculateWhole(top, bottom, offset, viewportHeight, scrollableHeight));
    }
}
