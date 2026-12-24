using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerListPlaceTests
{
    // The hosted run at 900 x 640 and 100% text: the list was 202 high, and the selection area under it left one row, 72.
    // The offset stayed, so row 500 lay below the visible part.
    [Theory]
    // The row that holds the place was wholly in view, and the list got lower: it is brought back.
    [InlineData(202, 72, true, false, true)]
    // The person had scrolled the row away on purpose: it never held the place, and the list stays.
    [InlineData(202, 72, false, false, false)]
    // It is still whole, or the list didn't get lower, or it got higher: nothing moves.
    [InlineData(202, 72, true, true, false)]
    [InlineData(202, 202, true, false, false)]
    [InlineData(72, 202, true, false, false)]
    // The edge of rounding: half a DIP or less is no change, more is.
    [InlineData(202, 201.5, true, false, false)]
    [InlineData(202, 201.4, true, false, true)]
    public void TheRowThatHoldsThePlaceComesBackOnlyWhenTheListGotLowerAndTheRowWasInViewBefore(
        double before, double after, bool wasVisible, bool isVisible, bool expected) =>
        Assert.Equal(expected, ContainerListPlace.ShouldBringBack(before, after, wasVisible, isVisible));

    [Theory]
    [InlineData(double.NaN, 72)]
    [InlineData(202, double.NaN)]
    [InlineData(double.PositiveInfinity, 72)]
    [InlineData(202, double.NegativeInfinity)]
    [InlineData(0, 72)]
    [InlineData(202, 0)]
    [InlineData(-202, -72)]
    public void AListWithoutAUsableHeightMovesNothing(double before, double after) =>
        Assert.False(ContainerListPlace.ShouldBringBack(before, after, true, false));

    // The place is the row that has the focus, selected or not. Two rows are selected and the person clicks B to deselect it:
    // the focus stays on B, the selection area for one row is taller than the one for two, and the list gets lower. The row
    // that stays selected, A, is not where the person is.
    private sealed record Row(string Name);

    private static readonly Row rowA = new("A");
    private static readonly Row rowB = new("B");
    private static readonly Row rowC = new("C");

    [Fact]
    public void TheRowThatHoldsTheFocusIsThePlaceEvenWhenItWasDeselected() =>
        Assert.Same(rowB, ContainerListPlace.ChooseAnchor(rowB, [rowA]));

    [Fact]
    public void TheRowThatHoldsTheFocusIsThePlaceWhenItIsSelectedToo()
    {
        Assert.Same(rowC, ContainerListPlace.ChooseAnchor(rowC, [rowA, rowC]));
        Assert.Same(rowC, ContainerListPlace.ChooseAnchor(rowC, [rowC]));
    }

    // Nothing selected yet has the focus, and the row that holds it is still the place.
    [Fact]
    public void TheRowThatHoldsTheFocusIsThePlaceWhenNothingIsSelected() =>
        Assert.Same(rowB, ContainerListPlace.ChooseAnchor(rowB, []));

    // A selection that UI Automation makes leaves the focus elsewhere: the one selected row is the place.
    [Fact]
    public void TheOneSelectedRowIsThePlaceOnlyWhenNoRowHoldsTheFocus() =>
        Assert.Same(rowA, ContainerListPlace.ChooseAnchor<Row>(null, [rowA]));

    [Fact]
    public void SeveralSelectedRowsAndNoFocusOnARowHaveNoPlace()
    {
        Assert.Null(ContainerListPlace.ChooseAnchor<Row>(null, [rowA, rowB]));
        Assert.Null(ContainerListPlace.ChooseAnchor<Row>(null, []));
    }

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
        var queued = changed.IndexOf("BringAnchorRowBack(place)", StringComparison.Ordinal);
        Assert.True(capture > 0 && selection > capture && queued > selection,
            "the list is looked at before the selection reaches the view model, and the row comes back after it");
        // Only a row that was whole before can have slid out of view, so only then is anything queued.
        Assert.Contains("if (place is { Anchor: not null, AnchorWasWhollyVisible: true })", changed, StringComparison.Ordinal);
        // Late work: nothing runs in a window that is closing or for a page that is out of it.
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(\s*DispatcherQueuePriority\.Low, \(\) => AppShutdown\.Run\(this, \(\) => BringAnchorRowBack\(place\)\)\);",
            changed);
        // The pane scroll that follows is late work too, and so is every other callback that this handler queues.
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(DispatcherQueuePriority\.Low, \(\) => AppShutdown\.Run\(this, \(\) =>\s*\{\s*if \(!InventoryRefreshRestore\.ShouldBringSelectionIntoView\(",
            changed);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(changed, @"DispatcherQueue\.TryEnqueue\("));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(changed, @"AppShutdown\.Run\(this, "));

        // The row that holds the place is chosen by the tested function from the row that has the focus, selected or not.
        var capturing = Member("    private ListPlace CaptureListPlace()");
        Assert.Contains("ContainerListPlace.ChooseAnchor(GetRowHoldingFocus(), selected)", capturing, StringComparison.Ordinal);
        Assert.Contains("IsRowWhollyVisible(anchor)", capturing, StringComparison.Ordinal);
        Assert.DoesNotContain("GetFocusedRow()", capturing, StringComparison.Ordinal);
        // GetFocusedRow answers only for a selected row that has the focus itself. This one looks up from the focused
        // element to the row, for the container and for what is in it, and doesn't ask whether the row is selected.
        var holding = Member("    private ContainerSummary? GetRowHoldingFocus()");
        Assert.Contains("FocusManager.GetFocusedElement(root)", holding, StringComparison.Ordinal);
        Assert.Contains("node = VisualTreeHelper.GetParent(node)", holding, StringComparison.Ordinal);
        Assert.Contains("ContainerList.ItemFromContainer(node) is ContainerSummary row", holding, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedItems", holding, StringComparison.Ordinal);

        var back = Member("    private void BringAnchorRowBack(ListPlace place)");
        // The decision is the tested function. The scroll doesn't animate, and the row goes to the top of the list.
        Assert.Contains("ContainerListPlace.ShouldBringBack(", back, StringComparison.Ordinal);
        Assert.Contains("place.Height, ContainerList.ActualHeight, place.AnchorWasWhollyVisible, IsRowWhollyVisible(anchor)", back, StringComparison.Ordinal);
        Assert.Contains("ContainerList.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);", back, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeView(", back, StringComparison.Ordinal);
        // The list is read when it holds still, after the page has fitted itself to the selection area.
        var layoutPass = back.IndexOf("ContainerList.UpdateLayout();", StringComparison.Ordinal);
        var decision = back.IndexOf("ContainerListPlace.ShouldBringBack(", StringComparison.Ordinal);
        Assert.True(layoutPass > 0 && decision > layoutPass, "the list is laid out again before the decision reads it");
        // A row that left the list is not brought back. The row may be deselected: it holds the focus.
        Assert.Contains("ReferenceEquals(item, anchor)", back, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedItems", back, StringComparison.Ordinal);
    }
}
