using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Brings one element of the scroll viewer of a form dialog or of a page into view when it appears, such as the message
/// under a field or the row that was just added, and keeps it there for a moment while the layout around it settles. The
/// first look comes after a layout pass, because an element that has just become visible has no layout before it, and a
/// request to bring it into view then has nothing to bring. What each look decides is <see cref="RevealLooks"/>: it scrolls
/// without animation, and never moves the focus.
/// </summary>
/// <remarks>
/// The looks end when the person takes over, as the reveal of a result bar does (OutcomeBar): a click anywhere in the
/// dialog or the page, a key that moves the focus or the view (<see cref="RevealKeys"/>), the wheel in the viewer, a scroll
/// that takes the view away from the message when nothing else explains it (<see cref="ScrollRevealGuard"/>, applied by
/// <see cref="RevealLooks"/>), and when the dialog closes or the owner of a page stops them. A scroll that WinUI makes by
/// itself for the caret or the focus of the field that a person types in goes toward the message, is not the person's, and is
/// followed by another look. A dialog is a popup, so its keys and clicks never reach the root of the window, and the dialog
/// is the root of its form. The keys of typing do not end the looks, because a message appears since the person typed. A key
/// ends only the looks that run, never a request that has not begun: such a request decides what to show when it begins,
/// from the focus at that time.
/// Nothing is built on the focus events or on the device that they report: GettingFocus names the last device of the person
/// and not the device of that move, and the moves that WinUI makes by itself keep the focus state of the old focus. What
/// the focus does is read at each look instead (<see cref="Target"/>.IsWanted). Focus that Narrator or Voice Access moves
/// through UI Automation raises no key or click, and ends the looks at the next look by that. The NativeSmoke build says how
/// each reveal went on the viewer (<see cref="RevealTrace"/>), so that a failure of the interface test explains itself.
/// </remarks>
internal sealed class ScrollReveal
{
    private readonly UIElement root;
    private readonly ScrollViewer viewer;
    // WinUI removes a routed handler by the COM object that it was given, and every new delegate is a new COM object.
    // So the delegates that were added are the ones that are removed.
    private readonly PointerEventHandler pointerInput;
    private readonly KeyEventHandler keyInput;
    private readonly RevealTrace trace = new();
    private DispatcherQueueTimer? timer;
    private RevealLooks? looks;
    private Target? target;
    private bool watching;
    private int request;

    /// <param name="dialog">The dialog that holds the form. It hears every key and click of the form, and it closes the reveal.</param>
    /// <param name="viewer">
    /// The viewer that scrolls. Late work runs only while it is in the window, and it is what asks for the queue and the timer.
    /// </param>
    internal ScrollReveal(ContentDialog dialog, ScrollViewer viewer) : this((UIElement)dialog, viewer)
    {
        dialog.Closed += (_, _) => Stop();
    }

    /// <param name="root">
    /// The element that hears every key and click of the place that holds the viewer, such as a page. Whoever owns the reveal
    /// calls <see cref="Stop"/> when that place is left.
    /// </param>
    /// <param name="viewer">
    /// The viewer that scrolls. Late work runs only while it is in the window, and it is what asks for the queue and the timer.
    /// </param>
    internal ScrollReveal(UIElement root, ScrollViewer viewer)
    {
        this.root = root;
        this.viewer = viewer;
        pointerInput = PointerInput;
        keyInput = KeyInput;
#if PODWIN_UI_SMOKE
        trace.Changed = () => AutomationProperties.SetItemStatus(viewer, trace.ToString());
        NativeSmokeFocusMoves.Record(root, trace);
#endif
        // Unloaded can come late, after the form was loaded again, so it counts only while the form is out of the tree.
        viewer.Unloaded += (_, _) =>
        {
            if (!viewer.IsLoaded)
                Stop();
        };
    }

    /// <summary>
    /// What to bring into view.
    /// </summary>
    /// <param name="Element">The element to show whole.</param>
    /// <param name="With">What is shown with it when both fit, such as the field that a message is for.</param>
    /// <param name="IsWanted">
    /// Whether the element is still wanted at each look. It says no when the message went, or the person moved on.
    /// </param>
    internal readonly record struct Target(FrameworkElement Element, FrameworkElement? With, Func<bool> IsWanted);

