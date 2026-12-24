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
/// <param name="HasAnchor">
/// Whether a row holds the place. The focus goes back to that row when it ended up on the list itself or on a row that is not
/// selected, whether or not the row had the focus before the read.
/// </param>
public sealed record RefreshPlace(
    IReadOnlyList<string> RowKeys,
    double Offset,
    double ViewportHeight,
    double? AnchorTop,
    double AnchorHeight,
    bool HasAnchor)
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
/// What a refresh that brings other rows does to the place of a list. Each page says it, and there is no default: the right
/// answer depends on what else the page does to its list after a read. The values start at one, so that a policy that was
/// never chosen (<c>default</c>) is refused.
/// </summary>
public enum RefreshRowsPolicy
{
    /// <summary>
    /// The place is restored only when the refresh brings the same rows in the same order. A page that scrolls to a row of
    /// its own after a read uses this: Create on Volumes and Networks scrolls to the new row, and a restore must never pull
    /// the list back from it. Images use it too.
    /// </summary>
    SameRowsOnly = 1,

    /// <summary>
    /// The place is restored also when the refresh added or removed rows. The row that holds the place keeps its distance
    /// from the top of the view, and when that row is gone the list keeps its offset, as far as its end. Containers keep
    /// their place this way, as they did before the shared keeper.
    /// </summary>
    AlsoWhenRowsChange = 2,
}

/// <summary>
/// Keeps a person's place in an inventory list across a refresh. While a page reads, its layout can change for a moment: a
/// line grows, the list gets lower, and the list scrolls to keep the row that holds the focus in view. When the read is
/// over and the layout is back, that row is somewhere else. A refresh has to leave the list where it was, so the page looks
/// at the list before it reads (<see cref="RefreshPlace"/>) and asks here, when the read is over, where the list belongs
/// (<see cref="Decide"/>).
/// </summary>
/// <remarks>
/// Four rules. A refresh that brings other rows restores the place only where the page says so
/// (<see cref="RefreshRowsPolicy"/>). The row that holds the place, which is whole in view, stays whole in view. A person who
/// scrolled, clicked or typed in the meantime keeps what they did. The page runs all of it as late work, and nothing runs
/// after the window began to close.
/// </remarks>
public sealed class InventoryRefreshRestore
{
    /// <summary>Two passes when the read is over, then one correction for each change of the list's height that follows.</summary>
    public const int PassLimit = 6;

    /// <summary>How long after the read a change of the list's height is still corrected.</summary>
    public const double SettleMilliseconds = 1500;

    private const double tolerance = 0.5;

    private readonly RefreshPlace before;
    private readonly RefreshRowsPolicy rows;
    private int passesStarted;
    private double lastViewportHeight;
    private double lastFoundOffset;
    private double lastLeftOffset;
    private bool listChangedHeight;

