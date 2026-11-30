namespace PodWin.App;

// Newest request wins; Cancel() invalidates a pending request (navigation, unload, a new operation).
public sealed class FocusRestoration
{
    private int generation;

    public int Begin() => ++generation;

    public void Cancel() => generation++;

    public bool ShouldRestore(int token, bool targetLoaded, bool targetUsable, bool otherDialogOpen) =>
        token == generation && targetLoaded && targetUsable && !otherDialogOpen;
}
