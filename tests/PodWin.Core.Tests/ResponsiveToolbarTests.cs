using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ResponsiveToolbarTests
{
    [Theory]
    [InlineData(18, 6, true, 62)]
    [InlineData(18, 6, false, 126)]
    public void IncludesStatusAndSpacingAndSelectsMinimumForPageState(
        double statusHeight,
        double rowSpacing,
        bool isEmptyState,
        double expected)
    {
        var minimum = ResponsiveToolbar.CalculateMinimumContentHeight(
            statusHeight,
            rowSpacing,
            isEmptyState);

        Assert.Equal(expected, minimum);
    }

    [Fact]
    public void ReturnsInfinityWhenHostMinusMinimumExactlyMatchesNaturalHeight()
    {
        var minimum = ResponsiveToolbar.CalculateMinimumContentHeight(20, 8, true);

        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: minimum + 101,
            naturalHeight: 101,
            minimumContentHeight: minimum);

        Assert.True(double.IsPositiveInfinity(cap));
    }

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
    public void NeverClipsTheToolbarToPreserveMinimumContent()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 300,
            naturalHeight: 220,
            minimumContentHeight: 96 + 24);

        Assert.Equal(220, cap);
    }

    [Fact]
    public void KeepsBothToolbarRowsVisibleWhenLargeTextLeavesOnlyAPartialViewport()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 280,
            naturalHeight: 101,
            minimumContentHeight: 226);

        Assert.Equal(101, cap);
    }

    [Fact]
    public void RetainsNaturalToolbarHeightWhenHostIsSmallerThanMinimumContent()
    {
        var cap = ResponsiveToolbar.CalculateMaxHeight(
            hostHeight: 80,
            naturalHeight: 160,
            minimumContentHeight: 96);

        Assert.False(double.IsNaN(cap));
        Assert.Equal(160, cap);
    }
}
