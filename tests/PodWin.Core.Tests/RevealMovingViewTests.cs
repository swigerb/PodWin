using PodWin.Presentation;

namespace PodWin.Core.Tests;

// RevealLooksTests decide one look from one snapshot. These tests run the looks against a view that moves on a clock, as a viewer
// does: it takes a scroll that was asked for after a delay, or never, WinUI scrolls it by itself for the caret of the field that a
// person types in, a person may pan, and the layout may change under the message. What decides whether the message ends up in
// view is the order of those changes between two looks, and the hosted run of the Run journey met one of those orders at 100% text.
public sealed class RevealMovingViewTests
{
    private static readonly int interval = (int)RevealLooks.Interval.TotalMilliseconds;

    // The Run form at 100% text, as it is when the text of the working directory was just set and its message appeared under the
    // field, which stands at the lower edge of the form. The hint that appeared under the form took 36 from the 560 that the view
    // had, so the field is below its lower edge, and the message took 20 from the content.
    private sealed class MovingForm
    {
        public double Offset { get; set; } = 72;
        public double Viewport { get; set; } = 524;
        public double Extent { get; set; } = 1420;
        public double FieldTop { get; } = 600;
        public double FieldBottom { get; } = 632;
        public double MessageTop { get; } = 640;
        public double MessageBottom { get; } = 660;
        public object Focus { get; } = new();

        public RevealView Look() => new(
            Offset, Viewport, Extent, Math.Max(0, Extent - Viewport), MessageTop, MessageBottom, FieldTop, Focus, FieldBottom);

        public bool IsMessageWholeInView => MessageTop >= Offset && MessageBottom <= Offset + Viewport;

        public bool IsFieldWholeInView => FieldTop >= Offset && FieldBottom <= Offset + Viewport;
    }

    // Something that happens to the view at a time, in milliseconds after the first look. A scroll of somebody else takes the place
    // of a request of the looks that has not been applied yet: the later request wins.
    private sealed record Change(int At, Action<MovingForm> Apply, bool Scrolls);

    private static Change Scroll(int at, double offset) => new(at, form => form.Offset = offset, Scrolls: true);

    // Runs the looks against the changes. The viewer applies a request after applyAfter milliseconds, and loses the first refused ones.
    // Whatever is still to happen when the looks end happens after them, as it would in the window.
    private static RevealLooks Run(MovingForm form, int applyAfter = 10, int refused = 0, Change[]? script = null)
    {
        var looks = new RevealLooks();
        var upcoming = (script ?? []).OrderBy(change => change.At).ToList();
        (double Offset, int At, int ApplyAt)? pending = null;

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
                if (refused > 0)
                    refused--;
                else if (pending is not { } current || Math.Abs(current.Offset - offset) >= 0.5)
                    pending = (offset, now, now + applyAfter);
            }

            if (step.IsOver)
                break;
        }

        Happen(int.MaxValue);
        return looks;
    }

    [Fact]
    public void AQuietFormShowsTheMessageWithItsFieldAndSettlesAfterTwoQuietLooks()
    {
        var form = new MovingForm();

        var looks = Run(form);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView);
        Assert.Equal(RevealEnd.Settled, looks.Ended);
        Assert.Equal(3, looks.Count);
    }

    [Fact]
    public void AScrollOfWinUIThatTakesThePlaceOfTheRequestDoesNotEndTheLooks()
    {
        var form = new MovingForm();

        // The caret of the field was out of view under the hint, and WinUI scrolls to show it: the field at the lower edge, at 108.
        // Its scroll comes after the look asked for 136, and takes the place of it.
        var looks = Run(form, script: [Scroll(30, 108)]);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollOfWinUIThatComesAfterTheLookThatFoundTheViewRightIsCorrectedToo()
    {
        var form = new MovingForm();

        // The request was applied and the next look found everything right. Then a scroll that WinUI worked out before the first look
        // arrives (animated, or late on a busy PC) and puts the view back at 108, with the field whole in it and the message cut.
        var looks = Run(form, script: [Scroll(150, 108)]);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void AScrollThatWasInFlightWhenTheMessageAppearedAndPassesSeveralLooksDoesNotEndThem()
    {
        var form = new MovingForm();

        // WinUI animates its scroll in frames that arrive between the looks, and each one takes the place of the request.
        var looks = Run(form, script: [Scroll(30, 80), Scroll(130, 95), Scroll(230, 108)]);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
        Assert.InRange(looks.Count, 1, RevealLooks.Maximum);
    }

    [Fact]
    public void AScrollThatTheViewerAppliesLateIsAskedForOnceAndNotAgainAndAgain()
    {
        var form = new MovingForm();

        // The viewer applies the request 250 ms after it was made, which is after two more looks. They find the view as it was and
        // ask for the same scroll, which does not delay the one that is coming.
        var looks = Run(form, applyAfter: 250);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void ARequestThatTheViewerLosesIsAskedForAgainPastTheMaximumUntilItIsApplied()
    {
        var form = new MovingForm();

        var looks = Run(form, refused: RevealLooks.Maximum + 2);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
        Assert.InRange(looks.Count, RevealLooks.Maximum + 3, RevealLooks.Limit);
    }

    [Fact]
    public void AViewerThatNeverTakesTheRequestIsLeftAfterTheLimit()
    {
        var form = new MovingForm();

        var looks = Run(form, refused: int.MaxValue);

        Assert.Equal(RevealEnd.Exhausted, looks.Ended);
        Assert.Equal(RevealLooks.Limit, looks.Count);
        Assert.False(form.IsMessageWholeInView);
    }

    [Fact]
    public void AHintThatWrapsLateAndShortensTheViewIsCorrectedByTheNextLook()
    {
        var form = new MovingForm();

        var looks = Run(form, script: [new Change(50, f => f.Viewport = 504, Scrolls: false)]);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }

    [Fact]
    public void APersonWhoPansAwayWithNoKeyClickOrWheelIsLeftAloneAndNotScrolledBack()
    {
        var form = new MovingForm();

        // The field is far out of view, and the message with it: this is not WinUI keeping the caret in view.
        var looks = Run(form, script: [Scroll(50, 20)]);

        Assert.Equal(RevealEnd.ForeignScroll, looks.Ended);
        Assert.Equal(20, form.Offset);
        Assert.False(form.IsMessageWholeInView);
    }

    [Fact]
    public void APersonWhoPansTowardTheMessageIsNotFoughtAndTheLooksFinishWhatTheyStarted()
    {
        var form = new MovingForm();

        var looks = Run(form, script: [Scroll(50, 100)]);

        Assert.True(form.IsMessageWholeInView && form.IsFieldWholeInView, $"The view ended at {form.Offset}.");
        Assert.Equal(RevealEnd.Settled, looks.Ended);
    }
}
