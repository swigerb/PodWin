using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The wiring that RevealLooks needs, in the files that these tests can't compile. What a look decides is tested in
// RevealLooksTests, and the offset and the guard that it uses in ScrollRevealOffsetTests and ScrollRevealGuardTests.
public sealed class ScrollRevealWiringTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Code(params string[] path) =>
        SourceTree.ReadCode(Path.Combine(path)).ReplaceLineEndings("\n");

    private static string Member(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start > 0, signature);
        return code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
    }

    // A pin on a whole statement, whatever its line breaks and indentation: a changed operator is a different statement, while
    // a pin on a part of it stays green when && becomes ||.
    private static string Squash(string code) => Regex.Replace(code, @"\s+", "");

    // The source with its comments and its literals, for what a literal is part of.
    private static string Raw(params string[] path) => SourceTree.Read(Path.Combine(path)).ReplaceLineEndings("\n");

    [Fact]
    public void TheRevealLooksAfterALayoutPassScrollsWithoutAnimationAndNeverMovesTheFocus()
    {
        var code = Code("src", "PodWin.App", "ScrollReveal.cs");
        var show = Member(code, "    internal void Show(");
        var look = Member(code, "    private void Look()");
        var view = Member(code, "    private RevealView View(");

        // A message that was just made visible has no layout until the next pass, so what to show is decided after one.
        Assert.True(show.IndexOf("viewer.UpdateLayout();", StringComparison.Ordinal) > 0);
        Assert.True(show.IndexOf("viewer.UpdateLayout();", StringComparison.Ordinal) < show.IndexOf("resolve()", StringComparison.Ordinal));
        Assert.Contains("DispatcherQueuePriority.Low", show, StringComparison.Ordinal);
        Assert.Contains("if (asked != request)", show, StringComparison.Ordinal);
        // A message that has no layout there has no top, and the looks wait for it.
        Assert.Contains("element.ActualHeight <= 0", code, StringComparison.Ordinal);
        Assert.Contains("element.TransformToVisual(content).TransformPoint(default).Y", code, StringComparison.Ordinal);
        Assert.Contains("viewer.VerticalOffset, viewer.ViewportHeight, viewer.ExtentHeight, viewer.ScrollableHeight,", view, StringComparison.Ordinal);
        Assert.Contains("FocusManager.GetFocusedElement(viewer.XamlRoot)", view, StringComparison.Ordinal);
        // The field that the message is for is measured too, top and bottom, so that a scroll that keeps it whole in view is known.
        Assert.Contains(Squash("withTop = alongTop; withBottom = alongTop + along.ActualHeight;"), Squash(view), StringComparison.Ordinal);
        // The decision is the tested one. The view moves without animation, which ends where the layout was when it began.
        Assert.Contains(Squash("var view = View(current); var step = looks.Look(view);"), Squash(look), StringComparison.Ordinal);
        Assert.Contains("refused = !viewer.ChangeView(null, offset, null, disableAnimation: true);", look, StringComparison.Ordinal);
        Assert.Contains("if (!viewer.IsLoaded || viewer.XamlRoot is null || !current.IsWanted())", look, StringComparison.Ordinal);
        Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.Focus\(", code);
    }

    [Fact]
    public void EveryCallbackOfTheRevealRunsAsLateWorkAndEveryHandlerThatWasAddedIsTheOneThatIsRemoved()
    {
        var code = Code("src", "PodWin.App", "ScrollReveal.cs");
        var show = Member(code, "    internal void Show(");
        var watch = Member(code, "    private void Watch()");
        var unwatch = Member(code, "    private void Unwatch()");
        var stop = Member(code, "    internal void Stop()");

        // The queue and the timer deliver late, so nothing starts or runs in a window that is closing.
        Assert.Equal(1, Regex.Count(code, @"\.TryEnqueue\("));
        Assert.Equal(1, Regex.Count(code, @"\.CreateTimer\("));
        Assert.Contains("if (AppShutdown.HasBegun || !viewer.IsLoaded)", show, StringComparison.Ordinal);
        Assert.True(show.IndexOf("if (AppShutdown.HasBegun || !viewer.IsLoaded)", StringComparison.Ordinal) <
            show.IndexOf("TryEnqueue(", StringComparison.Ordinal));
        Assert.Contains("AppShutdown.Run(viewer, () =>", show, StringComparison.Ordinal);
        Assert.Contains("}, Stop));", show, StringComparison.Ordinal);
        Assert.Contains("private void Timer_Tick(DispatcherQueueTimer sender, object args) => AppShutdown.Tick(Look, Stop);", code, StringComparison.Ordinal);
        // A request that was made and has not begun is cancelled by Stop, and by a newer request.
        Assert.Contains("request++;\n        End(RevealEnd.Closed);", stop, StringComparison.Ordinal);

        // The reveal ends when the dialog closes and when the form leaves the tree.
        Assert.Contains("dialog.Closed += (_, _) => Stop();", code, StringComparison.Ordinal);
        Assert.Contains("viewer.Unloaded += (_, _) =>\n        {\n            if (!viewer.IsLoaded)\n                Stop();\n        };", code, StringComparison.Ordinal);

        // WinUI removes a routed handler by the COM object that it was given, so the delegates that were added are fields.
        Assert.DoesNotContain("new PointerEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new KeyEventHandler(", code, StringComparison.Ordinal);
        Assert.Contains("private readonly PointerEventHandler pointerInput;", code, StringComparison.Ordinal);
        Assert.Contains("private readonly KeyEventHandler keyInput;", code, StringComparison.Ordinal);
        Assert.Contains("pointerInput = PointerInput;\n        keyInput = KeyInput;", code, StringComparison.Ordinal);
        // The dialog is a popup, so it is the root of its form: it hears every click and key, also after a control handled them.
        // A page is the root of its own viewer and does the same. The wheel counts only in the viewer.
        Assert.Contains("viewer.AddHandler(UIElement.PointerWheelChangedEvent, pointerInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("root.AddHandler(UIElement.PointerPressedEvent, pointerInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("root.AddHandler(UIElement.KeyDownEvent, keyInput, true);", watch, StringComparison.Ordinal);
        Assert.Contains("viewer.RemoveHandler(UIElement.PointerWheelChangedEvent, pointerInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(UIElement.PointerPressedEvent, pointerInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(UIElement.KeyDownEvent, keyInput);", unwatch, StringComparison.Ordinal);
        Assert.Contains("if (AppShutdown.HasBegun)", unwatch, StringComparison.Ordinal);
        Assert.True(unwatch.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) <
            unwatch.IndexOf("RemoveHandler(", StringComparison.Ordinal));
        Assert.Contains(
            "private void PointerInput(object sender, PointerRoutedEventArgs e) => End(RevealEnd.Input, \"Pointer\");",
            Raw("src", "PodWin.App", "ScrollReveal.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTimerOfTheLooksStopsInTheOnePlaceWhereTheLooksEndAndEveryEndOfThemGoesThroughThatPlace()
    {
        var code = Code("src", "PodWin.App", "ScrollReveal.cs");
        var end = Squash(Member(code, "    private void End("));
        var begin = Squash(Member(code, "    private void Begin("));
        var look = Squash(Member(code, "    private void Look()"));

        // The timer stops, and lets go of its handler, before anything else is cleared. A timer that was never stopped goes on
        // looking at a form that nobody follows any more, at every interval until the dialog closes, and keeps the form alive.
        Assert.Contains(
            Squash("if (target is not null) trace.End(reason, detail); if (timer is { } running) { running.Stop(); running.Tick -= Timer_Tick; } timer = null; target = null; looks = null; Unwatch();"),
            end, StringComparison.Ordinal);
        // A new reveal ends the looks of the one before it first, so that two timers never run. A look that has nothing left to
        // follow, or that has put the view in place, ends them too, each with its reason.
        Assert.Contains(Squash("{ End(RevealEnd.Replaced); target = chosen; looks = new(); trace.Begin(IdOf(chosen.Element));"), begin, StringComparison.Ordinal);
        Assert.Contains(
            Squash("if (!viewer.IsLoaded || viewer.XamlRoot is null || !current.IsWanted()) { End(RevealEnd.NotWanted, FocusId()); return; }"),
            look, StringComparison.Ordinal);
        Assert.Contains(Squash("if (step.IsOver) End(looks.Ended);"), look, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRevealTellsTheTraceWhatItAskedForAndWhatItFoundAndOnlyTheNativeSmokeBuildPublishesIt()
    {
        var raw = Raw("src", "PodWin.App", "ScrollReveal.cs");
        var code = Code("src", "PodWin.App", "ScrollReveal.cs");
        var show = Squash(Member(code, "    internal void Show("));

        // A request, a request that found nothing and the looks with the scroll that each asked for and whether the viewer took it.
        Assert.Contains(Squash("trace.Ask(); var asked = ++request;"), show, StringComparison.Ordinal);
        Assert.Contains(Squash("if (resolve() is { } chosen) Begin(chosen); else trace.Miss(FocusId());"), show, StringComparison.Ordinal);
        Assert.Contains("trace.Look(view, step.ScrollTo, refused);", code, StringComparison.Ordinal);

        // The one place that writes the reading is a smoke region of the constructor, so that no other build says anything.
        Assert.Equal(1, Regex.Count(raw, @"AutomationProperties\.SetItemStatus\("));
        Assert.Contains(
            "#if PODWIN_UI_SMOKE\n        trace.Changed = () => AutomationProperties.SetItemStatus(viewer, trace.ToString());\n" +
            "        NativeSmokeFocusMoves.Record(root, trace);\n#endif",
            raw, StringComparison.Ordinal);

        // What goes into the trace is the id of an element, or its type when it has none, a key code and numbers. A message or a
        // field can hold a value that a person typed, so no text of the form is read for it.
        Assert.Contains(
            Squash("private string FocusId() => viewer.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject focused ? IdOf(focused) : \"none\";"),
            Squash(raw), StringComparison.Ordinal);
        Assert.Contains(
            Squash("private static string IdOf(DependencyObject element) => AutomationProperties.GetAutomationId(element) is { Length: > 0 } id ? id : element is FrameworkElement { Name: { Length: > 0 } name } ? name : \"-\";"),
            Squash(raw), StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyAKeyThatMovesTheFocusOrTheViewEndsTheLooksAndNoKeyCancelsARequestThatHasNotBegun()
    {
        var code = Code("src", "PodWin.App", "ScrollReveal.cs");
        var key = Member(code, "    private void KeyInput(");

        // The message appears because the person typed, so the keys of typing go on (RevealKeys decides which keys do not).
        Assert.Contains(
            "if (RevealKeys.EndsReveal((int)e.Key))\n            End(RevealEnd.Input, FormattableString.Invariant($\"Key{(int)e.Key}\"));",
            Raw("src", "PodWin.App", "ScrollReveal.cs"), StringComparison.Ordinal);
        // A key ends the looks that run and cancels no request that has not begun: such a request decides what to show when it
        // begins, from the focus at that time.
        Assert.DoesNotContain("Stop(", key, StringComparison.Ordinal);
        Assert.DoesNotContain("request", key, StringComparison.Ordinal);
        // The handlers are added when the looks begin, so the key that made the message is already gone.
        Assert.Contains("Watch();", Member(code, "    private void Begin("), StringComparison.Ordinal);
    }

    private static readonly string[][] revealFiles =
    [
        ["src", "PodWin.App", "ScrollReveal.cs"],
        ["src", "PodWin.Presentation", "RevealLooks.cs"],
        ["src", "PodWin.Presentation", "RevealKeys.cs"],
        ["src", "PodWin.Presentation", "RevealTrace.cs"]
    ];

    [Fact]
    public void NoRuleOfTheRevealIsBuiltOnTheFocusEventsOrOnTheDeviceThatTheyReport()
    {
        // GettingFocus names the last input device of the person and not the device of that move, and the moves that WinUI makes
        // by itself keep the focus state of the old focus. What the focus does is read at each look instead.
        foreach (var path in revealFiles)
        {
            var code = Code(path);
            foreach (var forbidden in new[] { "GettingFocus", "GotFocus", "LosingFocus", "LostFocus", "InputDevice", "AppFocus", "IsPersonsFocusMove" })
                Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheRunFormBringsItsMessagesAndResultsIntoViewOnlyThroughTheOneReveal()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml.cs").ReplaceLineEndings("\n");
        var changed = Member(code, "    private void ViewModel_PropertyChanged(");
        var preset = Member(code, "    private void AnnouncePresetMessage()");
        var apply = Member(code, "    private void PresetApply_Click(");
        var click = Member(code, "    private void Dialog_PrimaryButtonClick(");
        var dispose = Member(code, "    public ValueTask DisposeAsync()");
        var fill = Member(code, "    private void CommandFill_Click(");
        var actionResult = Member(code, "    private ScrollReveal.Target? ActionResult(TextBlock result)");
        var first = Member(code, "    private ScrollReveal.Target? FirstMessage()");

        // A request to StartBringIntoView at the moment that a message appears was made before its layout pass, and a person
        // who works in a field at the lower edge of the form never saw the message that appeared under it.
        Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
        Assert.DoesNotContain("RevealFocusedFieldMessage", code, StringComparison.Ordinal);
        Assert.Contains("reveal = new(this, FormScroll);", code, StringComparison.Ordinal);
        Assert.Contains("if (e.PropertyName == nameof(ContainerRunViewModel.Messages))\n            reveal.Show(FocusedFieldMessage);", changed, StringComparison.Ordinal);
        Assert.Contains("RevealPresetResult();", preset, StringComparison.Ordinal);
        Assert.Contains("private void RevealPresetResult() => reveal.Show(() => ActionResult(PresetMessage));", code, StringComparison.Ordinal);
        Assert.Contains("private void RevealFirstMessage() => reveal.Show(FirstMessage);", code, StringComparison.Ordinal);
        Assert.Contains("RevealFirstMessage();", click, StringComparison.Ordinal);
        // The answer to Apply is its result, whatever the result says: the same text as the last one raises no change.
        Assert.Contains("ViewModel.ApplySelectedPreset();", apply, StringComparison.Ordinal);
        Assert.True(apply.IndexOf("ViewModel.ApplySelectedPreset();", StringComparison.Ordinal) <
            apply.IndexOf("RevealPresetResult();", StringComparison.Ordinal));
        // Filling in from a command answers the same way, also when it says what it said before.
        Assert.True(fill.IndexOf("ViewModel.FillFromCommand()", StringComparison.Ordinal) <
            fill.IndexOf("reveal.Show(() => ActionResult(CommandMessage));", StringComparison.Ordinal));
        Assert.DoesNotContain("DispatcherQueuePriority.Low, RevealFirstMessage", code, StringComparison.Ordinal);

        // The looks end with the form.
        Assert.Contains("reveal.Stop();", dispose, StringComparison.Ordinal);

        // Only the field that the person is in is followed, with the field itself. A result is followed with the button that
        // made it, and the first message after a refused Review where the focus was, while the focus stays there. The first
        // message can be the general one. None of them takes the focus.
        Assert.Contains("ScrollReveal.FocusedFieldMessage(XamlRoot, fieldMessages.Concat(rowMessages))", code, StringComparison.Ordinal);
        Assert.Contains("VisualTree.IsWithin(element, FormPanel) ? element : null", actionResult, StringComparison.Ordinal);
        Assert.Contains(".Append(GeneralError)", first, StringComparison.Ordinal);
        Assert.Contains("var focus = FocusManager.GetFocusedElement(XamlRoot);", first, StringComparison.Ordinal);
        // What keeps each of them wanted is pinned whole, as above: the focus check is what protects a person who uses a screen
        // reader or voice control, and an || in place of an && would keep every part of it in the text.
        Assert.Contains(
            Squash("return new ScrollReveal.Target(result, button, () => XamlRoot is not null && ScrollReveal.HasText(result) && string.Equals(result.Text, text, StringComparison.Ordinal) && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus));"),
            Squash(actionResult), StringComparison.Ordinal);
        Assert.Contains(
            Squash("return new ScrollReveal.Target(shown, null, () => XamlRoot is not null && ScrollReveal.HasText(shown) && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus));"),
            Squash(first), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.Focus\(", actionResult + first);
    }

    // The form of step 2 of Pull & run is the Run form itself, so that a message in it is brought into view by the same reveal.
    // A form of its own would need a reveal of its own, and one that nobody tested.
    [Fact]
    public void TheFormOfStepTwoOfPullAndRunIsTheRunFormAndSoItsMessagesAreRevealedTheSameWay()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs").ReplaceLineEndings("\n");
        var form = Member(page, "    public async Task<bool> ShowRunFormAsync(");

        Assert.Contains("dialog = new ContainerRunDialog(model)", form, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(page, @"new ContainerRunDialog\("));
        Assert.DoesNotContain("StartBringIntoView", form, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeView", form, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFieldMessageOfEveryFormDialogIsFollowedByTheSameRevealAndNeverByAnImmediateRequest()
    {
        var announcer = Code("src", "PodWin.App", "FormMessageAnnouncer.cs");
        var reveal = Code("src", "PodWin.App", "ScrollReveal.cs");
        var focused = Member(reveal, "    internal static Target? FocusedFieldMessage(");

        // One decision for the message of the field that has the focus, followed while the focus stays in the field. The
        // statement is pinned whole, so that && cannot become || with every test green: a message that has no text, or a focus
        // that is elsewhere, must not be revealed.
        Assert.Contains(
            Squash("if (HasText(message) && VisualTree.IsWithin(focused, field)) return new Target(message, field, () => HasText(message) && VisualTree.IsWithin(FocusManager.GetFocusedElement(root) as DependencyObject, field));"),
            Squash(focused), StringComparison.Ordinal);
        Assert.DoesNotContain("StartBringIntoView", announcer, StringComparison.Ordinal);
        Assert.DoesNotContain("RevealMessageOfFocusedField", announcer, StringComparison.Ordinal);

        foreach (var dialog in new[] { "VolumeCreateDialog", "NetworkCreateDialog", "NetworkAttachDialog" })
        {
            var code = SourceTree.Read($@"src\PodWin.App\{dialog}.xaml.cs").ReplaceLineEndings("\n");
            var doc = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\{dialog}.xaml"));
            var scroll = Assert.Single(doc.Descendants(), element => element.Name.LocalName == "ScrollViewer");

            Assert.Equal("FormScroll", (string?)scroll.Attribute(xaml + "Name"));
            Assert.Contains("reveal = new(this, FormScroll);", code, StringComparison.Ordinal);
            Assert.Contains("reveal.Show(() => ScrollReveal.FocusedFieldMessage(XamlRoot, fieldMessages));", code, StringComparison.Ordinal);
            Assert.Contains("reveal.Stop();", Member(code, "    public ValueTask DisposeAsync()"), StringComparison.Ordinal);
            Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
            Assert.DoesNotContain("RevealMessageOfFocusedField", code, StringComparison.Ordinal);
            Assert.DoesNotContain("TryEnqueue", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryMessageBesideAFieldOfTheRunFormIsFoundByItsFieldAndTheViewerHasAName()
    {
        var doc = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml"));
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml.cs");
        var scroll = Assert.Single(doc.Descendants(), element => element.Name.LocalName == "ScrollViewer");

        Assert.Equal("FormScroll", (string?)scroll.Attribute(xaml + "Name"));
        Assert.Equal("ContainerRunScroll", (string?)scroll.Attribute("AutomationProperties.AutomationId"));

        // A notice about the presets file is not a message beside a field.
        var messages = doc.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock" &&
                (string?)element.Attribute("Style") == "{StaticResource PodWinFieldErrorStyle}" &&
                (string?)element.Attribute(xaml + "Name") is not (null or "GeneralError" or "PresetNotice"))
            .ToArray();
        Assert.True(messages.Length >= 14, "The form lost messages.");
        foreach (var message in messages)
        {
            var name = (string)message.Attribute(xaml + "Name")!;
            var inRow = message.Ancestors().Any(ancestor => ancestor.Name.LocalName == "DataTemplate");
            // A message in a row is found by its name when the row loads. The others are listed with their field.
            Assert.True(
                inRow ? code.Contains($"\"{name}\"", StringComparison.Ordinal) : Regex.IsMatch(code, $@"\b{name}\)"),
                $"{name} is not paired with its field, so a person who works in the field is not shown the message.");
        }

        // The message of a Browse button is the result of the picker, and the button is what has the focus.
        var browse = Assert.Single(
            doc.Descendants(),
            element => element.Name.LocalName == "Button" &&
                ((string?)element.Attribute("AutomationProperties.AutomationId") ?? "").Contains("'MountBrowse'", StringComparison.Ordinal));
        Assert.Equal("MountBrowse_Loaded", (string?)browse.Attribute("Loaded"));
        Assert.Contains("DescribeLoaded((Control)sender, \"MountBrowseError\");", code, StringComparison.Ordinal);
    }
}
