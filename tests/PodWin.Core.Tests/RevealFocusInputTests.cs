using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// A result bar ends its reveal when a person moves the focus into its viewer (Tab from the navigation pane, an access key).
// WinUI reports an input device for a move that asks for a keyboard or pointer state, so the app's own moves of that kind,
// such as the focus that comes back to the opener of a dialog, have to say that they are its own.
public sealed class RevealFocusInputTests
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
    public void TheBarEndsItsRevealWhenAFocusMoveFromAnInputDeviceEntersTheViewer()
    {
        var code = Code("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs");
        var watch = Member(code, "    private void WatchInput(");
        var unwatch = Member(code, "    private void UnwatchInput()");
        var handler = Member(code, "    private void RevealFocusInput(");

        // The delegate that is added is the one that is removed, like the handlers beside it.
        Assert.Contains("private readonly TypedEventHandler<UIElement, GettingFocusEventArgs> revealFocusInput;", code, StringComparison.Ordinal);
        Assert.Contains("revealFocusInput = RevealFocusInput;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new TypedEventHandler<UIElement, GettingFocusEventArgs>(", code, StringComparison.Ordinal);
        Assert.Contains("viewer.GettingFocus += revealFocusInput;", watch, StringComparison.Ordinal);
        Assert.Contains("viewer.GettingFocus -= revealFocusInput;", unwatch, StringComparison.Ordinal);

        // The decision is the tested function, asked with what the event says and whether the app is moving the focus.
        Assert.Contains("ScrollRevealGuard.IsPersonsFocusMove(", handler, StringComparison.Ordinal);
        Assert.Contains("hasInputDevice: args.InputDevice != FocusInputDeviceKind.None,", handler, StringComparison.Ordinal);
        Assert.Contains("isProgrammatic: args.FocusState == FocusState.Programmatic,", handler, StringComparison.Ordinal);
        Assert.Contains("appIsMovingFocus: AppFocus.IsMoving", handler, StringComparison.Ordinal);
        Assert.Contains("EndReveal();", handler, StringComparison.Ordinal);
        // A move that is not the person's changes nothing: the handler neither scrolls nor moves the focus.
        Assert.DoesNotContain("ChangeView(", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("Focus(", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void AppFocusHoldsTheOneCounterThatTheBarAsks()
    {
        var appFocus = Code("src", "PodWin.App", "AppFocus.cs");

        Assert.Contains("private static readonly AppFocusMoves moves = new();", appFocus, StringComparison.Ordinal);
        Assert.Contains("public static bool IsMoving => moves.IsMoving;", appFocus, StringComparison.Ordinal);
        Assert.Contains("public static IDisposable Moving() => moves.Begin();", appFocus, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FocusRestorer.cs", "    public static void Restore(", "target.Focus(focus);")]
    [InlineData("ImagesPage.xaml.cs", "    private void UpdatePullOpenAccent()", "ImagesPullOpenButton.Focus(focus);")]
    [InlineData("Controls\\InventoryRow.cs", "    internal void ShowColumns()", "?.Focus(toggle.FocusState);")]
    public void AnOwnFocusMoveThatCarriesAKeyboardOrPointerStateRunsInsideAppFocus(string file, string signature, string call)
    {
        var method = Member(Code("src", "PodWin.App", file), signature);

        var scope = method.IndexOf("using var moving = AppFocus.Moving();", StringComparison.Ordinal);
        Assert.True(scope > 0, $"{file} begins an app focus move");
        Assert.True(method.IndexOf(call, StringComparison.Ordinal) > scope, $"{file} moves the focus inside it");
    }

    // A new Focus() call that asks for a keyboard or pointer state would end every reveal that it lands in, so it has to be
    // inside AppFocus.Moving() too. The two dialogs move their own focus inside their own tree, which the viewer never hears.
    [Fact]
    public void NoOtherCodeMovesTheFocusWithAStateThatIsNotProgrammaticOutsideAppFocus()
    {
        var dialogs = new[] { "CommandPaletteDialog.xaml.cs", "ImagePullDialog.xaml.cs" };
        var appRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var unguarded = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) &&
                           !path.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
            .Select(path => (Name: Path.GetFileName(path), Code: SourceTree.StripCommentsAndLiterals(File.ReadAllText(path))))
            .Where(file => Regex.Matches(file.Code, @"\.Focus\(\s*([A-Za-z_][A-Za-z_.]*)\s*\)")
                .Any(call => call.Groups[1].Value != "FocusState.Programmatic"))
            .Where(file => !dialogs.Contains(file.Name) && !file.Code.Contains("AppFocus.Moving()", StringComparison.Ordinal))
            .Select(file => file.Name)
            .ToArray();

        Assert.Empty(unguarded);
    }
}
