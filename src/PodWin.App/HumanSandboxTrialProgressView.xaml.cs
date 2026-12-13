using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class HumanSandboxTrialProgressView : UserControl
{
    public HumanSandboxTrialProgressView(HumanSandboxTrialViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
    }

    public HumanSandboxTrialViewModel ViewModel { get; }
}
