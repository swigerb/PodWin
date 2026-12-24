using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ScrollRevealGuardTests
{
    // The bar looked at the view when it was at `leftAt` and asked for `requested`. Touchpad panning and assistive
    // technology send no key, click or wheel to the viewer, so a view that moved by itself is the only sign.
    [Theory]
    // Nothing moved, or less than a sub-pixel did.
    [InlineData(53.5, 53.5, null, false, false, false)]
    [InlineData(54, 53.5, null, false, false, false)]
    // The scroll that the bar asked for, whether or not it was applied yet, is its own.
    [InlineData(53.5, 0, 53.5, false, false, false)]
    [InlineData(0, 0, 53.5, false, false, false)]
    // A pan, or Narrator scrolling an element into view, moved it somewhere else.
    [InlineData(120, 53.5, null, false, false, true)]
    [InlineData(10, 53.5, null, false, false, true)]
    [InlineData(120, 0, 53.5, false, false, true)]
    // The page's own changes move the view: its content or viewport changed size, or focus scrolled into view.
    [InlineData(120, 53.5, null, true, false, false)]
    [InlineData(120, 53.5, null, false, true, false)]
    [InlineData(120, 53.5, 53.5, true, true, false)]
    public void OnlyAViewThatMovedWithoutTheBarOrThePageIsAForeignScroll(
        double offset, double leftAt, double? requested, bool pageChanged, bool focusMoved, bool expected) =>
        Assert.Equal(expected, ScrollRevealGuard.IsForeignScroll(offset, leftAt, requested, pageChanged, focusMoved));

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(120, double.NaN)]
    [InlineData(double.PositiveInfinity, 0)]
    public void AViewThatWasNotMeasuredIsNeverForeign(double offset, double leftAt) =>
        Assert.False(ScrollRevealGuard.IsForeignScroll(offset, leftAt, null, false, false));

    [Fact]
    public void ARequestThatWasNotMeasuredDoesNotExcuseAMove() =>
        Assert.True(ScrollRevealGuard.IsForeignScroll(120, 0, double.NaN, false, false));

    // A list that got shorter clamps the view of the page, and one that got longer can move it: the page changed, not the person.
    [Theory]
    [InlineData(1200, 1200, 500, 500, false)]
    [InlineData(1200, 1200.4, 500, 500, false)]
    [InlineData(1200, 1200.5, 500, 500, true)]
    [InlineData(1200, 760, 500, 500, true)]
    [InlineData(1200, 1480, 500, 500, true)]
    [InlineData(1200, 1200, 500, 540, true)]
    [InlineData(1200, 1200, 500, 499.6, false)]
    [InlineData(double.NaN, 1200, 500, 500, false)]
    public void ThePageChangedWhenItsContentOrItsViewportChangedSize(
        double extentBefore, double extentNow, double viewportBefore, double viewportNow, bool expected) =>
        Assert.Equal(expected, ScrollRevealGuard.PageChanged(extentBefore, extentNow, viewportBefore, viewportNow));

    [Fact]
    public void AViewThatWasClampedByAShorterPageIsNotTheScrollOfThePerson()
    {
        var left = 640.0;
        var clamped = 310.0;

        Assert.True(ScrollRevealGuard.IsForeignScroll(clamped, left, null, pageChanged: false, focusMoved: false));
        Assert.False(ScrollRevealGuard.IsForeignScroll(
            clamped, left, null, ScrollRevealGuard.PageChanged(1400, 1070, 500, 500), focusMoved: false));
        Assert.True(ScrollRevealGuard.IsForeignScroll(
            clamped, left, null, ScrollRevealGuard.PageChanged(1400, 1400, 500, 500), focusMoved: false));
    }
}
