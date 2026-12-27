using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RowFocusReturnTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1400)]
    public void ARowThatLostTheFocusToWinUiGetsItBackAlsoWhenThatHappensLate(long elapsed) =>
        Assert.Equal(RowFocusStep.Focus, RowFocusReturn.Next(false, false, true, RowFocusPlace.Parked, elapsed));

    [Fact]
    public void ARowThatHasTheFocusIsOnlyWatched() =>
        Assert.Equal(RowFocusStep.Wait, RowFocusReturn.Next(false, false, true, RowFocusPlace.OnRow, 200));

    [Theory]
    [InlineData(true, false, true, RowFocusPlace.Parked, 0)]
    [InlineData(false, true, true, RowFocusPlace.Parked, 0)]
    [InlineData(false, false, false, RowFocusPlace.Parked, 0)]
    [InlineData(false, false, true, RowFocusPlace.Elsewhere, 0)]
    [InlineData(false, false, true, RowFocusPlace.Parked, RowFocusReturn.SettleMilliseconds)]
    [InlineData(false, false, true, RowFocusPlace.OnRow, RowFocusReturn.SettleMilliseconds)]
    public void ItEndsWhenThePersonMovedOnADialogOpenedTheRowIsGoneOrTheTimeIsOver(
        bool movedOn, bool dialog, bool listed, RowFocusPlace place, long elapsed) =>
        Assert.Equal(RowFocusStep.Stop, RowFocusReturn.Next(movedOn, dialog, listed, place, elapsed));
}
