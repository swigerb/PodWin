using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI.ViewManagement;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class NetworksPage : Page, INetworkReadConsent
{
    internal const double WideToolbarWidth = 720;
    private ShellPages pages = null!;
    private readonly UISettings uiSettings = new();
    private readonly InventoryRows rows;
    private readonly RefreshPlaceKeeper refreshPlace;
    private CancellationTokenSource? activeRead;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? rowFocusTimer;
    private NetworkListItem? rowBeforeRead;
    private object? focusMovedByRead;
    private int interactions;
    // The same delegates are added and removed: WinUI removes a routed handler by the COM object that it was given.
    private readonly PointerEventHandler pointerInput;
    private readonly KeyEventHandler keyInput;
    private UIElement? inputRoot;
    public NetworksViewModel ViewModel { get; private set; } = null!;
    public NetworksPage()
    {
        pointerInput = MarkInteraction;
        keyInput = MarkInteraction;
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        BoundedViewport.Attach(NetworksHeaderViewport, NetworksLayout);
#if PODWIN_UI_SMOKE
        NativeSmokeTextLayoutProbe.AttachAll(NetworksList,
            NativeSmokeTextLayoutProbe.NetworksEndpointsLabelAutomationId);
        NativeSmokeTextLayoutProbe.AttachAll(NetworksList,
            NativeSmokeTextLayoutProbe.NetworksCopyIdLabelAutomationId);
#endif
        NetworksToolbar.SizeChanged += (_, args) => UpdateToolbarLayout(args.NewSize.Width);
        InventoryColumnHeaders.Attach(NetworksColumnHeaders, NetworksList);
        rows = new(NetworksColumnHeaders, NetworksList, InventoryRowLayout.NetworksColumnsWidth,
            item => InventoryRowIdentity.For((NetworkListItem)item, pages.Strings));
        // Create scrolls to the new row, so a read that brings that row must not put the list back.
        refreshPlace = new(this, NetworksList, item => InventoryRowIdentity.KeyOf((NetworkListItem)item),
            RefreshRowsPolicy.SameRowsOnly);
        FocusedRowReveal.Attach(NetworksList);
        // A click, an access key and a screen reader all move the focus to the button before it starts the read.
        NetworksRead.GettingFocus += (_, args) =>
            rowBeforeRead = FocusedRowReveal.ItemInView(NetworksList, args.OldFocusedElement) as NetworkListItem;
        // A read turns the button off and empties the list. WinUI then moves the focus to the next control that can take it,
        // such as the log button of the window, and nobody chose that one.
        NetworksRead.LosingFocus += FocusLostDuringRead;
        NetworksList.LosingFocus += FocusLostDuringRead;
        // Whoever scrolls the list has moved on from the row, and giving it the focus would scroll back.
        PointerEventHandler listScrolled = (_, _) => StopRowFocusReturn();
        NetworksList.AddHandler(PointerWheelChangedEvent, listScrolled, true);
        NetworksLayout.SizeChanged += (_, _) => UpdateRows();
        // Whatever the person presses or types in the window chooses where focus goes: the title-bar search and the
        // navigation pane too, not only this page. The window's content is known once the page is in it.
        Loaded += (_, _) => WatchWindowInput();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Main.Networks;
        ViewModel.CreatedRowShown += Networks_CreatedRowShown;
        ViewModel.UpdateContainerInventory(pages.Main.Containers.InventoryItems);
        ViewModel.UpdateAvailability();
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        Bindings.Update();
        UpdateToolbarLayout(NetworksToolbar.ActualWidth);
        UpdateRows();
    }

    private void UpdateRows() => rows.Update(NetworksLayout.ActualWidth, uiSettings.TextScaleFactor);

    private void Networks_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is NetworkListItem item ? NetworksViewModel.RowAccessibleName(item, pages.Strings) : "");

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        activeRead?.Cancel();
        ViewModel.CreatedRowShown -= Networks_CreatedRowShown;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        base.OnNavigatedFrom(e);
    }
    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        UnwatchWindowInput();
        StopRowFocusReturn();
        activeRead?.Cancel();
    }

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateToolbarLayout(NetworksToolbar.ActualWidth);
            UpdateRows();
        });

    private void UpdateToolbarLayout(double width)
    {
        var wide = width >= WideToolbarWidth * Math.Max(1, uiSettings.TextScaleFactor);
        VisualStateManager.GoToState(this, wide ? "WideNetworks" : "NarrowNetworks", false);
    }

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) => action switch
    {
        EmptyStateActionKind.Connect => "NetworksConnectSession",
        EmptyStateActionKind.OpenSessionControls => "NetworksOpenSessionControls",
        EmptyStateActionKind.SwitchToPodWinSession => "NetworksSwitchToPodWinSession",
        EmptyStateActionKind.Read => "NetworksEmptyStateRead",
        EmptyStateActionKind.ClearFilters => "NetworksClearFilters",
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
            case EmptyStateActionKind.OpenSessionControls:
                OpenSessionControls_Click(sender, e);
                break;
            case EmptyStateActionKind.SwitchToPodWinSession:
                pages.SwitchToPodWinSession();
                break;
            case EmptyStateActionKind.Read:
                Read_Click(sender, e);
                break;
            case EmptyStateActionKind.ClearFilters:
                ViewModel.ClearFiltersCommand.Execute(null);
                if (XamlRoot is not null)
                    NetworksSearch.Focus(FocusState.Programmatic);
                break;
        }
    }

    private void EmptyStateConnect_Click(object sender, RoutedEventArgs e) => pages.ConnectOrOpenSession();
    private void OpenSessionControls_Click(object sender, RoutedEventArgs e) => pages.OpenSessionControls();

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NetworkListItem row })
#if PODWIN_UI_SMOKE
            ViewModel.CopyId(row, NativeSmokeRuntime.Instance);
