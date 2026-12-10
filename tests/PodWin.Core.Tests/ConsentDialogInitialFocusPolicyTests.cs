using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogInitialFocusPolicyTests
{
    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    public void MovesWhileTheOpenedDialogStillHasInitialFocus(ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false, focus));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public void DoesNotMoveOutsideAnActivePresentation(
        bool opened, bool closing, bool closed, bool canceled)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened, closing, closed, canceled, ConsentDialogFocus.Content));
    }

    [Fact]
    public void DoesNotStealFocusTheUserMovedElsewhere()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            ConsentDialogFocus.Elsewhere));
    }

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void LateFocusEventsKeepTryingUntilCloseOrTheBound(ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1, focus));
    }

    [Fact]
    public void ElsewhereAtTheFirstFocusEventDoesNotPermanentlyStopLaterCorrection()
    {
        var firstAttempt = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Elsewhere);
        Assert.True(firstAttempt);

        var laterFocusEvent = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1,
            ConsentDialogFocus.Elsewhere);
        Assert.True(laterFocusEvent);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void ClosedCancelledOrInactiveDialogsNeverMoveFocus(
        bool closing, bool closed, bool canceled, bool userInteracted)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: !closing && !closed && !canceled && !userInteracted,
            closing, closed, canceled, userInteracted,
            focusAssertions: 0, ConsentDialogFocus.Content));
    }

    [Fact]
    public void RealInputStopsReassertion()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: true, focusAssertions: 0, ConsentDialogFocus.Content));
    }

    [Fact]
    public void CloseAlreadyFocusedNeedsNoMove()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 2, ConsentDialogFocus.Close));
    }

    [Fact]
    public void FocusAssertionsStopAtTheConfiguredBound()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false,
            focusAssertions: ConsentDialogInitialFocusPolicy.MaximumFocusAssertions,
            ConsentDialogFocus.Content));
    }
}
