using System.Text.RegularExpressions;
using System.Xml.Linq;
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
        Assert.Contains("shown = null;\n            EndReveal();", apply, StringComparison.Ordinal);
        Assert.Matches(@"if \(isNewResult\)\s*\{\s*StartReveal\(\);", apply);
        Assert.DoesNotContain("revealTimer is not null", apply, StringComparison.Ordinal);
    }

    // A bar can't show a result while its page is away, and a person can leave within the window. Leaving ends the checks
    // and keeps the debt, coming back starts them as late work, and only a window that ran out on screen, the person, or a
    // result that closed pays it. A result that was shown whole is not shown again when the person returns.
    [Fact]
    public void TheBarShowsAResultThatItOwesWhenItIsBackAndNeverShowsItTwice()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        string Method(string signature)
        {
            var begin = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(begin > 0, signature);
            return code[begin..code.IndexOf("\n    }\n", begin, StringComparison.Ordinal)];
        }
        var startReveal = Method("    private void StartReveal()");
        var stopReveal = Method("    private void StopReveal()");
        var endReveal = Method("    private void EndReveal()");
        var resume = Method("    private void ResumeReveal()");
        var tick = Method("    private void RevealTimer_Tick(");

        // A reveal that is asked for is owed, also by a bar that can't show anything now. It starts only on screen.
        Assert.True(startReveal.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) <
            startReveal.IndexOf("pendingReveal.Owe();", StringComparison.Ordinal));
        Assert.True(startReveal.IndexOf("pendingReveal.Owe();", StringComparison.Ordinal) <
            startReveal.IndexOf("if (!IsLoaded)", StringComparison.Ordinal));
        Assert.True(startReveal.IndexOf("if (!IsLoaded)", StringComparison.Ordinal) <
            startReveal.IndexOf("CreateTimer()", StringComparison.Ordinal));
        // Leaving the window ends the checks and pays nothing.
        Assert.DoesNotContain("pendingReveal", stopReveal, StringComparison.Ordinal);
        Assert.Contains("Unloaded += (_, _) =>\n        {\n            if (!IsLoaded)\n                StopReveal();\n        };", code, StringComparison.Ordinal);
        // Coming back starts the checks for a result that is still owed and open, unless the window is closing. A result that
        // was shown is shown again only by a page that asks for it (ReframesResult), and not once the person took over.
        Assert.Contains("Loaded += (_, _) => AppShutdown.Run(this, Resume);", code, StringComparison.Ordinal);
        Assert.Contains(
            "if (pendingReveal.StartsOnReturn(Bar.IsOpen, AppShutdown.HasBegun))\n        {\n            StartReveal();\n            return;\n        }\n" +
            "        pendingReveal.Return();\n        Reframe();", resume, StringComparison.Ordinal);
        // The checks end for good in EndReveal, which pays, and a window that ran out pays only if the bar was on screen.
        Assert.Contains("StopReveal();\n        pendingReveal.Pay();", endReveal, StringComparison.Ordinal);
        Assert.Contains("StopReveal();\n                pendingReveal.WindowRanOut(IsLoaded);", tick, StringComparison.Ordinal);
        // Nothing else touches the debt.
        Assert.Equal(
            ["CanReframe", "KeepsWatching", "Owe", "Pause", "Pay", "Return", "StartsOnReturn", "TakeOver", "WindowRanOut"],
            System.Text.RegularExpressions.Regex.Matches(code, @"pendingReveal\.(\w+)")
                .Select(match => match.Groups[1].Value).Order().ToArray());
    }

    // A page that changes the room of its result after the window ran out asks the bar to show the result again. The Images
    // page does, with the cap of its controls, and the Volumes page, when the window shrinks. The bar answers only while the
    // page is on screen, no reveal runs, and the person has not taken over or paused it.
    [Fact]
    public void ThePageThatChangesTheRoomOfItsResultGetsItShownAgainUnlessThePersonTookOver()
    {
        var code = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var start = code.IndexOf("    public void Reframe()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var reframe = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        var takeOver = code[code.IndexOf("    private void TakeOver()", StringComparison.Ordinal)..];
        takeOver = takeOver[..takeOver.IndexOf("\n    }\n", StringComparison.Ordinal)];

        Assert.Matches(
            @"if \(ReframesResult && revealWindow is null && IsLoaded && pendingReveal\.CanReframe\(Bar\.IsOpen, AppShutdown\.HasBegun\)\)\s*StartReveal\(\);",
            reframe);
        // The person is heard before the reveal stops listening, so a take over also takes the listening away.
        Assert.Contains("pendingReveal.TakeOver();\n        StopReveal();", takeOver, StringComparison.Ordinal);

        var page = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs")).ReplaceLineEndings("\n");
        Assert.Contains("ImagesOutcomeBar.ReframesResult = true;", page, StringComparison.Ordinal);
        // The room of the result changes with the size of the controls and with anything above it, and everything above it is
        // one stack (ImagesControlsStack): the toolbar, the bar of a session switch and the result. The cap follows it, and the
        // result is shown again. The toolbar and the bar have no hooks of their own.
        Assert.Contains("ImagesControlsViewport.SizeChanged += (_, _) => ImagesOutcomeBar.Reframe();", page, StringComparison.Ordinal);
        Assert.DoesNotContain("ImagesToolbar.SizeChanged", page, StringComparison.Ordinal);
        Assert.DoesNotContain("ImagesOutcomeBar.SizeChanged", page, StringComparison.Ordinal);
        var markup = XDocument.Parse(SourceTree.Read(Path.Combine("src", "PodWin.App", "ImagesPage.xaml")));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var viewer = markup.Descendants(ui + "ScrollViewer").Single(element => (string?)element.Attribute(xaml + "Name") == "ImagesControlsViewport");
        var stack = Assert.Single(viewer.Elements());
        Assert.Equal("StackPanel", stack.Name.LocalName);
        Assert.Equal("ImagesControlsStack", (string?)stack.Attribute(xaml + "Name"));
        foreach (var child in new[] { "ImagesToolbar", "ImagesSessionSwitchBar", "ImagesOutcomeBar" })
            Assert.Contains(stack.Elements(), element => (string?)element.Attribute(xaml + "Name") == child);
        // The Volumes page asks too (#391): its result is cut off when the window shrinks after the reveal ran out.
        var volumes = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "VolumesPage.xaml.cs"));
        Assert.Contains("VolumesOutcomeBar.ReframesResult = true;", volumes, StringComparison.Ordinal);
        Assert.Contains("VolumesControlsViewport.SizeChanged += (_, _) => VolumesOutcomeBar.Reframe();", volumes, StringComparison.Ordinal);
        Assert.Contains("VolumesControlsStack.SizeChanged += (_, _) => VolumesOutcomeBar.Reframe();", volumes, StringComparison.Ordinal);
        // The result and everything above it are in the one stack that the page listens to.
        var volumesMarkup = XDocument.Parse(SourceTree.Read(Path.Combine("src", "PodWin.App", "VolumesPage.xaml")));
        var volumesViewer = volumesMarkup.Descendants(ui + "ScrollViewer")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "VolumesControlsViewport");
        var volumesStack = Assert.Single(volumesViewer.Elements());
        Assert.Equal("VolumesControlsStack", (string?)volumesStack.Attribute(xaml + "Name"));
        foreach (var child in new[] { "VolumesToolbar", "VolumesOutcomeBar" })
            Assert.Contains(volumesStack.Elements(), element => (string?)element.Attribute(xaml + "Name") == child);
        // Only those pages ask. The other pages keep the reveal that they had.
        foreach (var other in Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.xaml.cs", SearchOption.AllDirectories)
                     .Where(path => !path.EndsWith("ImagesPage.xaml.cs", StringComparison.Ordinal) &&
                                    !path.EndsWith("VolumesPage.xaml.cs", StringComparison.Ordinal) &&
                                    !path.EndsWith("OutcomeBar.xaml.cs", StringComparison.Ordinal)))
            Assert.DoesNotContain("ReframesResult", SourceTree.ReadCode(Path.GetRelativePath(SourceTree.Root(), other)), StringComparison.Ordinal);
    }

    // WinUI scrolls an element that gets keyboard focus into view with 20 DIP around it. A page gives the focus back to the
    // button that started an operation while the bar of its result frames the controls, and a scroll then moves them under
    // the result that the bar had placed: the buttons and the result no longer fit together at 200% text, and a result that
    // comes first in the smallest window was pushed out of view. Programmatic focus scrolls nothing, and every page with a
    // result bar gives focus back through FocusRestorer.Return.
    [Fact]
    public void EveryPageWithAResultBarGivesFocusBackWithoutAScrollThatMovesTheFramedResult()
    {
        var helper = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "FocusRestorer.cs")).ReplaceLineEndings("\n");
        Assert.Contains(
            "public static void Return(FocusRestoration state, Control target) =>\n        Restore(state, target, FocusState.Programmatic);",
            helper, StringComparison.Ordinal);

        // Every focus that these pages set asks for no scroll, and every return of focus goes through that one method.
        foreach (var name in new[] { "ContainersPage", "ImagesPage", "NetworksPage", "VolumesPage" })
        {
            var page = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", name + ".xaml.cs")).ReplaceLineEndings("\n");
            Assert.False(Regex.IsMatch(page, @"\.Focus\((?!FocusState\.Programmatic\))"), name);
            Assert.DoesNotContain("FocusState.Keyboard", page, StringComparison.Ordinal);
            Assert.DoesNotContain("FocusRestorer.Restore(", page, StringComparison.Ordinal);
        }

        // A pull and a load end with it, after the operation and not only after a dialog that was declined.
        var images = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs")).ReplaceLineEndings("\n");
        foreach (var (handler, launcher) in new[] { ("Pull_Click", "ImagesPullOpenButton"), ("Load_Click", "ImagesLoadOpenButton") })
        {
            var start = images.IndexOf($"private async void {handler}(", StringComparison.Ordinal);
            Assert.True(start > 0, handler);
            var body = images[start..images.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
            Assert.EndsWith($"FocusRestorer.Return(pullFocus, {launcher});", body.TrimEnd(), StringComparison.Ordinal);
        }
        // The read that the empty state offers ends with it too.
        var volumes = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "VolumesPage.xaml.cs")).ReplaceLineEndings("\n");
        Assert.Contains("FocusRestorer.Return(emptyStateReadFocus, target);", volumes, StringComparison.Ordinal);
    }

    // The Storage card has the same hazard. It gives the focus back to the Compact button that started a compaction while the
    // bar of its result is open, and the keyboard focus that it asked for once scrolled the page by 20 DIP under the result: at
    // 200% text the canceled compaction lost its title. The focus that follows the start of a compaction is the one that has to
    // scroll, because no result is open then and the person has to see Cancel compaction.
    [Fact]
    public void TheStorageCardGivesFocusBackAfterACompactionWithoutAScrollThatMovesTheResult()
    {
        var card = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "Controls", "StorageCard.xaml.cs")).ReplaceLineEndings("\n");
        var start = card.IndexOf("private void ViewModel_CompactionEnded(", StringComparison.Ordinal);
        Assert.True(start > 0, "ViewModel_CompactionEnded");
        var ended = card[start..card.IndexOf("\n    }\n", start, StringComparison.Ordinal)];

        Assert.Contains("FocusRestorer.Restore(focus, target, FocusState.Programmatic);", ended, StringComparison.Ordinal);
        Assert.DoesNotContain("FocusState.Keyboard", ended, StringComparison.Ordinal);
        // Two returns of focus in all: the Cancel button when a compaction starts, and the button that started it.
        Assert.Equal(2, Regex.Count(card, @"FocusRestorer\.Restore\("));
        Assert.Contains("FocusRestorer.Restore(focus, CompactCancelButton)", card, StringComparison.Ordinal);
    }
}