#else
            ViewModel.CopyId(row, WindowsClipboardWriter.Instance);
#endif
    }

    private void CopyEndpointId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NetworkEndpointListItem endpoint })
#if PODWIN_UI_SMOKE
            ViewModel.CopyEndpointId(endpoint, NativeSmokeRuntime.Instance);
#else
            ViewModel.CopyEndpointId(endpoint, WindowsClipboardWriter.Instance);
#endif
    }

    private void ViewEndpointInContainers_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NetworkEndpointListItem endpoint })
            ViewModel.ViewEndpointInContainers(endpoint, pages.ShowContainer);
    }

    private void RowActions_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout menu)
            return;
        rowActionsOpener = menu.Target as Control;
        // Every action waits for another operation of the window, so each item is checked again as the menu opens. The
        // items tell themselves apart by the automation ID that their row gave them.
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
            if (item.Tag is NetworkListItem row)
            {
                var id = Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(item);
                item.IsEnabled = id == row.ConnectAutomationId ? ViewModel.CanStartConnect(row)
                    : id == row.DisconnectAutomationId ? ViewModel.CanStartDisconnect(row)
                    : ViewModel.CanStartDelete(row);
            }
    }

    private void MarkInteraction(object sender, RoutedEventArgs e) => interactions++;

    private void WatchWindowInput()
    {
        if (inputRoot is not null || XamlRoot?.Content is not { } root)
            return;
        inputRoot = root;
        root.AddHandler(UIElement.PointerPressedEvent, pointerInput, true);
        root.AddHandler(UIElement.KeyDownEvent, keyInput, true);
    }

    private void UnwatchWindowInput()
    {
        if (inputRoot is not { } root)
            return;
        inputRoot = null;
        root.RemoveHandler(UIElement.PointerPressedEvent, pointerInput);
        root.RemoveHandler(UIElement.KeyDownEvent, keyInput);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: NetworkListItem row } || !ViewModel.CanStartDelete(row))
            return;
        var opener = rowActionsOpener;
        await Task.Yield();
        var before = interactions;
        await pages.DeleteNetworkAsync(row, XamlRoot);
        ReturnFocusToOpener(opener, row);
        // The person may have gone elsewhere while the delete ran, and focus stays where they put it. A key or a click in
        // the window says so, and so does focus that is now outside this page. WinUI moves focus by itself when the list
        // closes with the focused row, to the title bar control or to nothing, and that says nothing about what they want.
        if (ViewModel.Outcome.OffersRefresh && !ViewModel.IsListVisible)
            NetworksOutcomeBar.FocusRefresh(() => OutcomeFocus.ShouldMoveToRefresh(
                before, interactions, XamlRoot is { } root && ContentDialogPresenter.IsShowing(root), FocusIsElsewhere()));
    }

    // WinUI gives the focus back to what had it when a dialog opened. A dialog that a menu opens can come before the menu has
    // let go of the focus, and then its item is remembered, which is gone by the end, and the focus drops on the title bar.
    // The button that opened the menu gets it then. A list that changed or scrolled meanwhile can show another network at
    // that button, so it gets the focus only while it is still in the row that was asked about.
    private void ReturnFocusToOpener(Control? opener, NetworkListItem row, object? leftByWinUI = null) =>
        FocusRestorer.RestoreAfterDialog(opener, () => XamlRoot, () =>
            pages.AppLifetimeToken.IsCancellationRequested ||
            !ViewModel.Items.Contains(row, ReferenceEqualityComparer.Instance) ||
            NetworksList.ContainerFromItem(row) is not { } container ||
            !VisualTree.IsWithin(opener, container), leftByWinUI);

    private Control? rowActionsOpener;
    private int createInFlight;
    private int attachInFlight;
    private FlyoutBase? openEndpointsFlyout;

    // The endpoint list is a flyout. It is closed before a dialog opens, so that the dialog is the only thing on screen.
    private void EndpointsFlyout_Opened(object? sender, object e) => openEndpointsFlyout = sender as FlyoutBase;

    private void EndpointsFlyout_Closed(object? sender, object e)
    {
        if (ReferenceEquals(openEndpointsFlyout, sender))
            openEndpointsFlyout = null;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) =>
        await ChooseAndChangeAsync(sender, NetworkAttachmentAction.Connect);

    private async void Disconnect_Click(object sender, RoutedEventArgs e) =>
        await ChooseAndChangeAsync(sender, NetworkAttachmentAction.Disconnect);

    // The menu opens a dialog with the containers of the session. Its review and the command follow in the window's
    // one operation, like Delete does.
    private async Task ChooseAndChangeAsync(object sender, NetworkAttachmentAction action)
    {
        if (sender is not MenuFlyoutItem { Tag: NetworkListItem row } ||
            Interlocked.CompareExchange(ref attachInFlight, 1, 0) != 0)
            return;
        var opener = rowActionsOpener;
        object? leftByWinUI = null;
        try
        {
            if (ViewModel.AttachmentPicker(row, action) is not { } picker)
                return;
            var xamlRoot = XamlRoot;
            NetworkAttachDialog? dialog = null;
            await ContentDialogPresenter.ShowOwnedAsync(
                xamlRoot, () => dialog = new NetworkAttachDialog(picker) { RequestedTheme = ActualTheme },
                prepare: null, pages.AppLifetimeToken);
            if (dialog?.Accepted != true)
            {
                // The dialog has only just closed, so nobody has chosen a place yet.
                if (xamlRoot is not null && !pages.AppLifetimeToken.IsCancellationRequested)
                    leftByWinUI = FocusManager.GetFocusedElement(xamlRoot);
                return;
            }

            await ChangeAsync(picker.Request, xamlRoot);
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            // Window closure cancels this dialog flow.
        }
        finally
        {
            Volatile.Write(ref attachInFlight, 0);
            ReturnFocusToOpener(opener, row, leftByWinUI);
        }
    }

    // Disconnect also starts from the endpoint list of a network, where the container is already chosen.
    private async void DisconnectEndpoint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: NetworkEndpointListItem endpoint } ||
            !ViewModel.CanStartDisconnect(endpoint) || ViewModel.NetworkOf(endpoint) is not { } row ||
            Interlocked.CompareExchange(ref attachInFlight, 1, 0) != 0)
            return;
        var opener = openEndpointsFlyout?.Target as Control;
        try
        {
            openEndpointsFlyout?.Hide();
            await ChangeAsync(new(NetworkAttachmentAction.Disconnect, row.Id, endpoint.Id), XamlRoot);
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            // Window closure cancels this flow.
        }
        finally
        {
            Volatile.Write(ref attachInFlight, 0);
            ReturnFocusToOpener(opener, row);
        }
    }

    private async Task ChangeAsync(NetworkAttachmentRequest request, XamlRoot? xamlRoot)
    {
        await Task.Yield();
        var before = interactions;
        await (request.Action == NetworkAttachmentAction.Connect
            ? pages.ConnectNetworkAsync(request, xamlRoot)
            : pages.DisconnectNetworkAsync(request, xamlRoot));
        // The person may have gone elsewhere while the change ran. Focus stays where they put it, like after a delete.
        if (ViewModel.Outcome.OffersRefresh && !ViewModel.IsListVisible)
            NetworksOutcomeBar.FocusRefresh(() => OutcomeFocus.ShouldMoveToRefresh(
                before, interactions, XamlRoot is { } root && ContentDialogPresenter.IsShowing(root), FocusIsElsewhere()));
    }

    private async void CreateNetwork_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref createInFlight, 1, 0) != 0)
            return;
        try
        {
            if (!ViewModel.CanCreate || ViewModel.CreateForm() is not { } form)
                return;
            var xamlRoot = XamlRoot;
            NetworkCreateDialog? dialog = null;
            await ContentDialogPresenter.ShowOwnedAsync(
                xamlRoot, () => dialog = new NetworkCreateDialog(form) { RequestedTheme = ActualTheme },
                prepare: null, pages.AppLifetimeToken);
            if (dialog?.Accepted != true)
                return;
            await Task.Yield();
            var before = interactions;
            await pages.CreateNetworkAsync(form.Request, xamlRoot);
            if (ViewModel.Outcome.OffersRefresh && !ViewModel.IsListVisible)
                NetworksOutcomeBar.FocusRefresh(() => OutcomeFocus.ShouldMoveToRefresh(
                    before, interactions, XamlRoot is { } root && ContentDialogPresenter.IsShowing(root), FocusIsElsewhere()));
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

    // The new row has to be on screen, so the list scrolls to it once its rows are laid out. It is late work: the window
    // can close before the list is asked.
    private void Networks_CreatedRowShown(object? sender, NetworkListItem row) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            AppShutdown.Run(NetworksList, () =>
            {
                if (ViewModel.Items.Contains(row, ReferenceEqualityComparer.Instance))
                    NetworksList.ScrollIntoView(row);
            }));

    // Narrator and Voice Access move focus, and a click inside a popup does too, and none of them raises a key or a click
    // in the window. Focus on nothing, or on the title bar control, is WinUI's doing (FocusRestorer.IsParkedByWinUI).
    private bool FocusIsElsewhere() =>
        XamlRoot is { } root &&
        FocusManager.GetFocusedElement(root) is { } focused &&
        !FocusRestorer.IsParkedByWinUI(focused) &&
        focused is DependencyObject element &&
        !VisualTree.IsWithin(element, this);

    private async void Read_Click(object sender, RoutedEventArgs e) => await ReadAsync();

    // A network read always asks first, so the banner uses the same path as the toolbar.
    private async void Outcome_RefreshRequested(object? sender, EventArgs e)
    {
        if (ViewModel.Outcome.CanReadSession)
            await ReadAsync();
    }

    private async Task ReadAsync()
    {
        if (activeRead is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        activeRead = cancellation;
        var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as FrameworkElement : null;
        // The person can have scrolled the row away since the button took the focus.
        var place = ReferenceEquals(focused, NetworksRead) && rowBeforeRead is { } row
            ? NetworksList.ContainerFromItem(row) : focused;
        var focusedRow = FocusedRowReveal.ItemInView(NetworksList, place) as NetworkListItem;
        StopRowFocusReturn();
        focusMovedByRead = null;
        TraceRowFocus(NetworksRead, $"row={focusedRow is not null},focus={focused?.Name}", first: true);
        // The key or the click that asked for this read can still be on its way up the window. It is not a later choice.
        var before = interactions;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () => before = interactions);
        try
        {
            var context = new RuntimeCapabilityContext(
                pages.Main.Environment?.ClientVersion, null, null, Environment.OSVersion.Version.Build,
                HostArchitecture.Current(), AppServices.DistributionChannel);
            // The person asked for this read, so the line that reports it says it even when it reads the same as the last
            // one. A read that they refuse in the consent dialog leaves nothing behind. The list is looked at before the
            // dialog opens, and put back when the read brought the same rows.
            await LiveText.Confirming(
                () => refreshPlace.KeepAsync(
                    () => ViewModel.RefreshAsync(context, this, pages.ReadNetworkInventoryAsync, cancellation.Token)),
                NetworksStatusLine);
        }
        finally { activeRead = null; }
        if (focusedRow is not null)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                AppShutdown.Run(NetworksList, () => ReturnFocusToRow(InventoryRowIdentity.KeyOf(focusedRow), before)));
    }

    // The list is empty while a read asks and runs, so a row that had the focus loses it to the title bar or to nothing, and
    // the Refresh button that took the focus from a row is off meanwhile. The row gets the focus back when it is still there,
    // unless the person or a screen reader put the focus somewhere (RowFocusReturn).
    private void ReturnFocusToRow(string key, int before)
    {
        StopRowFocusReturn();
        var started = Environment.TickCount64;
        var timer = DispatcherQueue.CreateTimer();
        rowFocusTimer = timer;
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.Tick += (_, _) => AppShutdown.Tick(Look, StopRowFocusReturn);
        timer.Start();
        Look();

        void Look()
        {
            if (!ReferenceEquals(rowFocusTimer, timer))
                return;
            if (!NetworksList.IsLoaded || XamlRoot is not { } root)
            {
                StopRowFocusReturn();
                return;
            }

            var index = NetworksList.Items.Cast<NetworkListItem>().ToList()
                .FindIndex(item => string.Equals(InventoryRowIdentity.KeyOf(item), key, StringComparison.Ordinal));
            var focused = FocusManager.GetFocusedElement(root);
            var place = FocusRestorer.IsParkedByWinUI(focused) || ReferenceEquals(focused, NetworksList) ||
                ReferenceEquals(focused, focusMovedByRead) ? RowFocusPlace.Parked
                : FocusedRowReveal.ItemWithFocus(NetworksList) is NetworkListItem held &&
                    string.Equals(InventoryRowIdentity.KeyOf(held), key, StringComparison.Ordinal) ? RowFocusPlace.OnRow
                : RowFocusPlace.Elsewhere;
            var elapsed = Environment.TickCount64 - started;
            var step = RowFocusReturn.Next(
                interactions != before, ContentDialogPresenter.IsShowing(root), index >= 0, place, elapsed);
            TraceRowFocus(NetworksRead, $"{elapsed}ms,{place},{(focused as FrameworkElement)?.Name},listed={index >= 0},input={interactions - before},{step}");
            if (step == RowFocusStep.Stop)
                StopRowFocusReturn();
            else if (step == RowFocusStep.Focus)
            {
                // The Store build leaves out the trace with its arguments, so the work can't be one of them.
                var took = FocusRow(index);
                TraceRowFocus(NetworksRead, $"took={took}");
            }
        }
    }

    private bool FocusRow(int index)
    {
        // A row that is far out of view after the read isn't drawn yet, and only a row that is drawn can take the focus.
        NetworksList.UpdateLayout();
        if (NetworksList.ContainerFromIndex(index) is null)
        {
            NetworksList.ScrollIntoView(NetworksList.Items[index]);
            NetworksList.UpdateLayout();
        }

        return NetworksList.ContainerFromIndex(index) is Control row && row.Focus(FocusState.Programmatic);
    }

    private void FocusLostDuringRead(UIElement sender, LosingFocusEventArgs args)
    {
        if (activeRead is not null)
            focusMovedByRead = args.NewFocusedElement;
    }

    private void StopRowFocusReturn()
    {
        rowFocusTimer?.Stop();
        rowFocusTimer = null;
    }

    // Says how the focus came back, for the interface test. It holds no text of the page.
    static partial void TraceRowFocus(Button read, string step, bool first = false);
#if PODWIN_UI_SMOKE
    static partial void TraceRowFocus(Button read, string step, bool first)
    {
        var said = first ? "" : Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(read);
        if (said.Length < 1500)
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(read, $"{said}{step}; ");
    }
#endif

    public async Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken)
    {
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            XamlRoot, SessionConsentText.NetworkRead(pages.Strings, target), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return accepted;
    }

    public static Visibility ReasonVisibility(bool canDelete) =>
        canDelete ? Visibility.Collapsed : Visibility.Visible;

    public static bool BothOn(bool first, bool second) => first && second;
}
