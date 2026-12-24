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
    private bool expiryTimerStarted;
    private bool expired;
    private bool detached;
    private TimeSpan? closeFocusedAt;
    private int focusAssertions;
    private int canceled;

    public void Opened() => opened = true;

    public void Closing() => closing = true;

    public void Closed() => closed = true;

    public void UserInteracted() => userInteracted = true;

    public void Canceled() => Interlocked.Exchange(ref canceled, 1);

    public void Expire()
    {
        if (closeWasFocusedOnce)
            expired = true;
    }

    public ConsentDialogInitialFocusAction Advance(
        ConsentDialogFocus focus, bool closeButtonAvailable)
    {
        // An open control is a person's: the hold on the focus ends, and the focus that the control took stays where it went.
        if (focus == ConsentDialogFocus.OpenControl)
            UserInteracted();
        if (detached || expired)
            return ConsentDialogInitialFocusAction.Detach;

        var elapsed = opened ? elapsedSinceOpened() : TimeSpan.Zero;
        if (focus == ConsentDialogFocus.Close)
            RecordCloseFocus(elapsed);
        var policyElapsed = closeFocusedAt is { } closeElapsed
            ? elapsed - closeElapsed
            : elapsed;
        if (policyElapsed < TimeSpan.Zero)
            policyElapsed = TimeSpan.Zero;
        var wasCanceled = Volatile.Read(ref canceled) != 0;
        if (!ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
                opened, closing, closed, wasCanceled, userInteracted,
                focusAssertions, focus, policyElapsed, closeWasFocusedOnce))
        {
            if (!ConsentDialogInitialFocusPolicy.ShouldDetach(
                    opened, closing, closed, wasCanceled, userInteracted,
                    focusAssertions, policyElapsed, closeWasFocusedOnce))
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
            RecordCloseFocus(opened ? elapsedSinceOpened() : TimeSpan.Zero);

        if (focusAssertions < ConsentDialogInitialFocusPolicy.MaximumFocusAssertions)
            return false;

        detached = true;
        return true;
    }

    public bool TryStartExpiryTimer()
    {
        if (!closeWasFocusedOnce || expiryTimerStarted)
            return false;

        expiryTimerStarted = true;
        return true;
    }

    private void RecordCloseFocus(TimeSpan elapsed)
    {
        if (!closeWasFocusedOnce)
            closeFocusedAt = elapsed;
        closeWasFocusedOnce = true;
    }
}
