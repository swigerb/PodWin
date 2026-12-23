using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class NetworkCreateDialog : ContentDialog, IAsyncDisposable
{
    private readonly (Control Field, TextBlock Message)[] fieldMessages;
    private readonly FormMessageAnnouncer announcer;
    private readonly FormDialogViewport viewport;

    public NetworkCreateDialog(NetworkCreateViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        viewport = new(this, DialogBody);
        fieldMessages = [(NameBox, NameError), (SubnetBox, SubnetError), (GatewayBox, GatewayError), (OptionsBox, OptionsError)];
        foreach (var (field, message) in fieldMessages)
            AutomationProperties.GetDescribedBy(field).Add(message);
        AutomationProperties.GetDescribedBy(InternalBox).Add(InternalHelp);
        AutomationProperties.GetDescribedBy(Ipv6Box).Add(Ipv6Help);
        announcer = new(DispatcherQueue, ReviewHint, () => ViewModel.CurrentMessages, ViewModel.IsInReviewHint,
            "NetworkCreateFieldMessage");
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public NetworkCreateViewModel ViewModel { get; }

    // True only when Review was chosen with a valid form; the host decides what happens next.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync()
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        announcer.Dispose();
        viewport.Dispose();
        return ValueTask.CompletedTask;
    }

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "NetworkCreateReview");
        NameBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Accepted = ViewModel.IsReviewEnabled;
        args.Cancel = !Accepted;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NetworkCreateViewModel.Messages))
        {
            // A message inside the advanced group must not stay out of sight behind a closed group.
            if (ViewModel.Messages.HasAdvanced)
                AdvancedExpander.IsExpanded = true;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,
                () => FormMessageAnnouncer.RevealMessageOfFocusedField(XamlRoot, fieldMessages));
        }
        else if (e.PropertyName == nameof(NetworkCreateViewModel.Plan))
            announcer.Edited();
    }
}
