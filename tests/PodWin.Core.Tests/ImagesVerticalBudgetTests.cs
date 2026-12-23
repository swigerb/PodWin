using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagesVerticalBudgetTests
{
    [Fact]
    public void Text200ReservesMoreListRoomThanLight()
    {
        var light = ImagesVerticalBudget.ControlCap(500, 1);
        var text200 = ImagesVerticalBudget.ControlCap(500, 2);

        Assert.Equal(300, light);
        Assert.Equal(268, text200);
        Assert.True(text200 < light);
    }

    [Fact]
    public void ShortHostKeepsTheOneRowBudgetFirst()
    {
        Assert.Equal(84, ImagesVerticalBudget.ControlCap(200, 1));
    }

    [Fact]
    public void TallHostUsesTheSixtyPercentShare()
    {
        Assert.Equal(600, ImagesVerticalBudget.ControlCap(1000, 2));
    }

    [Theory]
    [InlineData(146, 2, 73)]
    [InlineData(100, 2, 50)]
    [InlineData(220, 2, 96)]
    [InlineData(130, 1, 48)]
    [InlineData(20, 1, 10)]
    public void AShortPageKeepsRoomForItsControlsAndItsList(double hostHeight, double scale, double expected)
    {
        Assert.True(ImagesVerticalBudget.TryControlCap(hostHeight, scale, rowsStacked: false, out var cap));
        Assert.Equal(expected, cap);
        Assert.True(hostHeight - cap > 0);
    }

    // At 1200x800 and 200% text the page is 465 high. Pull image and its result need 249 of it.
    [Fact]
    public void StackedRowsLeaveRoomForPullImageAndItsResult()
    {
        Assert.Equal(233, ImagesVerticalBudget.ControlCap(465, 2));
        Assert.Equal(279, ImagesVerticalBudget.ControlCap(465, 2, rowsStacked: true));
        Assert.Equal(279, new ImagesControlsCapState().TryApply(465, 2, rowsStacked: true));
        // One stacked row stays whole below them: 115 high, after a gap of 12.
        Assert.True(465 - ImagesVerticalBudget.ControlCap(465, 2, rowsStacked: true) >= 127);
        Assert.True(374 - ImagesVerticalBudget.ControlCap(374, 2, rowsStacked: true) >= 127);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidHostDoesNotApplyACollapsingCap(double hostHeight)
    {
        Assert.False(ImagesVerticalBudget.TryControlCap(hostHeight, 2, rowsStacked: false, out var cap));
        Assert.Equal(0, cap);
    }

    [Fact]
    public void ScaleChangeRequestsARecapOnlyForANewEffectiveScale()
    {
        Assert.True(ImagesVerticalBudget.ShouldRecomputeForScaleChange(1, 2));
        Assert.False(ImagesVerticalBudget.ShouldRecomputeForScaleChange(1, 1));
        Assert.False(ImagesVerticalBudget.ShouldRecomputeForScaleChange(0.5, 1));
        Assert.True(ImagesVerticalBudget.ShouldRecomputeForScaleChange(
            double.NaN, 1));
        Assert.False(ImagesVerticalBudget.ShouldRecomputeForScaleChange(
            1, double.PositiveInfinity));
    }

    [Fact]
    public void CapStateSkipsInvalidHostsWithoutRecordingAnApplication()
    {
        var state = new ImagesControlsCapState();

        Assert.Null(state.TryApply(0, 2));
        Assert.True(state.ShouldRecompute(2));
    }

    [Fact]
    public void CapStateRecapsAfterASizeChangedApplicationAndScaleChange()
    {
        var state = new ImagesControlsCapState();

        var firstCap = state.TryApply(500, 2);

        Assert.Equal(268, firstCap);
        Assert.True(state.ShouldRecompute(1));
        Assert.Equal(300, state.TryApply(500, 1));
        Assert.False(state.ShouldRecompute(1));
    }

    [Fact]
    public void ScaleChangeComputationReservesTheRowBudget()
    {
        Assert.True(ImagesVerticalBudget.TryControlCap(500, 2, rowsStacked: false, out var cap));
        Assert.Equal(268, cap);
    }
}
