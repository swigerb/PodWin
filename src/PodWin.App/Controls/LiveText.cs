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
/// setting and raises the event when a visible line shows new text. <see cref="StatusLineAnnouncement"/> decides when;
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

    private static readonly DependencyProperty announcerProperty = DependencyProperty.RegisterAttached(
        "Announcer", typeof(object), typeof(LiveText), new PropertyMetadata(null));

    public static AutomationLiveSetting GetAnnounces(TextBlock element) =>
        (AutomationLiveSetting)element.GetValue(AnnouncesProperty);

    public static void SetAnnounces(TextBlock element, AutomationLiveSetting value) =>
        element.SetValue(AnnouncesProperty, value);

    public static string GetPhase(TextBlock element) => (string?)element.GetValue(PhaseProperty) ?? "";

    public static void SetPhase(TextBlock element, string value) => element.SetValue(PhaseProperty, value);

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

    // Listens only while the element is loaded. Unloading stops the wait and the listeners, so a page that is cached or
    // dropped is not kept busy or alive by a line that no longer shows.
    private sealed class Announcer
    {
        private readonly TextBlock text;
        private readonly StatusLineAnnouncement line = new(TimeProvider.System);
        private DispatcherQueueTimer? timer;
        private long textToken;
        private long visibilityToken;
        private long phaseToken;
        private bool enabled;
        private bool attached;

        public Announcer(TextBlock text)
        {
            this.text = text;
            text.Loaded += Text_Loaded;
            text.Unloaded += Text_Unloaded;
        }

        public void Enable(bool value)
        {
            enabled = value;
            if (!enabled)
                Detach();
            else if (text.IsLoaded)
                Attach();
        }

        private void Text_Loaded(object sender, RoutedEventArgs args)
        {
            if (enabled)
                Attach();
        }

        private void Text_Unloaded(object sender, RoutedEventArgs args) => Detach();

        private void Attach()
        {
            if (attached)
                return;
            attached = true;
            line.Open(text.Text, GetPhase(text), text.Visibility == Visibility.Visible);
            textToken = text.RegisterPropertyChangedCallback(TextBlock.TextProperty, Changed);
            visibilityToken = text.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, Changed);
            phaseToken = text.RegisterPropertyChangedCallback(PhaseProperty, Changed);
        }

        private void Detach()
        {
            if (!attached)
                return;
            attached = false;
            text.UnregisterPropertyChangedCallback(TextBlock.TextProperty, textToken);
            text.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, visibilityToken);
            text.UnregisterPropertyChangedCallback(PhaseProperty, phaseToken);
            line.Close();
            if (timer is null)
                return;
            timer.Stop();
            timer.Tick -= Timer_Tick;
            timer = null;
        }

        private void Changed(DependencyObject sender, DependencyProperty property)
        {
            if (line.Change(text.Text, GetPhase(text), text.Visibility == Visibility.Visible))
                Wait(StatusLineAnnouncement.Pause);
            else
                timer?.Stop();
        }

        private void Wait(TimeSpan delay)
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

        private void Timer_Tick(DispatcherQueueTimer sender, object args)
        {
            sender.Stop();
            if (!attached)
                return;
            var shown = IsShown();
            if (shown)
                text.UpdateLayout();
            switch (line.Settle(shown, shown && text.ActualHeight > 0, out var wait))
            {
                case StatusLineStep.Wait:
                    Wait(wait);
                    break;
                case StatusLineStep.Announce:
                    (FrameworkElementAutomationPeer.FromElement(text)
                        ?? FrameworkElementAutomationPeer.CreatePeerForElement(text))
                        ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    break;
            }
        }

        // A line in a tab or section that isn't shown is not on screen, even though it is loaded.
        private bool IsShown()
        {
            if (!text.IsLoaded)
                return false;
            for (DependencyObject? current = text; current is not null; current = VisualTreeHelper.GetParent(current))
                if (current is UIElement { Visibility: not Visibility.Visible })
                    return false;
            return true;
        }
    }
}
