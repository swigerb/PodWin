using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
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
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ContainerRunViewModel ViewModel { get; }

    // True only when Review was chosen with a valid form; the host decides what happens next.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync()
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        return ValueTask.CompletedTask;
    }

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

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ContainerRunViewModel.ErrorMessages))
            (FrameworkElementAutomationPeer.FromElement(ErrorsList)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(ErrorsList))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void HostPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.HostPort = RunPortInput.FromNumberBox(args.NewValue);

    private void ContainerPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel.ContainerPort = RunPortInput.FromNumberBox(args.NewValue);
}
