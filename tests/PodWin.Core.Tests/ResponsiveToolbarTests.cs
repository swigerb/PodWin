using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ResponsiveToolbarTests
{
    [Fact]
    public void LeavesToolbarUncappedWhenNaturalHeightAndMinimumContentFit()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 640,
            naturalHeight: 101,
            minimumContentHeight: 96 + 24);

        Assert.True(double.IsPositiveInfinity(cap));
    }

    [Fact]
    public void YieldsOnlyTheHeightNeededToPreserveMinimumContent()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 300,
            naturalHeight: 220,
            minimumContentHeight: 96 + 24);

        Assert.Equal(180, cap);
    }

    [Fact]
    public void ReturnsZeroWhenHostIsSmallerThanMinimumContent()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 80,
            naturalHeight: 160,
            minimumContentHeight: 96);

        Assert.False(double.IsNaN(cap));
        Assert.True(cap >= 0);
        Assert.Equal(0, cap);
    }
}
