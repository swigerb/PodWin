using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class OutcomeFocusTests
{
    // The count of keys and clicks in the whole window decides, a dialog on screen, and focus on something outside the page
    // that WinUI didn't park there: nothing else comes into it.
    [Theory]
    [InlineData(0, 0, false, false, true)]
    [InlineData(7, 7, false, false, true)]
    [InlineData(7, 8, false, false, false)]
    [InlineData(7, 12, false, false, false)]
    [InlineData(7, 7, true, false, false)]
    [InlineData(7, 8, true, false, false)]
    [InlineData(7, 7, false, true, false)]
    [InlineData(7, 8, false, true, false)]
    [InlineData(7, 7, true, true, false)]
    public void FocusMovesToRefreshInventoryOnlyIfNothingWasPressedOrClickedAndNoDialogHasItAndNobodyPutFocusElsewhere(
        int atStart, int now, bool dialogIsOpen, bool focusIsElsewhere, bool expected) =>
        Assert.Equal(expected, OutcomeFocus.ShouldMoveToRefresh(atStart, now, dialogIsOpen, focusIsElsewhere));

    // The order that failed on the hosted runners: the list closes with the focused row, WinUI parks focus on the title
    // bar control by itself, and only then does the page look. Parked focus is not elsewhere, so it still moves.
    // Narrator and Voice Access move focus without a key or a click in the window, and so does a click inside a popup:
    // that focus is elsewhere, and the person keeps it.
    [Fact]
    public void FocusThatWinUIParkedIsNoChoiceAndFocusThatSomeoneMovedWithoutAKeyOrAClickIs()
    {
        var parameters = typeof(OutcomeFocus).GetMethod(nameof(OutcomeFocus.ShouldMoveToRefresh))!.GetParameters();
        Assert.Equal([typeof(int), typeof(int), typeof(bool), typeof(bool)], parameters.Select(parameter => parameter.ParameterType));
        Assert.Equal(["interactionsAtStart", "interactionsNow", "dialogIsOpen", "focusIsElsewhere"], parameters.Select(parameter => parameter.Name));

        var interactions = 3;
        var atStart = interactions;
        // The operation ends, the row goes, and WinUI parks focus on the title bar control or on nothing. Nothing was
        // pressed or clicked, and the page found no focus elsewhere.
        Assert.True(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false, focusIsElsewhere: false));
        // Narrator moves focus into the navigation pane, or a click inside a popup puts it there. No key was pressed and
        // no click reached the window, so only where focus is says that the person chose.
        Assert.False(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false, focusIsElsewhere: true));
        // The person clicks the title-bar search before the page looks: that is a choice, wherever focus lands after it.
        interactions++;
        Assert.False(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false, focusIsElsewhere: false));
        // A later operation starts counting again from its own start.
        atStart = interactions;
        Assert.True(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false, focusIsElsewhere: false));
    }
}
