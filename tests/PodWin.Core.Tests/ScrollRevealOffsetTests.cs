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

    // The failed pull at 1200 x 800 and 200% text: the toolbar's last line starts at 54, the result runs from 112.5 to
    // 374, and everything below it is 68 more.
    [Theory]
    // Both fit in 320.5: the smallest scroll that shows the buttons and the whole result.
    [InlineData(320.5, 0, 53.5)]
    [InlineData(320.5, 100, 54)]
    // They don't fit in 279: the result comes first and starts at the top, however far the view was.
    [InlineData(279, 0, 112.5)]
    [InlineData(279, 54, 112.5)]
    [InlineData(279, 160, 112.5)]
    public void TheButtonsComeWithTheResultOnlyWhenBothFit(double viewportHeight, double offset, double expected)
    {
        Assert.Equal(expected, ScrollRevealOffset.CalculateWhole(
            112.5, 374, offset, viewportHeight, 442 - viewportHeight, withTop: 54));
    }

    // Offsets 53.5 to 54 show the buttons from the top of their line and the whole result in a viewport of 320.5.
    [Fact]
    public void AViewThatShowsTheButtonsAndTheWholeResultIsLeftAlone()
    {
        Assert.Null(ScrollRevealOffset.CalculateWhole(112.5, 374, 53.5, 320.5, 121.5, withTop: 54));
        Assert.Null(ScrollRevealOffset.CalculateWhole(112.5, 374, 54, 320.5, 121.5, withTop: 54));
    }

    [Fact]
    public void AViewThatStartsAtTheResultIsLeftAloneWhenTheButtonsCannotFit()
    {
        Assert.Null(ScrollRevealOffset.CalculateWhole(112.5, 374, 112.5, 279, 163, withTop: 54));
    }

    // At 900 x 640 the completed pull is 162.4 high and the buttons don't fit with it. Spare room goes below the result,
    // not above it, where a sliver of the Pull image button would show.
    [Fact]
    public void AResultWithoutRoomForItsButtonsLeavesNoSliverOfThemAboveIt()
    {
        Assert.Equal(112.5, ScrollRevealOffset.CalculateWhole(112.5, 274.9, 0, 190, 150, withTop: 54));
        Assert.Equal(84.9, ScrollRevealOffset.CalculateWhole(112.5, 274.9, 0, 190, 150)!.Value, 0.01);
    }

    [Theory]
    [InlineData(112.5)]
    [InlineData(150)]
    [InlineData(double.NaN)]
    public void ButtonsBelowTheResultOrNotMeasuredAreIgnored(double withTop)
    {
        Assert.Equal(
            ScrollRevealOffset.CalculateWhole(111.5, 367.5, 0, 276, 224),
            ScrollRevealOffset.CalculateWhole(111.5, 367.5, 0, 276, 224, withTop));
    }

    // -ImagePull -PseudoLocale at 900 x 640 and 200% text (wave1m and wave1n, the same end state both times): the toolbar of
    // 790 DIP wraps to three lines, with the Pull button on the second and Load archive on the third. The completed pull was
    // shown from its top. Refresh inventory replaced it with a result of 110 that has no button, so the controls (183 high,
    // 332 of content) could scroll only 149, and the view was at its end. Both the buttons that made the result and the
    // result need 221.5 and the view has 183, so the result comes first, and it already starts 17 DIP below the top.
    // With the last line of the toolbar as the buttons, they needed 167, which fit: the view went up to 109, the line of
    // Load archive, with the Pull button above the view and the title 72 DIP down, so neither framing held.
    [Fact]
    public void AResultIsShownWithTheLineOfTheButtonThatMadeItAndNotWithTheLastLineOfTheToolbar()
    {
        var lines = WrapLayout.Lines([220, 300, 330, 210, 250], 790, 12);
        double[] lineTops = [0, 54.5, 109];
        const double barTop = 166, barBottom = 276, viewport = 183, scrollable = 149, view = 149;

        var pullLine = WrapLayout.FirstLineTop(lines, lineTops, [3, 4]);
        Assert.Equal(54.5, pullLine);
        Assert.Null(ScrollRevealOffset.CalculateWhole(barTop, barBottom, view, viewport, scrollable, pullLine));
        // What the last line did: the view went up to the line of Load archive.
        Assert.Equal(109, ScrollRevealOffset.CalculateWhole(barTop, barBottom, view, viewport, scrollable, lineTops[^1]));
    }

    // The same result in a viewport that has room for the buttons and the result: both show.
    [Fact]
    public void TheButtonThatMadeAResultShowsWithItWhenBothFit()
    {
        // The Pull line starts at 54.5, the result ends at 276: 221.5 in a viewport of 230.
        Assert.Equal(54.5, ScrollRevealOffset.CalculateWhole(166, 276, 149, 230, 102, withTop: 54.5));
        Assert.Null(ScrollRevealOffset.CalculateWhole(166, 276, 54.5, 230, 102, withTop: 54.5));
    }
}
