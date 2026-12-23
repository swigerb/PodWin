namespace PodWin.Presentation;

public sealed class ImagesControlsCapState
{
    private double appliedTextScaleFactor = double.NaN;

    public bool ShouldRecompute(double newTextScaleFactor) =>
        double.IsNaN(appliedTextScaleFactor) ||
        ImagesVerticalBudget.ShouldRecomputeForScaleChange(
            appliedTextScaleFactor, newTextScaleFactor);

    public double? TryApply(double hostHeight, double textScaleFactor, bool rowsStacked = false)
    {
        if (!ImagesVerticalBudget.TryControlCap(hostHeight, textScaleFactor, rowsStacked, out var cap))
            return null;

        appliedTextScaleFactor = textScaleFactor;
        return cap;
    }
}
