using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class OutcomeRevealTests
{
    private static readonly OutcomePresentation warning = new(
        OutcomeSeverity.Warning, "Image pulled. Inventory refresh failed.", "Refresh inventory to see the current list.", true);

    [Fact]
    public void AResultThatOpensIsBroughtIntoViewAndTheSameResultAgainIsNot()
    {
        var shown = ShownOutcome.Of(warning, showsTitle: true);

        Assert.True(OutcomeReveal.IsNewResult(null, shown));
        Assert.False(OutcomeReveal.IsNewResult(shown, ShownOutcome.Of(warning with { }, showsTitle: true)));
    }

    // Whatever a person can see change makes the open result another one: a new look, a new text or a button that
    // appears or goes. How long ago the result opened doesn't come into it.
    [Theory]
    [InlineData("severity")]
    [InlineData("title")]
    [InlineData("message")]
    [InlineData("button")]
    public void AnythingThatShowsMakesTheOpenResultAnotherOne(string change)
    {
        var next = change switch
        {
            "severity" => warning with { Severity = OutcomeSeverity.Error },
            "title" => warning with { Title = "Image pulled" },
            "message" => warning with { Message = "Inventory refreshed." },
            _ => warning with { OffersRefresh = false }
        };

        Assert.True(OutcomeReveal.IsNewResult(ShownOutcome.Of(warning, true), ShownOutcome.Of(next, true)));
    }

    // A dialog shows the title itself, so a title that changes there shows nothing new in the bar. The other parts still do.
    [Fact]
    public void AChangeThatShowsNothingMovesNothing()
    {
        var shown = ShownOutcome.Of(warning, showsTitle: false);

        Assert.False(OutcomeReveal.IsNewResult(shown, ShownOutcome.Of(warning with { Title = "Another title" }, showsTitle: false)));
        Assert.True(OutcomeReveal.IsNewResult(shown, ShownOutcome.Of(warning with { Message = "Another message" }, showsTitle: false)));
    }

    // The flow that the Images page showed in wave1g-t200: a warning is open, the person presses Refresh inventory in it,
    // and the same banner turns into a success with another height and no button. That is another result.
    [Fact]
    public void PressingRefreshInventoryTurnsTheOpenWarningIntoAnotherResult()
    {
        var session = new RuntimeSession(70, "PodWin");
        var outcome = new OutcomeBannerViewModel(LocalizationTests.English);
        outcome.SetConnectedSession(session);
        outcome.Show(new(OperationResult.Succeeded, "Image pulled"), session, InventoryRefresh.Failed);
        var before = ShownOutcome.Of(outcome.Current!, showsTitle: true);

        outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddSeconds(1));
        var after = ShownOutcome.Of(outcome.Current!, showsTitle: true);

        Assert.Equal(OutcomeSeverity.Warning, before.Severity);
        Assert.Equal(OutcomeSeverity.Success, after.Severity);
        Assert.True(before.OffersRefresh);
        Assert.False(after.OffersRefresh);
        Assert.True(OutcomeReveal.IsNewResult(before, after));
    }

    // The bar asks the rule on every change of its result and brings the result into view again when it says so. A
    // window that an opening started, and that the press of a button ended long before, has no say in it.
    [Fact]
    public void TheBarBringsAChangedResultBackIntoViewWheneverItChanges()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var start = code.IndexOf("    private void Apply()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var apply = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];

        Assert.Contains("var next = ShownOutcome.Of(current, ShowsTitle);", apply, StringComparison.Ordinal);
        Assert.Contains("var isNewResult = OutcomeReveal.IsNewResult(shown, next);", apply, StringComparison.Ordinal);
        // What was compared is what is shown, and a closed bar remembers nothing.
        Assert.Contains("Bar.Title = next.Title;", apply, StringComparison.Ordinal);
        Assert.Contains("shown = null;\n            StopReveal();", apply, StringComparison.Ordinal);
        Assert.Contains("if (isNewResult)\n                StartReveal();", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("revealTimer is not null", apply, StringComparison.Ordinal);
    }
}
