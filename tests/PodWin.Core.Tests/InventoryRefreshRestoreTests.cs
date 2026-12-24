using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The decision that puts a list back where the person had it after a refresh. The page looks at the list before it reads
// (RefreshPlace) and again when the read is over (RefreshNow); these tests describe lists that a refresh moved. The list in
// them is 600 DIP high with rows of 40 DIP, scrolled to 45900. The row that holds the place ends exactly at the bottom of
// the view, as the one that the 200 percent text journey measured did.
public sealed class InventoryRefreshRestoreTests
{
    private const double scrolledTo = 45900;
    private const double viewHeight = 600;
    private const double scrollRange = 100_000;

    private static readonly string[] rows = Enumerable.Range(0, 1000).Select(index => $"smoke-{index:D4}").ToArray();

    private static RefreshPlace Before(
        double? anchorTop = 560, double anchorHeight = 40, bool hadFocus = true, double offset = scrolledTo,
        double viewport = viewHeight) =>
        new(rows, offset, viewport, anchorTop, anchorHeight, hadFocus);

    private static RefreshNow Now(
        double offset, double viewport = viewHeight, double? anchorTop = 560, double anchorHeight = 40,
        double scrollable = scrollRange, IReadOnlyList<string>? rowKeys = null) =>
        new(rowKeys ?? rows, offset, viewport, scrollable, anchorTop, anchorHeight);

    [Fact]
    public void ListThatStayedWhereItWasIsNotScrolledAgain()
    {
        var decision = new InventoryRefreshRestore(Before()).Decide(Now(scrolledTo));

        Assert.Null(decision.Offset);
    }

