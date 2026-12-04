namespace PodWin.Presentation;

public sealed class InventoryRefreshRestore
{
    public const int PassCount = 2;

    private int passesStarted;

    public bool UserInteracted { get; private set; }

    public void MarkUserInteraction()
    {
        UserInteracted = true;
    }

    public void ObserveViewChange(bool isIntermediate)
    {
        if (isIntermediate)
            MarkUserInteraction();
    }

    public bool TryStartPass() => passesStarted++ < PassCount;

    public InventoryRefreshRestoreDecision Decide(
        double originalOffset,
        double scrollableHeight,
        double? anchorViewportTop,
        double? anchorContentTop,
        bool hasAnchor,
        bool isAnchorRealized)
    {
        if (UserInteracted)
            return InventoryRefreshRestoreDecision.Skip;

        return new(
            RefreshScrollRestore.CalculateTarget(
                originalOffset,
                scrollableHeight,
                anchorViewportTop,
                anchorContentTop,
                false),
            hasAnchor && !isAnchorRealized,
            hasAnchor);
    }

    public static bool ShouldBringSelectionIntoView(bool isLoaded, bool hasSingleSelection) =>
        isLoaded && hasSingleSelection;
}

public readonly record struct InventoryRefreshRestoreDecision(
    double? Offset,
    bool BringAnchorIntoView,
    bool RestoreFocus)
{
    public static InventoryRefreshRestoreDecision Skip { get; } = new(null, false, false);
}
