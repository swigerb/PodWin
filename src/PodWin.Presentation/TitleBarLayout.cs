namespace PodWin.Presentation;

public static class TitleBarLayout
{
    public const double SearchLabelMinimumWindowWidth = 1140;
    public const double SearchExpandedMinimumWidth = 240;
    public const double SearchExpandedMaximumWidth = 360;
    public const double SearchCompactWidth = 40;

    public static bool ShowsSearchLabel(double windowWidthDip) =>
        double.IsFinite(windowWidthDip) && windowWidthDip >= SearchLabelMinimumWindowWidth;

    public static int MirrorRegionLeft(
        int left,
        int width,
        int contentWidth,
        bool rightToLeft) =>
        rightToLeft ? contentWidth - left - width : left;

    public static (double Left, double Right) CorrectedInsets(
        double leftInsetPixels,
        double rightInsetPixels,
        double rasterizationScale,
        bool rightToLeft)
    {
        if (!double.IsFinite(leftInsetPixels) || leftInsetPixels < 0)
            throw new ArgumentOutOfRangeException(nameof(leftInsetPixels));
        if (!double.IsFinite(rightInsetPixels) || rightInsetPixels < 0)
            throw new ArgumentOutOfRangeException(nameof(rightInsetPixels));
        if (!double.IsFinite(rasterizationScale) || rasterizationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(rasterizationScale));

        var left = leftInsetPixels / rasterizationScale;
        var right = rightInsetPixels / rasterizationScale;
        return rightToLeft ? (right, left) : (left, right);
    }
}
