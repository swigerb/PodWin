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

    /// <summary>The width shared by every detail's label. Labels never take more than half of the row.</summary>
    public static double LabelWidth(IEnumerable<double> naturalWidths, double rowWidth, double spacing)
    {
        ArgumentNullException.ThrowIfNull(naturalWidths);
        return Math.Min(naturalWidths.DefaultIfEmpty(0).Max(), Math.Max(0, (rowWidth - spacing) / 2));
    }
}
