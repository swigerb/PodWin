using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.App.Controls;
using PodWin.Presentation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class VolumesPage : Page, ICommandPaletteInventoryRefresh
{
    internal const double WideContentWidth = 880;
    private readonly UISettings uiSettings = new();
    private readonly FocusRestoration emptyStateReadFocus = new();
    private readonly InventoryRows rows;
    private readonly RefreshPlaceKeeper refreshPlace;
    private ShellPages pages = null!;
    private bool focusEmptyStateReadResult;
    private bool synchronizingRows;
    public VolumesViewModel ViewModel { get; private set; } = null!;

    public VolumesPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        RefreshFocusReturn.Attach(RefreshButton);
        BoundedViewport.Attach(VolumesControlsViewport, VolumesLayout);
        // A window that shrinks after the reveal of a result ran out cuts the result off at the bottom of the controls, so
        // the result is brought into view again whenever its room changes, unless the person took over.
        VolumesOutcomeBar.ReframesResult = true;
        VolumesControlsViewport.SizeChanged += (_, _) => VolumesOutcomeBar.Reframe();
        VolumesControlsStack.SizeChanged += (_, _) => VolumesOutcomeBar.Reframe();
        InventoryColumnHeaders.Attach(VolumeInventoryHeader, VolumeList);
        rows = new(VolumeInventoryHeader, VolumeList, InventoryRowLayout.VolumesColumnsWidth,
            item => InventoryRowIdentity.For((VolumeListItem)item, pages.Strings));
        // Create scrolls to the new row, so a refresh that brings that row must not put the list back.
        refreshPlace = new(this, VolumeList, item => InventoryRowIdentity.KeyOf((VolumeListItem)item),
            RefreshRowsPolicy.SameRowsOnly);
        VolumesLayout.SizeChanged += (_, args) => UpdateContentLayout(args.NewSize);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Main.Volumes;
        ViewModel.PropertyChanged += Volumes_PropertyChanged;
        ViewModel.CreatedRowSelected += Volumes_CreatedRowSelected;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        Bindings.Update();
        SynchronizeRows();
        UpdateContentLayout(new Size(VolumesLayout.ActualWidth, VolumesLayout.ActualHeight));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        emptyStateReadFocus.Cancel();
        ViewModel.PropertyChanged -= Volumes_PropertyChanged;
        ViewModel.CreatedRowSelected -= Volumes_CreatedRowSelected;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        base.OnNavigatedFrom(e);
    }

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() => UpdateContentLayout(
            new Size(VolumesLayout.ActualWidth, VolumesLayout.ActualHeight)));

    private void UpdateContentLayout(Size size)
    {
        var wide = size.Width >= WideContentWidth * Math.Max(1, uiSettings.TextScaleFactor);
        VisualStateManager.GoToState(this, wide ? "WideVolumes" : "NarrowVolumes", false);
        rows.Update(size.Width, uiSettings.TextScaleFactor);
    }

    private void Volumes_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VolumesViewModel.Items))
            SynchronizeRows();
        else if (e.PropertyName == nameof(VolumesViewModel.SelectedVolume))
            SynchronizeSelection();
    }

    private void SynchronizeRows()
    {
        synchronizingRows = true;
        try { VolumeList.ItemsSource = ViewModel.Items; }
        finally { synchronizingRows = false; }
        SynchronizeSelection();
    }

    private void SynchronizeSelection()
    {
        if (!ReferenceEquals(VolumeList.SelectedItem, ViewModel.SelectedVolume))
        {
            synchronizingRows = true;
            try { VolumeList.SelectedItem = ViewModel.SelectedVolume; }
            finally { synchronizingRows = false; }
        }
    }

    private void VolumeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!synchronizingRows)
            ViewModel.SetSelection(VolumeList.SelectedItems.Cast<VolumeListItem>());
    }

    private void VolumeList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is VolumeListItem item
                ? VolumesViewModel.RowAccessibleName(item, pages.Strings)
                : "");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(args.ItemContainer,
            !args.InRecycleQueue && args.Item is VolumeListItem identified
                ? identified.RowAutomationId
                : "");
    }

    private void EmptyStateConnect_Click(object sender, RoutedEventArgs e) =>
        pages.ConnectOrOpenSession();

    private void EmptyStateAction_Click(object sender, RoutedEventArgs e)
    {
        switch (ViewModel.EmptyStateAction)
        {
            case EmptyStateActionKind.Connect:
                EmptyStateConnect_Click(sender, e);
                break;
            case EmptyStateActionKind.Read:
                focusEmptyStateReadResult = true;
                Refresh_Click(sender, e);
                break;
            case EmptyStateActionKind.ClearFilters:
                ViewModel.ClearFiltersCommand.Execute(null);
                if (XamlRoot is not null)
                    VolumesSearch.Focus(FocusState.Programmatic);
                break;
        }
    }

    private async void Outcome_RefreshRequested(object? sender, EventArgs e)
    {
        if (ViewModel.Outcome.Session is { } session)
            await pages.RefreshVolumesResultAsync(session);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();

    public bool CanExecute => ViewModel?.CanRefresh == true;

    public async Task ExecuteAsync()
    {
        var focusResult = focusEmptyStateReadResult;
        focusEmptyStateReadResult = false;
        // The person asked for this read, so the line that reports it says it even when it reads the same as the last one,
        // for as long as the request lasts. The list is looked at first, and put back when the read brought the same rows.
        await LiveText.Confirming(() => refreshPlace.KeepAsync(pages.RefreshVolumesAsync), VolumesCountLine);
        if (focusResult)
        {
            var target = ViewModel.Items.Count > 0
                ? (Control)VolumeList
                : VolumesEmptyStateControl;
            target.UpdateLayout();
            FocusRestorer.Return(emptyStateReadFocus, target);
        }
    }

    private async void RowDetails_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VolumeListItem row })
            return;
        ViewModel.SetSelection([row]);
        await OpenDetailsAsync(row);
    }

    private void RowActions_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout menu)
            return;
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
        {
            if (item.Tag is VolumeListItem row)
                item.IsEnabled = ViewModel.CanDelete(row);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: VolumeListItem row } || !ViewModel.CanDelete(row))
            return;
        await Task.Yield();
        await pages.DeleteVolumeAsync(row, XamlRoot);
    }

    private int createInFlight;

    private async void CreateVolume_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref createInFlight, 1, 0) != 0)
            return;
        try
        {
            if (!ViewModel.CanCreate || ViewModel.CreateForm() is not { } form)
                return;
            var xamlRoot = XamlRoot;
            VolumeCreateDialog? dialog = null;
            await ContentDialogPresenter.ShowOwnedAsync(
                xamlRoot, () => dialog = new VolumeCreateDialog(form) { RequestedTheme = ActualTheme },
                prepare: null, pages.AppLifetimeToken);
            if (dialog?.Accepted != true)
                return;
            await Task.Yield();
            await pages.CreateVolumeAsync(form.Request, xamlRoot);
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            // Window closure cancels this dialog flow.
        }
        finally
        {
            Volatile.Write(ref createInFlight, 0);
        }
    }

    // The new row is selected. It has to be on screen, so the list scrolls to it once its rows are laid out. It is late
    // work: the window can close before the list is asked.
    private void Volumes_CreatedRowSelected(object? sender, VolumeListItem row) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            AppShutdown.Run(VolumeList, () =>
            {
                if (ReferenceEquals(VolumeList.SelectedItem, row))
                    VolumeList.ScrollIntoView(row);
            }));

    private async void VolumeList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null)
            return;
        if (FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject)?.Content is not VolumeListItem row)
            return;
        ViewModel.SetSelection([row]);
        await OpenDetailsAsync(row);
    }

    private async Task OpenDetailsAsync(VolumeListItem row)
    {
        if (!ViewModel.CanUseIdentity(row))
            return;
        var xamlRoot = XamlRoot;
        VolumeDetailsDialog? dialog = null;
        await ContentDialogPresenter.ShowOwnedAsync(
            xamlRoot,
            () => dialog = new VolumeDetailsDialog(new(
                    pages.Strings,
                    token => pages.InspectVolumeAsync(row.Volume, token),
                    row))
                { RequestedTheme = ActualTheme },
            prepare: null,
            pages.AppLifetimeToken);
        if (dialog?.DeleteRequested == true)
        {
            await Task.Yield();
            await pages.DeleteVolumeAsync(row, xamlRoot);
        }
    }

    public static Visibility ReasonVisibility(bool canDelete) =>
        canDelete ? Visibility.Collapsed : Visibility.Visible;

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) =>
        action switch
        {
            EmptyStateActionKind.Connect => "VolumesConnectSession",
            EmptyStateActionKind.Read => "VolumesReadInventory",
            EmptyStateActionKind.ClearFilters => "VolumesClearFilters",
            EmptyStateActionKind.Unavailable or EmptyStateActionKind.None => "",
            _ => ""
        };

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is T match)
                return match;
        }
        return null;
    }
}
