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
        double viewportHeight = viewport, double extentHeight = extent) =>
        new(offset, viewportHeight, extentHeight, Math.Max(0, extentHeight - viewportHeight), top, bottom, withTop, focus);

    [Fact]
    public void ALookBeforeTheMessageHasItsLayoutScrollsNothingAndTheNextLookShowsIt()
    {
        var looks = new RevealLooks();

        // The message was just made visible. It has no size until the next layout pass.
        Assert.Equal(new RevealStep(null, false), looks.Look(View(top: null, bottom: null)));
        Assert.Equal(new RevealStep(20, false), looks.Look(View()));
        // The scroll came, and nothing else moved: everything is settled.
        Assert.Equal(new RevealStep(null, true), looks.Look(View(offset: 20)));
    }

    [Fact]
    public void AMessageThatIsWholeInViewNeedsNoScrollAndTheSecondLookEndsTheLooks()
    {
        var looks = new RevealLooks();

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

    [Fact]
    public void TheLooksEndAfterTheMaximumWhateverTheyFind()
    {
        var never = new RevealLooks();
        for (var count = 1; count < RevealLooks.Maximum; count++)
            Assert.False(never.Look(View(top: null, bottom: null)).IsOver);
        Assert.True(never.Look(View(top: null, bottom: null)).IsOver);
        Assert.Equal(RevealLooks.Maximum, never.Count);

        // A layout that keeps changing is never settled either.
        var moving = new RevealLooks();
        var ended = false;
        for (var count = 1; count <= RevealLooks.Maximum; count++)
            ended = moving.Look(View(top: 280 + count, bottom: 320 + count, extentHeight: extent + count)).IsOver;
        Assert.True(ended);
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
        // The scroll that was asked for has been applied, and the layout is as it was: settled.
        Assert.True(looks.Look(View(offset: 20)).IsOver);
    }

    [Fact]
    public void TheLooksAreFewAndQuickSoThatTheyEndBeforeAPersonCanMeanToScrollElsewhere()
    {
        Assert.InRange(RevealLooks.Maximum, 3, 10);
        Assert.InRange(RevealLooks.Interval.TotalMilliseconds, 50, 250);
        Assert.True(RevealLooks.Maximum * RevealLooks.Interval < TimeSpan.FromSeconds(1));
    }
}
