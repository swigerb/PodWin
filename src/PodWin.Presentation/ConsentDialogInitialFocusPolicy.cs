namespace PodWin.Presentation;

public enum ConsentDialogFocus
{
    None,
    Dialog,
    Content,
    Elsewhere
}

public static class ConsentDialogInitialFocusPolicy
{
    public static bool ShouldMoveToClose(
        bool opened, bool closing, bool closed, bool canceled, ConsentDialogFocus focus) =>
        opened && !closing && !closed && !canceled && focus != ConsentDialogFocus.Elsewhere;
}