    /// <summary>
    /// Asks for a reveal. What to show is decided after the layout pass that follows, and a newer request replaces one that
    /// has not begun. A request that finds nothing to show leaves the looks that run as they are.
    /// </summary>
    internal void Show(Func<Target?> resolve)
    {
        if (AppShutdown.HasBegun || !viewer.IsLoaded)
            return;
        trace.Ask();
        var asked = ++request;
        viewer.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(viewer, () =>
        {
            if (asked != request)
                return;
            viewer.UpdateLayout();
            if (resolve() is { } chosen)
                Begin(chosen);
            else
                trace.Miss(FocusId());
        }, Stop));
    }

    /// <summary>Ends the looks that run and the requests that have not begun.</summary>
    internal void Stop()
    {
        request++;
        End(RevealEnd.Closed);
    }

    /// <summary>
    /// The message of the field that has the focus, to be shown with its field, for a form that has a message beside each
    /// field. Nothing while the focus is in none of the fields, or the message has no text. It is wanted only while the
    /// message stays and the focus stays in that field, so a person who moves on is not scrolled back.
    /// </summary>
    internal static Target? FocusedFieldMessage(XamlRoot? root, IEnumerable<(Control Field, TextBlock Message)> fields)
    {
        if (root is null)
            return null;
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        foreach (var (field, message) in fields)
            if (HasText(message) && VisualTree.IsWithin(focused, field))
                return new Target(
                    message, field,
                    () => HasText(message) &&
                        VisualTree.IsWithin(FocusManager.GetFocusedElement(root) as DependencyObject, field));
        return null;
    }

    /// <summary>Whether a message is shown and says something.</summary>
    internal static bool HasText(TextBlock message) =>
        message.Visibility == Visibility.Visible && message.Text.Length > 0;

    private void Begin(Target chosen)
    {
        End(RevealEnd.Replaced);
        target = chosen;
        looks = new();
        trace.Begin(IdOf(chosen.Element));
        Watch();
        timer = viewer.DispatcherQueue.CreateTimer();
        timer.Interval = RevealLooks.Interval;
        timer.Tick += Timer_Tick;
        timer.Start();
        Look();
    }

    // A tick of the window that is closing ends the looks and touches nothing.
    private void Timer_Tick(DispatcherQueueTimer sender, object args) => AppShutdown.Tick(Look, Stop);

    private void Look()
    {
        if (target is not { } current || looks is null)
            return;
        if (!viewer.IsLoaded || viewer.XamlRoot is null || !current.IsWanted())
        {
            End(RevealEnd.NotWanted, FocusId());
            return;
        }

        var view = View(current);
        var step = looks.Look(view);
        var refused = false;
        if (step.ScrollTo is { } offset)
            refused = !viewer.ChangeView(null, offset, null, disableAnimation: true);
        trace.Look(view, step.ScrollTo, refused);
        if (step.IsOver)
            End(looks.Ended);
    }

    private RevealView View(Target current)
    {
        double? top = null;
        double? bottom = null;
        double? withTop = null;
        double? withBottom = null;
        if (viewer.Content is UIElement content && TopOf(current.Element, content) is { } start)
        {
            top = start;
            bottom = start + current.Element.ActualHeight;
            if (current.With is { } along && TopOf(along, content) is { } alongTop)
            {
                withTop = alongTop;
                withBottom = alongTop + along.ActualHeight;
            }
        }

        return new(
            viewer.VerticalOffset, viewer.ViewportHeight, viewer.ExtentHeight, viewer.ScrollableHeight,
            top, bottom, withTop, FocusManager.GetFocusedElement(viewer.XamlRoot), withBottom);
    }

    // Where an element starts in the content of the viewer, or null while it has no layout there.
    private static double? TopOf(FrameworkElement element, UIElement content)
    {
        if (!element.IsLoaded || element.Visibility != Visibility.Visible || element.ActualHeight <= 0)
            return null;
        try
        {
            return element.TransformToVisual(content).TransformPoint(default).Y;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Ends the looks that run, and says why in the trace. A request that was made and has not begun still comes.
    private void End(RevealEnd reason, string detail = "")
    {
        if (target is not null)
            trace.End(reason, detail);
        if (timer is { } running)
        {
            running.Stop();
            running.Tick -= Timer_Tick;
        }

        timer = null;
        target = null;
        looks = null;
        Unwatch();
    }

    // What has the focus, by its id or else its type, for the trace. It holds no text of the form.
    private string FocusId() =>
        viewer.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject focused ? IdOf(focused) : "none";

    private static string IdOf(DependencyObject element) =>
        AutomationProperties.GetAutomationId(element) is { Length: > 0 } id ? id
            : element is FrameworkElement { Name: { Length: > 0 } name } ? name : "-";

    // The dialog hears every click and key of the form, also the ones that a control handled (handledEventsToo), before WinUI
    // acts on them: Tab from a button of the dialog into the form puts the focus into the viewer without a key that the viewer
    // sees. A page is the root of its own viewer and does the same. The wheel only counts in the viewer.
    private void Watch()
    {
        if (watching)
            return;
        watching = true;
        viewer.AddHandler(UIElement.PointerWheelChangedEvent, pointerInput, true);
        root.AddHandler(UIElement.PointerPressedEvent, pointerInput, true);
        root.AddHandler(UIElement.KeyDownEvent, keyInput, true);
    }

    private void Unwatch()
    {
        if (!watching)
            return;
        watching = false;
        // The window that closes takes its handlers with it, and its elements answer nothing.
        if (AppShutdown.HasBegun)
            return;
        viewer.RemoveHandler(UIElement.PointerWheelChangedEvent, pointerInput);
        root.RemoveHandler(UIElement.PointerPressedEvent, pointerInput);
        root.RemoveHandler(UIElement.KeyDownEvent, keyInput);
    }

    // Whoever clicks in the dialog or turns the wheel over the viewer has taken over, handled or not.
    private void PointerInput(object sender, PointerRoutedEventArgs e) => End(RevealEnd.Input, "Pointer");

    // The keys of typing go on: the message appears because the person typed, and the next key may change it again. A key that
    // moves the focus or the view ends the looks before WinUI scrolls to what it moves to. It ends the looks that run and never
    // calls Stop(): a request that has not begun decides what to show when it begins, from the focus at that time, so it needs no
    // cancel, and a person who typed and then pressed Tab still gets the message of the field that has the focus.
    private void KeyInput(object sender, KeyRoutedEventArgs e)
    {
        if (RevealKeys.EndsReveal((int)e.Key))
            End(RevealEnd.Input, FormattableString.Invariant($"Key{(int)e.Key}"));
    }
}
