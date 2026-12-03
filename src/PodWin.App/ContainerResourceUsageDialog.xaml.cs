using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerResourceUsageDialog : ContentDialog, IAsyncDisposable
{
    public const string ConsentAutomationId = "ContainerResourceUsageConsent";

    public ContainerResourceUsageDialog(ContainerResourceUsageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ContainerResourceUsageViewModel ViewModel { get; }
    public bool RefreshRequested { get; private set; }

    public static Visibility Visible(bool value) =>
        value ? Visibility.Visible : Visibility.Collapsed;

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested = true;
        Hide();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
