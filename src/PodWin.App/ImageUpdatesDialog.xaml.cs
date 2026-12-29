using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Check for updates on the Images page. It sends nothing until the person chooses Check, and closing it stops the check. It pulls
/// nothing itself: Pull… closes the dialog and hands the image to the page, which shows the usual review.
/// </summary>
public sealed partial class ImageUpdatesDialog : ContentDialog, IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly FormDialogViewport viewport;
    private readonly IUiStrings strings;
    private bool disposed;

    public ImageUpdatesDialog(ImageUpdatesViewModel viewModel, IUiStrings strings)
    {
        ViewModel = viewModel;
        this.strings = strings;
        InitializeComponent();
        Bindings.Update();
        CloseButtonText = strings.GetString("ImageUpdatesCancel");
        viewport = new(this, DialogBody);
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ImageUpdatesViewModel ViewModel { get; }

    /// <summary>The image whose Pull… was chosen, or null when the dialog closed without one.</summary>
    internal ImageListItem? PullRequested { get; private set; }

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
        lifetime.Cancel();
        lifetime.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ImageUpdatesCheck");
        // The presenter keeps the focus on Cancel when the dialog opens (ContentDialogPresentationKind.Consent).
    }

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // The dialog stays open and shows the results.
        args.Cancel = true;
        var cancellationToken = lifetime.Token;
        try
        {
            await ViewModel.CheckAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed while it was checking. Nothing is shown and nothing more is asked.
        }
    }

    // Check goes away with the first step, so the focus moves to the button that stays. It names what it does: Cancel while there is
    // something to stop, and Close after that.
    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (disposed || e.PropertyName != nameof(ImageUpdatesViewModel.Step))
            return;
        PrimaryButtonText = "";
        if (ViewModel.IsResults)
            CloseButtonText = strings.GetString("ImageUpdatesClose");
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(DialogBody, FocusClose));
    }

    private void FocusClose()
    {
        if (!disposed)
            (GetTemplateChild("CloseButton") as Control)?.Focus(FocusState.Programmatic);
    }

    private void Pull_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ImageUpdateRow { CanPull: true } row })
            return;
        PullRequested = row.Image;
        Hide();
    }
}
