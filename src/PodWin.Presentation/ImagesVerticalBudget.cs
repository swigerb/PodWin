namespace PodWin.Presentation;

public static class ImagesVerticalBudget
{
    public const double ShareOfHost = 0.6;
    public const double HeaderHeight = 40;
    public const double RowHeight = 56;
    public const double StatusHeight = 20;

    public static double ControlCap(double hostHeight, double textScaleFactor)
    {
        if (!double.IsFinite(hostHeight) || hostHeight <= 0)
            return 0;

        var scale = double.IsFinite(textScaleFactor) ? Math.Max(1, textScaleFactor) : 1;
        var listRoom = (HeaderHeight + RowHeight + StatusHeight) * scale;
        return Math.Max(0, Math.Min(hostHeight * ShareOfHost, hostHeight - listRoom));
    }
}
