using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RevealWindowTests
{
    private static RevealLayout Layout(
        double extent = 400, double viewport = 283.2, double barTop = 110.5, double barHeight = 207,
        double? buttonsTop = 53.5) => new(extent, viewport, barTop, barHeight, buttonsTop);

    // Looks every 50 ms, as the bar's timer does, and returns when the window said that it was over.
    private static double? EndsAt(
        Func<double, RevealLayout?> layoutAt, Func<double, bool>? scrolledAt = null,
        double stepMilliseconds = 50, double untilMilliseconds = 15000)
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);
        for (var milliseconds = 0.0; milliseconds <= untilMilliseconds; milliseconds += stepMilliseconds)
        {
            now = TimeSpan.FromMilliseconds(milliseconds);
            if (layoutAt(milliseconds) is { } layout)
                window.Saw(layout, scrolled: scrolledAt?.Invoke(milliseconds) ?? false);
            if (window.IsOver())
                return milliseconds;
        }
        return null;
    }

    [Fact]
    public void TheTimesOfTheWindowAreShortForAnIdlePcAndFirmForABusyOne()
    {
        Assert.InRange(RevealWindow.Minimum.TotalMilliseconds, 500, 2000);
        Assert.InRange(RevealWindow.Quiet.TotalMilliseconds, 200, 1000);
        Assert.InRange(RevealWindow.Limit.TotalSeconds, 3, 30);
        Assert.True(RevealWindow.Limit > RevealWindow.Minimum + RevealWindow.Quiet);
    }

    [Fact]
    public void ALayoutThatNeverChangesEndsTheWindowWhenItsMinimumTimeIsOver()
    {
        Assert.Equal(1500, EndsAt(_ => Layout()));
    }

    // The window is over when the minimum time is over and nothing changed for half a second. So a layout that is still
    // changing when the minimum is over, or changed within the half second before it, keeps the window open.
    [Theory]
    [InlineData(1000, 1500)]
    [InlineData(1050, 1550)]
    [InlineData(1400, 1900)]
    [InlineData(1500, 2000)]
    public void ALayoutThatChangedWithinHalfASecondOfTheMinimumKeepsTheWindowOpenUntilItHasBeenQuiet(double changeAt, double endsAt)
    {
        Assert.Equal(endsAt, EndsAt(milliseconds => milliseconds < changeAt ? Layout() : Layout(extent: 424, barHeight: 231)));
    }

    [Fact]
    public void EveryLaterChangeStartsTheQuietTimeAgain()
    {
        Assert.Equal(2300, EndsAt(milliseconds =>
            milliseconds < 1400 ? Layout() : milliseconds < 1800 ? Layout(viewport: 288) : Layout(viewport: 288, barHeight: 231)));
    }

    [Fact]
    public void ALayoutThatKeepsChangingEndsAtTheFirmLimit()
    {
        Assert.Equal(RevealWindow.Limit.TotalMilliseconds, EndsAt(milliseconds => Layout(barHeight: 100 + milliseconds / 50)));
    }

    // A PC that was busy for three seconds: the bar looked at 0, 50 and 100 ms, and the next look came at 3000. The window
    // used to be over by then, with no look at what the layout became. The look comes first, and the layout is not quiet.
    [Fact]
    public void APcThatWasBusyForLongerThanTheWindowStillGetsALookAndTheQuietTimeThatFollowsIt()
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);
        foreach (var milliseconds in new[] { 0, 50, 100 })
        {
            now = TimeSpan.FromMilliseconds(milliseconds);
            window.Saw(Layout(), scrolled: false);
            Assert.False(window.IsOver());
        }

        now = TimeSpan.FromMilliseconds(3000);
        window.Saw(Layout(extent: 424, barHeight: 231), scrolled: false);
        Assert.False(window.IsOver());
        now = TimeSpan.FromMilliseconds(3450);
        window.Saw(Layout(extent: 424, barHeight: 231), scrolled: false);
        Assert.False(window.IsOver());
        now = TimeSpan.FromMilliseconds(3500);
        window.Saw(Layout(extent: 424, barHeight: 231), scrolled: false);
        Assert.True(window.IsOver());
    }

    // The same stall with a layout that was already what it became: nothing changed, and the time is over.
    [Fact]
    public void ABusyPcWhoseLayoutDidNotChangeEndsTheWindowAtOnce()
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);
        window.Saw(Layout(), scrolled: false);
        Assert.False(window.IsOver());

        now = TimeSpan.FromMilliseconds(3000);
        window.Saw(Layout(), scrolled: false);
        Assert.True(window.IsOver());
    }

    // A scroll that a look asks for can come late or be lost on a busy PC, and it is only seen to have worked by the next
    // look. So a look that had to scroll counts as a change: the window waits for a look that needed no scroll, and for the
    // quiet time after it.
    [Theory]
    [InlineData(1000, 1500)]
    [InlineData(1450, 1950)]
    [InlineData(1500, 2000)]
    public void ALookThatHadToScrollKeepsTheWindowOpenUntilALookNeededNoScrollAndHalfASecondPassed(double scrolledAt, double endsAt)
    {
        Assert.Equal(endsAt, EndsAt(_ => Layout(), milliseconds => milliseconds == scrolledAt));
    }

    [Fact]
    public void AViewThatTheBarKeepsCorrectingIsLookedAtUntilItHasBeenRightForHalfASecond()
    {
        Assert.Equal(3450, EndsAt(_ => Layout(), milliseconds => milliseconds < 3000));
    }

    [Fact]
    public void AViewThatNeverArrivesWhereTheBarWantsItEndsAtTheFirmLimit()
    {
        Assert.Equal(RevealWindow.Limit.TotalMilliseconds, EndsAt(_ => Layout(), _ => true));
    }

    // A look that measured nothing, because the bar is not on screen, says nothing about the layout.
    [Fact]
    public void ALookThatMeasuredNothingIsNeitherAChangeNorProofThatTheLayoutIsQuiet()
    {
        Assert.Equal(1500, EndsAt(_ => null));
        Assert.Equal(1500, EndsAt(milliseconds => milliseconds < 250 ? Layout() : null));
        // What it saw before counts after it: the change at 1.4 seconds was seen, and the looks that followed saw nothing.
        Assert.Equal(1900, EndsAt(milliseconds => milliseconds < 1400 ? Layout() : milliseconds == 1400 ? Layout(extent: 424) : null));
    }

    [Theory]
    [InlineData(0.4, 1500)]
    [InlineData(0.5, 1950)]
    public void AMoveOfLessThanAHalfDipIsNoChange(double move, double endsAt)
    {
        Assert.Equal(endsAt, EndsAt(milliseconds => milliseconds < 1450 ? Layout() : Layout(barHeight: 207 + move)));
    }

    [Fact]
    public void EachPartOfTheLayoutIsAChange()
    {
        var layout = Layout();
        Assert.True(layout.Matches(Layout()));
        Assert.False(layout.Matches(Layout(extent: 401)));
        Assert.False(layout.Matches(Layout(viewport: 288)));
        Assert.False(layout.Matches(Layout(barTop: 112)));
        Assert.False(layout.Matches(Layout(barHeight: 231)));
        // The toolbar wrapped differently: the line of the buttons moved, or they are not shown any more.
        Assert.False(layout.Matches(Layout(buttonsTop: 109)));
        Assert.False(layout.Matches(Layout(buttonsTop: null)));
        Assert.True(Layout(buttonsTop: null).Matches(Layout(buttonsTop: null)));
        Assert.True(Layout(extent: double.NaN).Matches(Layout(extent: double.NaN)));
    }

    // The Images page at 1200 x 800 and 200% text when a pull is canceled (wave1m-t200, -ImagePull, which failed on a PC
    // under heavy load and passed on an idle one). Its last reading: the controls show 288 of 400, scrolled to 34.5, with
    // the result cut off at its foot. The model: the strip collapses and the result opens 212 high, and the first look
    // shows the buttons and the whole result by scrolling to 34.5. The PC is starved: the timer ticks at 0, 50 and 100 ms,
    // and the next tick comes at 1.7 seconds. During the stall the page finished its layout: the result is 231 high, and
    // the pair needs 53.5.
    private static (double Extent, double Viewport, double BarTop, double BarHeight, double ButtonsTop) PageAt(double milliseconds) =>
        milliseconds < 1000 ? (381, 288, 110.5, 212, 53.5) : (400, 288, 110.5, 231, 53.5);

    private static IEnumerable<double> StarvedTicks()
    {
        foreach (var milliseconds in new[] { 0.0, 50, 100 })
            yield return milliseconds;
        for (var milliseconds = 1700.0; milliseconds <= 15000; milliseconds += 50)
            yield return milliseconds;
    }

    // What a look does at that time: asks for the scroll that shows the result, and tells the window what it saw.
    private static double Look(double milliseconds, double offset, RevealWindow? window)
    {
        var page = PageAt(milliseconds);
        var requested = ScrollRevealOffset.CalculateWhole(
            page.BarTop, page.BarTop + page.BarHeight, offset, page.Viewport, page.Extent - page.Viewport, page.ButtonsTop);
        window?.Saw(
            new RevealLayout(page.Extent, page.Viewport, page.BarTop, page.BarHeight, page.ButtonsTop), requested is not null);
        return requested ?? offset;
    }

    // The tick of the window that was fixed ended the window by the clock before it looked.
    [Fact]
    public void ATickThatCameAfterTheFixedWindowEndedTheRevealWithoutLookingAndLeftTheResultCutOffAt19Dip()
    {
        var offset = 0.0;
        foreach (var milliseconds in StarvedTicks())
        {
            if (milliseconds >= RevealWindow.Minimum.TotalMilliseconds)
                break;
            offset = Look(milliseconds, offset, window: null);
        }

        var late = PageAt(1700);
        Assert.Equal(34.5, offset, 0.01);
        Assert.Equal(19.0, late.BarTop + late.BarHeight - (offset + late.Viewport), 0.01);
    }

    [Fact]
    public void ATickThatComesLateLooksFirstAndThenShowsTheButtonAndTheWholeResultBeforeTheWindowEnds()
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);
        var offset = 0.0;
        double? endedAt = null;
        foreach (var milliseconds in StarvedTicks())
        {
            now = TimeSpan.FromMilliseconds(milliseconds);
            offset = Look(milliseconds, offset, window);
            if (window.IsOver())
            {
                endedAt = milliseconds;
                break;
            }
        }

        var late = PageAt(1700);
        // The late look scrolled, and the window waited until the view had been right for the quiet time.
        Assert.Equal(2200, endedAt);
        Assert.Equal(53.5, offset, 0.01);
        Assert.True(offset <= late.ButtonsTop && late.BarTop + late.BarHeight <= offset + late.Viewport + 0.01);
    }

    // WinUI scrolls the element that gets focus into view when its layout next runs, which can be after the look that first
    // saw the focus there: the button that made a result is disabled while the page reads, WinUI puts the focus somewhere
    // else, and the result opens at once. The scroll that follows is the page's for a second after the window began.
    [Theory]
    [InlineData(0, true)]
    [InlineData(50, true)]
    [InlineData(999, true)]
    [InlineData(1000, false)]
    [InlineData(5000, false)]
    public void AScrollNoOtherCauseExplainsIsThePagesForASecondAfterTheWindowBegan(double milliseconds, bool expected)
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);

        now = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Equal(expected, window.FocusScrollMayStillCome());
    }

    [Fact]
    public void EveryLookThatFindsTheFocusElsewhereStartsThatSecondAgain()
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);

        now = TimeSpan.FromMilliseconds(1200);
        Assert.False(window.FocusScrollMayStillCome());
        window.FocusMoved();
        now = TimeSpan.FromMilliseconds(1200 + 999);
        Assert.True(window.FocusScrollMayStillCome());
        now = TimeSpan.FromMilliseconds(1200 + 1000);
        Assert.False(window.FocusScrollMayStillCome());
        // A later move starts it once more.
        window.FocusMoved();
        now = TimeSpan.FromMilliseconds(1200 + 1000 + 500);
        Assert.True(window.FocusScrollMayStillCome());
    }

    [Fact]
    public void TheTimeThatTheScrollOfAFocusMoveMayTakeIsLongerThanALookAndShorterThanTheWindow() =>
        Assert.InRange(RevealWindow.FocusSettle.TotalMilliseconds, 250, RevealWindow.Minimum.TotalMilliseconds);

    // The Images page at the smallest window after Refresh inventory: the focus moved before the result opened (a hosted
    // run found it in the search box, and the controls scrolled to the top). The first look asked for 160 and the scroll of the
    // focus landed after it, so the next look found the view at 0 with the focus where the first look had seen it. That was
    // taken for the person's scroll, and the result stayed below the view.
    [Fact]
    public void AScrollOfAFocusThatMovedBeforeTheResultOpenedIsNotTheTakeOverOfAPersonButALaterOneIs()
    {
        var now = TimeSpan.Zero;
        var window = new RevealWindow(() => now);

        now = TimeSpan.FromMilliseconds(50);
        // The view is at 0 where the look left it, after the scroll of the focus, and it asked for 160.
        Assert.False(ScrollRevealGuard.IsForeignScroll(
            offset: 0, leftAt: 160, requested: 160, pageChanged: false, focusMoved: window.FocusScrollMayStillCome()));
        // The same move, with the focus long settled, is nobody's but a person's (a pan, or an assistive technology).
        now = TimeSpan.FromMilliseconds(1100);
        Assert.True(ScrollRevealGuard.IsForeignScroll(
            offset: 0, leftAt: 160, requested: 160, pageChanged: false, focusMoved: window.FocusScrollMayStillCome()));
        // A look that finds the focus elsewhere at 1.1 seconds excuses the scroll that follows it.
        window.FocusMoved();
        now = TimeSpan.FromMilliseconds(1150);
        Assert.False(ScrollRevealGuard.IsForeignScroll(
            offset: 0, leftAt: 160, requested: 160, pageChanged: false, focusMoved: window.FocusScrollMayStillCome()));
    }
}
