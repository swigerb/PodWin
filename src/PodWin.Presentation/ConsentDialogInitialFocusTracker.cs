namespace PodWin.Presentation;

public enum ConsentDialogInitialFocusAction
{
    Wait,
    FocusClose,
    Detach
}

public sealed class ConsentDialogInitialFocusTracker(Func<TimeSpan> elapsedSinceOpened)
{
    private readonly Func<TimeSpan> elapsedSinceOpened = elapsedSinceOpened;
    private bool opened;
    private bool closing;
    private bool closed;
    private bool userInteracted;
    private bool closeWasFocusedOnce;
    private bool expired;
    private bool detached;
    private int focusAssertions;
    private int canceled;

    public void Opened() => opened = true;

    public void Closing() => closing = true;

    public void Closed() => closed = true;

    public void UserInteracted() => userInteracted = true;

    public void Canceled() => Interlocked.Exchange(ref canceled, 1);

    public void Expire() => expired = true;

    public ConsentDialogInitialFocusAction Advance(
        ConsentDialogFocus focus, bool closeButtonAvailable)
    {
        if (detached || expired)
            return ConsentDialogInitialFocusAction.Detach;

        if (focus == ConsentDialogFocus.Close)
            closeWasFocusedOnce = true;

        var elapsed = opened ? elapsedSinceOpened() : TimeSpan.Zero;
        var wasCanceled = Volatile.Read(ref canceled) != 0;
        if (!ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
                opened, closing, closed, wasCanceled, userInteracted,
                focusAssertions, focus, elapsed, closeWasFocusedOnce))
        {
            if (!ConsentDialogInitialFocusPolicy.ShouldDetach(
                    opened, closing, closed, wasCanceled, userInteracted,
                    focusAssertions, elapsed, closeWasFocusedOnce))
                return ConsentDialogInitialFocusAction.Wait;

            detached = true;
            return ConsentDialogInitialFocusAction.Detach;
        }

        if (!closeButtonAvailable)
            return ConsentDialogInitialFocusAction.Wait;

        focusAssertions++;
        return ConsentDialogInitialFocusAction.FocusClose;
    }

    public bool CompleteFocusAttempt(bool focused)
    {
        if (focused)
            closeWasFocusedOnce = true;

        if (focusAssertions < ConsentDialogInitialFocusPolicy.MaximumFocusAssertions)
            return false;

        detached = true;
        return true;
    }
}
