namespace PodWin.Presentation;

public static class ContainersStaleRevealPolicy
{
    public static double? CalculateTargetOffset(
        double viewportHeight,
        double extentHeight,
        double currentOffset,
        double statusTop,
        double statusHeight,
        double firstRowTop,
        double rowHeight)
    {
        if (!AllFinite(viewportHeight, extentHeight, currentOffset, statusTop,
                statusHeight, firstRowTop, rowHeight) ||
            viewportHeight <= 0 ||
            rowHeight <= 0 ||
            statusHeight <= 0 ||
            rowHeight > viewportHeight)
            return null;

        if (firstRowTop >= 0 && firstRowTop + rowHeight <= viewportHeight)
            return null;

        var scrollable = Math.Max(0, extentHeight - viewportHeight);
        var clampedCurrentOffset = Math.Clamp(currentOffset, 0, scrollable);
        var rowContentTop = firstRowTop + clampedCurrentOffset;
        var statusContentTop = statusTop + clampedCurrentOffset;

        // The lowest valid offset is the first one that brings the whole row into view.
        // If that crosses the warning top, the full row takes priority and the smallest
        // required offset still leaves as much of the warning visible as possible.
        var fullRowTarget = Math.Max(0, rowContentTop + rowHeight - viewportHeight);
        var warningTopLimit = Math.Max(0, statusContentTop);
        var target = fullRowTarget <= warningTopLimit
            ? Math.Clamp(fullRowTarget, 0, warningTopLimit)
            : fullRowTarget;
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
