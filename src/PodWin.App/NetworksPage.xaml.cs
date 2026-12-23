using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private CancellationTokenSource? activeRead;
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
        NetworksLayout.SizeChanged += (_, _) => UpdateRows();
        // Whatever the person presses or types in the window chooses where focus goes: the title-bar search and the
        // navigation pane too, not only this page. The window's content is known once the page is in it.
        Loaded += (_, _) => WatchWindowInput();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Main.Networks;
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
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        base.OnNavigatedFrom(e);
    }
    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        UnwatchWindowInput();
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
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
            if (item.Tag is NetworkListItem row)
                item.IsEnabled = ViewModel.CanDelete(row);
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
        if (sender is not MenuFlyoutItem { Tag: NetworkListItem row } || !ViewModel.CanDelete(row))
            return;
        await Task.Yield();
        var before = interactions;
        await pages.DeleteNetworkAsync(row, XamlRoot);
        // The person may have gone elsewhere while the delete ran, and focus stays where they put it. A key or a click in
        // the window says so, and so does focus that is now outside this page. WinUI moves focus by itself when the list
        // closes with the focused row, to the title bar control or to nothing, and that says nothing about what they want.
        if (ViewModel.Outcome.OffersRefresh && !ViewModel.IsListVisible)
            NetworksOutcomeBar.FocusRefresh(() => OutcomeFocus.ShouldMoveToRefresh(
                before, interactions, XamlRoot is { } root && ContentDialogPresenter.IsShowing(root), FocusIsElsewhere()));
    }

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
        try
        {
            var context = new RuntimeCapabilityContext(
                pages.Main.Environment?.ClientVersion, null, null, Environment.OSVersion.Version.Build,
                HostArchitecture.Current(), AppServices.DistributionChannel);
            // The person asked for this read, so the line that reports it says it even when it reads the same as the last
            // one. A read that they refuse in the consent dialog leaves nothing behind.
            await LiveText.Confirming(
                () => ViewModel.RefreshAsync(context, this, pages.ReadNetworkInventoryAsync, cancellation.Token),
                NetworksStatusLine);
        }
        finally { activeRead = null; }
    }

    public async Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken)
    {
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            XamlRoot, SessionConsentText.NetworkRead(pages.Strings, target), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return accepted;
    }

    public static Visibility ReasonVisibility(bool canDelete) =>
        canDelete ? Visibility.Collapsed : Visibility.Visible;
}
