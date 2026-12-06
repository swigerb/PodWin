using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerResourceUsageDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    public const string ConsentAutomationId = "ContainerResourceUsageConsent";
    private readonly DialogViewport viewport;

    public ContainerResourceUsageDialog(ContainerResourceUsageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewport = new(this, DialogBody, DialogHeader, null, null);
    }

    public ContainerResourceUsageViewModel ViewModel { get; }
    public bool RefreshRequested { get; private set; }

    public static Visibility Visible(bool value) =>
        value ? Visibility.Visible : Visibility.Collapsed;

    DialogViewport IDialogViewport.Viewport => viewport;

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested = true;
        Hide();
    }

    private void CopySnapshot_Click(object sender, RoutedEventArgs e)
    {
#if PODWIN_UI_SMOKE
        ViewModel.CopySnapshot(NativeSmokeRuntime.Instance);
#else
        ViewModel.CopySnapshot(WindowsClipboardWriter.Instance);
#endif
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
