using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.App;

// Collects the file or folder of this PC and the folder in the container. The walk of the source happens once, here,
// and its plan is what the review shows and what is copied. Reviewing never starts a copy.
public sealed partial class ContainerCopyToDialog : ContentDialog, IAsyncDisposable
{
    private readonly IContainerCopyPicker picker;
    private readonly IContainerFileCopier copier;
    private readonly CancellationToken lifetime;
    private readonly CancellationTokenSource planning = new();

    public ContainerCopyToDialog(
        ContainerCopyToViewModel viewModel, IContainerCopyPicker picker, IContainerFileCopier copier,
        CancellationToken lifetime)
    {
        ViewModel = viewModel;
        this.picker = picker;
        this.copier = copier;
        this.lifetime = lifetime;
        InitializeComponent();
        Bindings.Update();
    }

    public ContainerCopyToViewModel ViewModel { get; }

    // True only when the person chose Review copy with a plan and a folder that passed the shell's checks.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync()
    {
        planning.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        // Distinguish this dialog's review button from the consent dialog's PrimaryButton.
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ContainerCopyToReview");
        FolderBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args) => planning.Cancel();

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (ViewModel.TryCheck(out _))
        {
            Accepted = true;
            return;
        }

        // Keep the dialog open and explain the problem next to the fields; never dispatch.
        args.Cancel = true;
        FolderBox.Focus(FocusState.Programmatic);
    }

    private void Folder_TextChanged(object sender, TextChangedEventArgs args) => ViewModel.ClearIssue();

    private async void ChooseFile_Click(object sender, RoutedEventArgs args) => await ChooseAsync(picker.PickSourceFileAsync);

    private async void ChooseFolder_Click(object sender, RoutedEventArgs args) => await ChooseAsync(picker.PickSourceFolderAsync);

    private async Task ChooseAsync(Func<CancellationToken, Task<string?>> pick)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, planning.Token);
            if (await pick(linked.Token) is { } path)
                await ViewModel.ChooseAsync(path, copier, linked.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
