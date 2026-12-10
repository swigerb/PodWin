namespace PodWin.Presentation;

public readonly record struct ContainersHeightBudget(
    double ContentHeight,
    double ListFloor,
    double SelectionViewportMaxHeight,
    bool NeedsPageScroll);

public static class ContainersHeightBudgetCalculator
{
    private const double maximumLayoutHeight = 1_000_000;

    public static ContainersHeightBudget Calculate(
        double viewportHeight,
        double controlsHeight,
        double statusHeight,
        double pageRowSpacing,
        double inventoryHeaderHeight,
        double realizedRowHeight,
        double rowMinimumHeight,
        double textScaleFactor,
        double contentRowSpacing,
        double actualContentHeight,
        double selectionBarHeight,
        double selectionStackSpacing,
        double selectionHeadingHeight,
        double selectionPaneChrome,
        bool listVisible,
        bool hasSelection,
        bool hasSingleSelection,
        bool wide)
    {
        var viewport = FiniteNonNegative(viewportHeight);
        var controls = FiniteNonNegative(controlsHeight);
        var status = FiniteNonNegative(statusHeight);
        var pageSpacing = FiniteNonNegative(pageRowSpacing);
        var scale = Math.Max(1, FiniteNonNegative(textScaleFactor));
        var header = FiniteNonNegative(inventoryHeaderHeight);
        var measuredRow = FiniteNonNegative(realizedRowHeight);
        var row = measuredRow > 0
            ? measuredRow
            : SafeMultiply(FiniteNonNegative(rowMinimumHeight), scale);
        var listFloor = listVisible
            ? SafeAdd(header, row)
            : ResponsiveToolbar.MinEmptyStateHeight;

        var selectionBar = FiniteNonNegative(selectionBarHeight);
        var stackSpacing = FiniteNonNegative(selectionStackSpacing);
        var selectionHeading = FiniteNonNegative(selectionHeadingHeight);
        var chrome = FiniteNonNegative(selectionPaneChrome);
        var inspectorFloor = hasSelection && hasSingleSelection
            ? ContainerInspectorLayout.MinimumNarrowViewportHeight(scale)
            : 0;
        var selectionSpacing = hasSelection
            ? SafeMultiply(wide && hasSingleSelection ? 2 : 1, stackSpacing)
            : 0;
        var selectionHeadingFloor = wide && hasSelection && hasSingleSelection
            ? selectionHeading
            : 0;
        var selectionViewportFloor = hasSelection
            ? SafeAdd(
                SafeAdd(selectionBar, inspectorFloor),
                SafeAdd(selectionSpacing, selectionHeadingFloor))
            : 0;
        var selectionPaneFloor = hasSelection ? SafeAdd(chrome, selectionViewportFloor) : 0;
        var contentSpacing = FiniteNonNegative(contentRowSpacing);
        var contentFloor = wide
            ? Math.Max(listFloor, selectionPaneFloor)
            : SafeAdd(listFloor, hasSelection ? SafeAdd(contentSpacing, selectionPaneFloor) : 0);
        var pageFloor = SafeAdd(
            SafeAdd(controls, SafeMultiply(2, pageSpacing)),
            SafeAdd(status, contentFloor));
        var contentHeight = Math.Max(viewport, pageFloor);
        var contentHeightAvailable = Math.Max(
            contentFloor,
            contentHeight - controls - (2 * pageSpacing) - status);
        var measuredContentHeight = FiniteNonNegative(actualContentHeight);

        var selectionViewportMaxHeight = 0d;
        if (hasSelection)
        {
            var room = wide
                ? measuredContentHeight - chrome
                : contentHeightAvailable - listFloor - contentSpacing - chrome;
            var desired = wide
                ? room
                : Math.Min(contentHeightAvailable * ContainerInspectorLayout.NarrowPaneShare, room);
            selectionViewportMaxHeight = Math.Max(selectionViewportFloor, FiniteNonNegative(desired));
        }

        return new(
            contentHeight,
            listFloor,
            selectionViewportMaxHeight,
            contentHeight > viewport);
    }

    private static double FiniteNonNegative(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, maximumLayoutHeight) : 0;

    private static double SafeAdd(double left, double right)
    {
        var result = left + right;
        return double.IsFinite(result) ? Math.Min(result, maximumLayoutHeight) : maximumLayoutHeight;
    }

    private static double SafeMultiply(double left, double right)
    {
        var result = left * right;
        return double.IsFinite(result) ? Math.Min(result, maximumLayoutHeight) : maximumLayoutHeight;
    }
}
