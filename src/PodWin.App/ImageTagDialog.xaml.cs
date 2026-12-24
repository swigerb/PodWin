using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.App.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ImageTagDialog : ContentDialog, IAsyncDisposable
{
    private readonly PrimaryHoldTimer holdTimer;
    private readonly FirstButtonPresses presses;
    private bool disposed;

    public ImageTagDialog(ImageTagViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        // The help describes the field. The reason does not: it is the one line that speaks when it appears, and as the
        // description of the field too it would be read again when the focus comes back to the field.
        AutomationProperties.GetDescribedBy(TargetBox).Add(TargetHelpText);
        holdTimer = new(DispatcherQueue, DialogBody, () => ViewModel.PrimaryHoldRemaining, ViewModel.PrimaryHoldEnded);
        presses = new(ViewModel.Guard);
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
        holdTimer.Dispose();
        presses.Detach();
        return ValueTask.CompletedTask;
    }

    // The title and the buttons follow the step. The step after the name offers Back, and every step keeps Cancel. Enter presses
    // the button that a person expects: Review tag… while the name is asked for, and Cancel in the consent. The first button stays
    // off for a moment after the step changed, and the timer turns it on again.
    private void ApplyStep()
    {
        Title = ViewModel.StepTitle;
        PrimaryButtonText = ViewModel.PrimaryButtonText;
        SecondaryButtonText = ViewModel.IsReviewStep ? ViewModel.BackButtonText : "";
        DefaultButton = ViewModel.PrimaryIsDefault ? ContentDialogButton.Primary : ContentDialogButton.Close;
        if (GetTemplateChild("PrimaryButton") is Control primary)
        {
            AutomationProperties.SetAutomationId(
                primary, ViewModel.IsReviewStep ? "ImageTagConfirm" : "ImageTagReview");
        }
        holdTimer.Restart();
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        presses.Attach(GetTemplateChild("PrimaryButton") as UIElement);
        ApplyStep();
        FocusStep();
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        holdTimer.Dispose();
        presses.Detach();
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
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(DialogBody, FocusStep));
    }

    // Enter in the name box reviews the name, as the first button does. The key is handled here, so the default button of the
    // dialog never sees it, and a name that is typed is never lost to a closed dialog. A held key repeats, and a repeat is not
    // another press: it would reach Cancel of the consent, where the focus has moved.
    private void TargetBox_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Enter)
            return;
        args.Handled = true;
        if (ViewModel.EnterReviews(isRepeat: args.KeyStatus.WasKeyDown))
            ReviewName();
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // A click that was pressed while the first button was off, or before the step changed, is the second click of a double click
        // and was made for the button of the step that went. It acts on nothing, whenever this thread handles it.
        if (!ViewModel.Guard.AcceptsClick())
        {
            args.Cancel = true;
            return;
        }
        if (ViewModel.IsReviewStep)
        {
            // The consent. The dialog closes with it, and the page then asks the window to add the tag.
            Accepted = ViewModel.CanConfirm;
            args.Cancel = !Accepted;
            return;
        }
        // The first step never closes the dialog: it checks the name and moves on, or says beside the field why it cannot.
        args.Cancel = true;
        ReviewName();
    }

    private void ReviewName()
    {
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
