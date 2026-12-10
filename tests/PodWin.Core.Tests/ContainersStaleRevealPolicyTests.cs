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
            statusTop: 210, statusHeight: 82,
            firstRowTop: 375.5, rowHeight: 92);

        Assert.Equal(110.5, target);
        Assert.True(375.5 - target + 92 <= viewportHeight);
    }

    [Fact]
    public void WarningTopRemainsVisibleWhenAFullRowFitsBelowIt()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            statusTop: 120, statusHeight: 70,
            firstRowTop: 350, rowHeight: 72);

        Assert.NotNull(target);
        Assert.True(target <= 120);
        Assert.True(350 - target + 72 <= viewportHeight);
    }

    [Fact]
    public void TargetIsClampedToTheScrollableRange()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            statusTop: 250, statusHeight: 70,
            firstRowTop: 410, rowHeight: 92);

        Assert.Equal(extentHeight - viewportHeight, target);
    }

    [Fact]
    public void VisibleRowDoesNotChangeTheViewport()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 18,
            statusTop: 200, statusHeight: 70,
            firstRowTop: 240, rowHeight: 92);

        Assert.Null(target);
    }

    [Fact]
    public void RowPriorityWinsWhenWarningAndFullRowCannotBothFit()
    {
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            viewportHeight, extentHeight, currentOffset: 0,
            statusTop: 80, statusHeight: 82,
            firstRowTop: 375.5, rowHeight: 92);

        Assert.Equal(110.5, target);
        Assert.True(375.5 - target + 92 <= viewportHeight);
        Assert.True(80 - target < 0);
    }
}
