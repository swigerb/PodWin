namespace PodWin.Presentation;

public static class ImagesVerticalBudget
{
    public const double ShareOfHost = 0.6;
    public const double HeaderHeight = 40;
    public const double RowHeight = 56;
    public const double StackedRowHeight = 60;
    public const double RowSpacing = 20;
    public const double MinimumControlsHeight = 48;

    public static double ControlCap(double hostHeight, double textScaleFactor, bool rowsStacked = false)
    {
        return TryControlCap(hostHeight, textScaleFactor, rowsStacked, out var cap) ? cap : 0;
    }

    public static bool TryControlCap(double hostHeight, double textScaleFactor, bool rowsStacked, out double cap)
    {
        if (!double.IsFinite(hostHeight) || hostHeight <= 0)
        {
            cap = 0;
            return false;
        }

        var scale = NormalizeScale(textScaleFactor);
        // Stacked rows are taller, but they have no column header above them.
        var listRoom = ((rowsStacked ? StackedRowHeight : HeaderHeight + RowHeight) + RowSpacing) * scale;
        // On a short page both parts scroll in what is left. Neither may collapse, or its actions can't be reached.
        var floor = Math.Min(MinimumControlsHeight * scale, hostHeight / 2);
        cap = Math.Max(floor, Math.Min(hostHeight * ShareOfHost, hostHeight - listRoom));
        return true;
    }

    public static bool ShouldRecomputeForScaleChange(
        double appliedTextScaleFactor,
        double newTextScaleFactor)
    {
        if (double.IsNaN(appliedTextScaleFactor))
            return true;

        var applied = NormalizeScale(appliedTextScaleFactor);
        var next = NormalizeScale(newTextScaleFactor);
        return Math.Abs(applied - next) > 0.0001;
    }

    private static double NormalizeScale(double textScaleFactor)
    {
        if (!double.IsFinite(textScaleFactor))
            return 1;
        return Math.Max(1, textScaleFactor);
    }
}
