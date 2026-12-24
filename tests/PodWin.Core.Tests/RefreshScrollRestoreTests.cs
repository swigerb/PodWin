using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RefreshScrollRestoreTests
{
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
    public void AnchorKeepsItsDistanceFromTheTopWhenTheHeightAboveItChanges()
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
