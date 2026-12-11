namespace PodWin.Presentation;

public static class ContainerLogsExportLayout
{
    public const string WideStateName = "WideContainerLogsExport";
    public const string NarrowStateName = "NarrowContainerLogsExport";

    public static bool UseWideActions(
        double availableWidth,
        double textScaleFactor,
        double wideMinimumWidth)
    {
        if (!double.IsFinite(availableWidth) ||
            availableWidth <= 0 ||
            !double.IsFinite(wideMinimumWidth) ||
            wideMinimumWidth <= 0)
            return false;

        var scale = double.IsFinite(textScaleFactor)
            ? Math.Max(1, textScaleFactor)
            : 1;
        return availableWidth >= wideMinimumWidth * scale;
    }
}
