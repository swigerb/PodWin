namespace PodWin.Presentation;

/// <summary>
/// What a list looked like when a refresh began: its rows, where it was scrolled, and the row that holds the person's place.
/// </summary>
/// <param name="RowKeys">The identity of every row, in the order of the list.</param>
/// <param name="Offset">How far the list was scrolled.</param>
/// <param name="ViewportHeight">The height of the part of the list that is in view.</param>
/// <param name="AnchorTop">
/// Where the row that holds the place starts inside the view. Null when no row holds the place, or when that row was not
/// drawn.
/// </param>
/// <param name="AnchorHeight">The height of that row.</param>
/// <param name="AnchorHadFocus">Whether that row had the keyboard focus.</param>
public sealed record RefreshPlace(
    IReadOnlyList<string> RowKeys,
    double Offset,
    double ViewportHeight,
    double? AnchorTop,
    double AnchorHeight,
    bool AnchorHadFocus)
{
    private const double tolerance = 0.5;

    /// <summary>
    /// Whether the row that holds the place was whole in view. Only such a row has to stay whole: a row that the edge of
    /// the list cut off, or that was out of view, is left as the person had it.
    /// </summary>
    public bool AnchorWasWhollyInView =>
        AnchorTop is double top && AnchorHeight > 0 && ViewportHeight > 0 &&
        top >= -tolerance && top + AnchorHeight <= ViewportHeight + tolerance;
}

/// <summary>What the list looks like when the restore looks at it again.</summary>
/// <param name="RowKeys">The identity of every row, in the order of the list.</param>
/// <param name="Offset">How far the list is scrolled.</param>
/// <param name="ViewportHeight">The height of the part of the list that is in view.</param>
/// <param name="ScrollableHeight">How far the list can be scrolled.</param>
/// <param name="AnchorTop">Where the row that holds the place starts inside the view. Null when it is not drawn.</param>
/// <param name="AnchorHeight">The height of that row.</param>
public sealed record RefreshNow(
    IReadOnlyList<string> RowKeys,
    double Offset,
    double ViewportHeight,
    double ScrollableHeight,
    double? AnchorTop,
    double AnchorHeight);

/// <summary>
/// Keeps a person's place in an inventory list across a refresh. While a page reads, its layout can change for a moment: a
/// line grows, the list gets lower, and the list scrolls to keep the row that holds the focus in view. When the read is
/// over and the layout is back, that row is somewhere else. A refresh that brings the same rows has to leave the list where
/// it was, so the page looks at the list before it reads (<see cref="RefreshPlace"/>) and asks here, when the read is over,
/// where the list belongs (<see cref="Decide"/>).
/// </summary>
/// <remarks>
/// Four rules. Only a refresh that brings the same rows in the same order restores anything: other rows have no place to go
/// back to. The row that holds the place, which is whole in view, stays whole in view. A person who scrolled, clicked or
/// typed in the meantime keeps what they did. The page runs all of it as late work, and nothing runs after the window began
/// to close.
/// </remarks>
public sealed class InventoryRefreshRestore(RefreshPlace before)
{
    /// <summary>Two passes when the read is over, then one correction for each change of the list's height that follows.</summary>
    public const int PassLimit = 6;

    /// <summary>How long after the read a change of the list's height is still corrected.</summary>
    public const double SettleMilliseconds = 1500;

    private const double tolerance = 0.5;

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

    public bool TryStartPass() => passesStarted++ < PassLimit;

    /// <summary>Whether the rows are the same rows in the same order.</summary>
    public static bool SameRows(IReadOnlyList<string> before, IReadOnlyList<string> now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        if (before.Count != now.Count)
            return false;
        for (var index = 0; index < before.Count; index++)
            if (!string.Equals(before[index], now[index], StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>
    /// Whether a change after the read calls for another pass: the list got lower or higher, and the settling time is not
    /// over. A list that only moved is left alone: that is someone scrolling, and the person's own scroll, also through
    /// assistive technology, is not undone. The pass itself decides whether anything has to move.
    /// </summary>
    public bool ShouldCorrect(double elapsedMilliseconds, double lastViewportHeight, double viewportHeight) =>
        !UserInteracted && elapsedMilliseconds >= 0 && elapsedMilliseconds < SettleMilliseconds &&
        Math.Abs(viewportHeight - lastViewportHeight) > tolerance;

    /// <summary>Where the list belongs now, and whether the focus goes back to the row that held it.</summary>
    public InventoryRefreshRestoreDecision Decide(RefreshNow now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (UserInteracted || !SameRows(before.RowKeys, now.RowKeys) || !IsFinite(now))
            return InventoryRefreshRestoreDecision.Skip;

        // The row keeps its distance from the top of the view. Where the heights above it changed, that is not the old offset.
        var anchorContentTop = now.AnchorTop is double top ? now.Offset + top : (double?)null;
        var target = RefreshScrollRestore.CalculateTarget(
            before.Offset, now.ScrollableHeight, before.AnchorTop, anchorContentTop, false) ?? now.Offset;
        if (before.AnchorWasWhollyInView && anchorContentTop is double contentTop)
            target = Math.Clamp(
                KeepWhole(target, contentTop, now.AnchorHeight, now.ViewportHeight), 0, Math.Max(0, now.ScrollableHeight));
        return new(Math.Abs(target - now.Offset) > tolerance ? target : null, before.AnchorHadFocus);
    }

    public static bool ShouldBringSelectionIntoView(bool isLoaded, bool hasSingleSelection) =>
        isLoaded && hasSingleSelection;

    // The least scrolling that shows the row whole. A row that is higher than the view shows its start.
    private static double KeepWhole(double offset, double rowTop, double rowHeight, double viewportHeight)
    {
        if (viewportHeight <= 0 || rowHeight <= 0)
            return offset;
        if (rowHeight >= viewportHeight)
            return rowTop;
        var rowBottom = rowTop + rowHeight;
        return offset + viewportHeight < rowBottom - tolerance ? rowBottom - viewportHeight : offset;
    }

    private static bool IsFinite(RefreshNow now) =>
        double.IsFinite(now.Offset) && double.IsFinite(now.ViewportHeight) && double.IsFinite(now.ScrollableHeight);
}

public readonly record struct InventoryRefreshRestoreDecision(double? Offset, bool RestoreFocus)
{
    public static InventoryRefreshRestoreDecision Skip { get; } = new(null, false);
}
