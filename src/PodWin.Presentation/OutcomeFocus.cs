namespace PodWin.Presentation;

/// <summary>When focus goes to the Refresh inventory button of a result.</summary>
public static class OutcomeFocus
{
    /// <summary>
    /// A page whose list closed with the focused row moves focus to the button of its result: that button is the only
    /// next step, and focus on the search box above would scroll the result out of view. WinUI moves focus by itself
    /// when the row goes, to the title bar control, to the log button or to nothing, and that says nothing about what the person wants.
    /// Two things do. A key or a click anywhere in the window since the operation began chose another place. So does focus
    /// that is now on something else outside the page: Narrator and Voice Access move focus, and so does a click inside a
    /// popup, and none of them raises a key or a click in the window. A dialog on screen has the focus.
    /// </summary>
    /// <param name="interactionsAtStart">The count of keys and clicks in the window when the operation began.</param>
    /// <param name="interactionsNow">The count when focus is about to move.</param>
    /// <param name="dialogIsOpen">A dialog is on screen, and focus is in it.</param>
    /// <param name="focusIsElsewhere">
    /// Focus is on an element outside the page, other than where WinUI parks it by itself. Focus on nothing,
    /// or inside the page, is not elsewhere.
    /// </param>
    public static bool ShouldMoveToRefresh(
        int interactionsAtStart, int interactionsNow, bool dialogIsOpen, bool focusIsElsewhere) =>
        interactionsNow == interactionsAtStart && !dialogIsOpen && !focusIsElsewhere;
}
