using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ImageDetailsDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly ContentLoadedGate contentLoaded = new();
    private readonly DialogViewport viewport;
    private readonly Action<ContainerSummary>? containerSelected;

    public ImageDetailsDialog(ImageDetailsViewModel viewModel, Action<ContainerSummary>? containerSelected = null)
    {
        ViewModel = viewModel;
        this.containerSelected = containerSelected;
        InitializeComponent();
        DialogBody.Loaded += (_, _) => contentLoaded.Loaded();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, DetailsTabs, DialogSectionsRow);
        Bindings.Update();
        DetailsTabs.SelectedItem = OverviewTab;
    }

    public ImageDetailsViewModel ViewModel { get; }

    DialogViewport IDialogViewport.Viewport => viewport;

    internal void SelectUsedByTab() => DetailsTabs.SelectedItem = UsedByTab;

    private void DetailsTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is not SelectorBarItem selected)
            return;
        OverviewSection.Visibility = VisibilityOf(selected, OverviewTab);
        ConfigurationSection.Visibility = VisibilityOf(selected, ConfigurationTab);
        EnvironmentSection.Visibility = VisibilityOf(selected, EnvironmentTab);
        LayersSection.Visibility = VisibilityOf(selected, LayersTab);
        UsedBySection.Visibility = VisibilityOf(selected, UsedByTab);
    }

    private static Visibility VisibilityOf(SelectorBarItem selected, SelectorBarItem tab) =>
        ReferenceEquals(selected, tab) ? Visibility.Visible : Visibility.Collapsed;

    // Dismisses exactly like Escape: Hide() completes ShowAsync with None, so the owner's DisposeAsync teardown runs
    // from there. It asks for no confirmation and reads nothing from the runtime.
    private void HeaderClose_Click(object sender, RoutedEventArgs args) => Hide();

    // The status line reads text that it finds at load as old news, so the data loads after the content has. The wait can
    // end with the window closing, and then nothing is loaded.
    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await contentLoaded.WaitAsync(cancellationToken);
            if (AppShutdown.HasBegun)
                return;
            await ViewModel.LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing discards the data; do not update the closed dialog.
        }
    }

    public ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        ViewModel.Discard();
        lifetime.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Reveal_Click(object sender, RoutedEventArgs args)
    {
        if (!ViewModel.EnvironmentValuesRevealed)
            ViewModel.RevealEnvironmentValues();
    }

    private void Overview_CopyRequested(object? sender, PropertyRow row)
    {
        bool copied;
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CopyInspectText(row.Value);
        copied = true;
#else
        copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,
            () => row.Value, ClipboardCopy.ForInspect());
#endif
        ViewModel.ReportCopy(copied);
    }

    private void Configuration_CopyRequested(object? sender, PropertyRow row)
        => CopyValue(row.Value);

    private void LayerCopy_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: ImageDetailsLayerRow row })
            CopyValue(row.Digest);
    }

    private void CopyValue(string value)
    {
        bool copied;
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CopyInspectText(value);
        copied = true;
#else
        copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,
            () => value, ClipboardCopy.ForInspect());
#endif
        ViewModel.ReportValueCopy(copied);
    }

    private void ViewInContainers_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not HyperlinkButton { Tag: ImageDetailsUsedByItem item } ||
            !ViewModel.CanViewContainer(item))
            return;
        containerSelected?.Invoke(item.Container);
        Hide();
    }
}
