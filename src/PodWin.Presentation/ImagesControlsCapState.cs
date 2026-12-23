namespace PodWin.Presentation;

public sealed class ImagesControlsCapState
{
    private double appliedTextScaleFactor = double.NaN;

    public bool ShouldRecompute(double newTextScaleFactor) =>
        double.IsNaN(appliedTextScaleFactor) ||
        ImagesVerticalBudget.ShouldRecomputeForScaleChange(
            appliedTextScaleFactor, newTextScaleFactor);

    public double? TryApply(
        double hostHeight, double textScaleFactor, bool rowsStacked = false, ResultSpace? result = null)
    {
        if (!ImagesVerticalBudget.TryControlCap(hostHeight, textScaleFactor, rowsStacked, result, out var cap))
            return null;

        appliedTextScaleFactor = textScaleFactor;
        return cap;
    }
}
