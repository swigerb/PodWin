namespace PodWin.Presentation;

/// <summary>
/// Keeps the row that holds a person's place in view when the container list gets lower. At a small window the selection
/// area opens under the list and takes most of its height, but the list keeps its scroll offset, so the row that was just
/// clicked slides below the visible part.
/// </summary>
public static class ContainerListPlace
{
    // A change of this many DIP or less is rounding, not a list that got lower.
    private const double roundingTolerance = 0.5;

    /// <summary>
    /// The row that holds the person's place: the row that has the focus, selected or not, because that is where the person
    /// is working. A click that deselects a row leaves the focus on it, and then the row that stays selected is not the one.
    /// Only when no row has the focus is the one selected row the place. With several rows selected and no focus on a row,
    /// no row holds it.
    /// </summary>
    /// <param name="rowHoldingFocus">The row whose container, or an element in it, has the focus. Null when none has.</param>
    /// <param name="selectedRows">The rows that are selected.</param>
    public static T? ChooseAnchor<T>(T? rowHoldingFocus, IReadOnlyList<T> selectedRows) where T : class
    {
        ArgumentNullException.ThrowIfNull(selectedRows);
        return rowHoldingFocus ?? (selectedRows.Count == 1 ? selectedRows[0] : null);
    }

    /// <summary>
    /// Whether the row that holds the place has to be scrolled back into view after the list changed its height.
    /// </summary>
    /// <param name="heightBefore">The height of the list when the selection changed.</param>
    /// <param name="heightAfter">The height of the list now.</param>
    /// <param name="anchorWasWhollyVisible">
    /// Whether the row that holds the place (<see cref="ChooseAnchor{T}"/>) was wholly in view when the selection changed.
    /// </param>
    /// <param name="anchorIsWhollyVisible">Whether that row is wholly in view now.</param>
    public static bool ShouldBringBack(
        double heightBefore,
        double heightAfter,
        bool anchorWasWhollyVisible,
        bool anchorIsWhollyVisible)
    {
        if (!double.IsFinite(heightBefore) || !double.IsFinite(heightAfter) || heightBefore <= 0 || heightAfter <= 0)
            return false;
        // Only a list that got lower pushes a row out of view.
        if (heightAfter >= heightBefore - roundingTolerance)
            return false;
        // A row that the person had scrolled away from never held the place, and a row that is still whole stays where it is.
        return anchorWasWhollyVisible && !anchorIsWhollyVisible;
    }
}
