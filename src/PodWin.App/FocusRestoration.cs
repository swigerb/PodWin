namespace PodWin.App;

// Newest request wins; Cancel() invalidates a pending request (navigation, unload, a new operation).
public sealed class FocusRestoration
{
    private int generation;

    public int Begin() => ++generation;

    public void Cancel() => generation++;

    public bool ShouldRestore(int token, bool targetLoaded, bool targetUsable, bool otherDialogOpen) =>
        token == generation && targetLoaded && targetUsable && !otherDialogOpen;

    public static bool ShouldRestoreAfterDialog(
        bool targetLoaded,
        bool targetUsable,
        bool otherDialogOpen,
        bool currentFocusExists,
        bool currentFocusLoaded,
        bool currentFocusAttachedToRoot,
        bool currentFocusUsable,
        bool currentFocusIsTarget) =>
        targetLoaded &&
        targetUsable &&
        !otherDialogOpen &&
        (!currentFocusExists ||
         !currentFocusLoaded ||
         !currentFocusAttachedToRoot ||
         !currentFocusUsable ||
         currentFocusIsTarget);
}
