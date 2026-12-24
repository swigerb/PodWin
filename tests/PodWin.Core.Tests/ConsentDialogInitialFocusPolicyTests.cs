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

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void WithinSettlingWindowSequentialRestoreMovesToClose(
        ConsentDialogFocus focus)
    {
        var firstMove = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, focus,
            elapsedSinceOpened: TimeSpan.FromMilliseconds(749),
            closeWasFocusedOnce: false);
        Assert.True(firstMove);

        var sequentialRestore = ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 1, focus,
            elapsedSinceOpened: TimeSpan.FromMilliseconds(749),
            closeWasFocusedOnce: true);
        Assert.True(sequentialRestore);
    }

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Close)]
    [InlineData(ConsentDialogFocus.Footer)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void AfterSettlingWindowNoProgrammaticRestoreForAnyFocus(
        ConsentDialogFocus focus)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, focus,
            elapsedSinceOpened: ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
                TimeSpan.FromTicks(1),
            closeWasFocusedOnce: true));
    }

    [Fact]
    public void IntentionalFooterFocusIsNotPulledBackAfterCloseWasFocused()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 3,
            ConsentDialogFocus.Footer,
            elapsedSinceOpened: TimeSpan.FromMilliseconds(749),
            closeWasFocusedOnce: true));
    }

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    public void NonFooterFocusStillCorrectedInsideWindowAfterCloseWasFocused(
        ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 3, focus,
            elapsedSinceOpened: TimeSpan.FromMilliseconds(749),
            closeWasFocusedOnce: true));
    }

    [Fact]
    public void PositiveControlMovesBeforeSettlingWindow()
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Content,
            elapsedSinceOpened: TimeSpan.Zero,
            closeWasFocusedOnce: false));
    }

    [Fact]
    public void SettlingWindowBoundaryAlwaysAllowsTheFirstCorrection()
    {
        var justInside = ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow -
            TimeSpan.FromTicks(1);
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Elsewhere, elapsedSinceOpened: justInside,
            closeWasFocusedOnce: false));

        var justOutside = ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
            TimeSpan.FromTicks(1);
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0,
            ConsentDialogFocus.Elsewhere, elapsedSinceOpened: justOutside,
            closeWasFocusedOnce: false));
    }

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void StalledFirstAttemptBeyondWindowMovesToClose(
        ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, focus,
            elapsedSinceOpened: ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
                TimeSpan.FromTicks(1),
            closeWasFocusedOnce: false));
    }

    [Fact]
    public void StalledLaterAttemptsRespectTheWindow()
    {
        var stalledElapsed = ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
            TimeSpan.FromTicks(1);

        foreach (var focus in new[]
                 {
                     ConsentDialogFocus.None,
                     ConsentDialogFocus.Content,
                     ConsentDialogFocus.Elsewhere
                 })
        {
            for (var focusAssertions = 1;
                 focusAssertions < ConsentDialogInitialFocusPolicy.MaximumFocusAssertions;
                 focusAssertions++)
            {
                Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
                    opened: true, closing: false, closed: false, canceled: false,
                    userInteracted: false, focusAssertions, focus,
                    elapsedSinceOpened: stalledElapsed,
                    closeWasFocusedOnce: false));
            }
        }
    }

    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Content)]
    [InlineData(ConsentDialogFocus.Elsewhere)]
    public void StalledAttemptDoesNotMoveWhenCloseWasFocusedOnce(
        ConsentDialogFocus focus)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions: 0, focus,
            elapsedSinceOpened: ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
                TimeSpan.FromTicks(1),
            closeWasFocusedOnce: true));
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void StalledLateFirstCorrectionIsBlockedBySingleGuard(
        bool closing, bool closed, bool canceled, bool userInteracted)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing, closed, canceled, userInteracted,
            focusAssertions: 0, ConsentDialogFocus.Content,
            elapsedSinceOpened: ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow +
                TimeSpan.FromTicks(1),
            closeWasFocusedOnce: false));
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

    // The list of a combo box that a person opens takes the focus, and so does a list that UI Automation's Expand opens for a
    // screen reader or Voice Access, with no key and no pointer press. That is not a stray move, and moving the focus back to Close
    // closes the list. The dialog never opens a control when it starts, so an open control is never moved, at any moment of the
    // hold. The same moment with the focus in the content and nothing open is corrected, which is what the hold is for.
    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(false, 0, 749)]
    [InlineData(true, 0, 100)]
    [InlineData(true, 3, 749)]
    [InlineData(true, 7, 0)]
    public void FocusInAnOpenControlIsNeverMovedBackToCloseWhereTheSameFocusInTheContentIs(
        bool closeWasFocusedOnce, int focusAssertions, int elapsedMilliseconds)
    {
        var elapsed = TimeSpan.FromMilliseconds(elapsedMilliseconds);

        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions, ConsentDialogFocus.OpenControl, elapsed,
            closeWasFocusedOnce));
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            userInteracted: false, focusAssertions, ConsentDialogFocus.Content, elapsed,
            closeWasFocusedOnce));
    }
}
