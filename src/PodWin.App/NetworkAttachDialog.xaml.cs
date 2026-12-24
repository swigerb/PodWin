using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Lists the containers of the session for one network, and takes the alias of a connect. A container that can't be
/// chosen stays in the list with its reason. Review is on only for a container that can be chosen and a valid alias.
/// </summary>
public sealed partial class NetworkAttachDialog : ContentDialog, IAsyncDisposable
{
    private readonly (Control Field, TextBlock Message)[] fieldMessages;
    private readonly FormMessageAnnouncer announcer;
    private readonly FormDialogViewport viewport;

    public NetworkAttachDialog(NetworkAttachmentPickerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ContainerList.ContainerContentChanging += List_ContainerContentChanging;
        Bindings.Update();
        viewport = new(this, DialogBody);
        fieldMessages = [(AliasBox, AliasError)];
        AutomationProperties.GetDescribedBy(AliasBox).Add(AliasError);
        announcer = new(DispatcherQueue, ReviewHint, () => ViewModel.CurrentMessages, ViewModel.IsInReviewHint,
            "NetworkAttachFieldMessage");
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public NetworkAttachmentPickerViewModel ViewModel { get; }

    // True only when Review was chosen with a container and a valid alias; the host decides what happens next.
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
            AutomationProperties.SetAutomationId(primary, "NetworkAttachReview");
        ContainerList.Focus(FocusState.Programmatic);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Accepted = ViewModel.IsReviewEnabled;
        args.Cancel = !Accepted;
    }

    // Each container reads out its name, ID, state and, when it can't be chosen, why.
    private static void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        var item = !args.InRecycleQueue && args.Item is NetworkAttachCandidate candidate ? candidate : null;
        AutomationProperties.SetName(args.ItemContainer, item?.AccessibleName ?? "");
        AutomationProperties.SetAutomationId(args.ItemContainer, item?.AutomationId ?? "");
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NetworkAttachmentPickerViewModel.Messages))
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,
                () => FormMessageAnnouncer.RevealMessageOfFocusedField(XamlRoot, fieldMessages));
        }
        else if (e.PropertyName == nameof(NetworkAttachmentPickerViewModel.Plan))
            announcer.Edited();
    }
}
