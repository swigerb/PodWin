using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// Makes a status line speak. <c>AutomationProperties.LiveSetting</c> only says how a change should be announced, and
/// a <c>TextBlock</c> never raises the event itself, so nothing is read without this. <c>Announces</c> sets the live
/// setting and raises the event when a visible line shows new text. <see cref="LiveLine"/> decides when and whether;
/// this class only connects it to the element. The state lives on the element, so a page or dialog that goes away
/// takes it along.
/// </summary>
public static class LiveText
{
    public static readonly DependencyProperty AnnouncesProperty = DependencyProperty.RegisterAttached(
        "Announces", typeof(AutomationLiveSetting), typeof(LiveText),
        new PropertyMetadata(AutomationLiveSetting.Off, OnAnnouncesChanged));

    /// <summary>
    /// The step a line is in, for a line whose text carries a moving number such as a byte count. The line is read when
    /// the step changes, not when the number does.
    /// </summary>
    public static readonly DependencyProperty PhaseProperty = DependencyProperty.RegisterAttached(
        "Phase", typeof(string), typeof(LiveText), new PropertyMetadata(""));

    /// <summary>
    /// The kind of line, from <see cref="VoiceSubject"/>, when its page can cover it: a page's read lines stay silent
    /// while its result banner or a transfer speaks. Without a subject only an open dialog covers the line.
    /// </summary>
    public static readonly DependencyProperty SubjectProperty = DependencyProperty.RegisterAttached(
        "Subject", typeof(string), typeof(LiveText), new PropertyMetadata(""));

    /// <summary>The page's view model, as <see cref="IPageVoices"/>. It is read when the line is about to speak.</summary>
    public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached(
        "Page", typeof(object), typeof(LiveText), new PropertyMetadata(null));

    private static readonly DependencyProperty announcerProperty = DependencyProperty.RegisterAttached(
        "Announcer", typeof(object), typeof(LiveText), new PropertyMetadata(null));

    public static AutomationLiveSetting GetAnnounces(TextBlock element) =>
        (AutomationLiveSetting)element.GetValue(AnnouncesProperty);

    public static void SetAnnounces(TextBlock element, AutomationLiveSetting value) =>
        element.SetValue(AnnouncesProperty, value);

    public static string GetPhase(TextBlock element) => (string?)element.GetValue(PhaseProperty) ?? "";

    public static void SetPhase(TextBlock element, string value) => element.SetValue(PhaseProperty, value);

    public static string GetSubject(TextBlock element) => (string?)element.GetValue(SubjectProperty) ?? "";

    public static void SetSubject(TextBlock element, string value) => element.SetValue(SubjectProperty, value);

    public static object? GetPage(TextBlock element) => element.GetValue(PageProperty);

    public static void SetPage(TextBlock element, object? value) => element.SetValue(PageProperty, value);

    /// <summary>
    /// Shows the result of something the person just did and says it, also when the line already shows the same text.
    /// The line is cleared first, because the same text again is not a change.
    /// </summary>
    public static void Say(TextBlock element, string text)
    {
        element.Text = "";
        element.Text = text;
    }

    /// <summary>
    /// Shows a text that the person has just heard from something else, such as a dialog that gave the result, and
    /// does not say it again.
    /// </summary>
    public static void ShowQuietly(TextBlock element, string text)
    {
        (element.GetValue(announcerProperty) as Announcer)?.Quiet(text);
        element.Text = text;
    }

    /// <summary>
    /// Runs what the person asked for, such as a read of a list, and has the lines that report it say its result, also when
    /// it looks the same as the last one. The confirmation lasts as long as the request. When the request ends and a line
    /// has not changed for it, because the request was refused, canceled or ran no read, the line drops the confirmation,
    /// so that a later read that nobody asked for says nothing new.
    /// </summary>
    public static async Task Confirming(Func<Task> request, params TextBlock[] lines)
    {
        var announcers = lines.Select(line => line.GetValue(announcerProperty)).OfType<Announcer>().ToArray();
        foreach (var announcer in announcers)
            announcer.Confirm();
        try
        {
            await request();
        }
        finally
        {
            foreach (var announcer in announcers)
                announcer.EndConfirm();
        }
    }

