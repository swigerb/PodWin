using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Dispatching;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using PodWin.Core;
using PodWin.Presentation;
using Windows.ApplicationModel.DataTransfer;

namespace PodWin.App;

public sealed partial class ContainersPage : Page, ICommandPaletteInventoryRefresh
{
    internal const string ContainerStatePillTag = "ContainerStatePill";
    internal const string ContainerStateDotTag = "ContainerStateDot";
    private const string staleContainerStatePillStyle = "ContainerStalePillStyle";
    private const string staleContainerStateDotStyle = "ContainerStaleDotStyle";
    internal const double WideContentWidth = 880;
    // One three-line row (about 84 epx) plus selection margin; ordinary layouts preserve this list allowance.
    internal const double MinListHeight = ResponsiveToolbar.MinListHeight;
    // A compact empty title remains readable while its icon and explanation stay reachable by scrolling.
    internal const double MinEmptyStateHeight = ResponsiveToolbar.MinEmptyStateHeight;
    // The normal-text viewport floor keeps the narrow pane from collapsing into a strip.
    internal const double MinViewportHeight = ContainerInspectorLayout.DefaultMinimumViewportHeight;
    private readonly UISettings uiSettings = new();
    private readonly double paneColumnSpacing;
    private readonly double selectionActionRowSpacing;
    private ShellPages pages = null!;
    private DateTimeOffset? countSnapshot;
    private bool synchronizingSelection;
    private InventoryRefreshRestore? refreshRestore;
    private StackPanel? emptyStateRoot;
    private FontIcon? emptyStateIcon;
    private Thickness emptyStatePadding;
    private double emptyStateSpacing;
    private bool staleRevealScheduled;
    private readonly ContainersStaleRevealState staleRevealState = new();
    private readonly ResettableObservableCollection<ContainerSummary> displayedRows = [];
    private readonly ConditionalWeakTable<Border, Microsoft.UI.Xaml.Style> statePillStyles = new();
    private readonly ConditionalWeakTable<Ellipse, Microsoft.UI.Xaml.Style> stateDotStyles = new();
    private readonly ConditionalWeakTable<FrameworkElement, object> observedRowHeights = new();
    public ContainersViewModel ViewModel { get; private set; } = null!;
    public ContainersPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        paneColumnSpacing = ContainerContentLayout.ColumnSpacing;
        selectionActionRowSpacing = ContainerSelectionActions.RowSpacing;
        ContainerList.ItemsSource = displayedRows;
        InventoryColumnHeaders.Attach(ContainerInventoryHeader, ContainerList);
        RefreshFocusReturn.Attach(RefreshButton);
        ContainersPageViewport.SizeChanged += (_, _) => UpdatePageLayout();
        ContainersPageViewport.LayoutUpdated += (_, _) => ScheduleStaleRowReveal();
        ContainersControlsViewport.SizeChanged += (_, _) => UpdatePageLayout();
        ContainerStatusPanel.SizeChanged += ContainerStatusPanel_SizeChanged;
        ContainerContentLayout.SizeChanged += (_, _) => UpdatePageLayout();
        ContainerInventoryHeader.SizeChanged += (_, _) => UpdatePageLayout();
        ContainerSelectionActions.SizeChanged += (_, _) =>
        {
            UpdateSelectionActionLayout();
            UpdatePageLayout();
        };
        ContainerSingleSelectionIdentity.SizeChanged += (_, _) => UpdateSelectionActionLayout();
        ContainerInspectorActions.SizeChanged += (_, _) => UpdateSelectionActionLayout();
        ContainerSelectionStack.SizeChanged += (_, _) => UpdatePageLayout();
        ContainerSelectionHeading.SizeChanged += (_, _) => UpdatePageLayout();
        ContainersEmptyStateView.SizeChanged += (_, _) => UpdateEmptyStateAnatomy();
        AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(MarkRefreshInteraction), true);
        AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(MarkRefreshInteraction), true);
        AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(MarkRefreshInteraction), true);
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ContainerRowText.Use(pages.Strings);
        ViewModel = pages.Main.Containers;
        countSnapshot = ViewModel.CapturedAt;
        ViewModel.PropertyChanged += Inventory_PropertyChanged;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        Bindings.Update();
        SynchronizeRows();
        ApplyStatePillAppearances();
        UpdateRealizedRowAccessibility();
        ScheduleStaleWarningAnnouncement();
        staleRevealState.ObserveNavigation(ViewModel.IsSnapshotStale);
        ScheduleStaleRowReveal();
        UpdatePageLayout();
        UpdateEmptyStateAnatomy();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= Inventory_PropertyChanged;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        base.OnNavigatedFrom(e);
    }

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdatePageLayout();
        });

    private void UpdateSelectionActionLayout()
    {
        if (ViewModel is not { HasSingleSelection: true })
        {
            ContainerSelectionActions.RowSpacing = 0;
            return;
        }
        if (ContainerSelectionActions.ActualWidth <= 0)
            return;
        ContainerSingleSelectionIdentity.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ContainerInspectorActions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var wrap = ContainerSingleSelectionIdentity.DesiredSize.Width +
            ContainerInspectorActions.DesiredSize.Width +
            ContainerSelectionActions.ColumnSpacing >
            ContainerSelectionActions.ActualWidth;
        ContainerSelectionActions.RowSpacing = wrap ? selectionActionRowSpacing : 0;
        var actionRow = wrap ? 1 : 0;
        var actionColumn = wrap ? 0 : 1;
        var actionColumnSpan = wrap ? 2 : 1;
        if (Grid.GetRow(ContainerInspectorActions) != actionRow)
            Grid.SetRow(ContainerInspectorActions, actionRow);
        if (Grid.GetColumn(ContainerInspectorActions) != actionColumn)
            Grid.SetColumn(ContainerInspectorActions, actionColumn);
        if (Grid.GetColumnSpan(ContainerInspectorActions) != actionColumnSpan)
            Grid.SetColumnSpan(ContainerInspectorActions, actionColumnSpan);
        if (Grid.GetColumnSpan(ContainerSingleSelectionIdentity) != (wrap ? 2 : 1))
            Grid.SetColumnSpan(ContainerSingleSelectionIdentity, wrap ? 2 : 1);
    }

    private void UpdateEmptyStateAnatomy()
    {
        if (ContainersEmptyStateView.Visibility != Visibility.Visible)
            return;
        emptyStateRoot ??= FindDescendant<StackPanel>(ContainersEmptyStateView);
        if (emptyStateRoot is null)
            return;
        if (emptyStateIcon is null)
        {
            emptyStateIcon = FindDescendant<FontIcon>(ContainersEmptyStateView);
            emptyStatePadding = emptyStateRoot.Padding;
            emptyStateSpacing = emptyStateRoot.Spacing;
        }
        if (emptyStateIcon is null)
            return;
        var compact = ContainersEmptyStateView.ActualHeight < MinListHeight;
        emptyStateRoot.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Center;
        emptyStateRoot.Padding = compact ? new Thickness(0) : emptyStatePadding;
        emptyStateRoot.Spacing = compact ? 0 : emptyStateSpacing;
        emptyStateIcon.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdatePageLayout()
    {
        if (ViewModel is null || ContainersPageViewport.ActualHeight <= 0 ||
            ContainersPageViewport.ActualWidth <= 0)
            return;
        var textScaleFactor = Math.Max(1, uiSettings.TextScaleFactor);
        var wide = ContainersPageViewport.ActualWidth >= WideContentWidth * textScaleFactor;
        var stateName = wide ? "WideContainers" : "NarrowContainers";
        var stateChanged = VisualStateManager.GoToState(this, stateName, false);
        Debug.Assert(stateChanged);
        if (!stateChanged)
            return;
        var hasSelection = ViewModel is { HasSelection: true };
        // The pane is bound to HasSelection and collapses entirely without one; the gap beside it goes too,
        // so the list uses the full width.
        ContainerContentLayout.ColumnSpacing = wide && hasSelection ? paneColumnSpacing : 0;
        var paneChrome = ContainerSelectionPane.Padding.Top + ContainerSelectionPane.Padding.Bottom +
            ContainerSelectionPane.BorderThickness.Top + ContainerSelectionPane.BorderThickness.Bottom;
        var realizedRowHeight = 0d;
        if (ContainerList.ItemsPanelRoot is { } itemsPanel)
            foreach (var child in itemsPanel.Children)
                if (child is FrameworkElement row && row.ActualHeight > realizedRowHeight)
                    realizedRowHeight = row.ActualHeight;
        UpdateSelectionActionLayout();
        var budget = ContainersHeightBudgetCalculator.Calculate(
            ContainersPageViewport.ActualHeight,
            ContainersControlsViewport.ActualHeight,
            ContainerStatusPanel.ActualHeight,
            ContainersLayout.RowSpacing,
            ContainerInventoryHeader.ActualHeight,
            realizedRowHeight,
            ContainerList.MinHeight,
            textScaleFactor,
            ContainerContentLayout.RowSpacing,
            ContainerContentLayout.ActualHeight,
            ContainerSelectionActions.ActualHeight,
            ContainerSelectionStack.Spacing,
            ContainerSelectionHeading.ActualHeight,
            paneChrome,
            ViewModel.IsListVisible,
            hasSelection,
            ViewModel.HasSingleSelection,
            wide);
        ContainerInventoryTable.MinHeight = budget.ListFloor;
        ContainerSelectionViewport.MaxHeight = budget.SelectionViewportMaxHeight;
        if (!ContainersLayout.Height.Equals(budget.ContentHeight))
            ContainersLayout.Height = budget.ContentHeight;
        UpdateEmptyStateAnatomy();
    }

    private void ContainerStatusPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdatePageLayout();
        ScheduleStaleRowReveal();
    }

    private void ScheduleStaleRowReveal()
    {
        if (staleRevealScheduled || ViewModel is null || !staleRevealState.IsArmed)
            return;
        staleRevealScheduled = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            staleRevealScheduled = false;
            RevealStaleFirstRow();
        });
    }

    private void RevealStaleFirstRow()
    {
        if (!IsLoaded || !ViewModel.IsSnapshotStale || !staleRevealState.IsArmed ||
            ContainersStaleSnapshotWarning.Visibility != Visibility.Visible ||
            !ContainersStaleSnapshotWarning.IsOpen)
            return;

        if (ContainerList.ContainerFromIndex(0) is not FrameworkElement firstRow ||
            ContainersStaleSnapshotWarning.ActualHeight <= 0)
            return;

        var rowTop = firstRow.TransformToVisual(ContainersPageViewport).TransformPoint(new Point()).Y;
        var target = ContainersStaleRevealPolicy.CalculateTargetOffset(
            ContainersPageViewport.ActualHeight,
            ContainersPageViewport.ExtentHeight,
            ContainersPageViewport.VerticalOffset,
            rowTop,
            firstRow.ActualHeight);
        staleRevealState.ObservePolicyResult(target);
        if (target is double offset)
        {
            if (ContainersPageViewport.ChangeView(null, offset, null, true))
                staleRevealState.MarkRevealSucceeded();
        }
    }

    private void Inventory_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.SearchText) or nameof(ViewModel.OnlyRunning) or
            nameof(ViewModel.SortIndex))
            QueueFilteredListPositionReset();
        if (e.PropertyName is nameof(ViewModel.HasRows) or nameof(ViewModel.HasSelection) or
            nameof(ViewModel.SelectionPaneText) or nameof(ViewModel.HasSingleSelection) or
            nameof(ViewModel.Items))
        {
            UpdatePageLayout();
        }
        if (e.PropertyName == nameof(ViewModel.ItemCountText) &&
            ViewModel.InventoryState == ContainerInventoryState.Ready)
        {
            // A new snapshot is a read, and the footer says it. The page says only what filtering did to the count.
            var filtered = VoiceOrder.PageSpeaksForCount(countSnapshot, ViewModel.CapturedAt);
            countSnapshot = ViewModel.CapturedAt;
            if (filtered)
                ScheduleStatusAnnouncement(ItemCount);
        }
        else if (e.PropertyName == nameof(ViewModel.InventoryStatus) &&
            ViewModel.InventoryState != ContainerInventoryState.Ready)
            ScheduleStatusAnnouncement(InventoryStatus, VoiceSubject.Read);
        if (e.PropertyName == nameof(ViewModel.Items))
            SynchronizeRows();
        else if (e.PropertyName == nameof(ViewModel.SelectedContainers))
            SynchronizeSelection();
        if (e.PropertyName == nameof(ViewModel.IsSnapshotStale))
        {
            ApplyStatePillAppearances();
            UpdateRealizedRowAccessibility();
        }
        if (e.PropertyName == nameof(ViewModel.IsSnapshotStale))
        {
            staleRevealState.ObserveSnapshotStale(ViewModel.IsSnapshotStale);
            ScheduleStaleRowReveal();
        }
        if (e.PropertyName is nameof(ViewModel.Items) or nameof(ViewModel.InventoryState))
        {
            SetActionStatus("");
            UpdateEmptyStateAnatomy();
        }
        if (e.PropertyName == nameof(ViewModel.ContainerActionStatus))
            SetActionStatus(ViewModel.ContainerActionStatus);
    }

    private void QueueFilteredListPositionReset() =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsLoaded && ViewModel.Items.Count > 0)
                ContainerList.ScrollIntoView(ViewModel.Items[0]);
        });

    private void SynchronizeRows()
    {
        synchronizingSelection = true;
        try { displayedRows.ResetFrom(ViewModel.Items); }
        finally { synchronizingSelection = false; }
        SynchronizeSelection();
    }

    private void SynchronizeSelection()
    {
        synchronizingSelection = true;
        try
        {
            foreach (var row in ContainerList.SelectedItems.Cast<ContainerSummary>().ToArray())
                if (!ViewModel.SelectedContainers.Any(item => ReferenceEquals(item, row)))
                    ContainerList.SelectedItems.Remove(row);
            foreach (var row in ViewModel.SelectedContainers)
                if (ViewModel.Items.Any(item => ReferenceEquals(item, row)) &&
                    !ContainerList.SelectedItems.Contains(row))
                    ContainerList.SelectedItems.Add(row);
        }
        finally { synchronizingSelection = false; }
    }

    internal void FocusPaletteResult(ContainerSummary row)
    {
        ViewModel.OnlyRunning = false;
        ViewModel.SearchText = row.Id;
        ViewModel.SelectedContainer = ViewModel.CanUseRow(row) ? row : null;
        ContainerFilter.Focus(FocusState.Programmatic);
    }

    private void Containers_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is ContainerSummary item
                ? ContainersViewModel.RowAccessibleName(item, pages.Strings, ViewModel.IsSnapshotStale)
                : "");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(args.ItemContainer,
            !args.InRecycleQueue && args.Item is ContainerSummary row
                ? ContainerRowText.ItemId(row.Id)
                : "");
        if (!args.InRecycleQueue && !observedRowHeights.TryGetValue(args.ItemContainer, out _))
        {
            observedRowHeights.Add(args.ItemContainer, new object());
            args.ItemContainer.SizeChanged += (_, _) => UpdatePageLayout();
        }
        if (!args.InRecycleQueue)
            ApplyStatePillAppearances(args.ItemContainer.ContentTemplateRoot);
    }

    private void UpdateRealizedRowAccessibility()
    {
        for (var index = 0; index < ContainerList.Items.Count; index++)
        {
            if (ContainerList.ContainerFromIndex(index) is not DependencyObject container ||
                ContainerList.Items[index] is not ContainerSummary row)
                continue;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                container,
                ContainersViewModel.RowAccessibleName(row, pages.Strings, ViewModel.IsSnapshotStale));
        }
    }

    private void ScheduleStaleWarningAnnouncement() =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || !ViewModel.IsSnapshotStale || !ContainersStaleSnapshotWarning.IsOpen ||
                string.IsNullOrWhiteSpace(ContainersStaleSnapshotWarning.Message))
                return;
            ContainersStaleSnapshotWarning.UpdateLayout();
            if (ContainersStaleSnapshotWarning.ActualHeight <= 0)
                return;
            (FrameworkElementAutomationPeer.FromElement(ContainersStaleSnapshotWarning)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(ContainersStaleSnapshotWarning))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });

    public static Visibility StateStatusVisibility(string? state, string? status) =>
        ContainersViewModel.IsSecondaryStatusDistinct(
            ContainerRowText.StateLabel(state), ContainerRowText.StateStatus(state, status))
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void ApplyStatePillAppearances()
    {
        ApplyStatePillAppearances(ContainerSelectionPane);
        for (var index = 0; index < ContainerList.Items.Count; index++)
            if (ContainerList.ContainerFromIndex(index) is DependencyObject container)
                ApplyStatePillAppearances(container);
    }

    private void ApplyStatePillAppearances(DependencyObject? root)
    {
        if (root is null)
            return;
        if (root is Border { Tag: string tag } pill && ContainersViewModel.IsContainerStatePillTag(tag))
        {
            var liveStyle = statePillStyles.GetValue(pill, static element => element.Style);
            if (ViewModel.IsSnapshotStale && Resources.TryGetValue(
                    staleContainerStatePillStyle, out var staleStyle))
                pill.Style = (Microsoft.UI.Xaml.Style)staleStyle;
            else
                pill.Style = liveStyle;
        }
        if (root is Ellipse { Tag: ContainerStateDotTag } dot)
        {
            var liveStyle = stateDotStyles.GetValue(dot, static element => element.Style);
            if (ViewModel.IsSnapshotStale && Resources.TryGetValue(
                    staleContainerStateDotStyle, out var staleStyle))
                dot.Style = (Microsoft.UI.Xaml.Style)staleStyle;
            else
                dot.Style = liveStyle;
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            ApplyStatePillAppearances(VisualTreeHelper.GetChild(root, index));
    }

    private void Containers_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (synchronizingSelection || ViewModel is null)
            return;
        // Opening the selection area under the list makes the list lower, so what holds the place is looked at first.
        var place = CaptureListPlace();
        ViewModel.SetSelection(ContainerList.SelectedItems.Cast<ContainerSummary>());
        if (place is { Anchor: not null, AnchorWasWhollyVisible: true })
            DispatcherQueue.TryEnqueue(
                DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () => BringAnchorRowBack(place)));
        // The window can be closing by the time that this runs, and the page may already be out of it.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () =>
        {
            if (!InventoryRefreshRestore.ShouldBringSelectionIntoView(IsLoaded, ViewModel.HasSingleSelection))
                return;
            ContainerSelectionViewport.ChangeView(null, 0, null, true);
            ContainerSingleSelectionIdentity.UpdateLayout();
            ContainerSingleSelectionIdentity.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = false,
                VerticalAlignmentRatio = 0
            });
        }));
    }

    // The row that holds the person's place: the row that has the focus, selected or not, or else the one selected row.
    private ListPlace CaptureListPlace()
    {
        var selected = ContainerList.SelectedItems.OfType<ContainerSummary>().ToArray();
        var anchor = ContainerListPlace.ChooseAnchor(GetRowHoldingFocus(), selected);
        return new(ContainerList.ActualHeight, anchor, anchor is not null && IsRowWhollyVisible(anchor));
    }

    // The row whose container, or an element in it such as its Details button, has the focus. A click that deselects a row
    // leaves the focus on it, so the row is not always one that is selected.
    private ContainerSummary? GetRowHoldingFocus()
    {
        if (XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not DependencyObject focused)
            return null;
        for (var node = focused; node is not null && !ReferenceEquals(node, ContainerList);
             node = VisualTreeHelper.GetParent(node))
            if (ContainerList.ItemFromContainer(node) is ContainerSummary row)
                return row;
        return null;
    }

    // The selection area took height from the list, which keeps its scroll offset, so a row that was in view can lie below
    // the visible part. It goes back to the top of the list. Scrolling into view doesn't animate, so the row is there with
    // the layout. A row that was not in view before is left alone: the person had scrolled it away.
    private void BringAnchorRowBack(ListPlace place)
    {
        if (place.Anchor is not { } anchor || !ViewModel.Items.Any(item => ReferenceEquals(item, anchor)))
            return;
        // Fitting the page to the selection area takes more than one layout pass, so the list is read when it holds still.
        var height = ContainerList.ActualHeight;
        for (var pass = 0; pass < 3; pass++)
        {
            ContainerList.UpdateLayout();
            if (Math.Abs(ContainerList.ActualHeight - height) < 0.5)
                break;
            height = ContainerList.ActualHeight;
        }
        if (ContainerListPlace.ShouldBringBack(
                place.Height, ContainerList.ActualHeight, place.AnchorWasWhollyVisible, IsRowWhollyVisible(anchor)))
            ContainerList.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);
    }

    private bool IsRowWhollyVisible(ContainerSummary row)
    {
        if (ContainerList.ContainerFromItem(row) is not FrameworkElement container || container.ActualHeight <= 0)
            return false;
        var bounds = container.TransformToVisual(ContainerList)
            .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        return bounds.Top >= -0.5 && bounds.Bottom <= ContainerList.ActualHeight + 0.5;
    }

    // What the list looked like when the selection changed.
    private sealed record ListPlace(double Height, ContainerSummary? Anchor, bool AnchorWasWhollyVisible);

    private void RowActions_Loading(FrameworkElement sender, object args) =>
        sender.SetBinding(IsEnabledProperty, new Binding
        {
            Source = ViewModel,
            Path = new PropertyPath(nameof(ViewModel.CanUseRows)),
            Mode = BindingMode.OneWay
        });

    private void RowActions_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout menu)
            return;
        ViewModel.SetManagedContainerIds(
            pages.AgentSandboxes.Items.Select(item => item.ContainerId));
        ViewModel.SetCopyContext(pages.IsCopyOwnerReady());
        var row = menu.Items.OfType<MenuFlyoutItem>()
            .Select(item => item.Tag as ContainerSummary)
            .FirstOrDefault(item => item is not null);
        if (row is null)
            return;
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>().Where(item => item.Tag is not null))
        {
            var id = AutomationProperties.GetAutomationId(item);
            if (ContainersViewModel.IsRowCopyAction(id))
            {
                // A disabled copy item says why, to a screen reader and to a mouse.
                var copyReason = ViewModel.CopyUnavailableReason(row);
                item.IsEnabled = copyReason.Length == 0;
                AutomationProperties.SetHelpText(item, copyReason);
                ToolTipService.SetToolTip(item, copyReason.Length == 0 ? null : copyReason);
                continue;
            }
            if (ContainersViewModel.IsRowShell(id))
            {
                UpdateShellItem(menu, item, row);
                continue;
            }
            var action = ContainersViewModel.RowMutationAction(id);
            if (action is null)
            {
                item.IsEnabled = ViewModel.CanUseIdentity(row);
                continue;
            }
            var reason = ViewModel.MutationUnavailableReason(row, action.Value);
            item.IsEnabled = reason.Length == 0;
            AutomationProperties.SetHelpText(item, reason);
        }
        var reasonItem = menu.Items.OfType<MenuFlyoutItem>().FirstOrDefault(item =>
            ContainersViewModel.IsRowActionReason(AutomationProperties.GetAutomationId(item)));
        if (reasonItem is not null)
        {
            var reason = ViewModel.MutationUnavailableReasonText(row);
            reasonItem.Text = reason;
            reasonItem.Visibility = reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // Open shell is shown or hidden by the host qualification. When it can't be used, the menu says why, and so does the
    // help text of the item. The view model decides all of it, and ShellMenuItems puts it on the items.
    private void UpdateShellItem(MenuFlyout menu, MenuFlyoutItem item, ContainerSummary row)
    {
        var reasonItem = menu.Items.OfType<MenuFlyoutItem>().FirstOrDefault(candidate =>
            ContainersViewModel.IsRowShellReason(AutomationProperties.GetAutomationId(candidate)));
        ShellMenuItems.Apply(item, reasonItem, ViewModel.ShellMenu(row));
    }

    private async void RowShell_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ContainerSummary row } || !ViewModel.CanOpenShell(row))
            return;
        await Task.Yield();
        await pages.OpenShellAsync(row, XamlRoot);
        RestoreFocusAfterShell(row);
    }

    // The review gives the focus back to where it came from. If something else took it, it goes to the row.
    private void RestoreFocusAfterShell(ContainerSummary row)
    {
        if (!IsLoaded || pages.AppLifetimeToken.IsCancellationRequested || XamlRoot is not { } root)
            return;
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        if (VisualTree.IsWithin(focused, ContainerList))
            return;
        if (FindItemByIdentity(row.Id) is { } current && ContainerList.ContainerFromItem(current) is Control container)
            container.Focus(FocusState.Programmatic);
        else
            _ = TryFocus(RefreshButton) || TryFocus(ContainerFilter) || TryFocus(ContainerList);
    }

    private async void Start_Click(object sender, RoutedEventArgs e) =>
        await MutateAsync(sender, ContainerMutationAction.Start);

    private async void Stop_Click(object sender, RoutedEventArgs e) =>
        await MutateAsync(sender, ContainerMutationAction.Stop);

    private async void Restart_Click(object sender, RoutedEventArgs e) =>
        await MutateAsync(sender, ContainerMutationAction.Restart);

    private async void ReadResourceUsage_Click(object sender, RoutedEventArgs e) =>
        await pages.ReadResourceUsageAsync();

    private async void Delete_Click(object sender, RoutedEventArgs e) =>
        await MutateAsync(sender, ContainerMutationAction.Delete);

    private async Task MutateAsync(object sender, ContainerMutationAction action)
    {
        if (sender is not MenuFlyoutItem { Tag: ContainerSummary row })
            return;
        if (!ViewModel.CanMutate(row, action))
            return;
        await Task.Yield();
        var mutationSucceeded = await pages.MutateContainerAsync(row, action, XamlRoot);
        if (mutationSucceeded)
            RestoreFocusAfterRemovedContainer(row, action, true);
    }

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ContainerSummary row } opener)
            await OpenDetailsAsync(row, ContainerDetailsSection.Overview, opener, () => ReferenceEquals(opener.Tag, row));
    }

    private async void InspectorLogs_Click(object sender, RoutedEventArgs e) =>
        await OpenSelectedDetailsAsync((Button)sender, ContainerDetailsSection.Logs);

    private async void InspectorInspect_Click(object sender, RoutedEventArgs e) =>
        await OpenSelectedDetailsAsync((Button)sender, ContainerDetailsSection.Inspect);

    private async Task OpenSelectedDetailsAsync(Button opener, ContainerDetailsSection section)
    {
        if (ViewModel.SelectedContainer is { } row)
            await OpenDetailsAsync(row, section, opener, () => ReferenceEquals(ViewModel.SelectedContainer, row));
    }

    // The dialog's inspect read reports display fields for this exact row back to the inspector; the
    // view model discards that report if the selection, snapshot, or session changed meanwhile.
    private async Task OpenDetailsAsync(
        ContainerSummary row, ContainerDetailsSection section, Button opener, Func<bool> openerStillCurrent)
    {
        if (!ViewModel.CanUseIdentity(row))
        {
            SetActionStatus(pages.Strings.GetString("ContainerDetailsUnavailable"));
            return;
        }
        ViewModel.SetManagedContainerIds(
            pages.AgentSandboxes.Items.Select(item => item.ContainerId));
        await ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => new ContainerDetailsDialog(
            pages.Strings,
            ViewModel,
            new(pages.Strings, token => pages.InspectAsync(row, token), ViewModel.CreateInspectReporter(row), row),
            pages.CreatePortLinks(),
            row,
            (options, token) => pages.CreateLogSourceAsync(row, options, token),
            pages.GetWindowId(), pages.AppLifetimeToken)
        {
            RequestedTheme = ActualTheme
        }, dialog => dialog.SelectSection(section), pages.AppLifetimeToken);
        var requestedMutation = ViewModel.TakeRequestedMutation(row);
        var shellRequested = ViewModel.TakeRequestedShell(row);
        var mutationRan = false;
        var mutationSucceeded = false;
        if (shellRequested &&
            !pages.AppLifetimeToken.IsCancellationRequested &&
            ViewModel.CanOpenShell(row))
            await pages.OpenShellAsync(row, XamlRoot);
        if (requestedMutation is { } action &&
            !pages.AppLifetimeToken.IsCancellationRequested &&
            ViewModel.CanMutate(row, action))
        {
            mutationRan = true;
            mutationSucceeded = await pages.MutateContainerAsync(row, action, XamlRoot);
        }
        var removed = RestoreFocusAfterRemovedContainer(
            row,
            mutationRan && mutationSucceeded ? requestedMutation : null,
            mutationRan && mutationSucceeded);
        if (!removed &&
            !pages.AppLifetimeToken.IsCancellationRequested &&
            XamlRoot is { } root &&
            root.Content is FrameworkElement content &&
            content.XamlRoot == root &&
            FindItemByIdentity(row.Id) is not null &&
            opener.IsLoaded &&
            opener.IsEnabled &&
            opener.Visibility == Visibility.Visible &&
            openerStillCurrent() &&
            opener.FocusState == FocusState.Unfocused)
            opener.Focus(FocusState.Programmatic);
    }

    private bool RestoreFocusAfterRemovedContainer(
        ContainerSummary row, ContainerMutationAction? action, bool mutationSucceeded)
    {
        if (!mutationSucceeded ||
            action != ContainerMutationAction.Delete ||
            FindItemByIdentity(row.Id) is not null)
            return false;
        _ = TryFocus(RefreshButton) || TryFocus(ContainerFilter) || TryFocus(ContainerList);
        return true;
    }

    private static bool TryFocus(Control target)
    {
        if (target.IsLoaded && target.IsEnabled &&
            target.Visibility == Visibility.Visible)
        {
            target.Focus(FocusState.Programmatic);
            return true;
        }
        return false;
    }

    private void CopyRowId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: ContainerSummary row } && ViewModel.CanUseIdentity(row))
            CopyIds(row.Id);
    }

    private void CopyIds_Click(object sender, RoutedEventArgs e)
    {
        var ids = ViewModel.GetSelectedIds();
        if (ids.Length > 0)
            CopyIds(ids);
    }

    private void CopyIds(string ids)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(ids);
            Clipboard.SetContent(data);
            SetActionStatus(pages.Strings.GetString("ContainerCopyIdsCopied"));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            SetActionStatus(pages.Strings.GetString("ContainerCopyIdsClipboardUnavailable"));
        }
    }

    private void SetActionStatus(string text)
    {
        ActionStatus.Text = text;
        ActionStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (!string.IsNullOrEmpty(text))
            ScheduleStatusAnnouncement(ActionStatus);
    }

    // The page decides when it speaks at the moment of speaking: a result banner that appeared since the change already
    // tells the person this, and so does a dialog that reports the read. Any other dialog hides the line, which then
    // waits for it to close, and for the pause after it, and is said then. A newer change of the same line takes over from
    // an older one that waits.
    private readonly Dictionary<TextBlock, int> announcementVersions = [];

    private void ScheduleStatusAnnouncement(TextBlock status, string? subject = null)
    {
        var version = announcementVersions[status] = announcementVersions.GetValueOrDefault(status) + 1;
        DispatcherQueue.TryEnqueue(() => AnnounceStatus(status, version, subject));
    }

    // The queue and the wait for a dialog deliver this late, so it is late work: it runs only while the window is open and
    // the page is in it, and the wait ends with either.
    private void AnnounceStatus(TextBlock status, int version, string? subject) => AppShutdown.Run(this, () =>
    {
        if (announcementVersions[status] != version)
            return;
        status.UpdateLayout();
        if (status.Visibility != Visibility.Visible || string.IsNullOrEmpty(status.Text) ||
            status.ActualHeight <= 0)
            return;
        var cover = VoiceOrder.Cover(
            subject ?? "", subject is null ? null : ViewModel, ContentDialogPresenter.IsShowingOrJustClosed(XamlRoot),
            ContentDialogPresenter.IsGivingResult(XamlRoot), lineIsInsideDialog: false);
        if (cover == StatusLineCover.Said)
            return;
        if (cover == StatusLineCover.Dialog)
        {
            AskAgainAfterThePause(status, version, subject);
            return;
        }
        status.StartBringIntoView();
        (FrameworkElementAutomationPeer.FromElement(status)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(status))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });

    // The pause runs on a pool thread. It takes the queue now, while the page can still say it, and a closing window gets
    // nothing from it.
    private void AskAgainAfterThePause(TextBlock status, int version, string? subject)
    {
        var queue = DispatcherQueue;
        _ = Task.Delay(StatusLineAnnouncement.Pause).ContinueWith(
            _ =>
            {
                if (!AppShutdown.HasBegun)
                    queue.TryEnqueue(() => AnnounceStatus(status, version, subject));
            },
            TaskScheduler.Default);
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SetSelection([]);
        ContainerList.Focus(FocusState.Programmatic);
    }

    private async void RowLogs_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ContainerSummary row } || !ViewModel.CanUseIdentity(row))
            return;
        ViewModel.SelectedContainer = row;
        await pages.LogsAsync();
    }

    private async void RowCopyFrom_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ContainerSummary row } || !ViewModel.CanCopy(row))
            return;
        await Task.Yield();
        await pages.CopyFromContainerAsync(row);
    }

    private async void RowCopyTo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ContainerSummary row } || !ViewModel.CanCopy(row))
            return;
        await Task.Yield();
        await pages.CopyToContainerAsync(row);
    }

    private void CopyCancel_Click(object sender, RoutedEventArgs e) => ViewModel.CopyProgress.Cancel();

    private async void CopyOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CopiedFolderToOpen is { } folder)
            await pages.OpenCopiedFolderAsync(folder);
    }

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) => action switch
    {
        EmptyStateActionKind.Connect => "ContainersConnectSession",
        EmptyStateActionKind.ClearFilters => "ContainersClearFilters",
        EmptyStateActionKind.Unavailable or EmptyStateActionKind.None => "",
        _ => ""
    };

    private void EmptyStateAction_Click(object sender, RoutedEventArgs e)
    {
        switch (ViewModel.EmptyStateAction)
        {
            case EmptyStateActionKind.Connect:
                EmptyStateConnect_Click(sender, e);
                break;
            case EmptyStateActionKind.ClearFilters:
                ViewModel.ClearFiltersCommand.Execute(null);
                if (XamlRoot is not null)
                    ContainerFilter.Focus(FocusState.Programmatic);
                break;
        }
    }

    private void EmptyStateConnect_Click(object sender, RoutedEventArgs e) => pages.ConnectOrOpenSession();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();

    private async void Outcome_RefreshRequested(object? sender, EventArgs e)
    {
        if (ViewModel.Outcome.Session is { } session)
            await pages.RefreshResultAsync(session);
    }

    public bool CanExecute => ViewModel?.CanRefresh == true;

    public async Task ExecuteAsync()
    {
        var focusedRow = GetFocusedRow();
        var anchorRow = focusedRow ?? ContainerList.SelectedItems.OfType<ContainerSummary>().FirstOrDefault();
        var viewport = FindDescendant<ScrollViewer>(ContainerList);
        var offset = viewport?.VerticalOffset;
        var anchorViewportTop = GetRowViewportTop(anchorRow, viewport);
        refreshRestore = new InventoryRefreshRestore();
        void ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
        {
            if (refreshRestore is { } restore)
                restore.ObserveViewChange(args.IsIntermediate);
        }
        if (viewport is not null)
            viewport.ViewChanged += ViewChanged;
        await pages.RefreshAsync();
        if (anchorRow is not null || (viewport is not null && offset is not null))
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                // The first pass realizes the collection; the second runs after container recycling settles.
                RestoreRefreshContext(anchorRow, anchorViewportTop, viewport, offset);
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    RestoreRefreshContext(anchorRow, anchorViewportTop, viewport, offset);
                    if (viewport is not null)
                        viewport.ViewChanged -= ViewChanged;
                    refreshRestore = null;
                });
            });
        else
        {
            if (viewport is not null)
                viewport.ViewChanged -= ViewChanged;
            refreshRestore = null;
        }
    }

    private void RestoreRefreshContext(
        ContainerSummary? anchorRow,
        double? anchorViewportTop,
        ScrollViewer? viewport,
        double? offset)
    {
        if (!IsLoaded || viewport is null || offset is null)
            return;

        var restore = refreshRestore;
        if (restore is null || !restore.TryStartPass())
            return;

        var targetRow = anchorRow is null ? null : FindItemByIdentity(anchorRow.Id);
        ContainerList.UpdateLayout();
        var realizeDecision = restore.Decide(
            offset.Value, viewport.ScrollableHeight, anchorViewportTop, null,
            targetRow is not null,
            targetRow is not null && ContainerList.ContainerFromItem(targetRow) is not null);
        if (realizeDecision.BringAnchorIntoView && targetRow is not null)
        {
            // Realize only an off-screen anchor. Scrolling before the calculation regresses #85 for realized rows.
            ContainerList.ScrollIntoView(targetRow);
            ContainerList.UpdateLayout();
        }
        double? anchorContentTop = null;
        // Virtualization can still leave an anchor unrealized; the policy then restores the clamped raw offset.
        if (targetRow is not null && ContainerList.ContainerFromItem(targetRow) is UIElement container)
        {
            var currentViewportTop = container.TransformToVisual(viewport).TransformPoint(new Point());
            anchorContentTop = viewport.VerticalOffset + currentViewportTop.Y;
        }
        var decision = restore.Decide(
            offset.Value,
            viewport.ScrollableHeight,
            anchorViewportTop,
            anchorContentTop,
            targetRow is not null,
            targetRow is not null && ContainerList.ContainerFromItem(targetRow) is not null);
        if (decision.Offset is not double target)
            return;
        viewport.ChangeView(null, target, null, true);
        if (decision.RestoreFocus && targetRow is not null)
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => RestoreFocusedRow(targetRow));
    }

    private ContainerSummary? GetFocusedRow()
    {
        if (XamlRoot is not { } root ||
            FocusManager.GetFocusedElement(root) is not DependencyObject focused)
            return null;
        return ContainerList.ItemFromContainer(focused) is ContainerSummary row &&
            ContainerList.SelectedItems.Contains(row)
                ? row
                : null;
    }

    private ContainerSummary? FindItemByIdentity(string? id) =>
        id is { Length: > 0 }
            ? ViewModel.Items.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.Ordinal))
            : null;

    private double? GetRowViewportTop(ContainerSummary? row, ScrollViewer? viewport)
    {
        if (row is null || viewport is null ||
            !ViewModel.Items.Any(item => ReferenceEquals(item, row)) ||
            ContainerList.ContainerFromItem(row) is not UIElement container)
            return null;
        return container.TransformToVisual(viewport).TransformPoint(new Point()).Y;
    }

    private void MarkRefreshInteraction(object sender, RoutedEventArgs e)
    {
        refreshRestore?.MarkUserInteraction();
        staleRevealState.MarkUserInteraction();
    }

    private void RestoreFocusedRow(ContainerSummary row)
    {
        if (!IsLoaded || XamlRoot is not { } root ||
            !ViewModel.Items.Any(item => ReferenceEquals(item, row)) ||
            ContainerList.ContainerFromItem(row) is not Control target ||
            target.FocusState != FocusState.Unfocused)
            return;
        var focused = FocusManager.GetFocusedElement(root);
        var focusedRow = focused is DependencyObject element
            ? ContainerList.ItemFromContainer(element) as ContainerSummary
            : null;
        if (focusedRow is null ? !ReferenceEquals(focused, ContainerList) :
            ContainerList.SelectedItems.Contains(focusedRow))
            return;
        target.Focus(FocusState.Programmatic);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                return match;
            if (FindDescendant<T>(child) is { } descendant)
                return descendant;
        }
        return null;
    }
}
