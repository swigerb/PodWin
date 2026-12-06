namespace PodWin.Presentation;

public static class EnvironmentTileLayout
{
    public static bool UseTwoColumns(
        double availableWidth,
        double textScaleFactor,
        double twoColumnMinWidth)
    {
        if (double.IsNaN(availableWidth) || availableWidth <= 0 || availableWidth < twoColumnMinWidth)
            return false;

        var normalizedTextScale = double.IsNaN(textScaleFactor)
            ? 1
            : Math.Max(1, textScaleFactor);
        return normalizedTextScale < 1.5;
    }
}
