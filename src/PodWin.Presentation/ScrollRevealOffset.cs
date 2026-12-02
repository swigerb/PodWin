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
}
