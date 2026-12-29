using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Clean up on the Environment page. It reads the lists when it opens, and removes only what the person selected and then confirmed
/// in the review. While it removes, the last button is Stop: the dialog stays and shows what happened to every item.
/// </summary>
public sealed partial class CleanupDialog : ContentDialog, IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly FormDialogViewport viewport;
    private readonly PrimaryHoldTimer holdTimer;
    private readonly FirstButtonPresses presses;
    private readonly IUiStrings strings;
    private bool disposed;

    public CleanupDialog(CleanupViewModel viewModel, IUiStrings strings)
    {
        ViewModel = viewModel;
        this.strings = strings;
        InitializeComponent();
        Bindings.Update();
        CloseButtonText = strings.GetString("CleanupCancel");
        viewport = new(this, DialogBody);
        holdTimer = new(DispatcherQueue, DialogBody, () => ViewModel.PrimaryHoldRemaining, ViewModel.PrimaryHoldEnded);
        presses = new(ViewModel.Guard);
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public CleanupViewModel ViewModel { get; }

    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility HiddenWhen(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleWithText(string text) => VisibleWhen(text.Length > 0);

    public ValueTask DisposeAsync()
    {
        if (disposed)
            return ValueTask.CompletedTask;
        disposed = true;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        viewport.Dispose();
        holdTimer.Dispose();
        presses.Detach();
        lifetime.Cancel();
        lifetime.Dispose();
        return ValueTask.CompletedTask;
    }

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        presses.Attach(GetTemplateChild("PrimaryButton") as UIElement);
        // The presenter keeps the focus on Cancel when the dialog opens (ContentDialogPresentationKind.Consent).
        await RunAsync(ViewModel.LoadAsync);
    }

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // The dialog stays open for the next step.
        args.Cancel = true;
        // Remove takes the place of Review…. The second click of a double click on Review… was not made for it, whenever this
        // thread handles it.
        if (!ViewModel.Guard.AcceptsClick() || !ViewModel.CanPrimary)
            return;
        if (ViewModel.IsChoose)
            ViewModel.Review();
        else if (ViewModel.IsReview)
            await RunAsync(ViewModel.RemoveAsync);
    }

    private void Dialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        ViewModel.Back();
    }

    private void Dialog_CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // While it removes, the last button is Stop. In every other step the dialog closes.
        args.Cancel = ViewModel.IsRemoving || ViewModel.HoldsClose;
        ViewModel.Stop();
    }

    private async Task RunAsync(Func<CancellationToken, Task> step)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await step(cancellationToken);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed, and a read that this ends can fail in any way. Nothing more is read, removed or shown.
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CleanupSection section })
            ViewModel.SelectAll(section);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (disposed)
            return;
        if (e.PropertyName != nameof(CleanupViewModel.Step))
            return;
        PrimaryButtonText = ViewModel.IsChoose ? strings.GetString("CleanupReview")
            : ViewModel.IsReview ? ViewModel.RemoveText : "";
        SecondaryButtonText = ViewModel.IsReview ? strings.GetString("CleanupBack") : "";
        CloseButtonText = strings.GetString(ViewModel.IsRemoving ? "CleanupStop" : ViewModel.IsResults ? "CleanupClose" : "CleanupCancel");
        holdTimer.Restart();
        ContentScroll.ChangeView(null, 0, null, disableAnimation: true);
        // The button that was pressed goes away or gets another meaning, so the focus moves to the button that does no harm.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(DialogBody, FocusClose));
    }

    private void FocusClose()
    {
        if (disposed)
            return;
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, ViewModel.IsReview ? "CleanupRemove" : "CleanupReview");
        (GetTemplateChild("CloseButton") as Control)?.Focus(FocusState.Programmatic);
    }
}
