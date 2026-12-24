using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Tells the <see cref="StepGuard"/> of a dialog when its first button is pressed with a pointer, and when that press is over. A
/// press has a time of its own, which says when the person pressed however late this thread handles it, and the guard judges the
/// click that the press makes by that time. The button marks its own pointer events as handled, so the handlers are added for
/// handled events too. A click from the keyboard or from UI Automation has no press, and the guard leaves it to the hold.
/// </summary>
internal sealed class FirstButtonPresses
{
    private readonly StepGuard guard;
    private readonly PointerEventHandler pressed;
    private readonly PointerEventHandler ended;
    private UIElement? button;

    internal FirstButtonPresses(StepGuard guard)
    {
        this.guard = guard;
        pressed = Button_PointerPressed;
        ended = Button_PressEnded;
    }

    /// <summary>Listens to the first button of the dialog. The template of the dialog has it once the dialog has opened.</summary>
    internal void Attach(UIElement? first)
    {
        if (first is null || ReferenceEquals(first, button))
            return;
        Detach();
        button = first;
        first.AddHandler(UIElement.PointerPressedEvent, pressed, handledEventsToo: true);
        first.AddHandler(UIElement.PointerReleasedEvent, ended, handledEventsToo: true);
        first.AddHandler(UIElement.PointerCanceledEvent, ended, handledEventsToo: true);
        first.AddHandler(UIElement.PointerCaptureLostEvent, ended, handledEventsToo: true);
    }

    internal void Detach()
    {
        if (button is not { } first)
            return;
        button = null;
        first.RemoveHandler(UIElement.PointerPressedEvent, pressed);
        first.RemoveHandler(UIElement.PointerReleasedEvent, ended);
        first.RemoveHandler(UIElement.PointerCanceledEvent, ended);
        first.RemoveHandler(UIElement.PointerCaptureLostEvent, ended);
    }

    private void Button_PointerPressed(object sender, PointerRoutedEventArgs args) =>
        guard.NotePress(args.GetCurrentPoint(null).Timestamp);

    // The click of the button is raised while the button handles the release, before this handler, so the press is used up by
    // its click first. A press that made no click is forgotten here, and a later click from the keyboard does not take it.
    private void Button_PressEnded(object sender, PointerRoutedEventArgs args) => guard.PressEnded();
}
