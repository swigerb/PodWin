using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogInitialFocusPolicyTests
{
    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void LateFocusEventsKeepTryingUntilCloseOrTheBound(ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1, focus,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: false));
    }

    [Fact]
    public void ElsewhereAtTheFirstFocusEventDoesNotPermanentlyStopLaterCorrection()
    {
        var firstAttempt = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Elsewhere, elapsedSinceOpened: TimeSpan.Zero,
            closeWasFocusedOnce: false);
        Assert.True(firstAttempt);

        var laterFocusEvent = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1,
            ConsentDialogFocus.Elsewhere, elapsedSinceOpened: TimeSpan.Zero,
            closeWasFocusedOnce: false);
        Assert.True(laterFocusEvent);
    }

    [Theory]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, false)]
    public void InactiveOrTerminalDialogsNeverMoveFocus(
        bool opened, bool closing, bool closed, bool canceled, bool userInteracted)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened, closing, closed, canceled, userInteracted,
            focusAssertions: 0, ConsentDialogFocus.Content,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: false));
    }

    [Fact]
    public void MoveQualifyingDialogStillMoves()
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, ConsentDialogFocus.Content,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: false));
    }

    [Fact]
    public void RealInputStopsReassertion()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: true, focusAssertions: 0, ConsentDialogFocus.Content,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: false));
    }

    [Fact]
    public void FocusMovingAwayFromCloseAfterAnEarlierSuccessIsCorrected()
    {
        var earlierSuccess = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, ConsentDialogFocus.Content,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: false);
        Assert.True(earlierSuccess);

        var focusMovedAway = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1, ConsentDialogFocus.Elsewhere,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: true);
        Assert.True(focusMovedAway);
    }

    [Fact]
    public void CloseAlreadyFocusedNeedsNoMove()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 2, ConsentDialogFocus.Close,
            elapsedSinceOpened: TimeSpan.Zero, closeWasFocusedOnce: true));
    }

    [Fact]
    public void FocusAssertionsStopAtTheConfiguredBound()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false,
            focusAssertions: ConsentDialogInitialFocusPolicy.MaximumFocusAssertions,
            ConsentDialogFocus.Content, elapsedSinceOpened: TimeSpan.Zero,
            closeWasFocusedOnce: false));
    }
}
