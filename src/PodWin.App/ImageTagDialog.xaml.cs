using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.App.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ImageTagDialog : ContentDialog, IAsyncDisposable
{
    private bool disposed;

    public ImageTagDialog(ImageTagViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        var describedBy = AutomationProperties.GetDescribedBy(TargetBox);
        describedBy.Add(TargetHelpText);
        describedBy.Add(TargetError);
        ApplyStep();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ImageTagViewModel ViewModel { get; }

    // True only when the person confirmed the review step. Closing, Escape and Cancel leave it false, and nothing is sent.
    public bool Accepted { get; private set; }

    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public ValueTask DisposeAsync()
    {
        if (disposed)
            return ValueTask.CompletedTask;
        disposed = true;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        return ValueTask.CompletedTask;
    }

    // The title and the buttons follow the step. The step after the name offers Back, and every step keeps Cancel.
    private void ApplyStep()
    {
        Title = ViewModel.StepTitle;
        PrimaryButtonText = ViewModel.PrimaryButtonText;
        SecondaryButtonText = ViewModel.IsReviewStep ? ViewModel.BackButtonText : "";
        if (GetTemplateChild("PrimaryButton") is Control primary)
        {
            AutomationProperties.SetAutomationId(
                primary, ViewModel.IsReviewStep ? "ImageTagConfirm" : "ImageTagReview");
        }
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        ApplyStep();
        FocusStep();
    }

    // The name box has the focus while the person types. The consent has Cancel in focus, as every consent does.
    private void FocusStep()
    {
        if (disposed)
            return;
        if (ViewModel.IsReviewStep)
        {
            (GetTemplateChild("CloseButton") as Control)?.Focus(FocusState.Programmatic);
            return;
        }
        if (TargetBox.IsEnabled)
        {
            TargetBox.Focus(FocusState.Programmatic);
            TargetBox.SelectAll();
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ImageTagViewModel.Step) || disposed)
            return;
        ApplyStep();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, FocusStep);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (ViewModel.IsReviewStep)
        {
            // The consent. The dialog closes with it, and the page then asks the window to add the tag.
            Accepted = ViewModel.CanConfirm;
            args.Cancel = !Accepted;
            return;
        }
        // The first step never closes the dialog: it checks the name and moves on, or says beside the field why it cannot.
        args.Cancel = true;
        if (ViewModel.TryReview())
            return;
        // The same reason again is said again, because the person pressed the button again.
        LiveText.Say(TargetError, ViewModel.Error);
        TargetBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        ViewModel.Back();
    }
}
