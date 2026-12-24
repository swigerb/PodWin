using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A message that appears below a field comes into view after the layout pass that gives it a size, and stays there while the
// layout around it settles. A person who scrolls is left alone, and the focus is never moved.
public sealed class RevealLooksTests
{
    private const double viewport = 300;
    private const double extent = 1000;

    // The message sits at 280..320, so at the top of the form its last 20 are below the edge.
    private static RevealView View(
        double offset = 0, double? top = 280, double? bottom = 320, double? withTop = null, object? focus = null,
        double viewportHeight = viewport, double extentHeight = extent, double? withBottom = null) =>
        new(offset, viewportHeight, extentHeight, Math.Max(0, extentHeight - viewportHeight), top, bottom, withTop, focus, withBottom);

    [Fact]
    public void ALookBeforeTheMessageHasItsLayoutScrollsNothingAndTheNextLookShowsIt()
    {
        var looks = new RevealLooks();

        // The message was just made visible. It has no size until the next layout pass.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(top: null, bottom: null)));
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));
        // The scroll came, and nothing else moved. One quiet look is not enough, because a scroll of WinUI can still come.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20)));
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 20)));
    }

    [Fact]
    public void AMessageThatIsWholeInViewNeedsNoScrollAndTheThirdLookEndsTheLooks()
    {
        var looks = new RevealLooks();

        Assert.Equal(new RevealStep(null, false), looks.Look(View(top: 100, bottom: 140)));
        Assert.Equal(new RevealStep(null, false), looks.Look(View(top: 100, bottom: 140)));
        Assert.Equal(new RevealStep(null, true), looks.Look(View(top: 100, bottom: 140)));
    }

    [Fact]
    public void AMessageAtTheLowerEdgeIsShownWithItsFieldWhenBothFit()
    {
        var looks = new RevealLooks();

        // The field ends where the message starts, at the lower edge of the form: the form scrolls by the message, so that
        // the field stays on screen.
        var step = looks.Look(View(top: 262, bottom: 302, withTop: 220));

        Assert.Equal(new RevealStep(2, false), step);
    }

    [Fact]
    public void TheSmallestScrollShowsAMessageWhoseFieldDoesNotFitWithItAndNeverScrollsTheFieldAway()
    {
        var looks = new RevealLooks();

        // The field (50..200) and its message (200..230) need 180 and the view shows 100. The message does not go to the top
        // of the view, which would scroll the field out. It is shown by the smallest scroll, with the lower part of the field.
        var step = looks.Look(View(top: 200, bottom: 230, withTop: 50, viewportHeight: 100));

        Assert.Equal(new RevealStep(130, false), step);
    }

    [Fact]
    public void ATallFieldKeepsItsLowerPartInViewWhenItsMessageAppearsInASmallView()
    {
        var looks = new RevealLooks();

        // A tall box at 200% text in the smallest window: 200 tall, in a view of 190, with its message below it. The caret
        // of a person who types is at the bottom of the box. The view ends at the bottom of the message and keeps 170 of the box.
        var step = looks.Look(View(top: 300, bottom: 320, withTop: 100, viewportHeight: 190));

        Assert.Equal(new RevealStep(130, false), step);
    }

    [Fact]
    public void AMessageThatFitsWithItsFieldIsStillShownWithTheWholeField()
    {
        var looks = new RevealLooks();

        // The field (100..300) and its message (300..320) need 220 and the view shows 300: the smallest scroll shows both whole.
        var step = looks.Look(View(top: 300, bottom: 320, withTop: 100, viewportHeight: 300, extentHeight: 1000));

        Assert.Equal(new RevealStep(20, false), step);
    }

    [Fact]
    public void AMessageAboveTheViewIsBroughtDownToItsTop()
    {
        var looks = new RevealLooks();

        Assert.Equal(new RevealStep(40, false), looks.Look(View(offset: 300, top: 40, bottom: 80)));
    }

    [Fact]
    public void APersonWhoScrollsEndsTheLooksAndIsNotScrolledBack()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // Nothing explains a view that moved from 20 to 400: not the layout, and not the focus. It is the person's, and the
        // message is above it now. Without the guard this look would scroll back to the message at 280, against the person.
        var step = looks.Look(View(offset: 400));

        Assert.Equal(new RevealStep(null, true), step);
    }

    [Fact]
    public void ALayoutThatChangedIsNotThePersonsScrollAndTheLooksCorrectTheViewAgain()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // The hint under the form wrapped to one more line: the viewport is shorter and the content longer.
        var step = looks.Look(View(offset: 20, viewportHeight: 280, extentHeight: 1040));

        Assert.Equal(new RevealStep(40, false), step);
    }

    [Fact]
    public void AFocusThatMovedExplainsAScrollThatWinUIMade()
    {
        var looks = new RevealLooks();
        var first = new object();
        var second = new object();
        Assert.Equal(new RevealStep(20, false), looks.Look(View(focus: first)));

        // WinUI scrolled to the element that got the focus, far below the message. That is not the person's scroll.
        var step = looks.Look(View(offset: 500, focus: second));

        Assert.Equal(new RevealStep(280, false), step);
    }

    [Fact]
    public void AScrollThatWasRequestedButNotAppliedYetIsNotThePersonsEither()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // The viewer has not moved yet at the second look. The request is made again, and is not taken for a takeover.
        var step = looks.Look(View(offset: 0));

        Assert.Equal(new RevealStep(20, false), step);
    }

    // The field at 200..270 and its message at 280..320, in a view of 300: the smallest scroll that shows both is 20.
    private static RevealView Pan(double offset, double extentHeight = extent) =>
        View(offset: offset, top: 280, bottom: 320, withTop: 200, withBottom: 270, extentHeight: extentHeight);

    [Fact]
    public void APanThatHoldsTheViewWithTheFieldWholeIsScrolledBackOnlyInTheFirstThreeLooksAndThenLeftAlone()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(Pan(0)));

        // A touchpad pan, or a screen reader, holds the view at 5 and sends no key, click or wheel. The field is whole in it, which a
        // scroll of WinUI for the caret does too, so the first looks excuse it and ask again.
        Assert.Equal(new RevealStep(20, false), looks.Look(Pan(5)));
        Assert.Equal(new RevealStep(20, false), looks.Look(Pan(5)));

        // From the fourth look the view is where the last look found it, although that look asked for a scroll: it is held, and it
        // is left alone instead of being scrolled back at every look until the limit.
        Assert.Equal(new RevealStep(null, true), looks.Look(Pan(5)));
        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
    }

    [Fact]
    public void AScrollThatKeepsTheFieldWholeIsExcusedOnlyInTheFirstThreeLooks()
    {
        var early = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), early.Look(Pan(0)));
        Assert.Equal(new RevealStep(null, false), early.Look(Pan(20)));
        // The third look: the view went back to 5 and the field is whole in it.
        Assert.Equal(new RevealStep(20, false), early.Look(Pan(5)));

        var late = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), late.Look(Pan(0)));
        Assert.Equal(new RevealStep(null, false), late.Look(Pan(20)));
        Assert.Equal(new RevealStep(null, false), late.Look(Pan(20, extentHeight: extent + 1)));
        // The same at the fourth look is not WinUI's caret any more.
        Assert.Equal(new RevealStep(null, true), late.Look(Pan(5, extentHeight: extent + 1)));
        Assert.Equal(RevealEnd.ForeignScroll, late.Ended);
    }

    [Fact]
    public void AViewThatTookTheLastRequestIsNotPulledBackAndTheLooksGoOnAfterTheFirstThree()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20)));
        // The layout moved the message by 10 at the third look, which needs a scroll of 10 more.
        Assert.Equal(new RevealStep(30, false), looks.Look(View(offset: 20, top: 290, bottom: 330, extentHeight: extent + 10)));

        // The fourth look finds the view where it was asked to be: that is the looks' own scroll, and they settle.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 30, top: 290, bottom: 330, extentHeight: extent + 10)));
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 30, top: 290, bottom: 330, extentHeight: extent + 10)));
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AViewerThatHasNotTakenARequestByTheFourthLookIsLeftAlone()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // Late is a few looks at most. After that a view that does not move is held, or the viewer is not taking requests.
        Assert.Equal(new RevealStep(null, true), looks.Look(View()));
        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
    }

    [Fact]
    public void TheLooksEndAfterTheMaximumWhenTheViewIsRightAndAfterTheLimitWhateverTheyFind()
    {
        // A message without a layout, that never gets one, is looked for the most looks and then left.
        var never = new RevealLooks();
        for (var count = 1; count < RevealLooks.Maximum; count++)
            Assert.False(never.Look(View(top: null, bottom: null)).IsOver);
        Assert.True(never.Look(View(top: null, bottom: null)).IsOver);
        Assert.Equal(RevealLooks.Maximum, never.Count);
        Assert.Equal(RevealEnd.Exhausted, never.Ended);

        // A view that is right, in a layout that keeps changing, is left after the most looks.
        var changing = new RevealLooks();
        var ended = false;
        for (var count = 1; count <= RevealLooks.Maximum; count++)
            ended = changing.Look(View(offset: 20 + count, top: 280 + count, bottom: 320 + count, extentHeight: extent + count)).IsOver;
        Assert.True(ended);
        Assert.Equal(RevealEnd.Exhausted, changing.Ended);

        // A scroll that is needed in a layout that keeps changing is asked for again until the limit, and then the looks end.
        var lost = new RevealLooks();
        for (var count = 1; count < RevealLooks.Limit; count++)
            Assert.False(lost.Look(View(top: 280 + count, bottom: 320 + count, extentHeight: extent + count)).IsOver);
        Assert.True(lost.Look(View(top: 280 + RevealLooks.Limit, bottom: 320 + RevealLooks.Limit, extentHeight: extent + RevealLooks.Limit)).IsOver);
        Assert.Equal(RevealLooks.Limit, lost.Count);
        Assert.Equal(RevealEnd.Exhausted, lost.Ended);
    }

    [Fact]
    public void ASettledViewEndsTheLooksWithSettledAfterTwoQuietLooks()
    {
        var looks = new RevealLooks();
        Assert.Equal(RevealEnd.None, looks.Ended);

        looks.Look(View(top: 100, bottom: 140));
        Assert.False(looks.Look(View(top: 100, bottom: 140)).IsOver);
        Assert.Equal(RevealEnd.None, looks.Ended);
        Assert.True(looks.Look(View(top: 100, bottom: 140)).IsOver);
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void ALookThatNeededAScrollBreaksTheRunOfQuietLooks()
    {
        var looks = new RevealLooks();
        looks.Look(View(top: 100, bottom: 140));
        Assert.False(looks.Look(View(top: 100, bottom: 140)).IsOver);

        // The message moved down and needs a scroll now: the quiet look before does not count any more.
        Assert.Equal(new RevealStep(20, false), looks.Look(View(top: 280, bottom: 320)));
        Assert.False(looks.Look(View(offset: 20, top: 280, bottom: 320)).IsOver);
        Assert.True(looks.Look(View(offset: 20, top: 280, bottom: 320)).IsOver);
    }

    [Fact]
    public void AScrollThatWinUIMadeTowardTheMessageIsNotThePersonsAndTheLooksCorrectTheViewAgain()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // WinUI scrolled for the caret of the field after the first look, and its scroll took the place of the one that was asked
        // for: the view is at 12, between where it was and where it should be. It is closer to the message than it was, so it is
        // not the person's, and the scroll is asked for again.
        Assert.Equal(new RevealStep(20, false), looks.Look(View(offset: 12)));
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20)));
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 20)));
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollAwayFromTheMessageIsThePersonsEvenWhenTheMessageIsStillPartlyInView()
    {
        var looks = new RevealLooks();
        // The message (280..320) is whole in a view that starts at 20.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20)));

        // The view went back by 20 and the message is cut at the lower edge again: farther from the message, and nothing explains it.
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 0)));
        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
    }

    [Fact]
    public void AScrollThatKeepsTheMessageWholeInViewIsNotThePersonsEither()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20, top: 100, bottom: 140)));

        // The view moved by 40 and the message is whole in view before and after. It is no farther from it, so this is not a
        // takeover: the looks go on, and settle.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 60, top: 100, bottom: 140)));
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 60, top: 100, bottom: 140)));
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollTowardTheFieldThatTheMessageIsForIsTowardTheMessageToo()
    {
        var looks = new RevealLooks();
        // The field (240..280) and its message (282..302) are shown together by the smallest scroll, which is 202.
        Assert.Equal(new RevealStep(202, false), looks.Look(View(offset: 100, top: 282, bottom: 302, withTop: 240, viewportHeight: 100)));

        // WinUI scrolled to 190 to show the caret, which is in the field, and the message is still below. Closer, so not the person's.
        Assert.Equal(new RevealStep(202, false), looks.Look(View(offset: 190, top: 282, bottom: 302, withTop: 240, viewportHeight: 100)));
    }

    [Fact]
    public void AScrollOfWinUIThatArrivesAfterTheLookAndTakesBackWhatItAskedForButKeepsTheFieldInViewIsNotThePersons()
    {
        var looks = new RevealLooks();
        // The field (240..280) and its message (282..302) in a view of 100 that starts at 100.
        Assert.Equal(new RevealStep(202, false), looks.Look(View(offset: 100, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 202, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));

        // A scroll that WinUI worked out before the look arrives after it: the view is back at 190, away from the message, and the
        // field that the person types in is whole in it. That is WinUI keeping the caret in view, so the scroll is asked for again.
        Assert.Equal(new RevealStep(202, false), looks.Look(View(offset: 190, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));
        Assert.Equal(RevealEnd.None, looks.Ended);
    }

    // The long list at 200% text that the first hosted run of -SandboxDestinations found (ec41c01e): the box that has the focus
    // (975..1031) is 400 above the row that was just added (1370..1417), and the view of 371 cannot show both. WinUI scrolls for the
    // caret of the box a frame or two after the focus went there, and its scroll takes the place of the one that the first look asked
    // for. The looks ask again, and settle on the row.
    [Fact]
    public void ARowFarBelowTheBoxThatHasTheFocusIsShownAfterWinUIScrolledBackToTheBox()
    {
        var looks = new RevealLooks();
        static RevealView At(double offset) => new(offset, 371, 2104, 1733, 1370, 1417, 975, null, 1031);

        // The first look finds the view at the box. The smallest scroll that shows the whole row is 1046, and the box leaves.
        Assert.Equal(new RevealStep(1046, false), looks.Look(At(975)));
        // The scroll of WinUI for the caret took its place. The view is where the first look found it, which is not the person's.
        Assert.Equal(new RevealStep(1046, false), looks.Look(At(975)));
        // The viewer took the request, and the layout is as it was: two quiet looks settle it.
        Assert.Equal(new RevealStep(null, false), looks.Look(At(1046)));
        Assert.Equal(new RevealStep(null, true), looks.Look(At(1046)));
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollThatTakesTheFieldOutOfViewIsThePersonsEvenWhenTheMessageWasCloseToIt()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(202, false), looks.Look(View(offset: 100, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 202, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));

        // The field is above a view that starts at 300: the person went elsewhere.
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 300, top: 282, bottom: 302, withTop: 240, withBottom: 280, viewportHeight: 100)));
        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
    }

    [Fact]
    public void ThePersonsScrollEndsTheLooksWithForeignScroll()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 400)));
        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
    }

    [Theory]
    [InlineData(0, 280, 320)]
    [InlineData(-5, 280, 320)]
    [InlineData(double.NaN, 280, 320)]
    [InlineData(300, 320, 280)]
    [InlineData(300, 280, 280)]
    [InlineData(300, double.NaN, 320)]
    [InlineData(300, 280, double.PositiveInfinity)]
    public void ALookAtAViewportOrAMessageThatCannotBeMeasuredScrollsNothing(double viewportHeight, double top, double bottom)
    {
        var looks = new RevealLooks();

        Assert.Null(looks.Look(View(top: top, bottom: bottom, viewportHeight: viewportHeight)).ScrollTo);
    }

    [Fact]
    public void ALookThatCouldNotMeasureTheMessageDoesNotSpoilTheOneThatWasMade()
    {
        var looks = new RevealLooks();
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));

        // The message went out of the tree for a moment. This look has nothing to scroll and leaves the last one as it was.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(offset: 20, top: null, bottom: null)));
        // The scroll that was asked for has been applied, and the layout is as it was: two quiet looks settle it.
        Assert.False(looks.Look(View(offset: 20)).IsOver);
        Assert.True(looks.Look(View(offset: 20)).IsOver);
    }

    [Fact]
    public void TheLooksAreFewAndQuickSoThatTheyEndBeforeAPersonCanMeanToScrollElsewhere()
    {
        Assert.InRange(RevealLooks.Maximum, 3, 10);
        Assert.InRange(RevealLooks.Interval.TotalMilliseconds, 50, 250);
        Assert.True(RevealLooks.Maximum * RevealLooks.Interval < TimeSpan.FromSeconds(1));
        // A scroll that is still needed gets more looks, but they end within a couple of seconds.
        Assert.InRange(RevealLooks.Limit, RevealLooks.Maximum, 30);
        Assert.True(RevealLooks.Limit * RevealLooks.Interval <= TimeSpan.FromSeconds(2));
    }
}
