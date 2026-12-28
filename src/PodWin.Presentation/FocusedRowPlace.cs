namespace PodWin.Presentation;

/// <summary>
/// Where a list scrolls so that the row with the keyboard focus is whole. WinUI brings the control that takes the focus into
/// view, such as the button of a row, and leaves the rest of a tall row cut off by the edge of the list.
/// </summary>
public static class FocusedRowPlace
{
    /// <summary>Whether any part of a row is in the view of its list.</summary>
    public static bool Shows(double viewport, double top, double height) =>
        double.IsFinite(viewport) && double.IsFinite(top) && double.IsFinite(height) &&
        height > 0 && top < viewport && top + height > 0;

    private const double tolerance = 0.5;

    /// <summary>
    /// The offset with the least scrolling that shows the whole row, or null when nothing has to move: the row is whole, or it
    /// is higher than the view, and then the control that has the focus decides what shows.
    /// </summary>
    /// <param name="offset">How far the list is scrolled.</param>
    /// <param name="viewportHeight">The height of the part of the list that is in view.</param>
    /// <param name="scrollableHeight">How far the list can be scrolled.</param>
    /// <param name="rowTop">Where the row starts inside the view.</param>
    /// <param name="rowHeight">The height of the row.</param>
    public static double? OffsetFor(
        double offset, double viewportHeight, double scrollableHeight, double rowTop, double rowHeight)
    {
        if (!double.IsFinite(offset) || !double.IsFinite(rowTop) || !double.IsFinite(scrollableHeight) ||
            !(viewportHeight > 0) || !(rowHeight > 0) || rowHeight > viewportHeight + tolerance)
            return null;
        var change = rowTop < -tolerance ? rowTop
            : rowTop + rowHeight > viewportHeight + tolerance ? rowTop + rowHeight - viewportHeight
            : 0;
        var target = Math.Clamp(offset + change, 0, Math.Max(0, scrollableHeight));
        return Math.Abs(target - offset) > tolerance ? target : null;
    }
}
