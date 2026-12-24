using PodWin.Presentation;

namespace PodWin.Core.Tests;

// RevealLooksTests decide one look from one snapshot. These tests run the looks against a view that moves on a clock, as a viewer
// does: it takes a scroll that was asked for after a delay, or never, WinUI scrolls it by itself for the caret of the field that a
// person types in, a person or a screen reader may pan, and the layout may change under the message. What decides whether the
// message ends up in view, and whether a pan is left alone, is the order of those changes between two looks. The hosted run of the
// Run journey met one of those orders at 100% text, and a review met another: a pan that holds the view.
public sealed class RevealMovingViewTests
{
    private static readonly int interval = (int)RevealLooks.Interval.TotalMilliseconds;

    private sealed class MovingForm(
        double offset, double viewport, double extent, double fieldTop, double fieldBottom, double messageTop, double messageBottom)
    {
        public double Offset { get; set; } = offset;
        public double Viewport { get; set; } = viewport;
        public double Extent { get; } = extent;
        public double FieldTop { get; } = fieldTop;
        public double FieldBottom { get; } = fieldBottom;
        public double MessageTop { get; } = messageTop;
        public double MessageBottom { get; } = messageBottom;
        public object Focus { get; } = new();

        public RevealView Look() => new(
            Offset, Viewport, Extent, Math.Max(0, Extent - Viewport), MessageTop, MessageBottom, FieldTop, Focus, FieldBottom);

        public bool IsMessageWholeInView => MessageTop >= Offset && MessageBottom <= Offset + Viewport;

        public bool IsFieldWholeInView => FieldTop >= Offset && FieldBottom <= Offset + Viewport;
    }

    // The Run form at 100% text, as it is when the text of the working directory was just set and its message appeared under the
    // field, which stands at the lower edge of the form. The hint that appeared under the form took 36 from the 560 that the view
    // had, so the field is below its lower edge, and the message took 20 from the content.
    private static MovingForm RunForm() => new(
        offset: 72, viewport: 524, extent: 1420, fieldTop: 600, fieldBottom: 632, messageTop: 640, messageBottom: 660);

    // A field at 200..270 and its message at 280..320 in a view of 300 that starts at the top: the smallest scroll that shows
    // both is 20.
    private static MovingForm SmallForm() => new(
        offset: 0, viewport: 300, extent: 1000, fieldTop: 200, fieldBottom: 270, messageTop: 280, messageBottom: 320);

    // Something that happens to the view at a time, in milliseconds after the first look. A scroll of somebody else takes the place
    // of a request of the looks that has not been applied yet: the later request wins.
    private sealed record Change(int At, Action<MovingForm> Apply, bool Scrolls);

    private static Change Scroll(int at, double offset) => new(at, form => form.Offset = offset, Scrolls: true);

    // What the looks did: the looks themselves, and how many scrolls they asked for.
    private sealed record Outcome(RevealLooks Looks, int Requests);

    // Runs the looks against the changes. The viewer applies a request after applyAfter milliseconds, and loses the first refused ones.
    // Whatever is still to happen when the looks end happens after them, as it would in the window.
    private static Outcome Run(MovingForm form, int applyAfter = 10, int refused = 0, Change[]? script = null)
    {
        var looks = new RevealLooks();
        var upcoming = (script ?? []).OrderBy(change => change.At).ToList();
        (double Offset, int At, int ApplyAt)? pending = null;
        var requests = 0;

        void Happen(int until)
        {
            while (true)
            {
                var change = upcoming.FirstOrDefault(candidate => candidate.At <= until);
                if (pending is { } due && due.ApplyAt <= until && (change is null || due.ApplyAt <= change.At))
                {
                    form.Offset = due.Offset;
                    pending = null;
                }
                else if (change is not null)
                {
                    upcoming.Remove(change);
                    change.Apply(form);
                    if (change.Scrolls && pending is { } superseded && superseded.At < change.At)
                        pending = null;
                }
                else
                {
                    return;
                }
            }
        }

        for (var index = 0; index < RevealLooks.Limit; index++)
        {
            var now = index * interval;
            Happen(now);
            var step = looks.Look(form.Look());
            if (step.ScrollTo is { } offset)
            {
                requests++;
                if (refused > 0)
                    refused--;
                else if (pending is not { } current || Math.Abs(current.Offset - offset) >= 0.5)
                    pending = (offset, now, now + applyAfter);
            }

            if (step.IsOver)
                break;
        }

        Happen(int.MaxValue);
        return new(looks, requests);
    }

