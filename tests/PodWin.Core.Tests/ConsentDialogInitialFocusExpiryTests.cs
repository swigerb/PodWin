using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogInitialFocusExpiryTests
{
    [Fact]
    public void MissingButtonDetachesAtTheAbsoluteExpiry()
    {
        var elapsed = TimeSpan.Zero;
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: false));

        elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry -
            TimeSpan.FromTicks(1);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Wait,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: false));

        elapsed += TimeSpan.FromTicks(1);
        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: false));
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
    public void ButtonAppearingAfterExpiryIsNeverFocused()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry +
            TimeSpan.FromTicks(1);
        var tracker = new ConsentDialogInitialFocusTracker(() => elapsed);
        tracker.Opened();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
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
    public void TimerExpiryDetachesWithoutAnotherClockedPass()
    {
        var tracker = new ConsentDialogInitialFocusTracker(() => TimeSpan.Zero);
        tracker.Opened();
        tracker.Expire();

        Assert.Equal(
            ConsentDialogInitialFocusAction.Detach,
            tracker.Advance(ConsentDialogFocus.Content, closeButtonAvailable: true));
    }

    [Fact]
    public void StalledFirstAttemptStopsAtTheAbsoluteExpiry()
    {
        var elapsed = ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow * 4;

        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Content, elapsed,
            closeWasFocusedOnce: false));
    }
}
