namespace PodWin.Presentation;

public static class RefreshScrollRestore
{
    public static double? CalculateTarget(
        double originalOffset,
        double scrollableHeight,
        double? anchorViewportTop,
        double? anchorContentTop,
        bool userInteracted)
    {
        if (userInteracted)
            return null;

        var maximum = Math.Max(0, scrollableHeight);
        var target = anchorViewportTop is double relative && anchorContentTop is double absolute
            ? absolute - relative
            : originalOffset;
        return Math.Clamp(target, 0, maximum);
    }
}
