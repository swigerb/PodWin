using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The Images page gives its controls the room that an open result needs, and measures the result when it opens. A page that is
// still settling is measured in a layout that is not final, and the toolbar above the result can grow after that without the
// result changing size. The bar looks at the result for as long as the layout changes, and tells the page when what it needs
// is not what the page was told.
public sealed class ImagesResultSpaceTests
{
    private static readonly ResultSpace measured = new(290, 211);

    [Fact]
    public void ASpaceThatIsTheSameOrWithinHalfADipIsNoChange()
    {
        Assert.False(ImagesVerticalBudget.SpaceChanged(measured, new ResultSpace(290, 211)));
        Assert.False(ImagesVerticalBudget.SpaceChanged(measured, new ResultSpace(290.4, 211.4)));
        Assert.False(ImagesVerticalBudget.SpaceChanged(null, null));
    }

    [Theory]
    [InlineData(325, 211)]
    [InlineData(290, 229)]
    [InlineData(290.5, 211)]
    [InlineData(289.5, 211)]
    public void ALargerOrSmallerSpaceOfEitherKindIsAChangeThatTheCapHasToFollow(double withButtons, double alone)
    {
        Assert.True(ImagesVerticalBudget.SpaceChanged(measured, new ResultSpace(withButtons, alone)));
    }

    [Fact]
    public void AResultThatWasMeasuredAndIsNotLaidOutAnyMoreIsAChangeAndSoIsTheFirstMeasure()
    {
        Assert.True(ImagesVerticalBudget.SpaceChanged(measured, null));
        Assert.True(ImagesVerticalBudget.SpaceChanged(null, measured));
    }

    // The cap that the page gives follows the space: the result that grew from 290 to 343 DIP needs the cap that it grew to,
    // where the stale cap cut its last 53 DIP off, and the page that has room for it gives it.
    [Fact]
    public void TheCapGrowsWithTheSpaceThatTheResultNeedsNow()
    {
        const double host = 469;
        const double scale = 2;

        ImagesVerticalBudget.TryControlCap(host, scale, rowsStacked: true, new ResultSpace(290, 211), out var stale);
        ImagesVerticalBudget.TryControlCap(host, scale, rowsStacked: true, new ResultSpace(343, 229), out var current);

        Assert.True(ImagesVerticalBudget.SpaceChanged(new ResultSpace(290, 211), new ResultSpace(343, 229)));
        Assert.Equal(290, stale);
        Assert.Equal(343, current);
    }

    [Fact]
    public void TheBarReportsAChangedSpaceWhileItRevealsAndThePageFollowsItsToolbar()
    {
        var bar = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var page = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs")).ReplaceLineEndings("\n");

        // One look measures the result the way the page does, and asks the one tested rule whether it is what the page knows.
        var look = bar[bar.IndexOf("    private void RevealOnce(", StringComparison.Ordinal)..];
        look = look[..look.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("var space = SpaceOf(top, buttons);", look, StringComparison.Ordinal);
        Assert.Contains("ResultChanged is not null && ImagesVerticalBudget.SpaceChanged(reportedSpace, space)", look, StringComparison.Ordinal);
        Assert.Contains("reportedSpace = space;", look, StringComparison.Ordinal);
        Assert.Contains("RaiseResultChanged();", look, StringComparison.Ordinal);
        Assert.True(look.IndexOf("SpaceChanged(", StringComparison.Ordinal) < look.IndexOf("ChangeView(", StringComparison.Ordinal),
            "the page is told before the view is corrected");

        // The page's own measure and the bar's look are one: the same function, and what the page measured counts as told.
        var measure = bar[bar.IndexOf("    public ResultSpace? MeasureSpace()", StringComparison.Ordinal)..];
        measure = measure[..measure.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("return reportedSpace = null;", measure, StringComparison.Ordinal);
        Assert.Contains("return reportedSpace = SpaceOf(", measure, StringComparison.Ordinal);

        // A result that closes forgets what the page was told, and anything above an open result that grows moves it: the
        // toolbar, the bar of a session switch and the result are one stack, and the cap follows it (ImagesControlsStack).
        Assert.Contains("shown = null;\n            EndReveal();\n            reportedSpace = null;", bar, StringComparison.Ordinal);
        Assert.Matches(
            @"ImagesControlsStack\.SizeChanged \+= \(_, _\) =>\s*\{\s*UpdateImagesControlsCap\(\);\s*ImagesOutcomeBar\.Reframe\(\);\s*\};",
            page);
    }
}
