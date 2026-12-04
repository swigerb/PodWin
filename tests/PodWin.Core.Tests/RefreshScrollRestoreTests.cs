using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RefreshScrollRestoreTests
{
    [Fact]
    public void RefreshRestoreFocusAndOffsetAreAppliedTogether()
    {
        var restore = new InventoryRefreshRestore();

        var decision = restore.Decide(200, 1000, 20, 240, true, true);

        Assert.Equal(220, decision.Offset);
        Assert.True(decision.RestoreFocus);
        Assert.False(decision.BringAnchorIntoView);
    }

    [Fact]
    public void IntermediateViewChangeSkipsRestore()
    {
        var restore = new InventoryRefreshRestore();

        restore.ObserveViewChange(false);
        Assert.False(restore.UserInteracted);
        restore.ObserveViewChange(true);

        Assert.Equal(InventoryRefreshRestoreDecision.Skip, restore.Decide(200, 1000, 20, 240, true, true));
    }

    [Fact]
    public void DirectInteractionSkipsRestore()
    {
        var restore = new InventoryRefreshRestore();

        restore.MarkUserInteraction();

        Assert.Equal(InventoryRefreshRestoreDecision.Skip, restore.Decide(200, 1000, 20, 240, true, true));
    }

    [Fact]
    public void RefreshRestoreRunsExactlyTwoPasses()
    {
        var restore = new InventoryRefreshRestore();

        Assert.True(restore.TryStartPass());
        Assert.True(restore.TryStartPass());
        Assert.False(restore.TryStartPass());
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void AnchorBringIntoViewRequiresAnAnchorAndUnrealizedContainer(
        bool hasAnchor, bool isRealized, bool expected)
    {
        var restore = new InventoryRefreshRestore();

        var decision = restore.Decide(20, 1000, 10, 30, hasAnchor, isRealized);

        Assert.Equal(expected, decision.BringAnchorIntoView);
    }

    [Theory]
    [InlineData(150, 100, 100)]
    [InlineData(-10, 100, 0)]
    public void ClampsUnanchoredOffset(double offset, double scrollableHeight, double expected)
    {
        Assert.Equal(expected, RefreshScrollRestore.CalculateTarget(
            offset, scrollableHeight, null, null, false));
    }

    [Fact]
    public void UnrealizedAnchorFallsBackToClampedOffset()
    {
        Assert.Equal(100, RefreshScrollRestore.CalculateTarget(
            140, 100, 20, null, false));
    }

    [Fact]
    public void InsertedRowKeepsAnchorAtSameViewportPosition()
    {
        Assert.Equal(220, RefreshScrollRestore.CalculateTarget(
            200, 1000, 20, 240, false));
    }

    [Fact]
    public void UserScrollSkipsRestore()
    {
        Assert.Null(RefreshScrollRestore.CalculateTarget(
            200, 1000, 20, 240, true));
    }

    [Fact]
    public void MissingAnchorKeepsPlainOffset()
    {
        Assert.Equal(135, RefreshScrollRestore.CalculateTarget(
            135, 1000, null, null, false));
    }
}
