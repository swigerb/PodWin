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
    private readonly ScrollReveal reveal;

    public NetworkCreateDialog(NetworkCreateViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        viewport = new(this, DialogBody);
        reveal = new(this, FormScroll);
        fieldMessages = [(NameBox, NameError), (SubnetBox, SubnetError), (GatewayBox, GatewayError), (OptionsBox, OptionsError)];
        FormFieldFocus.ScrollAtOnce(fieldMessages);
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
        reveal.Stop();
        viewport.Dispose();
        return ValueTask.CompletedTask;
    }

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    // The help of a field gives way to its message, which says the same rule and how to meet it.
    public static Visibility VisibleWithoutText(string text) =>
        text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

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

    // The link beside Review goes to the field that Review waits for. Nothing else moves the focus.
    private void ReviewLink_Click(object sender, RoutedEventArgs e)
    {
        var target = ViewModel.Review.Field;
        Control? field = target switch
        {
            FormField.Name => NameBox,
            FormField.Subnet => SubnetBox,
            FormField.Gateway => GatewayBox,
            FormField.Options => OptionsBox,
            _ => null
        };
        if (field is null)
            return;
        // A person can close the advanced group again while a field in it still needs attention.
        if (target != FormField.Name)
            AdvancedExpander.IsExpanded = true;
        FormFieldFocus.GoTo(this, ReviewLink, field, reveal, fieldMessages);
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NetworkCreateViewModel.Messages))
        {
            // A message inside the advanced group must not stay out of sight behind a closed group.
            if (ViewModel.Messages.HasAdvanced)
                AdvancedExpander.IsExpanded = true;
            reveal.Show(() => ScrollReveal.FocusedFieldMessage(XamlRoot, fieldMessages));
        }
        else if (e.PropertyName == nameof(NetworkCreateViewModel.Plan))
            announcer.Edited();
    }
}
