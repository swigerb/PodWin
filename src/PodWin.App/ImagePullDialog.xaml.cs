using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

// Collects the image reference only. Reviewing never starts a pull: the page then asks the shell
// for the separate, safe-default consent dialog, which stays the only place a pull is authorized.
public sealed partial class ImagePullDialog : ContentDialog, IAsyncDisposable
{
    public ImagePullDialog(ImagePullViewModel viewModel, SessionSwitchViewModel sessionSwitch)
    {
        ViewModel = viewModel;
        SessionSwitch = sessionSwitch;
        InitializeComponent();
        Bindings.Update();
    }

    public ImagePullViewModel ViewModel { get; }

    // The unavailable bar offers the same switch as the Images page, so the dialog never says anything else about it.
    public SessionSwitchViewModel SessionSwitch { get; }

    // The person chose the action of the unavailable bar. The page decides between the switch and the session controls.
    public bool OpenSessionControlsRequested { get; private set; }

    // True only when the user chose Review pull with a reference that passed the same validation the
    // shell applies. Closing, Escape and any refused attempt leave it false.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        // Distinguish this dialog's review button from the consent dialog's PrimaryButton.
        if (GetTemplateChild("PrimaryButton") is Control primary)
        {
            AutomationProperties.SetAutomationId(primary, "ImagePullStart");
            primary.Visibility = ViewModel.HasRunningOwner ? Visibility.Visible : Visibility.Collapsed;
        }
        if (ReferenceBox.IsEnabled && ViewModel.HasRunningOwner)
        {
            ReferenceBox.Focus(FocusState.Programmatic);
            ReferenceBox.SelectAll();
        }
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var issue = ViewModel.CheckDraft();
        if (issue != ImagePullDraftIssue.None || !ViewModel.CanPull)
        {
            // Keep the dialog open and explain the problem next to the field; never dispatch.
            args.Cancel = true;
            if (issue != ImagePullDraftIssue.None)
                ShowIssue(issue);
            return;
        }
        Accepted = true;
    }

    private void Reference_TextChanged(object sender, TextChangedEventArgs args) => ValidationNotice.IsOpen = false;

    private void OpenSessionControls_Click(object sender, RoutedEventArgs args)
    {
        OpenSessionControlsRequested = true;
        Accepted = false;
        Hide();
    }

    private void ShowIssue(ImagePullDraftIssue issue)
    {
        ValidationNotice.Message = ViewModel.DraftIssueMessage(issue);
        ValidationNotice.IsOpen = true;
        ReferenceBox.Focus(FocusState.Programmatic);
    }
}
