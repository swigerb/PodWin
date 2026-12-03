using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ImageTagDialog : ContentDialog, IAsyncDisposable
{
    public ImageTagDialog(ImageTagViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
    }

    public ImageTagViewModel ViewModel { get; }
    public ImageMutationPlan? AcceptedPlan { get; private set; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ImageTagReview");
        if (TargetBox.IsEnabled)
        {
            TargetBox.Focus(FocusState.Programmatic);
            TargetBox.SelectAll();
        }
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            AcceptedPlan = ViewModel.CreatePlan();
        }
        catch (Exception error)
        {
            args.Cancel = true;
            AcceptedPlan = null;
            ValidationNotice.Message = ViewModel.DraftError(error);
            ValidationNotice.IsOpen = true;
        }
    }

    private void Target_TextChanged(object sender, TextChangedEventArgs args)
    {
        ValidationNotice.IsOpen = false;
        AcceptedPlan = null;
    }
}
