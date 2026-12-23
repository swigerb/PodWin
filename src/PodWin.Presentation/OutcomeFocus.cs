namespace PodWin.Presentation;

/// <summary>When focus goes to the Refresh inventory button of a result.</summary>
public static class OutcomeFocus
{
    /// <summary>
    /// A page whose list closed with the focused row moves focus to the button of its result: that button is the only
    /// next step, and focus on the search box above would scroll the result out of view. WinUI has moved focus by itself
    /// when the row went, to the title bar, to the navigation pane or nowhere, so where focus is says nothing about what
    /// the person wants. Only what the person did does: a key or a click anywhere in the window since the operation began
    /// chose another place, and a dialog on screen has the focus.
    /// </summary>
    /// <param name="interactionsAtStart">The count of keys and clicks in the window when the operation began.</param>
    /// <param name="interactionsNow">The count when focus is about to move.</param>
    /// <param name="dialogIsOpen">A dialog is on screen, and focus is in it.</param>
    public static bool ShouldMoveToRefresh(int interactionsAtStart, int interactionsNow, bool dialogIsOpen) =>
        interactionsNow == interactionsAtStart && !dialogIsOpen;
}
