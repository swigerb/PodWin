namespace PodWin.Presentation;

public static class ScrollRevealOffset
{
    public static double? Calculate(
        double linkTop,
        double linkBottom,
        double viewportTop,
        double viewportHeight,
        double scrollableHeight)
    {
        var viewportBottom = viewportTop + viewportHeight;
        if (linkTop >= viewportTop && linkBottom <= viewportBottom)
            return null;

        var target = linkBottom > viewportBottom
            ? linkBottom - viewportHeight + 1
            : linkTop;
        return Math.Clamp(target, 0, Math.Max(0, scrollableHeight));
    }

    /// <summary>
    /// The smallest scroll that shows a whole element, or null when the view is already right. An element that is
    /// taller than the viewport starts at its top, so its text is read from the beginning.
    /// </summary>
    public static double? CalculateWhole(
        double top,
        double bottom,
        double viewportTop,
        double viewportHeight,
        double scrollableHeight)
    {
        if (!double.IsFinite(top) || !double.IsFinite(bottom) || !double.IsFinite(viewportTop) ||
            !double.IsFinite(viewportHeight) || !double.IsFinite(scrollableHeight) ||
            viewportHeight <= 0 || bottom <= top)
            return null;

        var target = Math.Clamp(
            FirstRunCardLayout.OffsetToShow(top, bottom, viewportHeight, viewportTop),
            0,
            Math.Max(0, scrollableHeight));
        return Math.Abs(target - viewportTop) < 0.5 ? null : target;
    }
}
