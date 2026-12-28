using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class FocusedRowPlaceTests
{
    // A list of 5 rows, 105 high each, that shows 175 of them: Networks at 900 x 640 with 200% text.
    private const double viewport = 175;
    private const double scrollable = 350;
    private const double row = 105;

    [Theory]
    [InlineData(0, 0)]
    [InlineData(70, 35)]
    [InlineData(70, 70)]
    [InlineData(350, 70)]
    public void ARowThatIsWholeMovesNothing(double offset, double top) =>
        Assert.Null(FocusedRowPlace.OffsetFor(offset, viewport, scrollable, top, row));

    [Theory]
    [InlineData(70, -70, 0)]
    [InlineData(140, -35, 105)]
    [InlineData(0, 105, 35)]
    [InlineData(300, 120, 350)]
    [InlineData(250, 400, 350)]
    public void ARowThatAnEdgeCutsOffIsShownWholeWithTheLeastScrolling(double offset, double top, double expected) =>
        Assert.Equal(expected, FocusedRowPlace.OffsetFor(offset, viewport, scrollable, top, row));

    [Fact]
    public void ARowHigherThanTheViewIsLeftToTheControlThatHasTheFocus() =>
        Assert.Null(FocusedRowPlace.OffsetFor(70, viewport, scrollable, -40, viewport + 1));

    [Theory]
    [InlineData(double.NaN, 100, 0)]
    [InlineData(0, 0, -10)]
    [InlineData(0, double.NaN, -10)]
    [InlineData(0, 175, double.PositiveInfinity)]
    public void AListWithoutALayoutMovesNothing(double offset, double height, double top) =>
        Assert.Null(FocusedRowPlace.OffsetFor(offset, height, scrollable, top, row));

    [Theory]
    [InlineData(0, true)]
    [InlineData(-104, true)]
    [InlineData(-105, false)]
    [InlineData(174, true)]
    [InlineData(175, false)]
    [InlineData(double.NaN, false)]
    public void ARowThatAPersonScrolledAwayFromIsNotInView(double top, bool shows) =>
        Assert.Equal(shows, FocusedRowPlace.Shows(175, top, row));

    [Fact]
    public void NetworksShowsTheWholeRowThatTakesTheFocusAndAClickMovesNothing()
    {
        Assert.Contains("FocusedRowReveal.Attach(NetworksList);", SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"),
            StringComparison.Ordinal);
        Assert.Contains("ReturnFocusToRow(InventoryRowIdentity.KeyOf(focusedRow), before)",
            SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("rowBeforeRead = FocusedRowReveal.ItemInView(NetworksList, args.OldFocusedElement)",
            SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"), StringComparison.Ordinal);
        // The row is judged again when the read starts: a person can scroll it away while the button has the focus.
        Assert.Contains("? NetworksList.ContainerFromItem(row) : focused;",
            SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"), StringComparison.Ordinal);
        // The read itself can push the focus to a control that follows the page, and that is nobody's choice either.
        Assert.Contains("NetworksRead.LosingFocus += FocusLostDuringRead;",
            SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(focused, focusMovedByRead) ? RowFocusPlace.Parked",
            SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"), StringComparison.Ordinal);
        // A build without the trace drops the arguments of its calls too.
        Assert.DoesNotMatch(@"TraceRowFocus\([^;]*FocusRow\(", SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs"));
        var reveal = SourceTree.Read(@"src\PodWin.App\Controls\FocusedRowReveal.cs");
        Assert.Contains("FocusState: not FocusState.Pointer", reveal, StringComparison.Ordinal);
        Assert.Contains("AppShutdown.Run(list", reveal, StringComparison.Ordinal);
        Assert.DoesNotContain(".Focus(", reveal, StringComparison.Ordinal);
    }
}
