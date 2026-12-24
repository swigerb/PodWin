using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The decision that puts a list back where the person had it after a refresh. The page looks at the list before it reads
// (RefreshPlace) and again when the read is over (RefreshNow); these tests describe lists that a refresh moved. The list in
// most of them is 600 DIP high with rows of 40 DIP, scrolled to 45900. The row that holds the place ends exactly at the
// bottom of the view, as the one that the 200 percent text journey measured did. The model tests use that journey's numbers:
// 1000 rows of 92 DIP.
//
// Each page chooses what a refresh that brings other rows does (RefreshRowsPolicy), so a test that depends on it says which.
public sealed class InventoryRefreshRestoreTests
{
    private const double scrolledTo = 45900;
    private const double viewHeight = 600;
    private const double scrollRange = 100_000;

    private const RefreshRowsPolicy sameRowsOnly = RefreshRowsPolicy.SameRowsOnly;
    private const RefreshRowsPolicy alsoWhenRowsChange = RefreshRowsPolicy.AlsoWhenRowsChange;

    private static readonly string[] rows = [.. RefreshListModel.SmokeRows(1000)];

    public static IEnumerable<object[]> EveryPolicy =>
    [
        [RefreshRowsPolicy.SameRowsOnly],
        [RefreshRowsPolicy.AlsoWhenRowsChange],
    ];

    private static RefreshPlace Before(
        double? anchorTop = 560, double anchorHeight = 40, bool hasAnchor = true, double offset = scrolledTo,
        double viewport = viewHeight) =>
        new(rows, offset, viewport, anchorTop, anchorHeight, hasAnchor);

    private static RefreshNow Now(
        double offset, double viewport = viewHeight, double? anchorTop = 560, double anchorHeight = 40,
        double scrollable = scrollRange, IReadOnlyList<string>? rowKeys = null) =>
        new(rowKeys ?? rows, offset, viewport, scrollable, anchorTop, anchorHeight);

    [Theory]
    [MemberData(nameof(EveryPolicy))]
    public void ListThatStayedWhereItWasIsNotScrolledAgain(RefreshRowsPolicy policy)
    {
        var decision = new InventoryRefreshRestore(Before(), policy).Decide(Now(scrolledTo));

        Assert.Null(decision.Offset);
    }

