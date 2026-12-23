namespace PodWin.Presentation;

/// <summary>
/// Keeps the row that holds a person's place in view when the container list gets lower. At a small window the selection
/// area opens under the list and takes most of its height, but the list keeps its scroll offset, so the row that was just
/// selected, and has the focus, slides below the visible part.
/// </summary>
public static class ContainerListPlace
{
    // A change of this many DIP or less is rounding, not a list that got lower.
    private const double roundingTolerance = 0.5;

    /// <summary>
    /// Whether the row that holds the place has to be scrolled back into view after the list changed its height.
    /// </summary>
    /// <param name="heightBefore">The height of the list when the selection changed.</param>
    /// <param name="heightAfter">The height of the list now.</param>
    /// <param name="selectedRows">How many rows are selected.</param>
    /// <param name="focusedRowIsSelected">Whether the focus is on a row that is selected.</param>
    /// <param name="anchorWasWhollyVisible">
    /// Whether the row that holds the place was wholly in view when the selection changed. That row is the one selected
    /// row or, among several, the selected row that has the focus.
    /// </param>
    /// <param name="anchorIsWhollyVisible">Whether that row is wholly in view now.</param>
    public static bool ShouldBringBack(
        double heightBefore,
        double heightAfter,
        int selectedRows,
        bool focusedRowIsSelected,
        bool anchorWasWhollyVisible,
        bool anchorIsWhollyVisible)
    {
        if (!double.IsFinite(heightBefore) || !double.IsFinite(heightAfter) || heightBefore <= 0 || heightAfter <= 0)
            return false;
        // Only a list that got lower pushes a row out of view.
        if (heightAfter >= heightBefore - roundingTolerance)
            return false;
        // With several rows selected, only the one that has the focus holds the place.
        var hasAnchor = selectedRows == 1 || (selectedRows > 1 && focusedRowIsSelected);
        // A row that the person had scrolled away from never held the place, and a row that is still whole stays where it is.
        return hasAnchor && anchorWasWhollyVisible && !anchorIsWhollyVisible;
    }
}
