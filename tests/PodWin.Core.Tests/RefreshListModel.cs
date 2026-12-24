using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A list of rows of one height in a view, as the inventory lists are. It scrolls the way the app's lists do in the two cases
// that matter after a refresh: the page keeps the row that holds the place whole when the view gets lower, and ScrollIntoView
// shows a row with the least scrolling. Rows that come or go leave the offset where it is, and every row counts as drawn.
internal sealed class RefreshListModel
{
    private readonly List<string> rows;

    public RefreshListModel(IEnumerable<string> rows, double rowHeight, double viewport, double offset, string anchorKey)
    {
        this.rows = [.. rows];
        RowHeight = rowHeight;
        Viewport = viewport;
        Offset = offset;
        AnchorKey = anchorKey;
    }

    public double RowHeight { get; }

    public double Viewport { get; private set; }

    public double Offset { get; set; }

    public string AnchorKey { get; }

    public double ScrollableHeight => Math.Max(0, rows.Count * RowHeight - Viewport);

    public double? AnchorTop => TopOf(AnchorKey);

    public static IEnumerable<string> SmokeRows(int count) =>
        Enumerable.Range(0, count).Select(index => $"smoke-{index:D4}");

    public double? TopOf(string key) => rows.IndexOf(key) is >= 0 and var index ? index * RowHeight - Offset : null;

    public bool IsWhole(string key) => TopOf(key) is double top && top >= 0 && top + RowHeight <= Viewport;

    // A view that gets lower hides the bottom of the row that holds the place, and the page scrolls the least that keeps it whole.
    public void Resize(double height)
    {
        var wasWhole = IsWhole(AnchorKey);
        Viewport = height;
        if (wasWhole && !IsWhole(AnchorKey))
            Offset = Math.Clamp((rows.IndexOf(AnchorKey) + 1) * RowHeight - Viewport, 0, ScrollableHeight);
    }

    public void Insert(int index, string key) => rows.Insert(index, key);

    public void Remove(string key) => rows.Remove(key);

    // ScrollIntoView: the least scrolling that shows the row whole.
    public void ScrollTo(string key)
    {
        var top = rows.IndexOf(key) * RowHeight;
        var target = top < Offset ? top : top + RowHeight > Offset + Viewport ? top + RowHeight - Viewport : Offset;
        Offset = Math.Clamp(target, 0, ScrollableHeight);
    }

    public RefreshPlace Place(bool hadFocus) =>
        new([.. rows], Offset, Viewport, AnchorTop, AnchorTop is null ? 0 : RowHeight, hadFocus);

    public RefreshNow Look() =>
        new([.. rows], Offset, Viewport, ScrollableHeight, AnchorTop, AnchorTop is null ? 0 : RowHeight);

    public void Apply(InventoryRefreshRestoreDecision decision)
    {
        if (decision.Offset is double target)
            Offset = Math.Clamp(target, 0, ScrollableHeight);
    }
}
