using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.StoreStartup;

public sealed partial class LaunchAtSignInSection : UserControl
{
    private readonly FocusRestoration restoration = new();

    public LaunchAtSignInViewModel ViewModel { get; }

    public LaunchAtSignInSection(IUiStrings strings)
    {
        ViewModel = new LaunchAtSignInViewModel(strings, CreateService(), new LaunchAtSignInDialog(this, strings));
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Unloaded += (_, _) => restoration.Cancel();
    }

    // The UI smoke build has no package identity and must not read or change the test user's startup setting.
    private static StartupTaskService CreateService() =>
#if PODWIN_UI_SMOKE
        new(new NativeSmokeStartupTaskSource());
#else
        new(new WindowsStartupTaskSource());
#endif

    // The Settings page is cached, so the Windows setting is read again each time it is shown. The view model ties the
    // read to this visit; Unloaded ends the visit, which cancels the read.
    private async void OnLoaded(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshAsync(CancellationToken.None);

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Cancel();

    // Toggled also fires when the binding moves the switch, so only a position the view model does not report is a request.
    private async void OnToggled(object sender, RoutedEventArgs e)
    {
        if (StartupToggle.IsOn == ViewModel.IsOn)
            return;
        // A mouse click leaves no focus rectangle, so the switch gets back the focus it had. With no focus it gets Programmatic.
        var focus = StartupToggle.FocusState == FocusState.Unfocused ? FocusState.Programmatic : StartupToggle.FocusState;
        await ViewModel.SetOnAsync(StartupToggle.IsOn);
        StartupToggle.IsOn = ViewModel.IsOn;
        // The switch is disabled while the change runs, so it lost the focus.
        FocusRestorer.Restore(restoration, StartupToggle, focus);
    }
}

internal sealed class LaunchAtSignInDialog(FrameworkElement owner, IUiStrings strings) : ILaunchAtSignInConsent
{
    public async Task<bool> ConfirmEnableAsync(CancellationToken cancellationToken)
    {
        if (owner.XamlRoot is not { } root)
            return false;
        return await ContentDialogPresenter.ConfirmAsync(
            root, DistributionConsentText.StoreStartup(strings), cancellationToken);
    }
}
