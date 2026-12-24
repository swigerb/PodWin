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
        // The decision is the tested one. The view moves without animation, which ends where the layout was when it began.
        Assert.Contains("looks.Look(View(current))", look, StringComparison.Ordinal);
        Assert.Contains("viewer.ChangeView(null, offset, null, disableAnimation: true);", look, StringComparison.Ordinal);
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
        var focus = Member(code, "    private void FocusInput(");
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
        Assert.Contains("request++;\n        End();", stop, StringComparison.Ordinal);

        // WinUI removes a routed handler by the COM object that it was given, so the delegates that were added are fields.
        Assert.DoesNotContain("new PointerEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new TypedEventHandler<UIElement, GettingFocusEventArgs>(", code, StringComparison.Ordinal);
        Assert.Contains("private readonly PointerEventHandler pointerInput;", code, StringComparison.Ordinal);
        Assert.Contains("pointerInput = Input;\n        focusInput = FocusInput;", code, StringComparison.Ordinal);
        foreach (var input in new[] { "PointerPressedEvent", "PointerWheelChangedEvent" })
        {
            Assert.Contains($"viewer.AddHandler(UIElement.{input}, pointerInput, true);", watch, StringComparison.Ordinal);
            Assert.Contains($"viewer.RemoveHandler(UIElement.{input}, pointerInput);", unwatch, StringComparison.Ordinal);
        }
        Assert.Contains("viewer.GettingFocus += focusInput;", watch, StringComparison.Ordinal);
        Assert.Contains("viewer.GettingFocus -= focusInput;", unwatch, StringComparison.Ordinal);
        Assert.Contains("if (AppShutdown.HasBegun)", unwatch, StringComparison.Ordinal);
        Assert.True(unwatch.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) <
            unwatch.IndexOf("viewer.RemoveHandler(", StringComparison.Ordinal));
        Assert.Contains("private void Input(object sender, RoutedEventArgs e) => End();", code, StringComparison.Ordinal);

        // A person's focus move ends the looks. A programmatic one, which is also what UI Automation makes, does not.
        Assert.Contains("ScrollRevealGuard.IsPersonsFocusMove(", focus, StringComparison.Ordinal);
        Assert.Contains("hasInputDevice: args.InputDevice != FocusInputDeviceKind.None,", focus, StringComparison.Ordinal);
        Assert.Contains("isProgrammatic: args.FocusState == FocusState.Programmatic,", focus, StringComparison.Ordinal);
        Assert.Contains("appIsMovingFocus: AppFocus.IsMoving", focus, StringComparison.Ordinal);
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
        var presetResult = Member(code, "    private ScrollReveal.Target? PresetResult()");
        var focusedField = Member(code, "    private ScrollReveal.Target? FocusedFieldMessage()");
        var first = Member(code, "    private ScrollReveal.Target? FirstMessage()");

        // A request to StartBringIntoView at the moment that a message appears was made before its layout pass, and a person
        // who works in a field at the lower edge of the form never saw the message that appeared under it.
        Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
        Assert.DoesNotContain("RevealFocusedFieldMessage", code, StringComparison.Ordinal);
        Assert.Contains("reveal = new(FormScroll);", code, StringComparison.Ordinal);
        Assert.Contains("if (e.PropertyName == nameof(ContainerRunViewModel.Messages))\n            reveal.Show(FocusedFieldMessage);", changed, StringComparison.Ordinal);
        Assert.Contains("RevealPresetResult();", preset, StringComparison.Ordinal);
        Assert.Contains("private void RevealPresetResult() => reveal.Show(PresetResult);", code, StringComparison.Ordinal);
        Assert.Contains("private void RevealFirstMessage() => reveal.Show(FirstMessage);", code, StringComparison.Ordinal);
        Assert.Contains("RevealFirstMessage();", click, StringComparison.Ordinal);
        // The answer to Apply is its result, whatever the result says: the same text as the last one raises no change.
        Assert.Contains("ViewModel.ApplySelectedPreset();", apply, StringComparison.Ordinal);
        Assert.True(apply.IndexOf("ViewModel.ApplySelectedPreset();", StringComparison.Ordinal) <
            apply.IndexOf("RevealPresetResult();", StringComparison.Ordinal));
        Assert.DoesNotContain("DispatcherQueuePriority.Low, RevealFirstMessage", code, StringComparison.Ordinal);

        // The looks end with the form, and a form that is out of the tree has none.
        Assert.Contains("reveal.Stop();", dispose, StringComparison.Ordinal);
        Assert.Contains("FormScroll.Unloaded += (_, _) =>\n        {\n            if (!FormScroll.IsLoaded)\n                reveal.Stop();\n        };", code, StringComparison.Ordinal);

        // Only the field that the person is in is followed, with the field itself. A result is followed with the button that
        // made it, while the focus stays on it. The first message can be the general one. None of them takes the focus.
        Assert.Contains("VisualTree.IsWithin(focused, field)", focusedField, StringComparison.Ordinal);
        Assert.Contains("new ScrollReveal.Target(message, field, () => IsStillIn(field, message))", focusedField, StringComparison.Ordinal);
        Assert.Contains("VisualTree.IsWithin(element, FormPanel) ? element : null", presetResult, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus)", presetResult, StringComparison.Ordinal);
        Assert.Contains(".Append(GeneralError)", first, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.Focus\(", presetResult + focusedField + first);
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
