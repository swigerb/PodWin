namespace PodWin.Presentation;

public static class DialogBodyLayout
{
    public const double MinBodyHeight = 640;
    public const double MaxBodyHeight = 820;
    public const double ChromeHeight = 176;
    public const double ChromeTextScaleGrowth = 44;
    public const double WindowMargin = 32;

    public static double ChromeAllowance(double textScaleFactor) =>
        ChromeHeight + (Math.Max(1, textScaleFactor) - 1) * ChromeTextScaleGrowth;

    public static (double Min, double Max) Bounds(double rootHeight, double textScaleFactor)
    {
        var max = Math.Min(
            MaxBodyHeight,
            Math.Max(0, rootHeight - WindowMargin - ChromeAllowance(textScaleFactor)));
        return (Math.Min(MinBodyHeight, max), max);
    }

    public static (double Min, double Max) Clamp(
        double allowance,
        double rootHeight,
        double textScaleFactor)
    {
        var (min, max) = Bounds(rootHeight, textScaleFactor);
        max = Math.Min(max, Math.Max(0, allowance));
        return (Math.Min(min, max), max);
    }

    /// <summary>
    /// The body of a dialog that has a bound of its own, inside a window and inside the template of a content dialog. It is never
    /// taller than the window leaves room for, than its own bound, or than what the template leaves after its title and buttons.
    /// A dialog that keeps its height while a list changes gets that height as its least too, so it does not jump.
    /// </summary>
    public static (double Min, double Max) Fit(
        double rootHeight, double textScaleFactor, double allowance, double templateMaxHeight, bool keepsHeight)
    {
        var (_, bounds) = Bounds(rootHeight, textScaleFactor);
        var max = Math.Max(0, Math.Min(Math.Min(bounds, allowance), templateMaxHeight - ChromeAllowance(textScaleFactor)));
        return (keepsHeight ? max : 0, max);
    }

}
