using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerRunDialog : ContentDialog, IAsyncDisposable
{
    public ContainerRunDialog(ContainerRunViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
    }

    public ContainerRunViewModel ViewModel { get; }

    // True only when Review was chosen with a valid form; the host decides what happens next.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public static bool Not(bool value) => !value;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ContainerRunReview");
        NameBox.Focus(FocusState.Programmatic);
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Accepted = ViewModel.IsRunEnabled;
        args.Cancel = !Accepted;
    }

    private void HostPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.HostPort = ToPort(args.NewValue);

    private void ContainerPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.ContainerPort = ToPort(args.NewValue);

    private static int? ToPort(double value) => double.IsNaN(value) ? null : (int)value;
}
