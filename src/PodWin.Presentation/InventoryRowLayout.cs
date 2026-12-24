namespace PodWin.Presentation;

/// <summary>
/// Decides when an inventory list is too narrow for its columns. The columns need more room as text grows, so the rule
/// compares the list's width with the text size, not with the window.
/// </summary>
public static class InventoryRowLayout
{
    // The narrowest list, at 100% text, where every column shows its content without breaking a word.
    public const double ImagesColumnsWidth = 900;
    public const double NetworksColumnsWidth = 760;
    public const double VolumesColumnsWidth = 760;

    // Going back to columns takes a little more room, so a width on the edge can't switch back and forth.
    public const double ReturnMargin = 8;

    public static bool IsStacked(double listWidth, double textScale, double columnsWidth, bool wasStacked)
    {
        if (!double.IsFinite(listWidth) || listWidth <= 0)
            return wasStacked;
        var scale = double.IsFinite(textScale) ? Math.Max(1, textScale) : 1;
        return listWidth < columnsWidth * scale + (wasStacked ? ReturnMargin : 0);
    }

    /// <summary>
    /// Whether a column width that a row reports can become the width of a header column. A row that has not laid out its
    /// columns, because it shows stacked rows or was switched a moment ago, reports no width or an infinite one, and
    /// GridLength refuses the infinite one.
    /// </summary>
    public static bool IsUsableColumnWidth(double width) => double.IsFinite(width) && width > 0;

    /// <summary>
    /// The width that a stacked row is measured with. A list measures a row that it has not realized without any limit, but
    /// only after it measured the row at its own width, and text that has no limit does not wrap: the row would be as high
    /// as one line per cell, and the list would scroll for a row that is shorter than it turns out to be, which can leave a
    /// long name partly below the list. So a measure without a limit is answered as the last measure of the list was, and
    /// only a row that never had one is measured without a limit (<see cref="StackedDesiredWidth"/>).
    /// </summary>
    public static double StackedMeasureWidth(double availableWidth, double? lastListWidth) =>
        !double.IsFinite(availableWidth) && lastListWidth is double last && double.IsFinite(last) && last > 0
            ? last
            : availableWidth;

    /// <summary>
    /// The width that a stacked row reports to its list. It takes the room that it is given. A list measures a row that is
    /// not on screen without any limit, to learn where the row goes before it scrolls there, and a row that answers with
    /// an infinite width breaks that layout: the list fails with an unspecified error, and PodWin closes. Without a limit
    /// the row reports the width that its content needs.
    /// </summary>
    public static double StackedDesiredWidth(double availableWidth, double contentWidth)
    {
        if (double.IsFinite(availableWidth))
            return Math.Max(0, availableWidth);
        return double.IsFinite(contentWidth) ? Math.Max(0, contentWidth) : 0;
    }

    /// <summary>The width shared by every detail's label. Labels never take more than half of the row.</summary>
    public static double LabelWidth(IEnumerable<double> naturalWidths, double rowWidth, double spacing)
    {
        ArgumentNullException.ThrowIfNull(naturalWidths);
        return Math.Min(naturalWidths.DefaultIfEmpty(0).Max(), Math.Max(0, (rowWidth - spacing) / 2));
    }

    /// <summary>
    /// The row to bring back into view after a layout switch changed the row heights. It is the focused row, then the
    /// selected row, then the first row on screen. A row that is off screen never holds the place, because the person
    /// scrolled away from it.
    /// </summary>
    /// <returns>The index to scroll to, or null when the list is at its start and has nothing to bring back.</returns>
    public static int? ScrollAnchor(int? focused, int? selected, int firstVisible, int lastVisible)
    {
        bool OnScreen(int? index) => index is { } value && value >= 0 && value >= firstVisible && value <= lastVisible;
        if (OnScreen(focused))
            return focused;
        if (OnScreen(selected))
            return selected;
        return firstVisible > 0 ? firstVisible : null;
    }
}