    /// <param name="before">What the list looked like when the refresh began.</param>
    /// <param name="rows">What a refresh that brings other rows does. The page chooses it, and nothing stands in for it.</param>
    public InventoryRefreshRestore(RefreshPlace before, RefreshRowsPolicy rows)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (!Enum.IsDefined(rows))
            throw new ArgumentOutOfRangeException(
                nameof(rows), rows, "A page chooses what a refresh that brings other rows does.");
        this.before = before;
        this.rows = rows;
    }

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

    /// <summary>
    /// The row that holds the person's place when a refresh begins: the row that has the focus, because that is where the person
    /// is working, and else the first row that is selected. One row with the focus is not the place: a row that is out of view
    /// and not selected, where a scroll left the focus. Then the selection holds the place, and the focus goes back to it. Where
    /// nothing is selected, as on Networks, whose rows can't be, the row that has the focus is the place wherever it is. With
    /// several rows selected and the focus on a button such as Refresh, the first of them is the place. (The selection area of
    /// Containers asks for exactly one row instead, <see cref="ContainerListPlace.ChooseAnchor{T}"/>, because it brings back a
    /// row that a click just selected.)
    /// </summary>
    /// <param name="rowHoldingFocus">The row whose container, or an element in it, has the focus. Null when none has.</param>
    /// <param name="focusShows">Whether a part of that row is in view (<see cref="Shows"/>).</param>
    /// <param name="selectedRows">The rows that are selected, in the order of the selection.</param>
    public static T? ChooseAnchor<T>(T? rowHoldingFocus, bool focusShows, IReadOnlyList<T> selectedRows) where T : class
    {
        ArgumentNullException.ThrowIfNull(selectedRows);
        if (rowHoldingFocus is not null &&
            (focusShows || selectedRows.Count == 0 || selectedRows.Any(row => ReferenceEquals(row, rowHoldingFocus))))
            return rowHoldingFocus;
        return selectedRows.Count > 0 ? selectedRows[0] : null;
    }

    /// <summary>Whether a part of a row is in view. A row that is not drawn has no top.</summary>
    public static bool Shows(double? top, double height, double viewportHeight) =>
        top is double start && start < viewportHeight - tolerance && start + height > tolerance;

    /// <summary>
    /// What a pass saw and did: the height of the list, the offset where it found the list, and the offset where it left it
    /// (the same one when it moved nothing). The offset where it found the list counts too, because the change that the pass
    /// asked for is applied a little later. A later change of the view is judged against these (<see cref="ObserveView"/>).
    /// </summary>
    public void RememberPass(double viewportHeight, double foundOffset, double leftOffset)
    {
        lastViewportHeight = viewportHeight;
        lastFoundOffset = foundOffset;
        lastLeftOffset = leftOffset;
        listChangedHeight = false;
    }

    /// <summary>
    /// The view after the passes. A list that got lower or higher moves by itself, and a pass corrects that. A list that is as
    /// high as the last pass saw it, and whose offset is neither where that pass found it nor where it left it, was scrolled by
    /// someone: nothing in the page does that, and a screen reader's scroll through UI Automation is one. It is the person's,
    /// like a click or a key, so no later pass puts the list back against it. Once the list changed its height, the offsets
    /// before the next pass are not judged: a scroll that the page made for the lower list can be reported when the list is
    /// high again.
    /// </summary>
    public void ObserveView(double viewportHeight, double offset)
    {
        if (UserInteracted || !double.IsFinite(viewportHeight) || !double.IsFinite(offset))
            return;
        if (Math.Abs(viewportHeight - lastViewportHeight) > tolerance)
            listChangedHeight = true;
        else if (!listChangedHeight && !IsWhereAPassPutIt(offset))
            MarkUserInteraction();
    }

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
    /// Whether a change after the read calls for another pass: the list got lower or higher since the last pass, and the
    /// settling time is not over. A list that only moved is left alone: that is someone scrolling, and the person's own
    /// scroll, also through assistive technology, is not undone (<see cref="ObserveView"/>). The pass itself decides whether
    /// anything has to move.
    /// </summary>
    public bool ShouldCorrect(double elapsedMilliseconds, double viewportHeight) =>
        !UserInteracted && elapsedMilliseconds >= 0 && elapsedMilliseconds < SettleMilliseconds &&
        (listChangedHeight || Math.Abs(viewportHeight - lastViewportHeight) > tolerance);

    /// <summary>Where the list belongs now, and whether the focus goes back to the row that holds the place.</summary>
    public InventoryRefreshRestoreDecision Decide(RefreshNow now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (UserInteracted || !IsFinite(now) || !RowsAllowRestore(now))
            return InventoryRefreshRestoreDecision.Skip;

        // The row keeps its distance from the top of the view. Where the heights above it changed, that is not the old offset.
        // A row that is gone, or not drawn, leaves the old offset, as far as the end of the list.
        var anchorContentTop = now.AnchorTop is double top ? now.Offset + top : (double?)null;
        var target = RefreshScrollRestore.CalculateTarget(
            before.Offset, now.ScrollableHeight, before.AnchorTop, anchorContentTop, false) ?? now.Offset;
        if (before.AnchorWasWhollyInView && anchorContentTop is double contentTop)
            target = Math.Clamp(
                KeepWhole(target, contentTop, now.AnchorHeight, now.ViewportHeight), 0, Math.Max(0, now.ScrollableHeight));
        return new(Math.Abs(target - now.Offset) > tolerance ? target : null, before.HasAnchor);
    }

    public static bool ShouldBringSelectionIntoView(bool isLoaded, bool hasSingleSelection) =>
        isLoaded && hasSingleSelection;

    // Whether the place that was taken in the rows before the read may be put back in the rows now. A value that is not a
    // policy leaves the list alone.
    private bool RowsAllowRestore(RefreshNow now) => rows switch
    {
        RefreshRowsPolicy.SameRowsOnly => SameRows(before.RowKeys, now.RowKeys),
        RefreshRowsPolicy.AlsoWhenRowsChange => true,
        _ => false,
    };

    private bool IsWhereAPassPutIt(double offset) =>
        Math.Abs(offset - lastFoundOffset) <= tolerance || Math.Abs(offset - lastLeftOffset) <= tolerance;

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
