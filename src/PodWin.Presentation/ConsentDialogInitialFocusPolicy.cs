namespace PodWin.Presentation;

public enum ConsentDialogFocus
{
    None,
    Dialog,
    Content,
    Close,
    Elsewhere
}

public static class ConsentDialogInitialFocusPolicy
{
    public const int MaximumFocusAssertions = 8;

    public static bool ShouldMoveToClose(
        bool opened, bool closing, bool closed, bool canceled, ConsentDialogFocus focus) =>
        opened && !closing && !closed && !canceled && focus != ConsentDialogFocus.Elsewhere;

    public static bool ShouldMoveToClose(
        bool opened, bool closing, bool closed, bool canceled, bool userInteracted,
        int focusAssertions, ConsentDialogFocus focus) =>
        opened && !closing && !closed && !canceled && !userInteracted &&
        focusAssertions < MaximumFocusAssertions &&
        focus != ConsentDialogFocus.Close;
}
