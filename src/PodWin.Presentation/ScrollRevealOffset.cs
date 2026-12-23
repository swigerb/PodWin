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
    /// <param name="withTop">
    /// The top of what should be seen with the element, such as the buttons that made a result. It is shown too when
    /// both fit. When they don't, the element comes first and starts at the top of the viewport.
    /// </param>
    public static double? CalculateWhole(
        double top,
        double bottom,
        double viewportTop,
        double viewportHeight,
        double scrollableHeight,
        double? withTop = null)
    {
        if (!double.IsFinite(top) || !double.IsFinite(bottom) || !double.IsFinite(viewportTop) ||
            !double.IsFinite(viewportHeight) || !double.IsFinite(scrollableHeight) ||
            viewportHeight <= 0 || bottom <= top)
            return null;

        double wanted;
        if (withTop is { } above && double.IsFinite(above) && above < top)
            wanted = bottom - above <= viewportHeight
                ? FirstRunCardLayout.OffsetToShow(above, bottom, viewportHeight, viewportTop)
                : top;
        else
            wanted = FirstRunCardLayout.OffsetToShow(top, bottom, viewportHeight, viewportTop);
        var target = Math.Clamp(wanted, 0, Math.Max(0, scrollableHeight));
        return Math.Abs(target - viewportTop) < 0.5 ? null : target;
    }
}
