using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class VolumeCreateDialog : ContentDialog, IAsyncDisposable
{
    private readonly (Control Field, TextBlock Message)[] fieldMessages;
    private readonly FormMessageAnnouncer announcer;
    private readonly FormDialogViewport viewport;
    private readonly ScrollReveal reveal;

    public VolumeCreateDialog(VolumeCreateViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        viewport = new(this, DialogBody);
        reveal = new(this, FormScroll);
        SizeBox.Value = ViewModel.SizeGigabytes ?? double.NaN;
        fieldMessages = [(NameBox, NameError), (SizeBox, SizeError)];
        FormFieldFocus.ScrollAtOnce(fieldMessages);
        foreach (var (field, message) in fieldMessages)
            AutomationProperties.GetDescribedBy(field).Add(message);
        AutomationProperties.GetDescribedBy(TypePicker).Add(TypeExplanation);
        announcer = new(DispatcherQueue, ReviewHint, () => ViewModel.CurrentMessages, ViewModel.IsInReviewHint,
            "VolumeCreateFieldMessage");
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public VolumeCreateViewModel ViewModel { get; }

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

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    // The help of a field gives way to its message, which says the same rule and how to meet it.
    public static Visibility VisibleWithoutText(string text) =>
        text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "VolumeCreateReview");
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
        Control? field = ViewModel.Review.Field switch
        {
            FormField.Name => NameBox,
            FormField.Size => SizeBox,
            _ => null
        };
        if (field is not null)
            FormFieldFocus.GoTo(this, ReviewLink, field, reveal, fieldMessages);
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VolumeCreateViewModel.Messages))
            reveal.Show(() => ScrollReveal.FocusedFieldMessage(XamlRoot, fieldMessages));
        else if (e.PropertyName == nameof(VolumeCreateViewModel.Plan))
            announcer.Edited();
    }

    private void Size_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.SizeGigabytes = VolumeSizeInput.FromNumberBox(args.NewValue);
}
