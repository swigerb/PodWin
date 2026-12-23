using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// The Storage card of the Environment page. The view model measures and holds the words; this control only shows them.
/// </summary>
public sealed partial class StorageCard : UserControl
{
    public StorageCard()
    {
        InitializeComponent();
        // Measure again is off while it runs, which would drop the keyboard focus onto an unrelated next stop.
        RefreshFocusReturn.Attach(MeasureButton);
    }

    public StorageInsightsViewModel ViewModel { get; private set; } = null!;

    public void Attach(StorageInsightsViewModel viewModel)
    {
        ViewModel = viewModel;
        StorageOutcomeBar.Outcome = viewModel.Outcome;
        Bindings.Update();
    }

    public void Detach() => StorageOutcomeBar.Outcome = null;
}
