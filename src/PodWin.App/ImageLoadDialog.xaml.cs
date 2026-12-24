using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

// The dialog of Load archive: the file, the check, what the file holds and the consent, in one place. It reads nothing until the
// person chooses Check file, and the window starts the load only from what this dialog hands over, so the consent is the one thing
// that starts a copy. Cancel is the default button in every step. While the file is read it is Stop, which answers at once.
public sealed partial class ImageLoadDialog : ContentDialog, IAsyncDisposable
{
    // The template of a content dialog stops at this height, whatever the window allows. DialogBodyLayout knows it too.
    private const double templateMaxHeight = 756;
    private static readonly TimeSpan progressInterval = TimeSpan.FromMilliseconds(200);

    private readonly UISettings uiSettings = new();
    private readonly DispatcherQueueTimer progressTimer;
    private readonly PrimaryHoldTimer holdTimer;
    private readonly FirstButtonPresses presses;
    private readonly double bodyAllowance;
    private XamlRoot? observedRoot;
    private bool disposed;

    public ImageLoadDialog(ImageLoadDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        bodyAllowance = DialogBody.MaxHeight;
        progressTimer = DispatcherQueue.CreateTimer();
        progressTimer.Interval = progressInterval;
        progressTimer.IsRepeating = true;
        progressTimer.Tick += ProgressTimer_Tick;
        holdTimer = new(DispatcherQueue, DialogBody, () => ViewModel.PrimaryHoldRemaining, ViewModel.PrimaryHoldEnded);
        presses = new(ViewModel.Guard);
        ApplyStep();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    // The dialog does not own its model: the window does, because the model holds the open file and the window must let go of it
    // after the dialog has closed, whichever way it closed.
    public ImageLoadDialogViewModel ViewModel { get; }

    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public ValueTask DisposeAsync()
    {
        if (disposed)
            return ValueTask.CompletedTask;
        disposed = true;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        Detach();
        progressTimer.Stop();
        progressTimer.Tick -= ProgressTimer_Tick;
        holdTimer.Dispose();
        presses.Detach();
        return ValueTask.CompletedTask;
    }

    // Sizes the body to the window before the dialog shows and again when the window or the text size changes, so the line above
    // the buttons stays in view at 900 by 640 with large text, and the one area that holds the file and the facts scrolls.
    internal void FitToWindow()
    {
        if (disposed || XamlRoot is not { } root)
            return;
        var (_, max) = DialogBodyLayout.Fit(
            root.Size.Height, uiSettings.TextScaleFactor, bodyAllowance, templateMaxHeight, keepsHeight: false);
        if (Math.Abs(DialogBody.MaxHeight - max) > 0.0001)
            DialogBody.MaxHeight = max;
    }

    // The title and the buttons follow the step. The first button names what comes next, and it is not there while the file is
    // read. The last one is always the way out: Cancel, or Stop while the file is read. The first button stays off for a moment
    // after the step changed, because the button of the next step is in the same place, and the timer turns it on again.
    private void ApplyStep()
    {
        Title = ViewModel.Title;
        PrimaryButtonText = ViewModel.PrimaryButtonText;
        CloseButtonText = ViewModel.CloseButtonText;
        if (GetTemplateChild("PrimaryButton") is Control primary)
        {
            AutomationProperties.SetAutomationId(primary, ViewModel.Step switch
            {
                ImageLoadStep.Facts => "ImageLoadConfirm",
                ImageLoadStep.Refused => "ImageLoadChooseAnother",
                _ => "ImageLoadCheck"
            });
        }
        holdTimer.Restart();
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (observedRoot is null && XamlRoot is { } root)
        {
            observedRoot = root;
            root.Changed += XamlRoot_Changed;
            uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        }
        presses.Attach(GetTemplateChild("PrimaryButton") as UIElement);
        ApplyStep();
        FitToWindow();
        progressTimer.Start();
        FocusCancel();
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        Detach();
        progressTimer.Stop();
        holdTimer.Dispose();
        presses.Detach();
    }

    private void Detach()
    {
        if (observedRoot is null)
            return;
        observedRoot.Changed -= XamlRoot_Changed;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        observedRoot = null;
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => FitToWindow();

    private void TextScaleFactor_Changed(UISettings sender, object args) => DispatcherQueue.TryEnqueue(FitToWindow);

    // The count of the read is sampled, so a fast reader cannot flood the screen. A tick that comes after the window began to
    // close ends the timer instead of touching the dialog.
    private void ProgressTimer_Tick(DispatcherQueueTimer sender, object args) =>
        AppShutdown.Run(DialogBody, ViewModel.UpdateProgress, sender.Stop);

    // Cancel has the focus in every step, as every consent does. The button that was pressed may be gone by now (the first
    // button is not there while the file is read), so the focus is put back after the step has changed.
    private void FocusCancel()
    {
        if (!disposed)
            (GetTemplateChild("CloseButton") as Control)?.Focus(FocusState.Programmatic);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ImageLoadDialogViewModel.Step) || disposed)
            return;
        ApplyStep();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(DialogBody, FocusCancel));
    }

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // A click that was pressed while the first button was off, or before the step changed, is the second click of a double click
        // and was made for the button of the step that went. It acts on nothing, whenever this thread handles it.
        if (!ViewModel.Guard.AcceptsClick())
        {
            args.Cancel = true;
            return;
        }
        switch (ViewModel.Step)
        {
            case ImageLoadStep.Choose:
                // The first step never closes the dialog: the file is read here, and the facts come next.
                args.Cancel = true;
                await ViewModel.StartCheckAsync();
                break;
            case ImageLoadStep.Facts:
                // The consent. The dialog closes with the check and the space that it showed, and nothing else starts a load.
                args.Cancel = !ViewModel.TryLoad();
                break;
            case ImageLoadStep.Refused:
                args.Cancel = !ViewModel.ChooseAnother();
                break;
            default:
                args.Cancel = true;
                break;
        }
    }

    private void Dialog_CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // While the file is read the last button is Stop: the dialog stays, goes back to the first step at once, and lets go of
        // the file as soon as the read notices. In every other step it is Cancel, and the dialog closes.
        if (ViewModel.Step != ImageLoadStep.Checking)
            return;
        args.Cancel = true;
        ViewModel.Stop();
    }
}
