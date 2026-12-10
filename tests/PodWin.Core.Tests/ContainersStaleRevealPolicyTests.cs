using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainersStaleRevealPolicyTests
{
    private const double viewportHeight = 357;
    private const double extentHeight = 467.5;

    [Fact]
    public void RegressedLargeTextGeometryRevealsTheRetainedRow()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            firstRowTop: 375.5, rowHeight: 92);

        Assert.Equal(110.5, target);
        Assert.True(375.5 - target + 92 <= viewportHeight);
    }

    [Fact]
    public void CalculatesTheSmallestOffsetThatRevealsTheWholeRow()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            firstRowTop: 350, rowHeight: 72);

        Assert.Equal(65, target);
        Assert.True(350 - target + 72 <= viewportHeight);
    }

    [Fact]
    public void TargetIsClampedToTheScrollableRange()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            firstRowTop: 410, rowHeight: 92);

        Assert.Equal(extentHeight - viewportHeight, target);
    }

    [Fact]
    public void VisibleRowDoesNotChangeTheViewport()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 18,
            firstRowTop: 240, rowHeight: 92);

        Assert.Null(target);
    }

    [Fact]
    public void RevealsTheWholeRowAtTheRequiredOffset()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            firstRowTop: 375.5, rowHeight: 92);

        Assert.Equal(110.5, target);
        Assert.True(375.5 - target + 92 <= viewportHeight);
    }

    [Fact]
    public void RowAboveViewportScrollsBackToTheRow()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight: 900, currentOffset: 150,
            firstRowTop: -50, rowHeight: 92);

        Assert.Equal(100, target);
    }

    [Fact]
    public void NonzeroStartingOffsetUsesTheRowsContentPosition()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight: 900, currentOffset: 40,
            firstRowTop: 330, rowHeight: 92);

        Assert.Equal(105, target);
    }

    [Fact]
    public void NavigationWithStaleSnapshotArmsReveal()
    {
        var state = new ContainersStaleRevealState();

        state.ObserveNavigation(snapshotStale: true);

        Assert.True(state.IsArmed);
    }

    [Fact]
    public void FalseToTrueStaleTransitionArmsReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(false);

        state.ObserveSnapshotStale(true);

        Assert.True(state.IsArmed);
    }

    [Fact]
    public void RepeatedStaleObservationDoesNotRearmReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(true);
        state.MarkRevealSucceeded();

        state.ObserveSnapshotStale(true);

        Assert.False(state.IsArmed);
    }

    [Fact]
    public void UserInteractionDisarmsReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(true);

        state.MarkUserInteraction();

        Assert.False(state.IsArmed);
    }

    [Fact]
    public void StaleClearDisarmsReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(true);

        state.ObserveSnapshotStale(false);

        Assert.False(state.IsArmed);
    }

    [Fact]
    public void SuccessfulRevealDisarmsReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(true);

        state.MarkRevealSucceeded();

        Assert.False(state.IsArmed);
    }

    [Fact]
    public void NullPolicyResultDisarmsReveal()
    {
        var state = new ContainersStaleRevealState();
        state.ObserveSnapshotStale(true);

        state.ObservePolicyResult(null);

        Assert.False(state.IsArmed);
    }
}
