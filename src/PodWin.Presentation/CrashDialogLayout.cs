namespace PodWin.Presentation;

public readonly record struct CrashDialogMetrics(
    double Scale,
    int Margin,
    int IconSize,
    int IconGap,
    int ButtonGap,
    int PreferredClientWidth);

public readonly record struct CrashDialogArea(
    int Width,
    int Height);

public static class CrashDialogLayout
{
    private const double baseDpi = 96;
    private const int basePreferredWidth = 640;
    private const int baseMargin = 16;
    private const int baseIconSize = 32;
    private const int baseIconGap = 16;
    private const int baseButtonGap = 8;
    private const int baseButtonPaddingWidth = 24;
    private const int baseButtonPaddingHeight = 12;

    public static CrashDialogMetrics Metrics(uint dpi, double textScale)
    {
        var scale = NormalizeScale(Math.Max(96, dpi) / baseDpi, textScale);
        return new(
            scale,
            Scale(baseMargin, scale),
            Scale(baseIconSize, scale),
            Scale(baseIconGap, scale),
            Scale(baseButtonGap, scale),
            Scale(basePreferredWidth, scale));
    }

    public static int ButtonWidth(
        int measuredTextWidth,
        int minimumWidth,
        uint dpi,
        double textScale) =>
        Math.Max(
            Math.Max(1, minimumWidth),
            Math.Max(1, measuredTextWidth) +
            Scale(baseButtonPaddingWidth, NormalizeScale(Math.Max(96, dpi) / baseDpi, textScale)));

    public static int ButtonHeight(
        int measuredTextHeight,
        int minimumHeight,
        uint dpi,
        double textScale) =>
        Math.Max(
            Math.Max(1, minimumHeight),
            Math.Max(1, measuredTextHeight) +
            Scale(baseButtonPaddingHeight, NormalizeScale(Math.Max(96, dpi) / baseDpi, textScale)));

    public static CrashDialogArea FitClientArea(
        int preferredWidth,
        int preferredHeight,
        int workWidth,
        int workHeight,
        int chromeWidth,
        int chromeHeight)
    {
        var maximumWidth = Math.Max(1, workWidth - Math.Max(0, chromeWidth));
        var maximumHeight = Math.Max(1, workHeight - Math.Max(0, chromeHeight));
        return new(
            Math.Min(Math.Max(1, preferredWidth), maximumWidth),
            Math.Min(Math.Max(1, preferredHeight), maximumHeight));
    }

    internal static double NormalizeScale(double dpiScale, double textScale) =>
        Math.Clamp(dpiScale, 1, 4) * Math.Clamp(textScale, 1, 4);

    private static int Scale(int value, double scale) =>
        Math.Max(1, (int)Math.Ceiling(value * scale));
}
