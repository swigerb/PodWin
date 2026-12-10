namespace PodWin.Presentation;

public enum ConsentDialogFocus
{
    None,
    Dialog,
    Content,
    Close,
    Footer,
    Elsewhere
}

public static class ConsentDialogInitialFocusPolicy
{
    public const int MaximumFocusAssertions = 8;
    public static readonly TimeSpan InitialFocusSettlingWindow = TimeSpan.FromMilliseconds(750);

    public static bool ShouldMoveToClose(
        bool opened, bool closing, bool closed, bool canceled, bool userInteracted,
        int focusAssertions, ConsentDialogFocus focus, TimeSpan elapsedSinceOpened,
        bool closeWasFocusedOnce) =>
        opened && !closing && !closed && !canceled && !userInteracted &&
        elapsedSinceOpened >= TimeSpan.Zero &&
        (focusAssertions == 0 && !closeWasFocusedOnce ||
         elapsedSinceOpened <= InitialFocusSettlingWindow) &&
        focusAssertions < MaximumFocusAssertions &&
        focus != ConsentDialogFocus.Close &&
        (focus != ConsentDialogFocus.Footer || !closeWasFocusedOnce);
}
