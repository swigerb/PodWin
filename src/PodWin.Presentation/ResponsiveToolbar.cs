namespace PodWin.Presentation;

public static class ResponsiveToolbar
{
    public const double MinListHeight = 96;
    public const double MinEmptyStateHeight = 32;

    public static double CalculateMinimumContentHeight(
        double statusHeight,
        double rowSpacing,
        bool isEmptyState)
    {
        var status = double.IsFinite(statusHeight) ? Math.Max(0, statusHeight) : 0;
        var spacing = double.IsFinite(rowSpacing) ? Math.Max(0, rowSpacing) : 0;
        var pageHeight = isEmptyState ? MinEmptyStateHeight : MinListHeight;

        return status + (2 * spacing) + pageHeight;
    }

    public static double CalculateMaxHeight(
        double hostHeight,
        double naturalHeight,
        double minimumContentHeight)
    {
        var host = double.IsFinite(hostHeight) ? Math.Max(0, hostHeight) : 0;
        var natural = double.IsFinite(naturalHeight) ? Math.Max(0, naturalHeight) : 0;
        var minimum = double.IsFinite(minimumContentHeight) ?
            Math.Max(0, minimumContentHeight) : 0;

        if (host - minimum >= natural)
            return double.PositiveInfinity;

        return Math.Max(0, host - minimum);
    }
}
