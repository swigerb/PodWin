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
        FocusedElementKind currentFocusKind,
        bool currentFocusLoaded,
        bool currentFocusAttachedToRoot,
        bool currentFocusUsable,
        bool currentFocusIsTarget,
        bool currentFocusIsParked = false) =>
        targetLoaded &&
        targetUsable &&
        !otherDialogOpen &&
        (!IsCurrentFocusValid(
             currentFocusKind,
             currentFocusLoaded,
             currentFocusAttachedToRoot,
             currentFocusUsable) ||
         currentFocusIsTarget ||
         currentFocusIsParked);

    public static bool ShouldHandoffBeforeDialog(
        bool targetLoaded,
        bool targetAttachedToRoot,
        bool targetUsable) =>
        targetLoaded && targetAttachedToRoot && targetUsable;

    public static bool IsCurrentFocusValid(
        FocusedElementKind kind,
        bool loaded,
        bool attachedToRoot,
        bool usable) =>
        kind switch
        {
            FocusedElementKind.None => false,
            FocusedElementKind.Control => loaded && attachedToRoot && usable,
            FocusedElementKind.FrameworkElement => loaded && attachedToRoot,
            _ => true,
        };
}

public enum FocusedElementKind
{
    None,
    Control,
    FrameworkElement,
    Other,
}