    [Fact]
    public void AQuietFormShowsTheMessageWithItsFieldAndSettlesAfterTwoQuietLooks()
    {
        var form = RunForm();

        var looks = Run(form).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView);
        Assert.Equal(RevealEnd.Settled, looks.Ended);
        Assert.Equal(3, looks.Count);
    }

    [Fact]
    public void AScrollOfWinUIThatTakesThePlaceOfTheRequestDoesNotEndTheLooks()
    {
        var form = RunForm();

        // The caret of the field was out of view under the hint, and WinUI scrolls to show it: the field at the lower edge, at 108.
        // Its scroll comes after the look asked for 136, and takes the place of it.
        var looks = Run(form, script: [Scroll(30, 108)]).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollOfWinUIThatComesAfterTheLookThatFoundTheViewRightIsCorrectedToo()
    {
        var form = RunForm();

        // The request was applied and the next look found everything right. Then a scroll that WinUI worked out before the first look
        // arrives (animated, or late on a busy PC) and puts the view back at 108, with the field whole in it and the message cut.
        var looks = Run(form, script: [Scroll(150, 108)]).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollThatWasInFlightWhenTheMessageAppearedAndPassesTwoLooksDoesNotEndThem()
    {
        var form = RunForm();

        // WinUI animates its scroll in frames that arrive between the looks, and each one takes the place of the request.
        var looks = Run(form, script: [Scroll(30, 80), Scroll(130, 108)]).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
        Assert.InRange(looks.Count, 1, RevealLooks.Maximum);
    }

    [Fact]
    public void AScrollThatGoesOnPastTheFirstThreeLooksIsNotTheCaretOfWinUIAndIsLeftAlone()
    {
        var form = RunForm();

        // A third frame arrives between the third look and the fourth. WinUI's scroll for the caret is over by then, so this is a pan.
        var looks = Run(form, script: [Scroll(30, 80), Scroll(130, 95), Scroll(230, 108)]).Looks;

        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
        Assert.Equal(108, form.Offset);
        Assert.Equal(4, looks.Count);
    }

    [Fact]
    public void AScrollThatTheViewerAppliesLateIsAskedForOnceAndNotAgainAndAgain()
    {
        var form = RunForm();

        // The viewer applies the request 250 ms after it was made, which is after two more looks. They find the view as it was and
        // ask for the same scroll, which does not delay the one that is coming.
        var looks = Run(form, applyAfter: 250).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void ARequestThatTheViewerLosesTwiceIsAskedForAgainAndAppliedAtTheThirdLook()
    {
        var form = RunForm();

        var looks = Run(form, refused: 2).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AViewerThatDoesNotTakeTheRequestInTheFirstThreeLooksIsLeftAtTheFourth()
    {
        var form = RunForm();

        var outcome = Run(form, refused: int.MaxValue);

        Assert.Equal(RevealEnd.ForeignScroll, outcome.Looks.Ended);
        Assert.Equal(4, outcome.Looks.Count);
        Assert.Equal(3, outcome.Requests);
        Assert.False(form.IsMessageWholeInView);
    }

    [Fact]
    public void AHintThatWrapsLateAndShortensTheViewIsCorrectedByTheNextLook()
    {
        var form = RunForm();

        var looks = Run(form, script: [new Change(50, f => f.Viewport = 504, Scrolls: false)]).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void APersonWhoPansAwayWithNoKeyClickOrWheelIsLeftAloneAndNotScrolledBack()
    {
        var form = RunForm();

        // The field is far out of view, and the message with it: this is not WinUI keeping the caret in view.
        var looks = Run(form, script: [Scroll(50, 20)]).Looks;

        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
        Assert.Equal(20, form.Offset);
        Assert.False(form.IsMessageWholeInView);
    }

    [Fact]
    public void APersonWhoPansTowardTheMessageIsNotFoughtAndTheLooksFinishWhatTheyStarted()
    {
        var form = RunForm();

        var looks = Run(form, script: [Scroll(50, 100)]).Looks;

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    // The case of the review: a touchpad pan, or a screen reader's scroll, that sends no event and keeps the field whole. It is
    // held at 5 for as long as it lasts, which undoes every scroll of the looks.
    [Fact]
    public void APanThatHoldsTheViewWithTheFieldWholeIsScrolledBackTwiceAndThenLeftAloneNotNineteenTimes()
    {
        var form = SmallForm();
        var held = Enumerable.Range(0, RevealLooks.Limit).Select(look => Scroll(50 + (look * interval), 5)).ToArray();

        var outcome = Run(form, script: held);

        Assert.Equal(RevealEnd.ForeignScroll, outcome.Looks.Ended);
        Assert.Equal(4, outcome.Looks.Count);
        Assert.Equal(3, outcome.Requests);
        Assert.Equal(5, form.Offset);
    }

    [Fact]
    public void APanThatMovesTheViewAfterTheThirdLookIsLeftAloneEvenWhenTheFieldStaysWhole()
    {
        var form = SmallForm();

        // The looks have not settled yet when the pan comes, because the view got one pixel shorter at the third look: it is the
        // fourth look that finds the view at 5, and the field is whole in it, which is no longer excused.
        var outcome = Run(form, script: [new Change(150, f => f.Viewport = 299, Scrolls: false), Scroll(250, 5)]);

        Assert.Equal(RevealEnd.ForeignScroll, outcome.Looks.Ended);
        Assert.Equal(4, outcome.Looks.Count);
        Assert.Equal(2, outcome.Requests);
        Assert.Equal(5, form.Offset);
        Assert.True(form.IsFieldWholeInView);
    }
}
