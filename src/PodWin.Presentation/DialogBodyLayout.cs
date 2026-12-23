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

    /// <summary>The height of a one-line dialog title at 100% text. A title grows with the text.</summary>
    public const double FormTitleHeight = 36;

    /// <summary>The least a form body keeps, so that a field and its message always have room, however small the window.</summary>
    public const double MinFormBodyHeight = 160;

    /// <summary>
    /// The tallest body that a form dialog with a title may have in a window of this height. The whole dialog stays inside
    /// the window, so the buttons and the reason that Review is off stay in view, and the fields scroll inside the body.
    /// </summary>
    /// <param name="cap">The height that the form takes in a window with room to spare.</param>
    public static double FormBodyMax(double rootHeight, double textScaleFactor, double cap)
    {
        var scale = Math.Max(1, textScaleFactor);
        var room = rootHeight - WindowMargin - ChromeAllowance(scale) - FormTitleHeight * scale;
        return Math.Min(cap, Math.Max(MinFormBodyHeight, room));
    }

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

}
