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

    // A child that the row skipped while it was collapsed was never measured, and when it became visible it was measured again with no
    // room, found itself the same size as before and told the row nothing. Cancel search in Pull image starts collapsed and never showed.
    // The row measures every child with the room that it would have, collapsed or not, as a StackPanel does. Only a window shows the
    // difference (-ImagePicker waits for the button), so the row's code is read here.
    [Fact]
    public void ARowMeasuresEveryChildWithItsRoomBeforeItSkipsTheCollapsedOnes()
    {
        var row = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "WrapRow.cs")).ReplaceLineEndings("\n");
        var measure = row.IndexOf("child.Measure(new Size(availableSize.Width, double.PositiveInfinity));", StringComparison.Ordinal);
        var collapsed = row.IndexOf("if (child.Visibility == Visibility.Collapsed)", StringComparison.Ordinal);

        Assert.True(measure > 0 && collapsed > 0);
        Assert.True(measure < collapsed, "The row skips a collapsed child before it has measured it.");
        Assert.Equal(1, row.Split("child.Measure(", StringSplitOptions.None).Length - 1);
    }

    // The last item of a line can ask for the end of the line, so that the button of a header stays at the end of it.
    [Fact]
    public void TheLastItemOfASharedLineCanSitAtTheEndAndOneThatIsAloneStartsTheLine()
    {
        double[] widths = [140, 120, 100];

        Assert.Equal([0, 148, 420], WrapLayout.Starts(widths, 520, 8, lastAtEnd: true));
        // Items that don't ask for it follow each other.
        Assert.Equal([0, 148, 276], WrapLayout.Starts(widths, 520, 8, lastAtEnd: false));
        Assert.Equal([0, 148], WrapLayout.Starts([140, 120], 520, 8, lastAtEnd: false));
        // Alone on its line, it starts the line.
        Assert.Equal([0], WrapLayout.Starts([330], 520, 8, lastAtEnd: true));
        Assert.Empty(WrapLayout.Starts([], 520, 8, lastAtEnd: true));
        // It never overlaps the item before it: where the line is exactly full or too full, the items keep following each other.
        Assert.Equal([0, 212], WrapLayout.Starts([204, 308], 520, 8, lastAtEnd: true));
        Assert.Equal([0, 308], WrapLayout.Starts([300, 300], 520, 8, lastAtEnd: true));
    }

    // The Agent connection card: heading, status and action. At 100% text all three share a line and the action stands at the
    // end of the row. At 200% text the action doesn't fit beside the other two, and it moves below them to the start of its own
    // line, while the heading keeps its natural width instead of being squeezed into the room that the action leaves.
    [Fact]
    public void TheActionOfTheConnectionCardStaysAtTheEndOfTheRowAndMovesBelowTheHeadingWhenItDoesNotFit()
    {
        double[] normal = [140, 120, 100];
        double[] large = [240, 170, 318];

        Assert.Equal([0, 0, 0], WrapLayout.Lines(normal, 560, 8));
        Assert.Equal([0, 148, 460], WrapLayout.Starts(normal, 560, 8, lastAtEnd: true));
        Assert.Equal([0, 0, 1], WrapLayout.Lines(large, 560, 8));
        Assert.Equal([0, 248], WrapLayout.Starts(large[..2], 560, 8, lastAtEnd: false));
        Assert.Equal([0], WrapLayout.Starts(large[2..], 560, 8, lastAtEnd: true));
    }

    // The tests above cover the rule, so the row has to place its lines by it.
    [Fact]
    public void TheRowPlacesTheItemsOfEachLineWithTheRuleThatTheTestsCover()
    {
        var row = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "WrapRow.cs")).ReplaceLineEndings("\n");

        Assert.Matches(
            @"WrapLayout\.Starts\(\[\.\. row\.Select\(item => item\.Width\)\], finalSize\.Width, ColumnSpacing, row\[\^1\]\.AtEnd\)",
            row);
        Assert.Contains("GetAlignEnd(child)", row, StringComparison.Ordinal);
    }
}