    [Fact]
    public void ListThatTheRefreshMovedGoesBackAndTheRowStaysWhole()
    {
        // The page scrolled 20 DIP to keep the row whole while the list was lower, and the list is high again.
        var decision = new InventoryRefreshRestore(Before()).Decide(Now(scrolledTo + 20, anchorTop: 540));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void RowThatWasWholeStaysWholeWhileTheListIsStillLower()
    {
        // Nobody moved the list, but it is 20 DIP lower for now and the row would hang below it.
        var decision = new InventoryRefreshRestore(Before()).Decide(Now(scrolledTo, viewport: 580));

        Assert.Equal(scrolledTo + 20, decision.Offset);
    }

    [Fact]
    public void RowThatWasCutOffIsPutBackWhereItWasAndNotMadeWhole()
    {
        // The edge of the list cut this row off before the read: the person had it that way, so it stays that way.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 570));

        Assert.Equal(scrolledTo, restore.Decide(Now(scrolledTo + 25, anchorTop: 545)).Offset);
        Assert.Null(restore.Decide(Now(scrolledTo, anchorTop: 570)).Offset);
    }

    [Fact]
    public void RowThatIsHigherThanTheListShowsItsStart()
    {
        // The list got lower than the row is high, so the row cannot be whole: its start is what stays in view.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 50, anchorHeight: 300, viewport: 400));

        var decision = restore.Decide(Now(1000, viewport: 280, anchorTop: 50, anchorHeight: 300));

        Assert.Equal(1050, decision.Offset);
    }

    [Fact]
    public void RowThatIsNotDrawnAnymoreSendsTheListBackToTheOffsetItHad()
    {
        // The refresh replaced the rows and the list went to the top: nothing is drawn to measure.
        var decision = new InventoryRefreshRestore(Before()).Decide(Now(0, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void ListWithNoRowThatHoldsThePlaceGoesBackToItsOffset()
    {
        var restore = new InventoryRefreshRestore(Before(anchorTop: null, anchorHeight: 0, hadFocus: false));

        var decision = restore.Decide(Now(0, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrolledTo, decision.Offset);
        Assert.False(decision.RestoreFocus);
    }

    [Fact]
    public void ListThatHasNoHeightLeavesTheRowToItsOwnPlace()
    {
        // A list that is collapsed has a view of no height, and no row can be whole in it.
        var decision = new InventoryRefreshRestore(Before()).Decide(Now(scrolledTo + 20, viewport: 0, anchorTop: 540));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void RowsAboveTheRowThatChangedTheirHeightMoveTheListWithTheRow()
    {
        // 80 DIP more above the row: its old distance from the top of the view, not the old offset, is what stays.
        var decision = new InventoryRefreshRestore(Before(anchorTop: 300)).Decide(Now(scrolledTo, anchorTop: 380));

        Assert.Equal(scrolledTo + 80, decision.Offset);
    }

    [Theory]
    [InlineData(150, 100)]
    [InlineData(500, 100)]
    public void ListIsNeverPutBeyondItsEnd(double beforeOffset, double scrollable)
    {
        var restore = new InventoryRefreshRestore(
            Before(anchorTop: null, anchorHeight: 0, offset: beforeOffset));

        var decision = restore.Decide(Now(0, scrollable: scrollable, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrollable, decision.Offset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusGoesBackOnlyToARowThatHadIt(bool rowHadFocus)
    {
        var restore = new InventoryRefreshRestore(Before(hadFocus: rowHadFocus));

        Assert.Equal(rowHadFocus, restore.Decide(Now(scrolledTo + 20, anchorTop: 540)).RestoreFocus);
        Assert.Equal(rowHadFocus, restore.Decide(Now(scrolledTo)).RestoreFocus);
    }

    [Fact]
    public void ARefreshThatBroughtOtherRowsLeavesTheListAndTheFocusAlone()
    {
        var restore = new InventoryRefreshRestore(Before());
        var moved = Now(scrolledTo + 20, anchorTop: 540);

        Assert.Equal(scrolledTo, restore.Decide(moved).Offset);
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip, restore.Decide(moved with { RowKeys = rows.Skip(1).ToArray() }));
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip, restore.Decide(moved with { RowKeys = [.. rows, "smoke-9999"] }));
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip,
            restore.Decide(moved with { RowKeys = [.. rows.Take(10).Reverse(), .. rows.Skip(10)] }));
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip,
            restore.Decide(moved with { RowKeys = [.. rows.Take(999), "smoke-other"] }));
        Assert.Equal(scrolledTo, restore.Decide(moved).Offset);
    }

    [Fact]
    public void RowsAreTheSameOnlyWithTheSameIdentitiesInTheSameOrder()
    {
        Assert.True(InventoryRefreshRestore.SameRows([], []));
        Assert.True(InventoryRefreshRestore.SameRows(["a", "b"], ["a", "b"]));
        Assert.False(InventoryRefreshRestore.SameRows(["a", "b"], ["b", "a"]));
        Assert.False(InventoryRefreshRestore.SameRows(["a", "b"], ["a"]));
        Assert.False(InventoryRefreshRestore.SameRows(["a"], ["a", "b"]));
        Assert.False(InventoryRefreshRestore.SameRows(["a", "b"], ["a", "B"]));
    }

    [Fact]
    public void PersonWhoUsedThePageDuringTheReadKeepsWhatTheyDid()
    {
        var restore = new InventoryRefreshRestore(Before());
        var moved = Now(scrolledTo + 20, anchorTop: 540);

        restore.ObserveViewChange(false);
        Assert.False(restore.UserInteracted);
        Assert.Equal(scrolledTo, restore.Decide(moved).Offset);

        restore.MarkUserInteraction();

        Assert.True(restore.UserInteracted);
        Assert.Equal(InventoryRefreshRestoreDecision.Skip, restore.Decide(moved));
    }

    [Fact]
    public void ScrollThatIsStillMovingIsThePersons()
    {
        var restore = new InventoryRefreshRestore(Before());

        restore.ObserveViewChange(true);

        Assert.True(restore.UserInteracted);
        Assert.Equal(InventoryRefreshRestoreDecision.Skip, restore.Decide(Now(scrolledTo + 20, anchorTop: 540)));
    }

    [Theory]
    [InlineData(double.NaN, viewHeight, scrollRange)]
    [InlineData(scrolledTo, double.NaN, scrollRange)]
    [InlineData(scrolledTo, viewHeight, double.PositiveInfinity)]
    public void AReadingThatIsNotANumberLeavesTheListAlone(double offset, double viewport, double scrollable)
    {
        var restore = new InventoryRefreshRestore(Before());

        var decision = restore.Decide(Now(offset, viewport, scrollable: scrollable));

        Assert.Equal(InventoryRefreshRestoreDecision.Skip, decision);
    }

    [Fact]
    public void PassesAreFewAndBounded()
    {
        var restore = new InventoryRefreshRestore(Before());

        var passes = Enumerable.Range(0, 100).Count(_ => restore.TryStartPass());

        Assert.Equal(InventoryRefreshRestore.PassLimit, passes);
        // The read is over: one pass realizes the rows and one runs after they settle. The rest is for late changes.
        Assert.InRange(InventoryRefreshRestore.PassLimit, 3, 10);
    }

    [Theory]
    [InlineData(0, 45900, 600, 45900, 580, true)]
    [InlineData(100, 45900, 600, 45920, 600, true)]
    [InlineData(499, 45900, 600, 45900, 620, true)]
    [InlineData(100, 45900, 600, 45900.3, 600.2, false)]
    [InlineData(100, 45900, 600, 45900, 600, false)]
    [InlineData(500, 45900, 600, 45920, 580, false)]
    [InlineData(-1, 45900, 600, 45920, 580, false)]
    public void ALayoutChangeIsCorrectedForAShortTimeAfterTheRead(
        double elapsed, double lastOffset, double lastViewport, double offset, double viewport, bool expected)
    {
        var restore = new InventoryRefreshRestore(Before());

        Assert.Equal(expected, restore.ShouldCorrect(elapsed, lastOffset, lastViewport, offset, viewport));
    }

    [Fact]
    public void NoLayoutChangeIsCorrectedAgainstAPersonWhoUsedThePage()
    {
        var restore = new InventoryRefreshRestore(Before());
        restore.MarkUserInteraction();

        Assert.False(restore.ShouldCorrect(0, scrolledTo, viewHeight, scrolledTo + 20, viewHeight - 20));
    }

    [Theory]
    [InlineData(0d, 40d, true)]
    [InlineData(560d, 40d, true)]
    [InlineData(-0.4, 40d, true)]
    [InlineData(560.4, 40d, true)]
    [InlineData(-10d, 40d, false)]
    [InlineData(570d, 40d, false)]
    [InlineData(null, 0d, false)]
    [InlineData(100d, 0d, false)]
    public void OnlyARowThatWasWholeInViewHasToStayWhole(double? top, double height, bool expected)
    {
        Assert.Equal(expected, Before(anchorTop: top, anchorHeight: height).AnchorWasWhollyInView);
    }

    [Fact]
    public void NoRowIsWholeInAListWithNoHeight()
    {
        Assert.False(Before(anchorTop: 0, viewport: 0).AnchorWasWhollyInView);
    }

    // A list that is lower for a moment while the page reads, and the page that scrolls to keep the focused row whole in
    // it, then the list is high again: the model is what the 200 percent text journey measured on Images. The row ends
    // where it was, and so does the list.
    [Fact]
    public void ListThatWasLowerForAMomentIsBackWhereItWasWhenItIsHighAgain()
    {
        var list = new ListModel(offset: scrolledTo, viewport: viewHeight, rowContentTop: scrolledTo + 560, rowHeight: 40);
        var restore = new InventoryRefreshRestore(
            new RefreshPlace(rows, list.Offset, list.Viewport, list.AnchorTop, list.RowHeight, true));

        list.Resize(viewHeight - 20);
        Assert.Equal(scrolledTo + 20, list.Offset);
        list.Apply(restore.Decide(list.Look()));
        Assert.Equal(scrolledTo + 20, list.Offset);
        Assert.True(list.RowIsWhole);

        list.Resize(viewHeight);
        list.Apply(restore.Decide(list.Look()));

        Assert.Equal(scrolledTo, list.Offset);
        Assert.Equal(560, list.AnchorTop);
        Assert.True(list.RowIsWhole);
    }

    [Fact]
    public void ListThatWasLowerForAMomentIsLeftToThePersonWhoScrolledInTheMeantime()
    {
        var list = new ListModel(offset: scrolledTo, viewport: viewHeight, rowContentTop: scrolledTo + 560, rowHeight: 40);
        var restore = new InventoryRefreshRestore(
            new RefreshPlace(rows, list.Offset, list.Viewport, list.AnchorTop, list.RowHeight, true));

        list.Resize(viewHeight - 20);
        restore.MarkUserInteraction();
        list.Offset += 400;
        list.Resize(viewHeight);
        list.Apply(restore.Decide(list.Look()));

        Assert.Equal(scrolledTo + 420, list.Offset);
    }

    [Fact]
    public void TheKeyOfARowIsTheKeyThatAnOpenRowRemembers()
    {
        var image = new ImageListItem(
            new ImageSummary("sha256:" + new string('a', 64), "example/web", "latest", "2 MB"), null, "", "");
        var network = new NetworkListItem("podwin", new string('b', 64), "bridge / local", []) { MoreAutomationId = "x" };
        var volume = new VolumeListItem(new()
        {
            Name = "data",
            Driver = "local",
            Scope = "local",
            Mountpoint = "/data",
            Size = "1 MB",
            Availability = "",
            Group = "",
            Labels = "",
            Links = "",
            Status = ""
        });

        Assert.Equal(InventoryRowIdentity.For(image, LocalizationTests.English).Key, InventoryRowIdentity.KeyOf(image));
        Assert.Equal(InventoryRowIdentity.For(network, LocalizationTests.English).Key, InventoryRowIdentity.KeyOf(network));
        Assert.Equal(InventoryRowIdentity.For(volume, LocalizationTests.English).Key, InventoryRowIdentity.KeyOf(volume));
        Assert.Equal("sha256:" + new string('a', 64) + "|example/web:latest", InventoryRowIdentity.KeyOf(image));
        Assert.Equal("data", InventoryRowIdentity.KeyOf(volume));
    }

    // A list that scrolls to keep the focused row whole when it gets lower, as the page does.
    private sealed class ListModel(double offset, double viewport, double rowContentTop, double rowHeight)
    {
        private const double extent = 120_000;

        public double Offset { get; set; } = offset;
        public double Viewport { get; private set; } = viewport;
        public double RowHeight { get; } = rowHeight;
        public double AnchorTop => rowContentTop - Offset;
        public bool RowIsWhole => AnchorTop >= 0 && AnchorTop + RowHeight <= Viewport;
        private double ScrollableHeight => extent - Viewport;

        public void Resize(double height)
        {
            Viewport = height;
            if (!RowIsWhole)
                Offset = Math.Clamp(rowContentTop + RowHeight - Viewport, 0, ScrollableHeight);
        }

        public RefreshNow Look() => new(rows, Offset, Viewport, ScrollableHeight, AnchorTop, RowHeight);

        public void Apply(InventoryRefreshRestoreDecision decision)
        {
            if (decision.Offset is double target)
                Offset = Math.Clamp(target, 0, ScrollableHeight);
        }
    }
}