    private static void OnAnnouncesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var text = (TextBlock)sender;
        var setting = (AutomationLiveSetting)args.NewValue;
        AutomationProperties.SetLiveSetting(text, setting);
        var announcer = text.GetValue(announcerProperty) as Announcer;
        if (announcer is null && setting != AutomationLiveSetting.Off)
        {
            announcer = new Announcer(text);
            text.SetValue(announcerProperty, announcer);
        }
        announcer?.Enable(setting != AutomationLiveSetting.Off);
    }

    // Connects one line to its LiveLine. It holds no decision: it answers questions about the element, forwards the
    // events and runs the timer. Listening starts when the line loads and ends when it leaves the tree, so a page that is
    // cached or dropped is not kept busy or alive by a line that no longer shows. Every event and every tick goes to the
    // controller, which runs it as late work: a window that is closing gets none of it.
    private sealed class Announcer : ILiveLineHost, IPauseTimer
    {
        private readonly TextBlock text;
        private readonly LiveLine line;
        private readonly List<Action> stopObserving = [];
        private DispatcherQueueTimer? timer;

        public Announcer(TextBlock text)
        {
            this.text = text;
            line = new LiveLine(this, this, TimeProvider.System);
            text.Loaded += Text_Loaded;
            text.Unloaded += Text_Unloaded;
        }

        public void Enable(bool value) => line.Enable(value);

        public void Quiet(string value) => line.Quiet(value);

        public void Confirm() => line.Confirm();

        public void EndConfirm() => line.EndConfirm();

        private void Text_Loaded(object sender, RoutedEventArgs args) => line.Loaded();

        private void Text_Unloaded(object sender, RoutedEventArgs args) => line.Unloaded();

        string ILiveLineHost.Text => text.Text;

        string ILiveLineHost.Phase => GetPhase(text);

        string ILiveLineHost.Subject => GetSubject(text);

        IPageVoices? ILiveLineHost.Page => GetPage(text) as IPageVoices;

        bool ILiveLineHost.IsVisible => text.Visibility == Visibility.Visible;

        bool ILiveLineHost.IsLoaded => text.IsLoaded;

        bool ILiveLineHost.HasHeight => text.ActualHeight > 0;

        // Read from the window and not from the element: a closing window's elements answer nothing.
        bool ILiveLineHost.WindowIsClosing => AppShutdown.HasBegun;

        bool ILiveLineHost.DialogIsOpen => text.XamlRoot is { } root && ContentDialogPresenter.IsShowingOrJustClosed(root);

        bool ILiveLineHost.DialogGivesResult => text.XamlRoot is { } root && ContentDialogPresenter.IsGivingResult(root);

        bool ILiveLineHost.IsInsideDialog => IsInsideDialog();

        IEnumerable<bool> ILiveLineHost.VisibleSelfAndParents()
        {
            for (DependencyObject? current = text; current is not null; current = VisualTreeHelper.GetParent(current))
                if (current is UIElement element)
                    yield return element.Visibility == Visibility.Visible;
        }

        void ILiveLineHost.Observe()
        {
            Observe(TextBlock.TextProperty);
            Observe(UIElement.VisibilityProperty);
            Observe(PhaseProperty);
        }

        void ILiveLineHost.StopObserving()
        {
            foreach (var stop in stopObserving)
                stop();
            stopObserving.Clear();
        }

        void ILiveLineHost.UpdateLayout() => text.UpdateLayout();

        void ILiveLineHost.Raise() =>
            (FrameworkElementAutomationPeer.FromElement(text)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(text))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

        void IPauseTimer.Start(TimeSpan delay)
        {
            if (timer is null)
            {
                timer = text.DispatcherQueue.CreateTimer();
                timer.IsRepeating = false;
                timer.Tick += Timer_Tick;
            }
            timer.Stop();
            timer.Interval = delay;
            timer.Start();
        }

        void IPauseTimer.Cancel() => timer?.Stop();

        private void Timer_Tick(DispatcherQueueTimer sender, object args) => line.Tick();

        // Every callback is registered here and can only be removed through its entry in the list.
        private void Observe(DependencyProperty property)
        {
            var token = text.RegisterPropertyChangedCallback(property, Changed);
            stopObserving.Add(() => text.UnregisterPropertyChangedCallback(property, token));
        }

        private void Changed(DependencyObject sender, DependencyProperty property) => line.Changed();

        private bool IsInsideDialog()
        {
            for (DependencyObject? current = text; current is not null; current = VisualTreeHelper.GetParent(current))
                if (current is ContentDialog)
                    return true;
            return false;
        }
    }
}
