namespace PodWin.Presentation;

public static class UserGuideLayout
{
    public static bool UseCompactLayout(
        double availableWidth,
        double textScaleFactor,
        double compactBelowWidth)
    {
        if (double.IsNaN(availableWidth) || availableWidth <= 0)
            return false;

        var normalizedTextScale = double.IsNaN(textScaleFactor)
            ? 1
            : Math.Max(1, textScaleFactor);
        return normalizedTextScale >= 1.5 || availableWidth < compactBelowWidth;
    }

    public static bool IsSelectedItemFullyVisible(
        bool compactLayout,
        double left,
        double top,
        double right,
        double bottom,
        double viewportWidth,
        double viewportHeight)
    {
        const double tolerance = 0.5;
        return compactLayout
            ? left >= -tolerance && right <= viewportWidth + tolerance
            : top >= -tolerance && bottom <= viewportHeight + tolerance;
    }
}
