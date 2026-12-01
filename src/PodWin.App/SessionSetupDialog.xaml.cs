using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class SessionSetupDialog : ContentDialog
{
    public SessionSetupDialog(
        IUiStrings strings, SessionResourceLimits limits, IEnumerable<string> discoveredSessionNames)
    {
        ViewModel = new(strings, limits, discoveredSessionNames);
        InitializeComponent();
        Bindings.Update();
    }

    public SessionSetupViewModel ViewModel { get; }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args) =>
        SessionNameBox.Focus(FocusState.Programmatic);

    private void Dialog_PrimaryButtonClick(
        ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!ViewModel.IsValid)
            args.Cancel = true;
    }
}
