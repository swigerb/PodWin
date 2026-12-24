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

    // The usual split, with no result open: at 1200x800 and 200% text the page is 465 high, the controls get 279 and one
    // stacked row stays whole below them. An open result takes more (see AnOpenResultTakesWhatItNeedsAndTheListKeepsAtLeastHalfARow).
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

    // A stacked row is 87 DIP high at 200% text (wave1e-t200). One row and the gap above it is the room that the list
    // keeps while a result is open, and half a row is the least it keeps when the page is too short for both.
    [Theory]
    [InlineData(1, 76, 44)]
    [InlineData(2, 100, 56)]
    [InlineData(2.25, 106, 59)]
    public void TheListKeepsOneStackedRowAndTheGapAboveIt(double scale, double room, double roomAtFloor)
    {
        Assert.Equal(room, ImagesVerticalBudget.ListRoom(scale, rowsStacked: true));
        Assert.Equal(roomAtFloor, ImagesVerticalBudget.ListRoomAtFloor(scale, rowsStacked: true));
        Assert.Equal(12 + 96 * scale, ImagesVerticalBudget.ListRoom(scale, rowsStacked: false));
    }

    // Measured at 200% text in the VM. The page is 465 DIP high at 1200 x 800 and 312 at 900 x 640. The button row
    // is 46.5 high, a gap of 12 follows it, and a result is 96 plus 33.2 for each line of its text: the completed pull
    // has 2 lines, the canceled one 4 and the failed one 5 at the width of 1200 x 800. The rule is on ImagesVerticalBudget.
    [Theory]
    // 1200 x 800: the failed pull is the tallest result and fits with its buttons. The completed one fits inside the
    // usual split, which stays.
    [InlineData(465, 222, 162.4, 279, ResultFit.ButtonsAndResult)]
    [InlineData(465, 286.9, 228.8, 286.9, ResultFit.ButtonsAndResult)]
    [InlineData(465, 320.5, 262, 320.5, ResultFit.ButtonsAndResult)]
    // 900 x 640: the buttons no longer fit with the result and one row, so the whole result with its own action wins.
    [InlineData(312, 222, 162.4, 162.4, ResultFit.ResultOnly)]
    [InlineData(312, 254.1, 195.6, 195.6, ResultFit.ResultOnly)]
    // A result that doesn't fit beside half a row is cut off: its text starts at the top and the page scrolls to the rest.
    [InlineData(312, 320.5, 262, 256, ResultFit.ResultCutOff)]
    public void AnOpenResultTakesWhatItNeedsAndTheListKeepsAtLeastHalfARow(
        double host, double withButtons, double alone, double expectedCap, ResultFit expectedFit)
    {
        var space = new ResultSpace(withButtons, alone);

        Assert.True(ImagesVerticalBudget.TryControlCap(host, 2, rowsStacked: true, space, out var cap));
        Assert.Equal(expectedCap, cap, 0.01);
        Assert.Equal(expectedFit, ImagesVerticalBudget.Fit(host, 2, rowsStacked: true, space));
        // The list keeps at least half a row.
        Assert.True(host - cap >= ImagesVerticalBudget.ListRoomAtFloor(2, rowsStacked: true) - 0.01);
    }

    [Fact]
    public void WithoutAResultTheUsualSplitReturns()
    {
        Assert.True(ImagesVerticalBudget.TryControlCap(465, 2, rowsStacked: true, null, out var closed));
        Assert.Equal(ImagesVerticalBudget.ControlCap(465, 2, rowsStacked: true), closed);
        Assert.Equal(279, closed);
        Assert.Equal(279, new ImagesControlsCapState().TryApply(465, 2, rowsStacked: true));

        var state = new ImagesControlsCapState();
        Assert.Equal(320.5, state.TryApply(465, 2, rowsStacked: true, new ResultSpace(320.5, 262)));
        // The result closes: the cap goes back by itself, with no memory of the larger one.
        Assert.Equal(279, state.TryApply(465, 2, rowsStacked: true, null));
    }

    // A result that was not measured, or measured wrongly, changes nothing.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 100)]
    [InlineData(double.NaN, 100)]
    [InlineData(200, double.PositiveInfinity)]
    [InlineData(100, 200)]
    public void AResultThatWasNotMeasuredChangesNothing(double withButtons, double alone)
    {
        Assert.True(ImagesVerticalBudget.TryControlCap(465, 2, rowsStacked: true, new ResultSpace(withButtons, alone), out var cap));
        Assert.Equal(279, cap);
    }

    // The rule at every result height. A result that the page can show whole is shown whole. The buttons join it when
    // the list can still keep a row. The list is never left with less than half a row, and the usual split never shrinks.
    [Theory]
    [InlineData(465, 2.0)]
    [InlineData(312, 2.0)]
    [InlineData(465, 2.25)]
    [InlineData(312, 2.25)]
    [InlineData(465, 1.0)]
    public void TheCapShowsAResultWholeWhenThePageCanAndNeverEmptiesTheList(double host, double scale)
    {
        var usual = ImagesVerticalBudget.ControlCap(host, scale, rowsStacked: true);
        for (var alone = 60.0; alone <= 500; alone += 20)
        {
            var space = new ResultSpace(alone + 58.5, alone);
            Assert.True(ImagesVerticalBudget.TryControlCap(host, scale, rowsStacked: true, space, out var cap));
            var label = $"host {host}, scale {scale}, result {alone}: cap {cap}";

            Assert.True(cap >= usual - 0.01, label);
            Assert.True(host - cap >= Math.Min(host - usual, ImagesVerticalBudget.ListRoomAtFloor(scale, true)) - 0.01, label);
            switch (ImagesVerticalBudget.Fit(host, scale, rowsStacked: true, space))
            {
                case ResultFit.ButtonsAndResult:
                    Assert.True(cap >= space.WithButtons - 0.01, label);
                    Assert.True(host - cap >= Math.Min(host - usual, ImagesVerticalBudget.ListRoom(scale, true)) - 0.01, label);
                    break;
                case ResultFit.ResultOnly:
                    Assert.True(cap >= space.Alone - 0.01, label);
                    break;
                default:
                    Assert.True(space.Alone > host - ImagesVerticalBudget.ListRoomAtFloor(scale, true) - 0.01, label);
                    Assert.Equal(Math.Max(usual, host - ImagesVerticalBudget.ListRoomAtFloor(scale, true)), cap, 0.01);
                    break;
            }
        }
    }
}
