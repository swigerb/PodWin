namespace PodWin.Core.Tests;

// A result bar ends its reveal when a person takes over. Tab from the navigation pane, an access key and a click put the focus
// into the viewer without a key or a click that the viewer sees, so the bar listens at the root of the window. It does not
// build the rule on GettingFocus: InputDevice reports the last input device of the person, not the device of that move, and
// the moves that WinUI makes by itself keep the focus state of the old focus, so a refresh that changes or removes the
// focused row would have ended the reveal of the result that it brought.
public sealed class RevealInputTests
{
    private static string Code(params string[] path) =>
        SourceTree.ReadCode(Path.Combine(path)).ReplaceLineEndings("\n");

    private static string Member(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start > 0, signature);
        return code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void TheBarHearsEveryKeyAndClickOfTheWindowAtItsRootEvenAfterAControlHandledThem()
    {
        var code = Code("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs");
        var watch = Member(code, "    private void WatchInput(");

        Assert.Contains("if (XamlRoot?.Content is { } root)", watch, StringComparison.Ordinal);
        Assert.Contains("root.AddHandler(PointerPressedEvent, revealPointerInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("root.AddHandler(KeyDownEvent, revealKeyInput, true);", watch, StringComparison.Ordinal);
        // The viewer keeps its own: a dialog is a popup outside the root, and the wheel only counts in the viewer.
        Assert.Contains("viewer.AddHandler(PointerPressedEvent, revealPointerInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("viewer.AddHandler(PointerWheelChangedEvent, revealPointerInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("viewer.AddHandler(KeyDownEvent, revealKeyInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("revealRoot = root;", watch, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDelegatesThatWereAddedAreTheOnesThatAreRemovedAndTheRootIsRememberedForIt()
    {
        var code = Code("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs");
        var unwatch = Member(code, "    private void UnwatchInput()");

        Assert.Contains("revealRoot = null;", unwatch, StringComparison.Ordinal);
        Assert.Contains("viewer.RemoveHandler(PointerPressedEvent, revealPointerInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("viewer.RemoveHandler(PointerWheelChangedEvent, revealPointerInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("viewer.RemoveHandler(KeyDownEvent, revealKeyInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(PointerPressedEvent, revealPointerInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(KeyDownEvent, revealKeyInput);", unwatch, StringComparison.Ordinal);
        // Nothing is asked of the elements of a window that is closing.
        Assert.True(
            unwatch.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) is var closing && closing > 0 &&
            unwatch.IndexOf("RemoveHandler(", StringComparison.Ordinal) > closing,
            "no handler is removed once the window is closing");
        Assert.Contains("revealPointerInput = RevealInput;", code, StringComparison.Ordinal);
        Assert.Contains("revealKeyInput = RevealInput;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new PointerEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new KeyEventHandler(", code, StringComparison.Ordinal);
    }

    // A click on the navigation pane takes the person to another page, within 1.5 seconds of a result and before the bar
    // learns that it left. The result is still owed when the page is back (PendingReveal), so that click only pauses the
    // reveal, and so does any other key or click that comes from outside the page. What the person does in the page ends it
    // for good.
    [Fact]
    public void AKeyOrAClickFromOutsideThePageOnlyPausesTheRevealAndTheResultIsShownWhenThePageIsBack()
    {
        var code = Code("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs");
        var input = Member(code, "    private void RevealInput(");
        var scope = Member(code, "    private DependencyObject? PageScope()");
        var stop = Member(code, "    private void StopReveal()");
        var end = Member(code, "    private void EndReveal()");

        Assert.Matches(
            @"if \(e\.OriginalSource is DependencyObject source && PageScope\(\) is \{ \} scope && VisualTree\.IsWithin\(source, scope\)\)\s*TakeOver\(\);\s*else\s*\{\s*StopReveal\(\);\s*pendingReveal\.Pause\(\);\s*\}",
            input);
        // The page is the one that holds the bar, and a bar that is on no page has its viewer.
        Assert.Contains("if (node is Page page)", scope, StringComparison.Ordinal);
        Assert.Contains("return revealViewer;", scope, StringComparison.Ordinal);
        // A pause keeps what the bar owes, and only the end pays it. What the person does in the page takes over.
        Assert.DoesNotContain("pendingReveal", stop, StringComparison.Ordinal);
        Assert.Contains("pendingReveal.Pay();", end, StringComparison.Ordinal);
        Assert.Contains("pendingReveal.TakeOver();", Member(code, "    private void TakeOver()"), StringComparison.Ordinal);
    }

    [Fact]
    public void NoRuleOfTheBarIsBuiltOnTheFocusEventsOrOnTheDeviceThatTheyReport()
    {
        var code = Code("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs");

        Assert.DoesNotContain("GettingFocus", code, StringComparison.Ordinal);
        Assert.DoesNotContain("InputDevice", code, StringComparison.Ordinal);
        Assert.DoesNotContain("AppFocus", code, StringComparison.Ordinal);

        // What existed only for that rule is gone: no focus scope of the app and no decision of it remain anywhere.
        var appRoot = Path.Combine(SourceTree.Root(), "src");
        var remaining = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) &&
                           !path.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
            .Where(path =>
            {
                var text = SourceTree.StripCommentsAndLiterals(File.ReadAllText(path));
                return text.Contains("AppFocus", StringComparison.Ordinal) ||
                       text.Contains("IsPersonsFocusMove", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToArray();
        Assert.Empty(remaining);
    }
}
