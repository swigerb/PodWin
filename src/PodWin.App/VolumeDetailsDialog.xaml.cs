using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class VolumeDetailsDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly ContentLoadedGate contentLoaded = new();
    private readonly DialogViewport viewport;

    public VolumeDetailsDialog(VolumeDetailsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DialogBody.Loaded += (_, _) => contentLoaded.Loaded();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, null, DialogSectionsRow);
        Bindings.Update();
    }

    public VolumeDetailsViewModel ViewModel { get; }
    internal bool DeleteRequested { get; private set; }

    DialogViewport IDialogViewport.Viewport => viewport;

    private void HeaderClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanDelete)
            return;
        DeleteRequested = true;
        Hide();
    }

    // The status line reads text that it finds at load as old news, so the data loads after the content has. The wait can
    // end with the window closing, and then nothing is loaded.
    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await contentLoaded.WaitAsync(cancellationToken);
            if (AppShutdown.HasBegun)
                return;
            await ViewModel.LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing discards the inspect result; there is no closed dialog left to update.
        }
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RevealValues();
        VolumeDetailsOptionsFocus.Focus(FocusState.Programmatic);
    }

    private void Overview_CopyRequested(object? sender, PropertyRow row)
    {
        bool copied;
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CopyInspectText(row.Value);
        copied = true;
#else
        copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,
            () => row.Value, ClipboardCopy.ForInspect());
#endif
        ViewModel.ReportCopyResult(copied);
    }

    public ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        ViewModel.Discard();
        lifetime.Dispose();
        return ValueTask.CompletedTask;
    }
}
