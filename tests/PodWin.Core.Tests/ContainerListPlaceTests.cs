using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerListPlaceTests
{
    // The hosted run at 900 x 640 and 100% text: the list was 202 high, and the selection area under it left one row, 72.
    // The offset stayed, so row 500 lay below the visible part.
    [Theory]
    // The row that was just selected was wholly in view, and the list got lower: it is brought back. The focus may be on
    // it or not, because a selection made by a click and one made by UI Automation differ in that.
    [InlineData(202, 72, 1, true, true, false, true)]
    [InlineData(202, 72, 1, false, true, false, true)]
    // The person had scrolled the selected row away on purpose: it never held the place, and the list stays.
    [InlineData(202, 72, 1, true, false, false, false)]
    [InlineData(202, 72, 1, false, false, false, false)]
    // It is still whole, or the list didn't get lower, or it got higher: nothing moves.
    [InlineData(202, 72, 1, true, true, true, false)]
    [InlineData(202, 202, 1, true, true, false, false)]
    [InlineData(72, 202, 1, true, true, false, false)]
    // The edge of rounding: half a DIP or less is no change, more is.
    [InlineData(202, 201.5, 1, true, true, false, false)]
    [InlineData(202, 201.4, 1, true, true, false, true)]
    // Several rows are selected: the one with the focus holds the place. When it is in view, the list stays, whatever the
    // other rows do. With no focus on a selected row there is no row to hold it.
    [InlineData(202, 72, 3, true, true, false, true)]
    [InlineData(202, 72, 3, true, true, true, false)]
    [InlineData(202, 72, 3, true, false, false, false)]
    [InlineData(202, 72, 3, false, true, false, false)]
    // Nothing is selected: the selection area is closing and the list gets higher, or there is nothing to hold.
    [InlineData(202, 72, 0, false, true, false, false)]
    [InlineData(202, 72, 0, true, true, false, false)]
    public void TheRowThatHoldsThePlaceComesBackOnlyWhenTheListGotLowerAndTheRowWasInViewBefore(
        double before, double after, int selectedRows, bool focusedRowIsSelected, bool wasVisible, bool isVisible, bool expected) =>
        Assert.Equal(expected, ContainerListPlace.ShouldBringBack(before, after, selectedRows, focusedRowIsSelected, wasVisible, isVisible));

    [Theory]
    [InlineData(double.NaN, 72)]
    [InlineData(202, double.NaN)]
    [InlineData(double.PositiveInfinity, 72)]
    [InlineData(202, double.NegativeInfinity)]
    [InlineData(0, 72)]
    [InlineData(202, 0)]
    [InlineData(-202, -72)]
    public void AListWithoutAUsableHeightMovesNothing(double before, double after) =>
        Assert.False(ContainerListPlace.ShouldBringBack(before, after, 1, true, true, false));

    // The page looks at the list before the selection opens the area under it, and brings the row back as late work. The
    // call that a pointer click makes, selection and focus together, never waits for the layout.
    [Fact]
    public void ThePageLooksAtTheListBeforeTheSelectionAreaOpensAndBringsTheRowBackAsLateWork()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\ContainersPage.xaml.cs").ReplaceLineEndings("\n");
        string Member(string signature)
        {
            var start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        }
        var changed = Member("    private void Containers_SelectionChanged(");
        var capture = changed.IndexOf("var place = CaptureListPlace();", StringComparison.Ordinal);
        var selection = changed.IndexOf("ViewModel.SetSelection(", StringComparison.Ordinal);
        var queued = changed.IndexOf("BringSelectedRowBack(place)", StringComparison.Ordinal);
        Assert.True(capture > 0 && selection > capture && queued > selection,
            "the list is looked at before the selection reaches the view model, and the row comes back after it");
        // Only a row that was whole before can have slid out of view, so only then is anything queued.
        Assert.Contains("if (place is { Anchor: not null, AnchorWasWhollyVisible: true })", changed, StringComparison.Ordinal);
        // Late work: nothing runs in a window that is closing or for a page that is out of it.
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(\s*DispatcherQueuePriority\.Low, \(\) => AppShutdown\.Run\(this, \(\) => BringSelectedRowBack\(place\)\)\);",
            changed);
        // The pane scroll that follows is late work too, and so is every other callback that this handler queues.
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(DispatcherQueuePriority\.Low, \(\) => AppShutdown\.Run\(this, \(\) =>\s*\{\s*if \(!InventoryRefreshRestore\.ShouldBringSelectionIntoView\(",
            changed);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(changed, @"DispatcherQueue\.TryEnqueue\("));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(changed, @"AppShutdown\.Run\(this, "));

        var capturing = Member("    private ListPlace CaptureListPlace()");
        Assert.Contains("var anchor = focused ?? (selected.Length == 1 ? selected[0] : null);", capturing, StringComparison.Ordinal);
        Assert.Contains("IsRowWhollyVisible(anchor)", capturing, StringComparison.Ordinal);

        var back = Member("    private void BringSelectedRowBack(ListPlace place)");
        // The decision is the tested function. The scroll doesn't animate, and the row goes to the top of the list.
        Assert.Contains("ContainerListPlace.ShouldBringBack(", back, StringComparison.Ordinal);
        Assert.Contains("place.Height, ContainerList.ActualHeight, place.SelectedRows, place.FocusedRowIsSelected,", back, StringComparison.Ordinal);
        Assert.Contains("ContainerList.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);", back, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeView(", back, StringComparison.Ordinal);
        // The list is read when it holds still, after the page has fitted itself to the selection area.
        var layoutPass = back.IndexOf("ContainerList.UpdateLayout();", StringComparison.Ordinal);
        var decision = back.IndexOf("ContainerListPlace.ShouldBringBack(", StringComparison.Ordinal);
        Assert.True(layoutPass > 0 && decision > layoutPass, "the list is laid out again before the decision reads it");
        // A row that left the selection or the list is not brought back.
        Assert.Contains("!ContainerList.SelectedItems.Contains(anchor)", back, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(item, anchor)", back, StringComparison.Ordinal);
    }
}
