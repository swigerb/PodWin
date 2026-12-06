namespace PodWin.Presentation;

public static class CommandPaletteViewportPolicy
{
    public static double ClampHeightBeforeOrphanedHeader(
        double viewportHeight,
        double headerTop,
        double firstRowTop)
    {
        if (viewportHeight <= 0 || headerTop < 0 || headerTop >= viewportHeight)
            return Math.Max(0, viewportHeight);

        return firstRowTop >= viewportHeight
            ? headerTop
            : viewportHeight;
    }
}
