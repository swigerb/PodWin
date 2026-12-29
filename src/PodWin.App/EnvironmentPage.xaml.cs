using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Core;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class EnvironmentPage : Page
{
    private ShellPages pages = null!;
    private readonly EnvironmentContentHeightGuard contentHeight = new();
    private readonly FocusRestoration sessionActionFocus = new();
    private readonly UISettings uiSettings = new();
    public EnvironmentViewModel ViewModel { get; private set; } = null!;
    public EnvironmentPage() { InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Required; }
    private void EnvironmentContent_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (contentHeight.TryGetReservedMinHeight(
                e.NewSize.Width, e.NewSize.Height, ViewModel is { IsSessionStateMeasured: true },
                out var minHeight))
            EnvironmentContent.MinHeight = minHeight;
        else
            EnvironmentContent.ClearValue(FrameworkElement.MinHeightProperty);
    }
    private void ResetContentHeight()
    {
        contentHeight.Reset();
        EnvironmentContent.ClearValue(FrameworkElement.MinHeightProperty);
    }
    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EnvironmentViewModel.IsSessionStateMeasured))
            return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ViewModel.IsSessionStateMeasured)
                return;
            contentHeight.OnSessionStateMeasured();
            EnvironmentContent.ClearValue(FrameworkElement.MinHeightProperty);
        });
    }
    private Style MetricStyle(bool measured) =>
        (Style)Resources[measured ? "EnvironmentMetricValueStyle" : "EnvironmentUnknownValueStyle"];
    public static Visibility StatusVisibility(bool visible) =>
        visible ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Invert(bool visible) =>
        visible ? Visibility.Collapsed : Visibility.Visible;
    public static string SessionConnectAutomationId(long id) =>
        FormattableString.Invariant($"EnvironmentSessionConnect_{id}");
    public static string SessionDisconnectAutomationId(long id) =>
        FormattableString.Invariant($"EnvironmentSessionDisconnect_{id}");
    private bool? twoColumns;

    private void EnvironmentPage_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateTileLayout(e.NewSize.Width);

    private void UpdateTileLayoutForCurrentWidth()
    {
        if (EnvironmentRoot.ActualWidth > 0)
            UpdateTileLayout(EnvironmentRoot.ActualWidth);
    }

    // Use the available page width after navigation chrome, not the reading column's internal cap.
    private void UpdateTileLayout(double availableWidth)
    {
        var wide = EnvironmentTileLayout.UseTwoColumns(
            availableWidth,
            uiSettings.TextScaleFactor,
            (double)TileGrid.Tag);
        if (twoColumns == wide) return;
        twoColumns = wide;
        TileGrid.RowDefinitions.Clear();
        FrameworkElement[] tiles = [RuntimeTile, InventoryTile];
        var rows = wide ? 2 : 3;
        for (var i = 0; i < rows; i++) TileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < tiles.Length; i++)
        {
            Grid.SetRow(tiles[i], wide ? i / 2 : i);
            Grid.SetColumn(tiles[i], wide ? i % 2 : 0);
            Grid.SetColumnSpan(tiles[i], wide ? 1 : 2);
        }
        Grid.SetRow(DiscoveredTile, rows - 1);
        Grid.SetColumn(DiscoveredTile, 0);
        Grid.SetColumnSpan(DiscoveredTile, 2);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Main.EnvironmentPage;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        UpdateTileLayoutForCurrentWidth();
        ResetContentHeight();
        ViewModel.ConfigureDiagnostics(pages.PodWinVersion, pages.DiagnosticsChannel);
        // The policy is read when the page opens, and then only when someone asks. Nothing watches it.
        ViewModel.Managed.Refresh(report: false);
        StorageCardView.Attach(pages.StorageInsights);
        Bindings.Update();
        // Opening the page measures. The read looks at file sizes only: it starts no virtual machine and opens no disk.
        _ = pages.StorageInsights.ActivateAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        sessionActionFocus.Cancel();
        pages.StorageInsights.Deactivate();
        StorageCardView.Detach();
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        ResetContentHeight();
        base.OnNavigatedFrom(e);
    }

    private void TextScaleFactor_Changed(UISettings sender, object args)
    {
        DispatcherQueue.TryEnqueue(ResetContentHeight);
        DispatcherQueue.TryEnqueue(UpdateTileLayoutForCurrentWidth);
    }

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,
            () => ViewModel.BuildDiagnosticsText(), ClipboardWriteOptions.Private);
        ViewModel.ReportDiagnosticsCopy(copied);
    }

    private void ManagedPolicyRefresh_Click(object sender, RoutedEventArgs e) => ViewModel.Managed.Refresh();

    private void ManagedPolicyCopyList_Click(object sender, RoutedEventArgs e)
    {
#if PODWIN_UI_SMOKE
        ViewModel.Managed.CopyList(NativeSmokePolicy.Clipboard);
#else
        ViewModel.Managed.CopyList(WindowsClipboardWriter.Instance);
#endif
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        var button = sender as Button;
        await pages.DiscoverAsync();
        if (button is not null)
            FocusRestorer.Restore(sessionActionFocus, button);
    }

    // Clean up needs a connected session, so the button is off without one.
    private async void CleanUp_Click(object sender, RoutedEventArgs e)
    {
        await pages.CleanUpAsync(XamlRoot);
        if (sender is Button button)
            FocusRestorer.Restore(sessionActionFocus, button);
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RuntimeSession session })
            return;
        await pages.ConnectToSession(session);
        RestoreSessionActionFocus(session.Id);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RuntimeSession session })
            return;
        pages.DisconnectSession();
        RestoreSessionActionFocus(session.Id);
    }

    private void RestoreSessionActionFocus(long sessionId)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            EnvironmentSessionsList.UpdateLayout();
            var button = FindButton(EnvironmentSessionsList, SessionConnectAutomationId(sessionId))
                ?? FindButton(EnvironmentSessionsList, SessionDisconnectAutomationId(sessionId));
            if (button is not null)
                FocusRestorer.Restore(sessionActionFocus, button);
        });
    }

    private static Button? FindButton(DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button { IsEnabled: true, Visibility: Visibility.Visible } button &&
                AutomationProperties.GetAutomationId(button) == automationId)
                return button;
            if (FindButton(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }
}
