namespace PodWin.Presentation;

public static class ContainersStaleRevealPolicy
{
    public static double? CalculateTargetOffset(
        double viewportHeight,
        double extentHeight,
        double currentOffset,
        double firstRowTop,
        double rowHeight)
    {
        if (!AllFinite(viewportHeight, extentHeight, currentOffset, firstRowTop, rowHeight) ||
            viewportHeight <= 0 ||
            rowHeight <= 0 ||
            rowHeight > viewportHeight)
            return null;

        if (firstRowTop >= 0 && firstRowTop + rowHeight <= viewportHeight)
            return null;

        var scrollable = Math.Max(0, extentHeight - viewportHeight);
        var clampedCurrentOffset = Math.Clamp(currentOffset, 0, scrollable);
        var rowContentTop = firstRowTop + clampedCurrentOffset;
        var target = firstRowTop < 0
            ? rowContentTop
            : rowContentTop + rowHeight - viewportHeight;
        target = Math.Clamp(target, 0, scrollable);

        return Math.Abs(target - clampedCurrentOffset) < 0.01 ? null : target;
    }

    private static bool AllFinite(params double[] values)
    {
        foreach (var value in values)
            if (!double.IsFinite(value))
                return false;
        return true;
    }
}
