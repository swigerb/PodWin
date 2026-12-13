using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class HumanSandboxTrialDialog : ContentDialog, IAsyncDisposable
{
    public HumanSandboxTrialDialog(HumanSandboxTrialViewModel viewModel, string reference)
    {
        ViewModel = viewModel;
        Reference = reference;
        InitializeComponent();
        Bindings.Update();
    }

    public HumanSandboxTrialViewModel ViewModel { get; }
    public string Reference { get; }

    public static InfoBarSeverity StatusSeverity(bool hasError) =>
        hasError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;

    public static Visibility ResultVisibility(bool value) =>
        value ? Visibility.Visible : Visibility.Collapsed;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("CloseButton") is Control close)
            close.Focus(FocusState.Programmatic);
    }

    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (ViewModel.IsBusy)
            args.Cancel = true;
    }
}