    [Theory]
    [MemberData(nameof(EveryPolicy))]
    public void ListThatTheRefreshMovedGoesBackAndTheRowStaysWhole(RefreshRowsPolicy policy)
    {
        // The page scrolled 20 DIP to keep the row whole while the list was lower, and the list is high again.
        var decision = new InventoryRefreshRestore(Before(), policy).Decide(Now(scrolledTo + 20, anchorTop: 540));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void RowThatWasWholeStaysWholeWhileTheListIsStillLower()
    {
        // Nobody moved the list, but it is 20 DIP lower for now and the row would hang below it.
        var decision = new InventoryRefreshRestore(Before(), sameRowsOnly).Decide(Now(scrolledTo, viewport: 580));

        Assert.Equal(scrolledTo + 20, decision.Offset);
    }

    [Fact]
    public void RowThatWasCutOffIsPutBackWhereItWasAndNotMadeWhole()
    {
        // The edge of the list cut this row off before the read: the person had it that way, so it stays that way.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 570), sameRowsOnly);

        Assert.Equal(scrolledTo, restore.Decide(Now(scrolledTo + 25, anchorTop: 545)).Offset);
        Assert.Null(restore.Decide(Now(scrolledTo, anchorTop: 570)).Offset);
    }

    [Fact]
    public void RowThatIsHigherThanTheListShowsItsStart()
    {
        // The list got lower than the row is high, so the row cannot be whole: its start is what stays in view.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 50, anchorHeight: 300, viewport: 400), sameRowsOnly);

        var decision = restore.Decide(Now(1000, viewport: 280, anchorTop: 50, anchorHeight: 300));

        Assert.Equal(1050, decision.Offset);
    }

    [Fact]
    public void RowThatIsNotDrawnAnymoreSendsTheListBackToTheOffsetItHad()
    {
        // The refresh replaced the rows and the list went to the top: nothing is drawn to measure.
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

        var decision = restore.Decide(Now(0, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void ListWithNoRowThatHoldsThePlaceGoesBackToItsOffset()
    {
        var restore = new InventoryRefreshRestore(
            Before(anchorTop: null, anchorHeight: 0, hasAnchor: false), sameRowsOnly);

        var decision = restore.Decide(Now(0, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrolledTo, decision.Offset);
        Assert.False(decision.RestoreFocus);
    }

    [Fact]
    public void ListThatHasNoHeightLeavesTheRowToItsOwnPlace()
    {
        // A list that is collapsed has a view of no height, and no row can be whole in it.
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

        var decision = restore.Decide(Now(scrolledTo + 20, viewport: 0, anchorTop: 540));

        Assert.Equal(scrolledTo, decision.Offset);
    }

    [Fact]
    public void RowsAboveTheRowThatChangedTheirHeightMoveTheListWithTheRow()
    {
        // 80 DIP more above the row: its old distance from the top of the view, not the old offset, is what stays.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 300), sameRowsOnly);

        var decision = restore.Decide(Now(scrolledTo, anchorTop: 380));

        Assert.Equal(scrolledTo + 80, decision.Offset);
    }

    [Theory]
    [InlineData(150, 100)]
    [InlineData(500, 100)]
    public void ListIsNeverPutBeyondItsEnd(double beforeOffset, double scrollable)
    {
        var restore = new InventoryRefreshRestore(
            Before(anchorTop: null, anchorHeight: 0, offset: beforeOffset), sameRowsOnly);

        var decision = restore.Decide(Now(0, scrollable: scrollable, anchorTop: null, anchorHeight: 0));

        Assert.Equal(scrollable, decision.Offset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusGoesBackToTheRowThatHoldsThePlaceWhetherOrNotItHadTheFocus(bool hasAnchor)
    {
        // The page decides where the focus is now (it stays on a button or a selected row), and asks only when a row holds the place.
        var restore = new InventoryRefreshRestore(Before(hasAnchor: hasAnchor), sameRowsOnly);

        Assert.Equal(hasAnchor, restore.Decide(Now(scrolledTo + 20, anchorTop: 540)).RestoreFocus);
        Assert.Equal(hasAnchor, restore.Decide(Now(scrolledTo)).RestoreFocus);
    }

    [Fact]
    public void SameRowsOnlyLeavesTheListAndTheFocusAloneWhenTheRefreshBroughtOtherRows()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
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
    public void AlsoWhenRowsChangeARowThatCameAboveMovesTheListWithTheRowThatHoldsThePlace()
    {
        // The offset stayed, so the row slid 40 DIP down the view: it goes back to where it was in the view.
        var restore = new InventoryRefreshRestore(Before(anchorTop: 300), alsoWhenRowsChange);

        var decision = restore.Decide(Now(scrolledTo, anchorTop: 340, rowKeys: ["smoke-new", .. rows]));

        Assert.Equal(scrolledTo + 40, decision.Offset);
        Assert.True(decision.RestoreFocus);
    }

    [Fact]
    public void AlsoWhenRowsChangeARowThatWentAboveMovesTheListBack()
    {
        var restore = new InventoryRefreshRestore(Before(anchorTop: 300), alsoWhenRowsChange);

        var decision = restore.Decide(Now(scrolledTo, anchorTop: 260, rowKeys: rows.Skip(1).ToArray()));

        Assert.Equal(scrolledTo - 40, decision.Offset);
    }

    [Fact]
    public void AlsoWhenRowsChangeRowsThatCameOrWentBelowLeaveTheListWhereItIs()
    {
        var restore = new InventoryRefreshRestore(Before(anchorTop: 300), alsoWhenRowsChange);

        Assert.Null(restore.Decide(Now(scrolledTo, anchorTop: 300, rowKeys: [.. rows, "smoke-new"])).Offset);
        Assert.Null(restore.Decide(Now(scrolledTo, anchorTop: 300, rowKeys: rows.Take(999).ToArray())).Offset);
    }

    [Fact]
    public void AlsoWhenRowsChangeARowThatHeldThePlaceAndIsGoneLeavesTheListAtItsOffset()
    {
        // The list went to the top, and the row is not in it anymore: the offset that the list had is what comes back.
        var restore = new InventoryRefreshRestore(Before(), alsoWhenRowsChange);
        var withoutTheRow = rows.Where(key => key != "smoke-0500").ToArray();

        Assert.Equal(scrolledTo, restore.Decide(Now(0, anchorTop: null, anchorHeight: 0, rowKeys: withoutTheRow)).Offset);
        Assert.Null(restore.Decide(Now(scrolledTo, anchorTop: null, anchorHeight: 0, rowKeys: withoutTheRow)).Offset);
    }

    [Theory]
    [MemberData(nameof(EveryPolicy))]
    public void PersonWhoUsedThePageDuringTheReadKeepsWhatTheyDidWhateverRowsCame(RefreshRowsPolicy policy)
    {
        var restore = new InventoryRefreshRestore(Before(), policy);
        var moved = Now(scrolledTo + 20, anchorTop: 540);

        restore.ObserveViewChange(false);
        Assert.False(restore.UserInteracted);
        Assert.Equal(scrolledTo, restore.Decide(moved).Offset);

        restore.MarkUserInteraction();

        Assert.True(restore.UserInteracted);
        Assert.Equal(InventoryRefreshRestoreDecision.Skip, restore.Decide(moved));
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip, restore.Decide(moved with { RowKeys = rows.Skip(1).ToArray() }));
    }

    [Fact]
    public void ScrollThatIsStillMovingIsThePersons()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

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
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

        var decision = restore.Decide(Now(offset, viewport, scrollable: scrollable));

        Assert.Equal(InventoryRefreshRestoreDecision.Skip, decision);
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
    public void APolicyThatWasNeverChosenIsRefused()
    {
        Assert.False(Enum.IsDefined(default(RefreshRowsPolicy)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InventoryRefreshRestore(Before(), default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InventoryRefreshRestore(Before(), (RefreshRowsPolicy)99));
    }

    [Fact]
    public void PassesAreFewAndBounded()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

        var passes = Enumerable.Range(0, 100).Count(_ => restore.TryStartPass());

        Assert.Equal(InventoryRefreshRestore.PassLimit, passes);
        // The read is over: one pass realizes the rows and one runs after they settle. The rest is for late changes.
        Assert.InRange(InventoryRefreshRestore.PassLimit, 3, 10);
    }

    [Theory]
    [InlineData(0, 600, 580, true)]
    [InlineData(100, 600, 620, true)]
    [InlineData(InventoryRefreshRestore.SettleMilliseconds - 1, 600, 620, true)]
    [InlineData(100, 600, 600.2, false)]
    [InlineData(100, 600, 600, false)]
    [InlineData(InventoryRefreshRestore.SettleMilliseconds, 600, 580, false)]
    [InlineData(-1, 600, 580, false)]
    public void AListThatGetsLowerOrHigherIsCorrectedForAShortTimeAfterTheRead(
        double elapsed, double lastViewport, double viewport, bool expected)
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(lastViewport, scrolledTo, scrolledTo);

        Assert.Equal(expected, restore.ShouldCorrect(elapsed, viewport));
    }

    [Fact]
    public void NoLayoutChangeIsCorrectedAgainstAPersonWhoUsedThePage()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo, scrolledTo);
        restore.MarkUserInteraction();

        Assert.False(restore.ShouldCorrect(0, viewHeight - 20));
    }

    // After the two passes the view is watched, and a scroll that the person made is told from a list that moved by itself.
    // A screen reader's scroll through UI Automation raises no key, click or wheel, and it is not an intermediate change.
    [Fact]
    public void AScrollThatLeftTheListAsHighAndNeitherWhereAPassFoundItNorLeftItIsThePersons()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo + 20, scrolledTo);

        restore.ObserveView(viewHeight, scrolledTo + 400);

        Assert.True(restore.UserInteracted);
        // The list gets lower afterwards, and nothing is put back against the scroll.
        Assert.False(restore.ShouldCorrect(100, viewHeight - 20));
        Assert.Equal(
            InventoryRefreshRestoreDecision.Skip,
            restore.Decide(Now(scrolledTo + 400, viewport: viewHeight - 20, anchorTop: 140)));
    }

    [Theory]
    [InlineData(scrolledTo + 20)]
    [InlineData(scrolledTo)]
    [InlineData(scrolledTo + 0.3)]
    [InlineData(scrolledTo + 20.4)]
    public void AListWhereAPassFoundItOrLeftItWasNotScrolledBySomeone(double offset)
    {
        // Found 20 DIP off and put back: the change that the pass asked for is applied a little later, so both count.
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo + 20, scrolledTo);

        restore.ObserveView(viewHeight, offset);

        Assert.False(restore.UserInteracted);
    }

    [Fact]
    public void AListThatGotLowerMovesByItselfAndItsOffsetIsNotThePersons()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo, scrolledTo);

