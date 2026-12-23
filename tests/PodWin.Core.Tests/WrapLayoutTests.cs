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

    // The Images toolbar in a language with long labels, in the 790 DIP of the smallest window (-ImagePull -PseudoLocale at
    // 200% text, wave1m and wave1n): the search and Refresh share the first line, Remove unused images and Pull image the
    // second, and Load archive is alone on the last. The line of the button that made a pull is the second one.
    [Fact]
    public void TheLineOfTheButtonsThatMadeAResultIsNotAlwaysTheLastLine()
    {
        double[] widths = [220, 300, 330, 210, 250];
        var lines = WrapLayout.Lines(widths, 790, 12);
        double[] tops = [0, 54.5, 109];

        Assert.Equal([0, 0, 1, 1, 2], lines);
        // Pull image (3) and Load archive (4): the first line that holds one of them, in whatever order they are given.
        Assert.Equal(54.5, WrapLayout.FirstLineTop(lines, tops, [3, 4]));
        Assert.Equal(54.5, WrapLayout.FirstLineTop(lines, tops, [4, 3]));
        Assert.Equal(54.5, WrapLayout.FirstLineTop(lines, tops, [3]));
        Assert.Equal(109, WrapLayout.FirstLineTop(lines, tops, [4]));
        // Where both are on the last line, as in English, it is the last line.
        Assert.Equal(54.5, WrapLayout.FirstLineTop(WrapLayout.Lines([220, 105, 290, 155, 178], 738, 12), [0, 54.5], [3, 4]));
    }

    [Fact]
    public void ALineIsOnlyFoundForItemsThatAreShownAndArranged()
    {
        int[] lines = [0, 0, 1, 1, 2];

        Assert.Null(WrapLayout.FirstLineTop(lines, [0, 54.5, 109], []));
        Assert.Null(WrapLayout.FirstLineTop(lines, [0, 54.5, 109], [-1, 5]));
        // Lines that were not arranged yet have no top.
        Assert.Null(WrapLayout.FirstLineTop(lines, [0], [3, 4]));
        Assert.Equal(0, WrapLayout.FirstLineTop(lines, [0], [3, 1]));
        Assert.Null(WrapLayout.FirstLineTop([], [], [0]));
    }
}
