using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class EnvironmentTileLayoutTests
{
    [Theory]
    [InlineData(960, 1.0, true)]
    [InlineData(959.9, 1.0, false)]
    [InlineData(900, 1.0, false)]
    [InlineData(1200, 1.0, true)]
    [InlineData(1200, 1.49, true)]
    [InlineData(1200, 1.5, false)]
    [InlineData(1200, 2.0, false)]
    [InlineData(1200, 0.8, true)]
    [InlineData(1200, double.NaN, true)]
    [InlineData(double.NaN, 1.0, false)]
    [InlineData(0, 1.0, false)]
    [InlineData(-1, 1.0, false)]
    public void UseTwoColumnsFollowsWidthAndTextScale(double width, double scale, bool expected)
    {
        Assert.Equal(expected, EnvironmentTileLayout.UseTwoColumns(width, scale, 960));
    }
}
