using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App.DirectUpdates;

public sealed partial class UpdatesSection : UserControl
{
    private readonly FocusRestoration restoration = new();

    public UpdateViewModel ViewModel { get; }

    public UpdatesSection(UpdateViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.ConsentDeclined += OnConsentDeclined;
        ViewModel.PropertyChanged += OnPropertyChanged;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.ConsentDeclined -= OnConsentDeclined;
        ViewModel.PropertyChanged -= OnPropertyChanged;
        restoration.Cancel();
    }

    // A new operation supersedes a pending restoration.
    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UpdateViewModel.IsBusy) && ViewModel.IsBusy)
            restoration.Cancel();
    }

    private void OnConsentDeclined(UpdateOpener opener) => FocusRestorer.Restore(restoration,
        opener == UpdateOpener.Download ? DownloadUpdateButton : ApplyUpdateButton);
}