using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerRunDialog : ContentDialog, IAsyncDisposable
{
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(700);
    private readonly (Control Field, TextBlock Message)[] fieldMessages;
    private readonly DispatcherQueueTimer announceTimer;
    private readonly SettledAnnouncement announcement;

    public ContainerRunDialog(ContainerRunViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        fieldMessages =
        [
            (NameBox, NameError), (ArgumentsBox, ArgumentsError),
            (HostPortBox, HostPortError), (ContainerPortBox, ContainerPortError)
        ];
        foreach (var (field, message) in fieldMessages)
            AutomationProperties.GetDescribedBy(field).Add(message);
        announcement = new(ViewModel.CurrentMessages);
        announceTimer = DispatcherQueue.CreateTimer();
        announceTimer.Interval = typingPause;
        announceTimer.IsRepeating = false;
        announceTimer.Tick += AnnounceTimer_Tick;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ContainerRunViewModel ViewModel { get; }

    // True only when Review was chosen with a valid form; the host decides what happens next.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync()
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        announceTimer.Stop();
        announceTimer.Tick -= AnnounceTimer_Tick;
        return ValueTask.CompletedTask;
    }

    public static bool Not(bool value) => !value;

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ContainerRunReview");
        NameBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Accepted = ViewModel.IsRunEnabled;
        args.Cancel = !Accepted;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ContainerRunViewModel.Messages))
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RevealFocusedFieldMessage);
        else if (e.PropertyName == nameof(ContainerRunViewModel.Validation))
        {
            // Every edit restarts the wait, so a message is announced after typing stops.
            announceTimer.Stop();
            announceTimer.Start();
        }
    }

    private void AnnounceTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var fresh = announcement.NewAmong(ViewModel.CurrentMessages);
        if (fresh.Count == 0)
            return;
        var peer = FrameworkElementAutomationPeer.FromElement(ReviewHint)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(ReviewHint);
        // The Review hint is the one live region, so it reads out its own messages. The others sit beside their fields.
        var beside = fresh.Where(message => !ViewModel.IsInReviewHint(message)).ToArray();
        if (beside.Length < fresh.Count)
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (beside.Length > 0)
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,
                string.Join(" ", beside), "ContainerRunFieldMessage");
    }

    // A message can appear below the visible part of the form. Follow it only while the user is in that field.
    private void RevealFocusedFieldMessage()
    {
        if (XamlRoot is null)
            return;
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        foreach (var (field, message) in fieldMessages)
            if (message.Visibility == Visibility.Visible && VisualTree.IsWithin(focused, field))
                message.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    private void HostPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.HostPort = RunPortInput.FromNumberBox(args.NewValue);

    private void ContainerPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.ContainerPort = RunPortInput.FromNumberBox(args.NewValue);
}
