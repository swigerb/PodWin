namespace PodWin.Presentation;

public static class ContainerInspectorLayout
{
    public const double DefaultMinimumViewportHeight = 20;
    public const double LargeTextMinimumViewportHeight = 96;
    public const double NarrowPaneShare = 0.4;

    public static double MinimumNarrowViewportHeight(double textScaleFactor)
    {
        var scale = double.IsFinite(textScaleFactor) ? textScaleFactor : 1;
        return scale > 1 ? LargeTextMinimumViewportHeight : DefaultMinimumViewportHeight;
    }

    public static double NarrowViewportHeight(
        double hostHeight,
        double availableHeight,
        double textScaleFactor)
    {
        var hostShare = Math.Max(0, hostHeight) * NarrowPaneShare;
        var available = Math.Max(0, availableHeight);
        var cap = Math.Min(hostShare, available);
        return Math.Max(MinimumNarrowViewportHeight(textScaleFactor), cap);
    }
}
