namespace PodWin.Presentation;

public static class TitleBarLayout
{
    public const double SearchLabelMinimumWindowWidth = 1140;
    public const double SearchExpandedMinimumWidth = 240;
    public const double SearchExpandedMaximumWidth = 360;
    public const double SearchCompactWidth = 40;
    public const double SessionStatusMaximumWidth = 280;
    public const double SessionStatusChromeWidth = 60;

    public static bool ShowsSearchLabel(double windowWidthDip, double textScaleFactor)
    {
        var scale = double.IsFinite(textScaleFactor)
            ? Math.Clamp(textScaleFactor, 1, 2)
            : 1;
        return double.IsFinite(windowWidthDip) &&
            windowWidthDip >= SearchLabelMinimumWindowWidth * scale;
    }

    public static (double ButtonMaxWidth, double TextMaxWidth) SessionStatusWidths(
        double windowWidthDip,
        double textScaleFactor)
    {
        var scale = double.IsFinite(textScaleFactor)
            ? Math.Clamp(textScaleFactor, 1, 2)
            : 1;
        var availableButtonWidth = double.IsFinite(windowWidthDip) && windowWidthDip > 0
            ? Math.Max(SessionStatusMaximumWidth, windowWidthDip * 0.35)
            : SessionStatusMaximumWidth;
        var buttonMaxWidth = Math.Min(SessionStatusMaximumWidth * scale, availableButtonWidth);
        return (buttonMaxWidth, buttonMaxWidth - SessionStatusChromeWidth);
    }

    public static (int Left, int Right) MirrorRegionEdges(
        int left,
        int right,
        int contentWidth,
        bool rightToLeft)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(contentWidth);
        if (left < 0 || right < left || right > contentWidth)
            throw new ArgumentOutOfRangeException(nameof(right));

        return rightToLeft
            ? (contentWidth - right, contentWidth - left)
            : (left, right);
    }

    public static (double Width, double Height) ClippedElementSize(
        double actualWidth,
        double actualHeight,
        double layoutSlotWidth,
        double layoutSlotHeight)
    {
        if (!double.IsFinite(actualWidth) || actualWidth < 0)
            throw new ArgumentOutOfRangeException(nameof(actualWidth));
        if (!double.IsFinite(actualHeight) || actualHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(actualHeight));
        if (!double.IsFinite(layoutSlotWidth) || layoutSlotWidth < 0)
            throw new ArgumentOutOfRangeException(nameof(layoutSlotWidth));
        if (!double.IsFinite(layoutSlotHeight) || layoutSlotHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(layoutSlotHeight));

        return (
            Math.Min(actualWidth, layoutSlotWidth),
            Math.Min(actualHeight, layoutSlotHeight));
    }

    public static (int Left, int Top, int Width, int Height) PassthroughRegion(
        double firstX,
        double firstY,
        double secondX,
        double secondY,
        double rasterizationScale,
        int contentWidth,
        int contentHeight,
        bool rightToLeft)
    {
        if (!double.IsFinite(firstX) || !double.IsFinite(firstY) ||
            !double.IsFinite(secondX) || !double.IsFinite(secondY) ||
            !double.IsFinite(rasterizationScale) || rasterizationScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rasterizationScale));
        }
        if (contentWidth <= 0 || contentHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(contentWidth));

        var left = Math.Clamp(
            (int)Math.Floor(Math.Min(firstX, secondX) * rasterizationScale),
            0,
            contentWidth);
        var top = Math.Clamp(
            (int)Math.Floor(Math.Min(firstY, secondY) * rasterizationScale),
            0,
            contentHeight);
        var right = Math.Clamp(
            (int)Math.Ceiling(Math.Max(firstX, secondX) * rasterizationScale),
            0,
            contentWidth);
        var bottom = Math.Clamp(
            (int)Math.Ceiling(Math.Max(firstY, secondY) * rasterizationScale),
            0,
            contentHeight);
        var mirroredEdges = MirrorRegionEdges(left, right, contentWidth, rightToLeft);
        return (
            mirroredEdges.Left,
            top,
            Math.Max(0, mirroredEdges.Right - mirroredEdges.Left),
            Math.Max(0, bottom - top));
    }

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
