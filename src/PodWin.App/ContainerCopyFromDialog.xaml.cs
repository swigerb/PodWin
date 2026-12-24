using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

// Collects the path in the container, the folder on this PC and the size limit. Reviewing never starts a copy: the shell
// then asks for the separate consent, which stays the only place that a copy is authorized.
public sealed partial class ContainerCopyFromDialog : ContentDialog, IAsyncDisposable
{
    private readonly IContainerCopyPicker picker;
    private readonly CancellationToken lifetime;

    public ContainerCopyFromDialog(
        ContainerCopyFromViewModel viewModel, IContainerCopyPicker picker, CancellationToken lifetime)
    {
        ViewModel = viewModel;
        this.picker = picker;
        this.lifetime = lifetime;
        InitializeComponent();
        Bindings.Update();
    }

    public ContainerCopyFromViewModel ViewModel { get; }

    // True only when the person chose Review copy and the input passed the checks that the shell applies again.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        // Distinguish this dialog's review button from the consent dialog's PrimaryButton.
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ContainerCopyFromReview");
        PathBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (ViewModel.TryCheck(out _))
        {
            Accepted = true;
            return;
        }

        // Keep the dialog open and explain the problem next to the fields; never dispatch. The message comes into view,
        // and the focus goes to the control that fixes it.
        args.Cancel = true;
        Control fix = ViewModel.IssueTarget == ContainerCopyIssueTarget.ChooseButton ? BrowseButton : PathBox;
        fix.Focus(FocusState.Programmatic);
        RevealIssue();
    }

    // The message opens at the bottom of the dialog, which can be below the visible part at 200% text or in a long
    // language. It is brought into view without animation, after the layout pass that opens it, as in the other forms.
    private void RevealIssue() => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (IssueBar.IsLoaded)
            IssueBar.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    });

    private void Path_TextChanged(object sender, TextChangedEventArgs args) => ViewModel.ClearIssue();

    private async void Browse_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            if (await picker.PickTargetFolderAsync(lifetime) is { } folder)
            {
                ViewModel.TargetFolder = folder;
                ViewModel.ClearIssue();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
