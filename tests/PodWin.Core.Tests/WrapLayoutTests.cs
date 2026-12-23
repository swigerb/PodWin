using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class WrapLayoutTests
{
    // Widths measured on the Images page: search from 220, Refresh, Remove unused, Pull, Load, then sort, filter, status.
    [Theory]
    [InlineData(1003, "0,0,0,0,0", new double[] { 220, 70, 157, 98, 112 })]
    [InlineData(792, "0,0,0,0,0", new double[] { 220, 70, 157, 98, 112 })]
    [InlineData(738, "0,0,0,1,1", new double[] { 220, 105, 290, 155, 178 })]
    [InlineData(452, "0,0,1,2,2", new double[] { 220, 105, 290, 155, 178 })]
    [InlineData(792, "0,0,0", new double[] { 182, 226, 214 })]
    [InlineData(738, "0,0,1", new double[] { 279, 337, 420 })]
    [InlineData(452, "0,1,2", new double[] { 279, 337, 420 })]
    public void ItemsWrapOnlyWhenTheyDoNotFit(double available, string expected, double[] widths) =>
        Assert.Equal(expected, string.Join(',', WrapLayout.Lines(widths, available, 12)));

    [Fact]
    public void AnItemThatExactlyFitsStaysAndOneThatIsTooWideGetsItsOwnLine()
    {
        Assert.Equal([0, 0], WrapLayout.Lines([100, 88], 200, 12));
        Assert.Equal([0, 1], WrapLayout.Lines([100, 89], 200, 12));
        Assert.Equal([0, 1, 2], WrapLayout.Lines([50, 500, 50], 200, 12));
        Assert.Empty(WrapLayout.Lines([], 200, 12));
    }
}
