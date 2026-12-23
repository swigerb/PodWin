using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App;

/// <summary>
/// Brings one element of a scroll viewer into view when it appears, such as the message under a field in a form, and keeps
/// it there for a moment while the layout around it settles. The first look comes after a layout pass, because an element
/// that has just become visible has no layout before it, and a request to bring it into view then has nothing to bring.
/// What each look decides is <see cref="RevealLooks"/>: it scrolls without animation, and never moves the focus. The looks
/// end when the person takes over, by the wheel or a click in the viewer, by a focus move that an input device makes, or by
/// a scroll that nothing else explains (see <see cref="ScrollRevealGuard"/>).
/// </summary>
internal sealed class ScrollReveal
{
    private readonly ScrollViewer viewer;
    private readonly FrameworkElement owner;
    // WinUI removes a routed handler by the COM object that it was given, and every new delegate is a new COM object.
    // So the delegates that were added are the ones that are removed.
    private readonly PointerEventHandler pointerInput;
    private readonly TypedEventHandler<UIElement, GettingFocusEventArgs> focusInput;
    private DispatcherQueueTimer? timer;
    private RevealLooks? looks;
    private Target? target;
    private bool watching;
    private int request;

    /// <param name="viewer">The viewer that scrolls.</param>
    /// <param name="owner">What the viewer is in. Late work runs only while it is in the window.</param>
    internal ScrollReveal(ScrollViewer viewer, FrameworkElement owner)
    {
        this.viewer = viewer;
        this.owner = owner;
        pointerInput = Input;
        focusInput = FocusInput;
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
        if (AppShutdown.HasBegun || !owner.IsLoaded)
            return;
        var asked = ++request;
        owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(owner, () =>
        {
            if (asked != request)
                return;
            viewer.UpdateLayout();
            if (resolve() is { } chosen)
                Begin(chosen);
        }, Stop));
    }

    /// <summary>Ends the looks that run and the requests that have not begun.</summary>
    internal void Stop()
    {
        request++;
        End();
    }

    private void Begin(Target chosen)
    {
        End();
        target = chosen;
        looks = new();
        Watch();
        timer = owner.DispatcherQueue.CreateTimer();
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
        if (!owner.IsLoaded || owner.XamlRoot is null || !current.IsWanted())
        {
            End();
            return;
        }

        var step = looks.Look(View(current));
        if (step.ScrollTo is { } offset)
            viewer.ChangeView(null, offset, null, disableAnimation: true);
        if (step.IsOver)
            End();
    }

    private RevealView View(Target current)
    {
        double? top = null;
        double? bottom = null;
        double? withTop = null;
        if (viewer.Content is UIElement content && TopOf(current.Element, content) is { } start)
        {
            top = start;
            bottom = start + current.Element.ActualHeight;
            withTop = current.With is { } along ? TopOf(along, content) : null;
        }

        return new(
            viewer.VerticalOffset, viewer.ViewportHeight, viewer.ExtentHeight, viewer.ScrollableHeight,
            top, bottom, withTop, FocusManager.GetFocusedElement(owner.XamlRoot));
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

    // Ends the looks that run. A request that was made and has not begun still comes.
    private void End()
    {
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

    private void Watch()
    {
        if (watching)
            return;
        watching = true;
        viewer.AddHandler(UIElement.PointerPressedEvent, pointerInput, true);
        viewer.AddHandler(UIElement.PointerWheelChangedEvent, pointerInput, true);
        viewer.GettingFocus += focusInput;
    }

    private void Unwatch()
    {
        if (!watching)
            return;
        watching = false;
        // The window that closes takes its handlers with it, and its elements answer nothing.
        if (AppShutdown.HasBegun)
            return;
        viewer.RemoveHandler(UIElement.PointerPressedEvent, pointerInput);
        viewer.RemoveHandler(UIElement.PointerWheelChangedEvent, pointerInput);
        viewer.GettingFocus -= focusInput;
    }

    // Whoever scrolls or clicks in the viewer has taken over, handled or not.
    private void Input(object sender, RoutedEventArgs e) => End();

    // GettingFocus bubbles, so the viewer hears every focus move into its content, before WinUI scrolls the element into
    // view. A move that the app makes with FocusState.Programmatic reports no input device and is not the person's.
    private void FocusInput(UIElement sender, GettingFocusEventArgs args)
    {
        if (ScrollRevealGuard.IsPersonsFocusMove(
                hasInputDevice: args.InputDevice != FocusInputDeviceKind.None,
                isProgrammatic: args.FocusState == FocusState.Programmatic,
                appIsMovingFocus: AppFocus.IsMoving))
            End();
    }
}
