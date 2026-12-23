using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class OutcomeFocusTests
{
    // The count of keys and clicks in the whole window decides, and a dialog on screen: nothing else comes into it.
    [Theory]
    [InlineData(0, 0, false, true)]
    [InlineData(7, 7, false, true)]
    [InlineData(7, 8, false, false)]
    [InlineData(7, 12, false, false)]
    [InlineData(7, 7, true, false)]
    [InlineData(7, 8, true, false)]
    public void FocusMovesToRefreshInventoryOnlyIfNothingWasPressedOrClickedAndNoDialogHasIt(
        int atStart, int now, bool dialogIsOpen, bool expected) =>
        Assert.Equal(expected, OutcomeFocus.ShouldMoveToRefresh(atStart, now, dialogIsOpen));

    // The order that failed on the hosted runners: the list closes with the focused row, WinUI moves focus to the title
    // bar by itself, and only then does the page look. The page was asking where focus was, took the title bar for the
    // person's choice and left it there. The decision has no input for it any more.
    [Fact]
    public void WhereWinUIParkedFocusBeforeThePageLooksDoesNotComeIntoTheDecision()
    {
        var parameters = typeof(OutcomeFocus).GetMethod(nameof(OutcomeFocus.ShouldMoveToRefresh))!.GetParameters();
        Assert.Equal([typeof(int), typeof(int), typeof(bool)], parameters.Select(parameter => parameter.ParameterType));

        var interactions = 3;
        var atStart = interactions;
        // The operation ends, the row goes, and WinUI parks focus on the title bar. Nothing was pressed or clicked.
        Assert.True(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false));
        // The person clicks the title-bar search before the page looks: that is a choice, wherever focus lands after it.
        interactions++;
        Assert.False(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false));
        // A later operation starts counting again from its own start.
        atStart = interactions;
        Assert.True(OutcomeFocus.ShouldMoveToRefresh(atStart, interactions, dialogIsOpen: false));
    }
}
