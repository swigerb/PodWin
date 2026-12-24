namespace PodWin.Presentation;

public enum ConsentDialogFocus
{
    None,
    Dialog,
    Content,
    Close,
    Footer,
    Elsewhere,

    /// <summary>
    /// A control of the content is open, such as the list of a combo box, or the focus is inside it. The dialog never opens
    /// one when it starts, so a person did, with a key or the pointer or through an assistive technology. UI Automation's
    /// Expand sends neither a key nor a pointer press, so this is how the dialog sees it.
    /// </summary>
    OpenControl
}

public static class ConsentDialogInitialFocusPolicy
{
    public const int MaximumFocusAssertions = 8;
    public static readonly TimeSpan InitialFocusSettlingWindow = TimeSpan.FromMilliseconds(750);
    public static readonly TimeSpan AbsoluteFocusExpiry =
        TimeSpan.FromTicks(InitialFocusSettlingWindow.Ticks * 4);
    public static readonly TimeSpan InitialFocusSafetyExpiry = TimeSpan.FromSeconds(30);

    public static bool ShouldMoveToClose(
        bool opened, bool closing, bool closed, bool canceled, bool userInteracted,
        int focusAssertions, ConsentDialogFocus focus, TimeSpan elapsedSinceOpened,
        bool closeWasFocusedOnce) =>
        opened && !closing && !closed && !canceled && !userInteracted &&
        elapsedSinceOpened >= TimeSpan.Zero &&
        (closeWasFocusedOnce
            ? elapsedSinceOpened < AbsoluteFocusExpiry
            : elapsedSinceOpened < InitialFocusSafetyExpiry) &&
        (focusAssertions == 0 && !closeWasFocusedOnce ||
         elapsedSinceOpened <= InitialFocusSettlingWindow) &&
        focusAssertions < MaximumFocusAssertions &&
        focus != ConsentDialogFocus.Close &&
        focus != ConsentDialogFocus.OpenControl &&
        (focus != ConsentDialogFocus.Footer || !closeWasFocusedOnce);

    public static bool ShouldDetach(
        bool opened, bool closing, bool closed, bool canceled, bool userInteracted,
        int focusAssertions, TimeSpan elapsedSinceOpened, bool closeWasFocusedOnce) =>
        closing || closed || canceled || userInteracted ||
        focusAssertions >= MaximumFocusAssertions ||
        opened && ((closeWasFocusedOnce
                       ? elapsedSinceOpened >= AbsoluteFocusExpiry
                       : elapsedSinceOpened >= InitialFocusSafetyExpiry) ||
                   elapsedSinceOpened > InitialFocusSettlingWindow &&
                   (focusAssertions != 0 || closeWasFocusedOnce));
}
