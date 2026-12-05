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
}
