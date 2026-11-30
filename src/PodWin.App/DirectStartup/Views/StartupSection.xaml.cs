using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.DirectStartup.Views;

public sealed partial class StartupSection : UserControl
{
    private readonly FocusRestoration restoration = new();

    public StartupViewModel ViewModel { get; }

    public StartupSection(Func<IDirectStartupConfirmation, StartupViewModel> createViewModel, IUiStrings strings)
    {
        ViewModel = createViewModel(new StartupConfirmation(this, strings));
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Unloaded += (_, _) => restoration.Cancel();
        // Only a declined consent raises this, and consent is requested only by a user toggle, never by a binding echo.
        ViewModel.ConsentDeclined += () => FocusRestorer.Restore(restoration, StartupToggle);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshAsync(CancellationToken.None);

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Cancel();

    // Toggled also fires when the binding moves the switch, so only a position the view model does not report is a request.
    private async void OnToggled(object sender, RoutedEventArgs e)
    {
        if (StartupToggle.IsOn == ViewModel.IsOn)
            return;
        await ViewModel.SetOnAsync(StartupToggle.IsOn);
        StartupToggle.IsOn = ViewModel.IsOn;
    }
}

internal sealed class StartupConfirmation(FrameworkElement owner, IUiStrings strings) : IDirectStartupConfirmation
{
    public async Task<bool> ConfirmEnableAsync(string command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = owner.XamlRoot ?? throw new InvalidOperationException("The startup dialog has no owner.");
        return await ContentDialogPresenter.ConfirmAsync(
            root, DistributionConsentText.DirectStartup(strings, command), cancellationToken);
    }
}