        // The page scrolls the least that keeps the row whole in the lower list.
        restore.ObserveView(viewHeight - 20, scrolledTo + 12);

        Assert.False(restore.UserInteracted);
        Assert.True(restore.ShouldCorrect(100, viewHeight - 20));
    }

    [Fact]
    public void TheScrollOfALowerListThatIsReportedWhenTheListIsHighAgainIsStillTheListsOwn()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo, scrolledTo);

        restore.ObserveView(viewHeight - 20, scrolledTo + 12);
        restore.ObserveView(viewHeight, scrolledTo + 12);

        Assert.False(restore.UserInteracted);
        Assert.True(restore.ShouldCorrect(100, viewHeight));

        // The pass puts the list back, and the next pass is judged against what it saw and did.
        restore.RememberPass(viewHeight, scrolledTo + 12, scrolledTo);
        restore.ObserveView(viewHeight, scrolledTo + 12);
        restore.ObserveView(viewHeight, scrolledTo);

        Assert.False(restore.UserInteracted);
        Assert.False(restore.ShouldCorrect(100, viewHeight));
    }

    [Fact]
    public void NothingIsJudgedAScrollOfThePersonBeforeAPassHasSeenTheList()
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);

        restore.ObserveView(viewHeight, scrolledTo + 400);

        Assert.False(restore.UserInteracted);
    }

    [Theory]
    [InlineData(double.NaN, scrolledTo)]
    [InlineData(viewHeight, double.NaN)]
    [InlineData(viewHeight, double.PositiveInfinity)]
    public void AViewThatIsNotANumberIsNotJudged(double viewport, double offset)
    {
        var restore = new InventoryRefreshRestore(Before(), sameRowsOnly);
        restore.RememberPass(viewHeight, scrolledTo, scrolledTo);

        restore.ObserveView(viewport, offset);

        Assert.False(restore.UserInteracted);
    }

    [Fact]
    public void TheRowThatHasTheFocusHoldsThePlaceUnlessItIsOutOfViewAndAnotherRowIsSelected()
    {
        var first = new object();
        var second = new object();
        var third = new object();
        var notSelected = new object();

        // A selected row that has the focus, in view or not.
        Assert.Same(second, InventoryRefreshRestore.ChooseAnchor(second, true, [first, second, third]));
        Assert.Same(second, InventoryRefreshRestore.ChooseAnchor(second, false, [first, second, third]));
        // The person reached a row with Ctrl and an arrow key, which does not select it: it is in view, and it is the place.
        Assert.Same(notSelected, InventoryRefreshRestore.ChooseAnchor(notSelected, true, [first, second]));
        // A scroll left the focus on a row that is out of view and not selected: the selection is the place, and gets the focus.
        Assert.Same(first, InventoryRefreshRestore.ChooseAnchor(notSelected, false, [first, second]));
        // Several rows selected and the focus on Refresh: the first selected row.
        Assert.Same(first, InventoryRefreshRestore.ChooseAnchor<object>(null, false, [first, second]));
        Assert.Same(first, InventoryRefreshRestore.ChooseAnchor<object>(null, false, [first]));
        // Nothing is selected, which is always so on Networks: the row that has the focus, wherever it is.
        Assert.Same(notSelected, InventoryRefreshRestore.ChooseAnchor(notSelected, true, []));
        Assert.Same(notSelected, InventoryRefreshRestore.ChooseAnchor(notSelected, false, []));
        Assert.Null(InventoryRefreshRestore.ChooseAnchor<object>(null, false, []));
    }

    [Theory]
    [InlineData(0d, true)]      // whole
    [InlineData(36d, true)]     // cut off at the bottom
    [InlineData(-35d, true)]    // one line is left at the top
    [InlineData(-36d, false)]   // just above the view
    [InlineData(72d, false)]    // just below the view
    [InlineData(-288d, false)]  // the row that had the focus in the smallest window
    [InlineData(null, false)]   // not drawn
    public void ARowShowsWhenAPartOfItIsInTheView(double? top, bool shows) =>
        Assert.Equal(shows, InventoryRefreshRestore.Shows(top, 36, 72));

    // The journey that moved the focus of Containers in the smallest window: 1000 rows of 72 DIP in a list 72 DIP high, the
    // selected row smoke-0500 cut off by half at the bottom (offset 35964, on purpose), and the keyboard focus on a row out of
    // view that is not selected. Before the refresh, the offset of the list and the cut row stay as they were, and the focus
    // goes to the selected row. A row that was cut off is not made whole.
    [Fact]
    public void ARowThatTheEdgeCutOffStaysWhereItWasAndTheFocusGoesBackToIt()
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 72, 72, 35964, "smoke-0500");
        Assert.False(list.IsWhole("smoke-0500"));
        var restore = new InventoryRefreshRestore(list.Place(), alsoWhenRowsChange);

        list.Offset += 10;
        var moved = restore.Decide(list.Look());
        list.Apply(moved);

        Assert.Equal(35964, list.Offset);
        Assert.False(list.IsWhole("smoke-0500"));
        Assert.True(moved.RestoreFocus);

        var unmoved = restore.Decide(list.Look());

        Assert.Null(unmoved.Offset);
        Assert.True(unmoved.RestoreFocus);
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

    // The two windows of the hosted 200 percent text run that moved the list of Images: 1000 rows of 92 DIP, the row
    // smoke-0500 selected and focused, and a line above the list that makes the list 20 DIP lower for a moment. The page
    // scrolls the least that keeps the row whole (to 45912 and 45964, what the run measured without a restore), and the list
    // is high again. The row ends where it was, and so does the list.
    [Theory]
    [InlineData(200, 45900, 45912)]
    [InlineData(148, 45944, 45964)]
    public void ListThatWasLowerForAMomentIsBackWhereItWasWhenItIsHighAgain(double viewport, double offset, double movedTo)
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, viewport, offset, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), sameRowsOnly);

        list.Resize(viewport - 20);
        Assert.Equal(movedTo, list.Offset);
        list.Apply(restore.Decide(list.Look()));
        Assert.True(list.IsWhole("smoke-0500"));

        list.Resize(viewport);
        list.Apply(restore.Decide(list.Look()));

        Assert.Equal(offset, list.Offset);
        Assert.True(list.IsWhole("smoke-0500"));
    }

    [Fact]
    public void ListThatWasLowerForAMomentIsLeftToThePersonWhoScrolledInTheMeantime()
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, 200, 45900, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), sameRowsOnly);

        list.Resize(180);
        restore.MarkUserInteraction();
        list.Offset += 400;
        list.Resize(200);
        list.Apply(restore.Decide(list.Look()));

        Assert.Equal(45912 + 400, list.Offset);
    }

    // Create on Volumes and Networks adds a row and scrolls the list to it, far from the row that holds the place. The page
    // that says SameRowsOnly gets that scroll, whichever of the two comes first: a refresh that brings other rows leaves the
    // list alone, so the person sees the row that they just created.
    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1000, true)]
    [InlineData(1000, false)]
    public void SameRowsOnlyLeavesCreatesOwnScrollToTheNewRowAlone(int newRowIndex, bool createScrollsFirst)
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, 200, 45900, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), sameRowsOnly);

        list.Insert(newRowIndex, "smoke-created");
        if (createScrollsFirst)
            list.ScrollTo("smoke-created");
        list.Apply(restore.Decide(list.Look()));
        if (!createScrollsFirst)
            list.ScrollTo("smoke-created");

        Assert.True(list.IsWhole("smoke-created"));
    }

    // The same read under the other policy puts the list back where the row that holds the place was, and the new row is out
    // of view. That is why the pages that Create scrolls on do not choose it.
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void AlsoWhenRowsChangeWouldPullCreatesScrollToTheNewRowBack(int newRowIndex)
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, 200, 45900, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), alsoWhenRowsChange);

        list.Insert(newRowIndex, "smoke-created");
        list.ScrollTo("smoke-created");
        list.Apply(restore.Decide(list.Look()));

        Assert.False(list.IsWhole("smoke-created"));
        Assert.True(list.IsWhole("smoke-0500"));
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
}
