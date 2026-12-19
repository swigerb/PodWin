using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogInitialFocusExpiryTests
{
    [Fact]
    public void MissingButtonWaitsBeyondTheOldExpiryAndFocusesWhenItAppears()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry +
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: false));

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
    }

    [Fact]
    public void FirstCloseFocusStartsANewExpiryWindow()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry +
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));

        elapsed += ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry;
        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void ButtonAppearingJustBeforeExpiryIsFocused()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry -
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        var action = tracker.Advance(
            ConsentDialogFocus.Content, closeButtonAvailable: true);

        Assert.Equal(ConsentDialogInitialFocusAction.FocusClose, action);
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
    }

    [Fact]
    public void ButtonAppearingAfterTheOldExpiryIsFocused()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry +
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
    }

    [Fact]
    public void UserInteractionDetachesImmediately()
    {
        var tracker = new ConsentDialogInitialFocusTracker(() => TimeSpan.Zero);
        tracker.Opened();
        tracker.UserInteracted();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void TimerExpiryAfterFirstCloseFocusDetaches()
    {
        var tracker = new ConsentDialogInitialFocusTracker(() => TimeSpan.Zero);
        tracker.Opened();
        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
        tracker.Expire();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void ReobservingCloseDoesNotRestartTheFirstFocusSettlingWindow()
    {
        var elapsed = TimeSpan.Zero;
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Close, closeButtonAvailable: true));

        elapsed += TimeSpan.FromMilliseconds(700);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Close, closeButtonAvailable: true));

        elapsed += TimeSpan.FromMilliseconds(100);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void TimerExpiryBeforeFirstCloseFocusDoesNotStopTheInitialFocus()
    {
        var tracker = new ConsentDialogInitialFocusTracker(() => TimeSpan.Zero);
        tracker.Opened();
        tracker.Expire();

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
    }

    [Fact]
    public void ExpiryTimerArmsOnceAndOnlyAfterFirstCloseFocus()
    {
        var tracker = new ConsentDialogInitialFocusTracker(() => TimeSpan.Zero);
        tracker.Opened();

        Assert.False(tracker.TryStartExpiryTimer());
        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.TryStartExpiryTimer());
        Assert.False(tracker.CompleteFocusAttempt(focused: true));
        Assert.True(tracker.TryStartExpiryTimer());
        Assert.False(tracker.TryStartExpiryTimer());
    }

    [Fact]
    public void StalledFirstAttemptRemainsEligibleAtTheOldAbsoluteExpiry()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow * 4;

        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Content, elapsed,
            closeWasFocusedOnce: false));
    }

    [Fact]
    public void InitialFocusSafetyCapStopsAnUnfocusedDialogAfterThirtySeconds()
    {
        var elapsed = TimeSpan.FromSeconds(30) - TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();
        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: false));

        elapsed += TimeSpan.FromTicks(1);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void InitialFocusSafetyCapAllowsCloseToAppearAfterTenSeconds()
    {
        var elapsed = TimeSpan.FromSeconds(10);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void NarratorFooterFocusAfterCloseIsRespected()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry +
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.FocusClose,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
        Assert.False(tracker.CompleteFocusAttempt(focused: true));

        elapsed += TimeSpan.FromMilliseconds(100);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Footer, closeButtonAvailable: true));
    }
}
