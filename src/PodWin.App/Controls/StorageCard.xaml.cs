using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// The Storage card of the Environment page. The view model measures, compacts and holds the words; this control only shows
/// them, asks for the review of a compaction, and keeps the keyboard focus where a person left it.
/// </summary>
public sealed partial class StorageCard : UserControl
{
    private readonly FocusRestoration focus = new();
    private StorageInsightsViewModel? attached;

    public StorageCard()
    {
        InitializeComponent();
        // Measure again is off while it runs, which would drop the keyboard focus onto an unrelated next stop.
        RefreshFocusReturn.Attach(MeasureButton);
    }

    public StorageInsightsViewModel ViewModel { get; private set; } = null!;

    public void Attach(StorageInsightsViewModel viewModel)
    {
        Release();
        ViewModel = viewModel;
        attached = viewModel;
        StorageOutcomeBar.Outcome = viewModel.Outcome;
        viewModel.AttachConfirmation(new RetainedStorageConfirmation(this));
        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        viewModel.CompactionEnded += ViewModel_CompactionEnded;
        Bindings.Update();
    }

    public void Detach() => Release();

    private void Release()
    {
        focus.Cancel();
        if (attached is { } viewModel)
        {
            viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            viewModel.CompactionEnded -= ViewModel_CompactionEnded;
            viewModel.AttachConfirmation(null);
        }
        attached = null;
        StorageOutcomeBar.Outcome = null;
    }

    // The Compact button of a row is off while a compaction runs, so its Cancel takes the focus: a person who started it by
    // keyboard stays on the card and can stop it. The review is a dialog, and the focus comes back here when it closes.
    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(StorageInsightsViewModel.IsCompacting) or
                nameof(StorageInsightsViewModel.IsCompactionRunning)) ||
            attached is not { IsCompacting: true })
            return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this,
            () => FocusRestorer.Restore(focus, CompactCancelButton)));
    }

    // The compaction and the measurement after it are over. The focus goes back to the button that started it, or to Measure
    // again when that row is gone. It is never asked for with keyboard focus: WinUI scrolls an element that gets that into view
    // with 20 DIP around it, which moves the page under the result that the bar has just framed, and at 200% text the result
    // then lost its title. Programmatic focus scrolls nothing, and WinUI still draws the focus rectangle after a keyboard.
    private void ViewModel_CompactionEnded(string suffix)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () =>
        {
            StorageList.UpdateLayout();
            var button = FindButton(StorageList, StorageRowViewModel.CompactAutomationId(suffix));
            Control target = button is { IsEnabled: true, Visibility: Visibility.Visible } ? button : MeasureButton;
            FocusRestorer.Restore(focus, target, FocusState.Programmatic);
        }));
    }

    private static Button? FindButton(DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(button) == automationId)
                return button;
            if (FindButton(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }
}
