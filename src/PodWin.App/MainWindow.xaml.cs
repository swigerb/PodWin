using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.App.Shell;
using PodWin.Core;
using PodWin.Presentation;
using PodWin.Presentation.Logging;
using Windows.System;
using Windows.UI.Core;
using Windows.ApplicationModel.DataTransfer;

namespace PodWin.App;

public sealed partial class MainWindow : Window, IDisposable, IConnectionDialogs, IWindowCloseHost
#if PODWIN_DIRECT
    , DirectUpdates.IUpdateConsent
#endif
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly WslcClient client;
    private readonly ICommandRunner mutationRunner;
    private readonly MainViewModel viewModel;
    private readonly SettingsViewModel settings;
    private readonly LocalDiagnostics diagnostics;
    private readonly NewLogErrors newLogErrors;
    private readonly WindowPlacementCoordinator windowPlacement;
    private readonly IUiStrings strings;
    private readonly PodWinChannelCapabilities channelCapabilities;
    private SessionFlyoutPresenter sessionFlyout = null!;
    private ShellCommandPaletteHost paletteHost = null!;
    private TitleBarInsetCorrection titleBarInsets = null!;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer titleBarPassthroughRefresh = null!;
    private readonly ShellPages pages;
    private bool settingsReady;
    private XamlRoot? minimumSizeRoot;
    private long rootFlowDirectionChangedToken;
    private readonly NavigationViewModel navigation;
    private readonly FirstRunSetupViewModel firstRun;
    private readonly SessionSwitchViewModel sessionSwitch;
    private readonly ConnectionService connection;
    private readonly SessionLaunchFlowViewModel sessionFlow;
    private readonly IPrivateStorageRepairer storageRepairer;
    // Create and reconnect confirm and dispatch this exact request; reconnect must match the retained settings.
    private RuntimeSession? connectedSession;
    private RuntimeSession? consentedOwnedConnectionTarget;
    private Inventory? inventory;
    private bool busy;
    private bool closing;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? footerAnnouncement;
    private string footerAnnouncementText = "";
    private bool footerConfirmsRead;
    private bool discoveryInProgress;
    private bool discoveryFailed;
    private readonly SessionStatusViewModel sessionStatus;
    private readonly TitleBarStatusVoice titleBarVoice = new();
    private readonly WindowCloseCoordinator close;
    private bool closePending => close.IsActive;
    private bool noticeIsClose;
    private bool noticeIsStorageRepairSuccess;
    private bool disposed;
    private readonly Windows.UI.ViewManagement.UISettings uiSettings = new();
    private double navigationPaneBaseWidth;
    private double navigationPaneMaximumWidth;
    private FrameworkElement? shownFirstRunStep;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer titleBarActivationRefresh = null!;
    private readonly AppServiceLifetime serviceLifetime;
    private readonly OwnedSessionService ownedSession;
    private readonly OwnedRuntimeTelemetry ownedTelemetry;
    private readonly ContainerResourceUsageViewModel resourceUsage;
    private readonly ContainerRunFlow containerRunFlow = new();
    private readonly IRunUiThread runUi;
    private readonly IImageArchivePicker? imageArchivePicker;
    private readonly IImageLoadStaging? imageLoadStaging;
    private readonly OpenShellList openShells;
    private readonly RunFormServices runFormServices;
#if PODWIN_DIRECT
    private RuntimeSession? updateConfirmedTarget;
    private readonly SessionShutdownCoordinator shutdown;
#endif

    public MainWindow(WslcClient client, ICommandRunner mutationRunner, MainViewModel viewModel, SettingsViewModel settings,
        NavigationViewModel navigation, LocalDiagnostics diagnostics,
        CommandPaletteViewModel commandPalette, SessionLaunchFlowViewModel sessionFlow,
        SessionStatusViewModel sessionStatus, SessionFlyoutPresenterFactory sessionFlyoutFactory,
        FirstRunSetupViewModel firstRun,
        IUiStrings strings,
        PodWinChannelCapabilities channelCapabilities,
        Func<PublishedPortLinksViewModel> createPortLinks,
        Func<HumanSandboxTrialViewModel> createHumanSandboxTrial,
        IHumanSandboxTrialAvailability humanSandboxTrialAvailability,
        OwnedSessionService ownedSession,
        OwnedRuntimeTelemetry telemetry,
        AppServiceLifetime serviceLifetime, ConnectionService connection, ConnectionDialogsHost connectionDialogs,
        AgentSandboxesViewModel agentSandboxes, StorageInsightsViewModel storageInsights, IPrivateStorageRepairer storageRepairer,
        IPortLinkLauncher portLinkLauncher, OpenShellList openShells, IContainerShellLauncher shellLauncher,
        RunFormServices runFormServices
#if PODWIN_UI_SMOKE
        , NativeSmokeSandboxServices agentOperationConsent
        , AgentSandboxConsent agentSandboxConsent
#endif
        , AgentSandboxes.WinUiSandboxConsent sandboxDialogs
#if PODWIN_DIRECT
        , SessionShutdownCoordinator shutdown
        , DirectStartup.DirectStartupRegistrationFacade startupRegistration
        , DirectStartup.IDirectStartupCommandProvider startupCommands
#endif
        , IImageArchivePicker? imageArchivePicker = null
        , IImageLoadStaging? imageLoadStaging = null
        )
    {
        this.imageLoadStaging = imageLoadStaging;
        this.runFormServices = runFormServices;
#if PODWIN_UI_SMOKE
        this.imageArchivePicker = imageArchivePicker;
#else
        this.imageArchivePicker = imageArchivePicker ?? new WindowImageArchivePicker(() => AppWindow.Id);
#endif
        this.client = client;
        this.mutationRunner = mutationRunner;
        this.viewModel = viewModel;
        this.settings = settings;
        this.navigation = navigation;
        this.firstRun = firstRun;
        this.diagnostics = diagnostics;
        newLogErrors = new(diagnostics.Log?.Recent, strings, action => DispatcherQueue.TryEnqueue(() =>
        {
            if (!closing)
                action();
        }));
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.UseLog(diagnostics.Log?.Operations ?? OperationLog.None);
#endif
        this.sessionFlow = sessionFlow;
        this.sessionStatus = sessionStatus;
        this.strings = strings;
        this.channelCapabilities = channelCapabilities;
        this.storageRepairer = storageRepairer;
        this.ownedSession = ownedSession;
        this.openShells = openShells;
        runUi = new DispatcherRunUiThread(DispatcherQueue);
        this.ownedTelemetry = telemetry;
        resourceUsage = new(strings, (target, token) =>
        {
#if PODWIN_UI_SMOKE
            return NativeSmokeRuntime.Instance.ReadResourceUsageAsync(target, token);
#else
            return telemetry.ReadStatsSnapshotAsync(target, token);
#endif
        })
        {
            // A minimized window ends a live run. The run asks before every reading, and the window also tells it.
            IsWindowMinimized = () => IsMinimized(AppWindow),
            // A failed reading leaves the owner unconfirmed. Looking again shows the dialog what is still possible. The
            // reading can end after the window is gone, so the look is late work: it does nothing in a closing window.
            RefreshContext = () => AppShutdown.Run(Root, UpdateResourceUsageContext)
        };
#if PODWIN_UI_SMOKE
        resourceUsage.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.IsLive) && !resourceUsage.IsLive)
                NativeSmokeRuntime.Instance.NoteLiveUsageEnded();
        };
#endif
        this.serviceLifetime = serviceLifetime;
        close = new(this, ownedSession, serviceLifetime, diagnostics);
        this.connection = connection;
        sessionSwitch = new(strings);
        viewModel.Volumes.FreeBytes = SessionStorageFreeBytes;
        connectionDialogs.Attach(this);
        pages = new(viewModel, settings, RefreshAsync, LogsAsync, OpenLogsFolderAsync, PullImageAsync,
            InspectContainerAsync);
        pages = pages with
        {
            AgentSandboxes = agentSandboxes,
            StorageInsights = storageInsights,
            ConnectOrOpenSession = ConnectOrOpenSession,
            OpenSessionControls = () => sessionFlyout.Open(),
            SwitchToPodWinSession = SwitchToPodWinSession,
            SessionSwitch = sessionSwitch,
            LastRunFailure = () => diagnostics.Log?.LastRunFailure(),
            ShowLogsAsync = ShowLogsAsync,
            ShowContainer = ShowContainer,
            CreatePortLinks = createPortLinks,
            ChannelCapabilities = channelCapabilities,
            CreateLogSourceAsync = CreateLogSourceAsync,
            CreateHumanSandboxTrial = createHumanSandboxTrial,
            HumanSandboxTrialAvailability = humanSandboxTrialAvailability,
            Strings = strings,
            AppLifetimeToken = lifetime.Token,
            GetWindowId = () => AppWindow.Id,
            RefreshVolumesAsync = RefreshVolumesAsync,
            RefreshResultAsync = RefreshResultAsync,
            RefreshVolumesResultAsync = RefreshVolumesResultAsync,
            IsConnectedTo = session => connectedSession == session,
            MutateContainerAsync = MutateContainerAsync,
            CopyFromContainerAsync = CopyFromContainerAsync,
            CopyToContainerAsync = CopyToContainerAsync,
            IsCopyOwnerReady = () => CopyOwnerReady(),
            OpenCopiedFolderAsync = OpenCopiedFolderAsync,
            InspectVolumeAsync = InspectVolumeAsync,
            DeleteVolumeAsync = DeleteVolumeAsync,
            CreateVolumeAsync = CreateVolumeAsync,
            MutateImagesAsync = MutateImagesAsync,
            CleanUpAsync = CleanUpAsync,
            ReadNetworkInventoryAsync = (session, context, token) =>
                connection.ReadNetworkInventoryAsync(session, context, token),
            DeleteNetworkAsync = DeleteNetworkAsync,
            CreateNetworkAsync = CreateNetworkAsync,
            ConnectNetworkAsync = ConnectNetworkAsync,
            DisconnectNetworkAsync = DisconnectNetworkAsync,
            CreateImageTagViewModel = CreateImageTagViewModel,
            ImageTagUnavailableReason = ImageTagUnavailableReason,
            TagImageAsync = TagImageAsync,
            CreateContainerRunViewModel = CreateContainerRunViewModel,
            RunContainerAsync = RunContainerAsync,
            RunStarterLaunchAsync = RunStarterLaunchAsync,
            CanOfferPullAndRun = CanOfferPullAndRun,
            LaunchPortLinkAsync = portLinkLauncher.LaunchAsync,
            PodWinVersion = CurrentPodWinVersion(channelCapabilities.Channel),
            DiagnosticsChannel = channelCapabilities.Channel,
            DiscoverAsync = DiscoverAsync,
            OpenRuntimeUnavailableGuide = OpenRuntimeUnavailableGuideAsync,
            ConnectToSession = target => sessionFlyout.ConnectAsync(target),
            DisconnectSession = () => sessionFlyout.DisconnectFromPage()
        };
#if PODWIN_DIRECT
        this.shutdown = shutdown;
        pages = pages with
        {
            Updates = new(strings,
#if PODWIN_UI_SMOKE
                NativeSmokeRuntime.Instance,
#else
                new DirectUpdates.VelopackUpdateBackend(),
#endif
                this, PrepareUpdateRestartAsync, Close, () => !sessionFlow.IsBusy),
            CreateStartupViewModel = confirmation => new(strings, startupRegistration, startupCommands, confirmation)
        };
        pages.Updates.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DirectUpdates.UpdateViewModel.IsBusy) && !closing)
            {
                UpdateControls();
                close.NotifyIdle();
            }
        };
#endif
        pages = pages with
        {
            InspectImageAsync = InspectImageAsync,
            LoadImageAsync = LoadImageAsync,
            ResourceUsage = resourceUsage,
            ReadResourceUsageAsync = ReadResourceUsageAsync,
            OpenShellAsync = OpenShellAsync
        };
        viewModel.Containers.ConfigureShells(new ContainerShellHost(
            openShells,
            shellLauncher,
            () => channelCapabilities.ShowsOpenShell,
            () => ownedSession.Lifecycle is { State: SessionState.Running } owner ? owner.Target : null,
            () => connection.Generation,
            (session, containerId, token) => connection.ReadInspectJsonBeforeChangeAsync(session, containerId, token),
            // A shell can end at any time, also while PodWin closes. Late work never touches a window that is closing.
            ContainerShellHost.PostUnlessClosing(action => DispatcherQueue.TryEnqueue(() => action()), () => closing)));
        InitializeComponent();
        // The notice can show a new result while it is open, such as a second failed check, and WinUI says nothing for
        // that. It gets its automation peer once it has loaded, so a result that opens it is heard, and SetNotice says a
        // result that replaces an open one.
        Controls.InfoBarVoice.Prepare(Notice);
        navigationPaneBaseWidth = Navigation.OpenPaneLength;
        navigationPaneMaximumWidth = (double)Navigation.Tag;
        ApplyNavigationPaneTextScale(uiSettings.TextScaleFactor);
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
#if PODWIN_UI_SMOKE
        var accessKeyToggle = new Button
        {
            Width = 1,
            Height = 1,
            Opacity = 0,
            IsTabStop = false
        };
        AutomationProperties.SetAutomationId(accessKeyToggle, "NativeSmokeAccessKeyToggle");
        AutomationProperties.SetAccessibilityView(accessKeyToggle, AccessibilityView.Content);
        accessKeyToggle.Click += (_, _) =>
        {
            if (AccessKeyManager.IsDisplayModeEnabled)
                AccessKeyManager.ExitDisplayMode();
            else if (Root.XamlRoot is { } xamlRoot)
                AccessKeyManager.EnterDisplayMode(xamlRoot);
        };
        Root.Children.Add(accessKeyToggle);
#endif
        if (!channelCapabilities.ShowsComposePage)
            ComposeNavigationItem.Visibility = Visibility.Collapsed;
        titleBarInsets = new(
            ShellTitleBar,
            AppWindow.TitleBar,
            AppWindow.Id,
            WinRT.Interop.WindowNative.GetWindowHandle(this));
        titleBarActivationRefresh = DispatcherQueue.CreateTimer();
        titleBarActivationRefresh.Interval = TimeSpan.FromMilliseconds(100);
        titleBarActivationRefresh.IsRepeating = true;
        titleBarActivationRefresh.Tick += (_, _) => titleBarInsets.RefreshActivationState();
        titleBarActivationRefresh.Start();
        titleBarPassthroughRefresh = DispatcherQueue.CreateTimer();
        titleBarPassthroughRefresh.Interval = TimeSpan.FromMilliseconds(100);
        titleBarPassthroughRefresh.IsRepeating = false;
        titleBarPassthroughRefresh.Tick += (_, _) =>
        {
            if (!closing)
                titleBarInsets.RefreshPassthroughRegions();
        };
        ShellTitleBar.Loaded += (_, _) => ScheduleTitleBarPassthroughRefresh();
        ShellTitleBar.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();
        CommandPaletteButton.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();
        SessionStatusButton.SizeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();
        Root.ActualThemeChanged += (_, _) => ScheduleTitleBarPassthroughRefresh();
        Activated += Window_Activated;
        sessionFlyout = sessionFlyoutFactory.Create(
            new SessionFlyoutParts(
                Root,
                SessionStatusFlyout,
                SessionStatusButton,
                SessionFlyoutHeadingText,
                SessionFlyoutScroll,
                SessionPicker,
                FlyoutBadgeText,
                FlyoutBadgeNeutralGlyph,
                FlyoutBadgeSuccessGlyph,
                FlyoutBadgeCautionGlyph,
                FlyoutBadgeCriticalGlyph,
                SessionCapabilityPill,
                SessionCapabilityText,
                SessionFlyoutGuidancePanel,
                SessionFlyoutGuidance,
                SwitchToPodWinSessionButton,
                RetainedSessionStatusText,
                OwnedSessionStatusText,
                OwnedSessionStatusPanel,
                OwnedSessionRecoveryText,
                PrimaryActions,
                SecondaryActions,
                ConnectButton,
                SwitchSessionButton,
                ObserveOwnedSessionButton,
                DisconnectButton,
                CreateOwnedSessionButton,
                RemoveEmptySessionRootButton,
                ReconnectOwnedSessionButton,
                CheckAgainButton,
                DiscoverButton,
                TerminateOwnedSessionButton),
            new SessionFlyoutCallbacks(
                () => closing,
                () => busy,
                () => connectedSession,
                CanUseRuntime,
                () => viewModel.Environment?.Sessions,
                ConnectSessionAsync,
                DisconnectSession,
                () => ShowOperationFailureNotice(new InvalidOperationException()),
                ClearConnection,
                CloseConnectionForSwitch,
                ReportSwitchResult,
                SetSwitching,
                () => SetNotice(InfoBarSeverity.Informational, strings.GetString("ShellNotConnectedTitle"),
                    strings.GetString("ShellNotConnectedMessage")),
                DiscoverAsync,
                operation => RunOperationAsync(operation),
                ConnectOwnedAfterConsentAsync,
                ShowOperationFailureNotice,
                ReportSessionFlow,
                ReportObservedSessionFlow,
                ApplySessionStatus,
                UpdateControls,
                close.NotifyIdle,
                lifetime.Token,
                DisconnectQuestion));
        paletteHost = new(
            commandPalette,
            viewModel,
            navigation,
            channelCapabilities,
            strings,
            () => sessionFlyout.Open(),
            () => Root.XamlRoot,
            ContentFrame,
            DispatcherQueue,
            () => closing,
            ShowContainer,
            lifetime.Token);
        SetRuntimeVersion(null);
        sandboxDialogs.Attach(() => closing ? null : Root.XamlRoot);
#if PODWIN_UI_SMOKE
        Root.Loaded += async (_, _) =>
        {
            try { await agentOperationConsent.RunOperationConsentAsync(agentSandboxConsent, lifetime.Token); }
            catch (OperationCanceledException) when (lifetime.Token.IsCancellationRequested) { }
        };
        // Mirrors the whole window content as a right-to-left app would.
        if (Environment.GetCommandLineArgs().Contains(NativeSmokeRuntime.RightToLeftArgument, StringComparer.Ordinal))
            Root.FlowDirection = FlowDirection.RightToLeft;

        static IEnumerable<ScrollViewer> FindScrolls(DependencyObject parent)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is ScrollViewer scroll)
                    yield return scroll;
                foreach (var descendant in FindScrolls(child))
                    yield return descendant;
            }
        }

        static string ScrollId(ScrollViewer scroll)
        {
            for (DependencyObject? current = scroll; current is not null; current = VisualTreeHelper.GetParent(current))
            {
                if (current is ListView list &&
                    !string.IsNullOrEmpty(AutomationProperties.GetAutomationId(list)))
                    return $"{AutomationProperties.GetAutomationId(list)}/{scroll.Name}";
            }
            return scroll.Name;
        }

        static string RegionRects(IEnumerable<Windows.Graphics.RectInt32> rectangles) =>
            string.Join('|', rectangles.Select(rectangle =>
                FormattableString.Invariant(
                    $"{rectangle.X},{rectangle.Y},{rectangle.Width},{rectangle.Height}")));

        var passthroughRegions = string.Empty;
        var captionRegions = string.Empty;
        var titleBarRegionRefresh = DispatcherQueue.CreateTimer();
        titleBarRegionRefresh.Interval = TimeSpan.FromMilliseconds(250);
        void ScheduleTitleBarRegionRefresh()
        {
            titleBarRegionRefresh.Stop();
            passthroughRegions = string.Empty;
            captionRegions = string.Empty;
            ReportSmokeState();
            titleBarRegionRefresh.Start();
        }
        titleBarRegionRefresh.Tick += (_, _) =>
        {
            titleBarRegionRefresh.Stop();
            if (closing || !ShellTitleBar.IsLoaded || ShellTitleBar.XamlRoot is null)
                return;
            var pointerSource = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            passthroughRegions =
                RegionRects(pointerSource.GetRegionRects(NonClientRegionKind.Passthrough));
            captionRegions =
                RegionRects(pointerSource.GetRegionRects(NonClientRegionKind.Caption));
            ReportSmokeState();
        };

        // Expose actual native theme, frame/list viewports, and dispatched fake reads.
        void ReportSmokeState() => DispatcherQueue.TryEnqueue(() =>
        {
            if (closing)
                return;
            var scrolls = string.Join("|", FindScrolls(ContentFrame).Select(scroll =>
                FormattableString.Invariant(
                    $"{ScrollId(scroll)}:Viewport={scroll.ViewportWidth}x{scroll.ViewportHeight},Extent={scroll.ExtentWidth}x{scroll.ExtentHeight},Offset={scroll.HorizontalOffset}x{scroll.VerticalOffset},Scrollable={scroll.ScrollableWidth}x{scroll.ScrollableHeight}")));
            var xamlRoot = Root.XamlRoot;
            var focusedId = xamlRoot is not null &&
                FocusManager.GetFocusedElement(xamlRoot) is DependencyObject focused
                ? AutomationProperties.GetAutomationId(focused)
                : "";
            var status = FormattableString.Invariant(
                $"NativeSmoke;Reads={NativeSmokeRuntime.Instance.InventoryReads};Trace={NativeSmokeRuntime.Instance.Trace};Theme={Root.ActualTheme};CaptionTheme={AppWindow.TitleBar.PreferredTheme};Viewport={Root.ActualWidth}x{Root.ActualHeight};RasterizationScale={Root.XamlRoot?.RasterizationScale};TextScale={new Windows.UI.ViewManagement.UISettings().TextScaleFactor};HighContrast={new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast};OpenPaneLength={Navigation.OpenPaneLength};Frame={ContentFrame.ActualWidth}x{ContentFrame.ActualHeight};Scrolls={scrolls};Close={close.NativeSmokeState};PassthroughRegions={passthroughRegions};CaptionRegions={captionRegions};Focus={focusedId};EndpointClipboard={NativeSmokeRuntime.Instance.EndpointClipboardText};EndpointClipboardWrites={NativeSmokeRuntime.Instance.EndpointClipboardWrites};Channel={AppServices.DistributionChannel}");
            if (!string.Equals(AutomationProperties.GetItemStatus(PageTitle), status, StringComparison.Ordinal))
                AutomationProperties.SetItemStatus(PageTitle, status);
        });
        NativeSmokeRuntime.Instance.Changed += ReportSmokeState;
        close.NativeSmokeStateChanged += ReportSmokeState;
        Root.GotFocus += (_, _) => ReportSmokeState();
        Root.LostFocus += (_, _) => ReportSmokeState();
        Root.ActualThemeChanged += (_, _) => ReportSmokeState();
        Root.SizeChanged += (_, _) =>
        {
            ReportSmokeState();
            ScheduleTitleBarRegionRefresh();
        };
        ShellTitleBar.Loaded += (_, _) => ScheduleTitleBarRegionRefresh();
        ShellTitleBar.LayoutUpdated += (_, _) => ScheduleTitleBarRegionRefresh();
        ContentFrame.LayoutUpdated += (_, _) => ReportSmokeState();
        ReportSmokeState();
        NativeSmokeHangRecord.Watch(DispatcherQueue);
        NativeSmokeMeasurement.Start(new(
            () => settingsReady && !busy && viewModel.Environment is not null,
            () => viewModel.Environment?.Sessions ?? [],
            target => sessionFlyout.ConnectAsync(target),
            () => viewModel.Containers.InventoryState == ContainerInventoryState.Ready ? inventory : null,
            page => navigation.NavigateCommand.Execute(page),
            () => ContentFrame.Content,
            RefreshAsync,
            () => Root.XamlRoot));
#endif
        ApplyNavigationKeyTipPlacement();
        rootFlowDirectionChangedToken = Root.RegisterPropertyChangedCallback(
            FrameworkElement.FlowDirectionProperty,
            (_, _) =>
            {
                ApplyNavigationKeyTipPlacement();
                titleBarInsets.Apply();
                ScheduleTitleBarPassthroughRefresh();
            });
        settings.PropertyChanged += Settings_PropertyChanged;
        viewModel.PropertyChanged += Discovery_PropertyChanged;
        viewModel.Containers.PropertyChanged += Containers_PropertyChanged;
        navigation.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NavigationViewModel.Current))
                ApplyNavigation();
        };
        ApplyNavigation();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(ShellTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "PodWin.ico"));
        SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt };
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));
        windowPlacement = new WindowPlacementCoordinator(settings, new AppWindowFrame(AppWindow,
            WinRT.Interop.WindowNative.GetWindowHandle(this)), new Win32MonitorProvider());
        AppWindow.Closing += Window_Closing;
        AppWindow.Changed += AppWindow_Changed;
        Closed += (_, _) =>
        {
            closing = true;
            AppShutdown.Begin();
            // PodWin is closing, so nobody waits for a reading: it is canceled.
            resourceUsage.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.Now);
            titleBarActivationRefresh.Stop();
            titleBarPassthroughRefresh.Stop();
            footerAnnouncement?.Stop();
#if PODWIN_UI_SMOKE
            titleBarRegionRefresh.Stop();
#endif
            if (minimumSizeRoot is not null)
                minimumSizeRoot.Changed -= XamlRoot_Changed;
            if (rootFlowDirectionChangedToken != 0)
                Root.UnregisterPropertyChangedCallback(
                    FrameworkElement.FlowDirectionProperty, rootFlowDirectionChangedToken);
#if PODWIN_DIRECT
            pages.Updates.Cancel();
#endif
            sessionFlyout.Dispose();
            settings.PropertyChanged -= Settings_PropertyChanged;
            viewModel.PropertyChanged -= Discovery_PropertyChanged;
            viewModel.Containers.PropertyChanged -= Containers_PropertyChanged;
            uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
            if (!disposed && !lifetime.IsCancellationRequested)
                lifetime.Cancel();
        };
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        newLogErrors.Dispose();
        lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    // App awaits this before the first activation so a saved placement never makes the window jump.
    public async Task RestorePlacementAsync()
    {
        try { await settings.LoadAsync(lifetime.Token); }
        catch (OperationCanceledException) when (closing) { return; }
        windowPlacement.Restore();
    }

    private async Task CapturePlacementAsync()
    {
        // Best effort and bounded: saving placement must never block or fail closing.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await windowPlacement.CaptureAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            diagnostics.Record(DiagnosticEvent.PlacementSaveFailed, ex.HResult);
        }
    }

    bool IWindowCloseHost.IsBusy => busy || sessionFlow.IsBusy
#if PODWIN_DIRECT
        || pages.Updates.IsBusy
#endif
        ;

    Task<bool?> IWindowCloseHost.ConfirmExitAsync(RuntimeSession target) =>
        ConfirmCloseAsync(SessionConsentText.Exit(strings, target, sessionFlow.State, openShells.Counts));

    ShellCounts IWindowCloseHost.OpenShells => openShells.Counts;

    Task<bool?> IWindowCloseHost.ConfirmShellsExitAsync(ShellCounts shells) =>
        ConfirmCloseAsync(SessionConsentText.ExitWithShells(strings, shells));

    Task<bool?> IWindowCloseHost.ConfirmUnknownExitAsync(SessionCreationRequest request) =>
        ConfirmCloseAsync(SessionConsentText.UnknownExit(strings, request, openShells.Counts));

    private async Task<bool?> ConfirmCloseAsync(ConsentContent content)
    {
        var root = Root.XamlRoot;
        if (root is null || ContentDialogPresenter.IsShowing(root))
            return null;
        // A focus on the log button counts as left there by WinUI (FocusRestorer.IsParkedByWinUI). Here a person can have it.
        var onLogs = ReferenceEquals(FocusManager.GetFocusedElement(root), LogsButton);
        var confirmed = await ContentDialogPresenter.ConfirmAsync(root, content, CancellationToken.None,
            dialog =>
            {
                AutomationProperties.SetAutomationId(dialog, nameof(IWindowCloseHost.ConfirmExitAsync));
                dialog.Closing += (_, _) => close.NotifyCloseConsentClosing();
            });
        // Alt+F4 can come from the open session flyout. The flyout is gone when the person cancels, so WinUI has nothing to
        // give the focus back to and can park it on the title bar. The focus then goes to the button that opens the flyout.
        // Whoever closed the window from the log button stays there.
        if (!confirmed && !onLogs)
            FocusRestorer.RestoreAfterDialog(SessionStatusButton, () => Root.XamlRoot, () => closing);
        return confirmed;
    }

    async Task IWindowCloseHost.BeginTeardownAsync()
    {
        closing = true;
        AppShutdown.Begin();
        // The person confirmed closing PodWin. A reading that may hang is canceled at once, also when its run ended with
        // its dialog earlier, because the close waits for owner work.
        resourceUsage.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.Now);
        UpdateControls();
        await CapturePlacementAsync();
        if (!disposed)
            lifetime.Cancel();
    }

    void IWindowCloseHost.ShowNotice(WindowCloseNotice notice)
    {
        if (notice is WindowCloseNotice.Cleared)
        {
            if (noticeIsClose)
                Notice.IsOpen = false;
            return;
        }

        var (severity, title, message) = notice switch
        {
            WindowCloseNotice.Deferred => (InfoBarSeverity.Warning,
                strings.GetString("OwnedSessionExitBusyTitle"),
                strings.GetString("OwnedSessionExitBusyMessage")),
            WindowCloseNotice.Closing => (InfoBarSeverity.Warning,
                strings.GetString("ShutdownClosingTitle"),
                strings.GetString("ShutdownClosingMessage")),
            WindowCloseNotice.ConsentUnavailable => (InfoBarSeverity.Error,
                strings.GetString("OwnedSessionExitFailedTitle"),
                strings.GetString("OwnedSessionExitConsentFailed")),
            WindowCloseNotice.Failed => (InfoBarSeverity.Error,
                strings.GetString("OwnedSessionExitFailedTitle"),
                strings.GetString("OwnedSessionExitFailedMessage")),
            _ => throw new ArgumentOutOfRangeException(nameof(notice), notice, null)
        };
        SetNotice(severity, title, message);
        noticeIsClose = true;
    }

    void IWindowCloseHost.CloseStateChanged()
    {
        if (!closing)
            UpdateControls();
    }

    void IWindowCloseHost.CloseWindow() => Close();

    bool IWindowCloseHost.Post(Action action) =>
        DispatcherQueue.TryEnqueue(() => action());

    private void Window_Activated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        titleBarInsets.ApplyActivationState(
            args.WindowActivationState != WindowActivationState.Deactivated);
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            ScheduleTitleBarPassthroughRefresh();
    }

    private async void Root_Loaded(object sender, RoutedEventArgs e)
    {
        if (Root.XamlRoot is { } root)
        {
            ContentDialogPresenter.RegisterBeforeShow(root, sessionFlyout.DismissAsync);
            ContentDialogPresenter.RegisterWindowLifecycle(root, () =>
                Root.XamlRoot == root &&
                root.Content is FrameworkElement content &&
                content.XamlRoot == root);
        }
        _ = sessionFlyout.RefreshRetainedSessionAsync(lifetime.Token);
        ApplyTitleBarLayout();
        titleBarInsets.Apply();
        // Replaces the XAML placeholder so the footer never shows text of its own before the first projection.
        ApplySessionStatus();
        if (Navigation.SettingsItem is NavigationViewItem settingsItem)
        {
            AutomationProperties.SetAutomationId(settingsItem, "NavigateSettings");
            AutomationProperties.SetName(settingsItem, strings.GetString("ShellNavSettingsName"));
            AutomationProperties.SetHelpText(settingsItem, strings.GetString("ShellNavSettingsHelpText"));
            settingsItem.AccessKey = "S";
            settingsItem.KeyTipPlacementMode = SettingsNavigationKeyTipPlacementMode();
        }
        if (!settingsReady)
        {
            minimumSizeRoot ??= Root.XamlRoot;
            minimumSizeRoot.Changed -= XamlRoot_Changed;
            minimumSizeRoot.Changed += XamlRoot_Changed;
            ApplyMinimumSize();
            try { await settings.LoadAsync(lifetime.Token); }
            catch (OperationCanceledException) when (closing) { return; }
            if (closing)
                return;
            ApplyAppearance();
            settingsReady = true;
            await sessionFlyout.RefreshRetainedSessionAsync(lifetime.Token);
        }
        Navigation_PaneChanged(Navigation, EventArgs.Empty);
        await DiscoverAsync();
    }

    private const int minimumWidth = 900;
    private const int minimumHeight = 640;

    private KeyTipPlacementMode NavigationKeyTipPlacementMode() =>
        Root.FlowDirection == FlowDirection.RightToLeft
            ? KeyTipPlacementMode.Top
            : KeyTipPlacementMode.Right;

    private static KeyTipPlacementMode SettingsNavigationKeyTipPlacementMode() =>
        KeyTipPlacementMode.Top;

    private void ApplyNavigationKeyTipPlacement()
    {
        var placement = NavigationKeyTipPlacementMode();
        foreach (var item in Navigation.MenuItems.OfType<NavigationViewItem>())
            item.KeyTipPlacementMode = placement;
        HelpNavigationItem.KeyTipPlacementMode = placement;
        if (Navigation.SettingsItem is NavigationViewItem settingsItem)
            settingsItem.KeyTipPlacementMode = SettingsNavigationKeyTipPlacementMode();
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyTitleBarLayout();
        UpdateFirstRunFrameMargin();
    }

    private void ApplyTitleBarLayout()
    {
        var windowWidthDip = Root.ActualWidth;
        var compact = !TitleBarLayout.ShowsSearchLabel(
            windowWidthDip,
            uiSettings.TextScaleFactor);
        var sessionStatusWidths = TitleBarLayout.SessionStatusWidths(
            windowWidthDip,
            uiSettings.TextScaleFactor);
        SessionStatusButton.MaxWidth = sessionStatusWidths.ButtonMaxWidth;
        SessionStatusText.MaxWidth = sessionStatusWidths.TextMaxWidth;
        var resources = CommandPaletteButton.Resources;
        var state = compact
            ? "CommandPaletteCompact"
            : "CommandPaletteExpanded";
        VisualStateManager.GoToState(CommandPaletteButton, state, false);
        CommandPaletteButton.MinWidth = compact
            ? TitleBarLayout.SearchCompactWidth
            : TitleBarLayout.SearchExpandedMinimumWidth;
        CommandPaletteButton.MaxWidth = TitleBarLayout.SearchExpandedMaximumWidth;
        CommandPaletteButton.Width = double.NaN;
        if (compact)
        {
            CommandPaletteButton.Padding = new Thickness(0);
            CommandPaletteButton.MinHeight = TitleBarLayout.SearchCompactWidth;
        }
        else
        {
            CommandPaletteButton.ClearValue(Control.PaddingProperty);
            CommandPaletteButton.ClearValue(FrameworkElement.MinHeightProperty);
        }
        var visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CommandPaletteButtonLabel.Visibility = visibility;
        CommandPaletteButtonShortcut.Visibility = visibility;
        CommandPaletteButtonContent.ColumnSpacing = compact
            ? (double)resources["CommandPaletteCompactSpacing"]
            : (double)resources["CommandPaletteExpandedSpacing"];
        ShellTitleBar.InvalidateMeasure();
        ScheduleTitleBarPassthroughRefresh();
    }

    private void ScheduleTitleBarPassthroughRefresh()
    {
        if (closing)
            return;
        titleBarPassthroughRefresh.Stop();
        titleBarPassthroughRefresh.Start();
    }

    private void ApplyMinimumSize()
    {
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            var scale = Root.XamlRoot.RasterizationScale;
            presenter.PreferredMinimumWidth = (int)Math.Ceiling(minimumWidth * scale);
            presenter.PreferredMinimumHeight = (int)Math.Ceiling(minimumHeight * scale);
        }
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        ApplyMinimumSize();
        ApplyTitleBarLayout();
        ScheduleTitleBarPassthroughRefresh();
    }

    private async void PrerequisiteCheckAgain_Click(object sender, RoutedEventArgs e) => await DiscoverAsync();

    private void Discovery_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (closing || args.PropertyName != nameof(MainViewModel.Discovery))
            return;

        ApplyNoticeChrome();
        ApplyFirstRunSetup();
        if (viewModel.Discovery == DiscoveryNotice.Checking(strings))
            SetNotice(InfoBarSeverity.Informational, viewModel.Discovery.Title, viewModel.Discovery.Message, discoveryNotice: true);
    }

    private void ApplyNoticeChrome()
    {
        var chrome = PrerequisiteNoticeVisibility.For(
            noticeIsDiscovery, viewModel.Discovery.HasChecklist, viewModel.Discovery.HasHelpLink,
            viewModel.Discovery.CanRetryPrerequisites);
        var availability = chrome.ShowChecklist
            ? viewModel.Discovery.RuntimeAvailability
            : viewModel.Discovery.RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc
                ? RuntimeAvailability.UnavailableOnThisPc
            : viewModel.Discovery == DiscoveryNotice.Checking(strings)
                ? viewModel.RuntimeAvailability
                : RuntimeAvailability.Available;
        viewModel.RuntimeAvailability = availability;
        pages.AgentSandboxes.RuntimeAvailability = availability;
        var runtimeUnavailable = availability == RuntimeAvailability.UnavailableOnThisPc;
        if (runtimeUnavailable)
            chrome = new PrerequisiteNoticeVisibility(false, false, false);
        PrerequisiteChecklist.Visibility = chrome.ShowChecklist ? Visibility.Visible : Visibility.Collapsed;
        PrerequisiteActions.Visibility = chrome.ShowActions ? Visibility.Visible : Visibility.Collapsed;
        NoticeHelpLink.Visibility = chrome.ShowHelpLink ? Visibility.Visible : Visibility.Collapsed;
        RuntimeUnavailableActions.Visibility =
            runtimeUnavailable ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task DiscoverAsync()
    {
        await RunOperationAsync(async token =>
        {
            viewModel.NativeRuntime.AdvanceNativeObservationGeneration();
            viewModel.Environment = null;
            viewModel.EnvironmentPage.ApplyDiscovery(null);
            sessionFlow.BeginDiscovery();
            SetRuntimeVersion(null);
            discoveryFailed = false;
            discoveryInProgress = true;
            ApplySessionStatus();
            try
            {
                using var cancellation = token.Register(viewModel.DiscoverCommand.Cancel);
                await viewModel.DiscoverCommand.ExecuteAsync(null);
            }
            finally
            {
                discoveryInProgress = false;
            }
            var environment = viewModel.Environment
                ?? throw new IOException("Runtime discovery did not return an environment.");
            viewModel.EnvironmentPage.ApplyDiscovery(environment);
            sessionFlow.ApplyDiscoveredSessions(environment.Sessions);
            SetRuntimeVersion(environment.ClientVersion);
            if (!ReconcileConnectedSessionAfterDiscovery(environment))
            {
                SetNotice(environment.MeetsBaseline ? InfoBarSeverity.Informational : InfoBarSeverity.Warning,
                    viewModel.Discovery.Title, viewModel.Discovery.Message, discoveryNotice: true);
            }
            var nativeOutcome = await viewModel.ObserveNativeRuntimeAsync(token);
            viewModel.NativeRuntime.Accept(nativeOutcome);
            viewModel.EnvironmentPage.ApplyNativeRuntime(
                viewModel.NativeRuntime.VersionFor(environment, AppServices.DistributionChannel));
            UpdateControls();
        }, discovery: true);
    }

    private bool ReconcileConnectedSessionAfterDiscovery(PodWin.Core.RuntimeEnvironment environment)
    {
        if (connectedSession is not { } connected || environment.Sessions.Contains(connected))
            return false;
        ClearConnection();
        viewModel.Networks.UpdateAvailability();
        SetNotice(InfoBarSeverity.Warning, strings.GetString("OwnedSessionUnavailable"),
            strings.GetString("ShellDisconnectedMessage"), discoveryNotice: true);
        return true;
    }

    // Disconnect only clears PodWin's own connection state: no runtime call, no termination, because nothing in any session
    // is read or changed. The one question is for a shell that is open or opening: an open shell stays open and keeps the
    // session running, and a shell that is still opening may not open. A retained PodWin-owned session stays retained and is
    // reported as detached; the pages fall back to their existing not-connected state through the same path as a picker change.
    private Task<bool>? DisconnectQuestion(RuntimeSession session) =>
        SessionConsentText.DisconnectQuestion(strings, session, openShells) is { } question
            ? ContentDialogPresenter.ConfirmAsync(Root.XamlRoot, question, lifetime.Token)
            : null;

    private void DisconnectSession()
    {
        ClearConnection();
        viewModel.Networks.UpdateAvailability();
        SetNotice(InfoBarSeverity.Informational, strings.GetString("ShellNotConnectedTitle"),
            strings.GetString("ShellDisconnectedMessage"));
        UpdateControls();
    }

    // Every entry point of Switch to PodWin session calls this. The presenter owns the command and its review.
    private async void SwitchToPodWinSession()
    {
        if (closing)
            return;
        try
        {
            await sessionFlyout.SwitchToPodWinSessionAsync();
        }
        catch (OperationCanceledException) when (closing)
        {
        }
    }

    // The switch closes the old connection only after the PodWin session is proven to run. This clears PodWin's own
    // connection state and nothing else: the connection's session keeps running, and nothing is stopped or changed.
    private void CloseConnectionForSwitch()
    {
        ClearConnection();
        viewModel.Networks.UpdateAvailability();
        ApplySessionStatus();
    }

    // The switch runs the connection closed and open again. Until it ends, every page that needs the PodWin session
    // names the wait and offers nothing, so a click can't start a second operation in the middle of it.
    private void SetSwitching(bool switching)
    {
        sessionSwitch.SetSwitching(switching);
        viewModel.Networks.IsSwitching = switching;
    }

    // Cancel and a switch that completed say nothing more: Cancel changed nothing, and a success has its own connected
    // notice. Everything else says what happened, names the connection that really exists now, and what to do next. The
    // person who chose Switch must see why nothing happened, so "Nothing was switched" opens although it is informational.
    private void ReportSwitchResult(SessionSwitchResult result)
    {
        if (SessionSwitchNotices.For(result, connectedSession, strings, SwitchFailureDetail) is { } notice)
        {
            SetNotice(
                notice.Tone == SessionSwitchNoticeTone.Warning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
                notice.Title, notice.Message, alwaysOpen: true);
            // One action that connects again. It reads the lists of the PodWin session, which is proven to run.
            if (notice.OffersConnect)
                NoticeConnectPodWinSessionButton.Visibility = Visibility.Visible;
        }
        UpdateControls();
    }

    private string SwitchFailureDetail(Exception failure) =>
        OperationErrorBoundary.OperationFailureNotice(failure, strings).Message;

    private async void NoticeConnectPodWinSession_Click(object sender, RoutedEventArgs e) =>
        await ConnectSessionAsync();

    // Shell entry point for every explicit inventory Connect, including an Environment row. Nothing calls it on
    // navigation, discovery, picker change, or flyout open.
    private async Task ConnectSessionAsync()
    {
        sessionFlyout.Dismiss();
        // Another operation owns the connection right now, for example a switch that closed one and opens the next. A
        // click then changes nothing, and the notice says so instead of reporting a failure that never happened.
        if (busy)
        {
            SetNotice(InfoBarSeverity.Informational, strings.GetString("ShellBusyTitle"),
                strings.GetString("ShellBusyMessage"), alwaysOpen: true);
            return;
        }
        if (!HasConnectTarget)
        {
            ShowOperationFailureNotice(new InvalidOperationException());
            return;
        }
        // An explicit picker selection always wins, so an external target is never swapped for the owner.
        if (client is not null && sessionFlyout.SelectedSession is null && RunningOwnerTarget() is { } owner)
        {
            await RunConnectAsync(owner);
            return;
        }
        if (sessionFlyout.SelectedSession is not { } selected || client is null)
        {
            ShowOperationFailureNotice(new InvalidOperationException());
            return;
        }

        await RunConnectAsync(selected);
    }

    private Task RunConnectAsync(RuntimeSession selected) =>
        RunOperationAsync(token => ConnectTargetAsync(selected, token));

    private async Task ConnectTargetAsync(RuntimeSession selected, CancellationToken token)
    {
        Inventory? snapshot;
        try
        {
            snapshot = await connection.ConnectAsync(selected, token);
        }
        catch
        {
            viewModel.Containers.Invalidate(InventoryStaleReason.ReadFailed, selected);
            throw;
        }
        if (snapshot is null)
            return;
        connectedSession = selected;
        ApplyInventory(snapshot);
        viewModel.Networks.UpdateAvailability();
        // Whatever connected, the picker shows it, so the flyout never pairs a connection with an empty picker.
        sessionFlyout.SelectConnectedSession(selected);
        // A step that failed before this connection is over, so a later Disconnect doesn't show it again.
        sessionFlow.ConnectionSucceeded(selected);
    }

    private async Task ConnectOwnedAfterConsentAsync(
        RuntimeSession target, CancellationToken cancellationToken)
    {
        if (sessionFlow.Target != target || sessionFlow.State != SessionState.Running)
            throw new IOException(strings.GetString("OwnedSessionUnavailable"));
        consentedOwnedConnectionTarget = target;
        try
        {
            await ConnectTargetAsync(target, cancellationToken);
        }
        finally
        {
            consentedOwnedConnectionTarget = null;
        }
    }

    // Only the retained owner that a consented observation proved Running qualifies, never an implicit default, an
    // unknown, stopped, failed, or busy owner, or a stale discovery. ConnectionService still confirms the exact name and
    // ID, re-runs the prerequisites, and re-validates the identity against fresh discovery before any inventory read.
    private RuntimeSession? RunningOwnerTarget() =>
        sessionFlow is { Target: { } target, State: SessionState.Running, IsBusy: false } &&
        sessionFlow.FlowState is not (SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown) &&
        viewModel.Environment?.MeetsBaseline == true && !discoveryFailed && connectedSession is null
            ? target
            : null;

    private bool HasConnectTarget =>
        sessionFlow.SessionDiscoveryState == SessionDiscoveryState.Succeeded &&
        (sessionFlyout.SelectedSession is not null || RunningOwnerTarget() is not null);

    private bool HasPendingSessionSwitch =>
        connectedSession is not null &&
        sessionFlyout.SelectedSession is { } selected &&
        selected != connectedSession;

    async Task<bool> IConnectionDialogs.ConfirmConnectionAsync(RuntimeSession selected, CancellationToken cancellationToken)
    {
        if (consentedOwnedConnectionTarget == selected)
            return true;
        sessionFlyout.Dismiss();
        var current = connectedSession;
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            Root.XamlRoot,
            SessionConsentText.ConnectOrSwitch(strings, selected, current, openShells),
            cancellationToken);
        if (accepted)
        {
            ClearConnection();
            viewModel.Networks.UpdateAvailability();
            ApplySessionStatus();
        }
        else if (current is not null && current != selected)
        {
            sessionFlyout.SelectConnectedSession(connectedSession);
        }
        sessionFlyout.RestoreFocus();
        return accepted;
    }

    // An explicit picker target wins, else the exact observed Running owner, both through the existing confirmation
    // dialog and fresh identity check in ConnectionService; with no target it only opens the flyout.
    private async void ConnectOrOpenSession()
    {
        if (!closing && HasConnectTarget)
            await ConnectSessionAsync();
        else
            sessionFlyout.Open();
    }

    private async Task RefreshAsync()
    {
        if (connectedSession is not { } session || client is null)
        {
            ShowOperationFailureNotice(new InvalidOperationException());
            return;
        }
        // The person pressed Refresh, so the footer says the read when it is the one that does, also when the read says
        // the same as the last one.
        footerConfirmsRead = true;
        try
        {
            await RunOperationAsync(async token =>
            {
                var read = viewModel.Containers.ReadInventoryAsync(
                    readToken => connection.RefreshAsync(session, readToken), token);
                viewModel.EnvironmentPage.ApplyInventory(connectedSession, inventory, viewModel.Containers.InventoryState);
                ApplyInventory(await read);
            });
        }
        finally
        {
            footerConfirmsRead = false;
        }
    }

    private async Task RefreshVolumesAsync()
    {
        if (connectedSession is not { } session || !viewModel.Volumes.IsSessionConnected)
        {
            ShowOperationFailureNotice(new InvalidOperationException());
            return;
        }
        await RunOperationAsync(token => ReadVolumesAsync(session, token));
    }

    private Task<VolumeInventory> ReadVolumesAsync(RuntimeSession session, CancellationToken token)
    {
        var context = VolumeCapabilityContext();
        return viewModel.Volumes.ReadMutationInventoryAsync(
            readToken => connection.ReadVolumeInventoryAsync(session, context, readToken), context, token);
    }

    // "Refresh inventory" in a result banner. It reads the operation's own session once and never repeats the operation.
    private async Task<InventoryRefresh> RefreshResultAsync(RuntimeSession session)
    {
        var refresh = InventoryRefresh.NotRun;
        await RunOperationAsync(async token =>
            refresh = await TryReadResultInventoryAsync(session, () => connectedSession == session, token));
        return refresh;
    }

    private Task RefreshVolumesResultAsync(RuntimeSession session) => RunOperationAsync(async token =>
    {
        if (connectedSession != session)
            return;
        try
        {
            await ReadVolumesAsync(session, token);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // The view model marked the list and the result, so there is no second notice.
        }
    });

    private async Task<InventoryRefresh> TryReadResultInventoryAsync(
        RuntimeSession session, Func<bool> isCurrent, CancellationToken token)
    {
        if (!isCurrent())
            return InventoryRefresh.NotRun;
        try
        {
            await ReadResultInventoryAsync(session, isCurrent, token);
            return InventoryRefresh.Succeeded;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return InventoryRefresh.NotRun;
        }
        catch
        {
            return InventoryRefresh.Failed;
        }
    }

    // The read that belongs to a result. It is applied only while that session is still current. A failure marks every
    // list as out of date, and the caller makes it part of the result.
    private async Task<Inventory> ReadResultInventoryAsync(
        RuntimeSession session, Func<bool> isCurrent, CancellationToken token)
    {
        try
        {
            var fresh = await viewModel.Containers.ReadInventoryAsync(async readToken =>
            {
                var read = await connection.RefreshAsync(session, readToken);
                return isCurrent()
                    ? read
                    : throw new InvalidOperationException("The session changed while its inventory was read.");
            }, token);
            ApplyInventory(fresh);
            return fresh;
        }
        catch
        {
            viewModel.EnvironmentPage.ApplyInventory(
                connectedSession, inventory, viewModel.Containers.InventoryState);
            throw;
        }
    }

    private async Task<bool> MutateContainerAsync(
        ContainerSummary row, ContainerMutationAction action, XamlRoot? xamlRoot)
    {
        var success = false;
        await RunOperationAsync(async token =>
        {
            var context = ContainerCapabilityContext();
            var session = connectedSession;
            viewModel.Containers.SetManagedContainerIds(
                pages.AgentSandboxes.Items.Select(item => item.ContainerId));
            viewModel.Containers.SetMutationContext(
                session, session, context);
            success = await viewModel.Containers.MutateAsync(
                row,
                action,
                (prompt, cancellation) =>
                    ContainerMutationDialog.ConfirmAsync(
                        xamlRoot, prompt, strings, cancellation),
                (session, requestedAction, containerId, options, capabilities, cancellation) =>
                    connection.MutateContainerAsync(
                        session, requestedAction, containerId, options,
                        capabilities, cancellation),
                readToken =>
                {
                    if (session is null)
                        throw new InvalidOperationException();
                    return connection.RefreshAsync(session, readToken);
                },
                token,
                refreshed =>
                {
                    if (connectedSession == session)
                        ApplyContainerMutationInventory(refreshed);
                });
            viewModel.EnvironmentPage.ApplyInventory(
                connectedSession, inventory, viewModel.Containers.InventoryState);
        });
        return success;
    }

    // The review runs inside the page's operation, like every other confirmation. The shell itself does not: once the
    // person confirms, the operation ends and the launch goes on in the background. It ends with the window.
    private Task OpenShellAsync(ContainerSummary row, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var session = connectedSession;
            viewModel.Containers.SetManagedContainerIds(
                pages.AgentSandboxes.Items.Select(item => item.ContainerId));
            viewModel.Containers.SetMutationContext(session, session, ContainerCapabilityContext());
            await viewModel.Containers.OpenShellAsync(
                row,
                (content, model, cancellation) =>
                    ShellReviewDialog.ConfirmAsync(xamlRoot, content, model, strings, cancellation),
                token);
        });

    private Task DeleteVolumeAsync(VolumeListItem row, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = VolumeCapabilityContext();
            await viewModel.Volumes.DeleteAsync(
                row,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.RemoveVolumeAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session ||
                        !viewModel.Volumes.IsSessionConnected)
                        throw new InvalidOperationException();
                    return connection.ReadVolumeInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    // A VHD volume's disk is a file under the session's own storage. PodWin knows that folder only for the session
    // that it owns, so the free space of any other session is not known.
    private long? SessionStorageFreeBytes()
    {
#if PODWIN_UI_SMOKE
        return NativeSmokeRuntime.Instance.VolumeFreeBytes;
#else
        return connectedSession is { } session && sessionFlow.Target == session
            ? StorageFreeSpace.Of(AppServices.ResolveStoragePaths().SessionDirectory)
            : null;
#endif
    }

    private Task CreateVolumeAsync(VolumeCreateRequest request, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = VolumeCapabilityContext();
            await viewModel.Volumes.CreateAsync(
                request,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.CreateVolumeAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session ||
                        !viewModel.Volumes.IsSessionConnected)
                        throw new InvalidOperationException();
                    return connection.ReadVolumeInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    private Task DeleteNetworkAsync(NetworkListItem row, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = NetworkCapabilityContext();
            await viewModel.Networks.DeleteAsync(
                row,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.RemoveNetworkAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session)
                        throw new InvalidOperationException();
                    return connection.ReadNetworkInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    private Task CreateNetworkAsync(NetworkCreateRequest request, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = NetworkCapabilityContext();
            await viewModel.Networks.CreateAsync(
                request,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.CreateNetworkAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session)
                        throw new InvalidOperationException();
                    return connection.ReadNetworkInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    private Task ConnectNetworkAsync(NetworkAttachmentRequest request, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = NetworkCapabilityContext();
            await viewModel.Networks.ConnectAsync(
                request,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.ConnectNetworkAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session)
                        throw new InvalidOperationException();
                    return connection.ReadNetworkInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    private Task DisconnectNetworkAsync(NetworkAttachmentRequest request, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            var context = NetworkCapabilityContext();
            await viewModel.Networks.DisconnectAsync(
                request,
                (content, cancellation) =>
                    ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation),
                (plan, consent, cancellation) =>
                    connection.DisconnectNetworkAsync(plan, consent, context, cancellation),
                readToken =>
                {
                    if (connectedSession is not { } session)
                        throw new InvalidOperationException();
                    return connection.ReadNetworkInventoryAsync(session, context, readToken);
                },
                context, token);
        });

    private Task MutateImagesAsync(ImageListItem? row, XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            if (connectedSession is not { } session)
                throw new InvalidOperationException();
            var context = VolumeCapabilityContext();
            await viewModel.Images.MutateAsync(
                row, session, context,
                (prompt, cancellation) =>
                    ImageMutationDialog.ConfirmAsync(xamlRoot, prompt, strings, cancellation),
                (plan, cancellation) =>
                    connection.RemoveImagesAsync(session, plan, context, cancellation),
                cancellation => ReadResultInventoryAsync(session, () => connectedSession == session, cancellation),
                token);
        });

    // The dialog runs inside one operation, so nothing else changes the session while it checks and removes.
    private Task CleanUpAsync(XamlRoot? xamlRoot) =>
        RunOperationAsync(async token =>
        {
            if (connectedSession is not { } session)
                throw new InvalidOperationException();
            var resources = VolumeCapabilityContext();
            var model = new CleanupViewModel(
                strings, new ConnectionCleanupPort(connection, session, ContainerCapabilityContext(), resources), session,
                pages.AgentSandboxes.ReadContainerIdsAsync,
                failure => OperationErrorBoundary.OperationFailureNotice(failure, strings).Message, DoubleClickGuard.Create());
            await ContentDialogPresenter.ShowOwnedAsync(
                xamlRoot, () => new CleanupDialog(model, strings), prepare: null, token,
                kind: ContentDialogPresentationKind.Consent);
            if (!model.MayHaveChanged || connectedSession != session)
                return;
            // The results were in the dialog. A read that fails here marks its own list as out of date.
            await TryReadResultInventoryAsync(session, () => connectedSession == session, token);
            try
            {
                if (connectedSession == session)
                    await ReadVolumesAsync(session, token);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
            }
        });

    private RuntimeCapabilityContext VolumeCapabilityContext() => new(
        viewModel.Environment?.ClientVersion, null, null,
        Environment.OSVersion.Version.Build, HostArchitecture.Current(),
        AppServices.DistributionChannel);

    private RuntimeCapabilityContext NetworkCapabilityContext() => VolumeCapabilityContext();

    private RuntimeCapabilityContext ContainerCapabilityContext()
    {
#if PODWIN_UI_SMOKE
        _ = viewModel;
        return NativeSmokeRuntime.Instance.ContainerActionsCapabilityContext(
            AppServices.DistributionChannel);
#else
        return new(
            viewModel.Environment?.ClientVersion,
            viewModel.NativeRuntime.VersionFor(
                viewModel.Environment, AppServices.DistributionChannel),
            WslcSdk.PackageVersion,
            Environment.OSVersion.Version.Build,
            HostArchitecture.Current(),
            AppServices.DistributionChannel);
#endif
    }

    // The PodWin session is the one connection with an SDK route to tag through, and only while it runs, on a PC that has a row in
    // ImageTagQualification. Any other connection has no owner: adding a tag is off for it, with its reason, instead of an action
    // that could not finish.
    private bool ImageTagOwnerAvailable(RuntimeSession? target) =>
#if PODWIN_UI_SMOKE
        // The synthetic runtime tags through its own port, so the owner only has to be the running PodWin session.
        channelCapabilities.SupportsImageTag &&
        ownedSession.Lifecycle is { State: SessionState.Running } lifecycle && lifecycle.Target == target;
#else
        channelCapabilities.SupportsImageTag && ownedSession.ImageTagOwnerFor(target) is not null;
#endif

    private string? ImageTagUnavailableReason() =>
        ImageTagOwnerAvailable(connectedSession) ? null : strings.GetString("ImageTagUnavailableReason");

    private ImageTagViewModel CreateImageTagViewModel(ImageListItem row)
    {
        var target = connectedSession ?? new RuntimeSession(0, "");
        var available = inventory is not null &&
            ImageTagOwnerAvailable(connectedSession) &&
            viewModel.Images.CanUseIdentity(row.Image);
        var reason = available ? "" : strings.GetString("ImageTagUnavailableReason");
        return new(strings, inventory ?? new([], [], DateTimeOffset.MinValue),
            row.Image, target, available, reason, DoubleClickGuard.Create());
    }

    private async Task<ImageTagRun> TagImageAsync(ImageTagViewModel model)
    {
        ImageTagRun? run = null;
        await RunOperationAsync(async token =>
        {
            // The dialog's review step was the consent, for this image, this name and this session. What can still have changed
            // is read again here: the session, and the list, right before the change.
            if (!channelCapabilities.SupportsImageTag ||
                ownedSession.Lifecycle is not { State: SessionState.Running } owner ||
                owner.Target != model.TargetSession ||
                model.TargetSession != connectedSession)
            {
                run = new(ImageTagOutcomeFactory.SessionUnavailable(model.SourceId), InventoryRefresh.NotRun);
                return;
            }
#if PODWIN_UI_SMOKE
            var port = new NativeSmokeImageMutationPort(mutationRunner, model.TargetSession, model.Reference);
#else
            // The route is the PodWin session's SDK owner, which looks at its session again at the moment of sending. For any
            // other connection there is no owner: the port then sends nothing, and the result says so.
            var port = new WslcImageMutationPort(
                mutationRunner, model.TargetSession, ContainerCapabilityContext(),
                ownedSession.ImageTagOwnerFor(model.TargetSession));
#endif
            var flow = await ImageTagFlow.RunAsync(port, model.SourceId, model.Reference, token);
            // One list read follows a tag that can have gone out, and its failure belongs to the result and not to the tag.
            run = await ImageTagFlow.ReadAfterAsync(
                flow,
                cancellation => TryReadResultInventoryAsync(
                    model.TargetSession, () => connectedSession == model.TargetSession, cancellation),
                token);
        });
        return run ?? new(ImageTagOutcomeFactory.NotStarted(model.SourceId), InventoryRefresh.NotRun);
    }

    private ContainerRunViewModel CreateContainerRunViewModel(ImageListItem row)
    {
        var target = connectedSession ?? new RuntimeSession(0, "");
        var isAvailable = channelCapabilities.SupportsContainerRun &&
            inventory is not null &&
            ownedSession.Lifecycle is { State: SessionState.Running } owner &&
            owner.Target == connectedSession &&
            viewModel.Images.CanUseIdentity(row.Image);
        var reason = isAvailable ? "" : strings.GetString("ContainerRunOutcomeRefusedCapabilityUnavailableMessage");
        // The NativeSmoke build evaluates Run capability against the synthetic scenario context; production keeps
        // the real context.
#if PODWIN_UI_SMOKE
        var context = NativeSmokeRuntime.Instance.ContainerRunCapabilityContext(AppServices.DistributionChannel);
#else
        var context = ContainerCapabilityContext();
#endif
        // The form chooses a volume from the list that this window has read, and the window owns the folder picker.
        var form = runFormServices with
        {
            CurrentVolumeNames = () => viewModel.Volumes.CurrentVolumeNames(target),
            CurrentContainerNames = () => target == connectedSession && viewModel.Containers.IsListCurrent
                ? inventory?.Containers.Select(container => container.Name).ToArray()
                : null,
#if !PODWIN_UI_SMOKE
            FolderPicker = new WindowRunFolderPicker(() => AppWindow.Id)
#endif
        };
        return new(strings, row.Image, target, context, isAvailable, reason, form);
    }

    private Task<ContainerRunFlowResult> RunContainerAsync(ContainerRunViewModel model, XamlRoot? xamlRoot) =>
        RunContainerAsync(model, xamlRoot, observe: null);

    // The run of a plain Run and the run of step 2 of Pull & run are the same run. Step 2 passes a decorator for the ports, so its flow
    // sees the review and the dispatch. The ports themselves are the same for both.
    private async Task<ContainerRunFlowResult> RunContainerAsync(
        ContainerRunViewModel model, XamlRoot? xamlRoot, Func<ContainerRunHostPorts, ContainerRunHostPorts>? observe)
    {
        ContainerRunFlowResult? outcome = null;
        await RunOperationAsync(async token =>
        {
            var host = new ContainerRunHostPorts(
                IsOwnerReady: () => channelCapabilities.SupportsContainerRun &&
                    ownedSession.Lifecycle is { State: SessionState.Running } owner &&
                    owner.Target == model.Target &&
                    model.Target == connectedSession,
                Confirm: (content, t) => ContentDialogPresenter.ConfirmAsync(xamlRoot, content, t,
                    dialog => AutomationProperties.SetAutomationId(dialog, "ContainerRunReviewDialog")),
                ReadInventory: connection.RefreshBeforeChangeAsync,
                Run: ownedSession.RunContainerAsync,
                RefreshContainers: t => ReadResultInventoryAsync(
                    model.Target, () => connectedSession == model.Target, t),
                InspectContainer: async (id, t) =>
                {
                    var summary = inventory?.Containers.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));
                    return summary is null
                        ? null
                        : WslcJson.ParseContainerInspect(await connection.ReadInspectJsonAsync(model.Target, summary, t));
                });
            host = RunLogging.Observe(host, diagnostics.Log?.Operations ?? OperationLog.None);
            outcome = await ContainerRunComposition.RunAsync(
                containerRunFlow, model, observe is null ? host : observe(host), runUi, token);
            if (outcome.Result is { } result && ContainerRunDiagnostics.EventFor(result) is { } diagnosticEvent)
                diagnostics.Record(diagnosticEvent, result.NativeHResult);
        });
        return outcome ?? new(ContainerRunFlowStatus.Completed,
            new(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null),
            null, ContainerRunPostRun.NotAttempted);
    }

    private bool ImageLoadAvailable()
    {
#if PODWIN_UI_SMOKE
        return channelCapabilities.ShowsImageLoad;
#else
        return channelCapabilities.ShowsImageLoad &&
            RuntimeCapabilities.Evaluate(ContainerCapabilityContext(), RuntimeOperation.LoadImage).IsAvailable;
#endif
    }

    private async Task LoadImageAsync()
    {
        await RunOperationAsync(async token =>
        {
            var model = viewModel.Images.Load;
            var picker = imageArchivePicker;
            if (!ImageLoadAvailable() || imageLoadStaging is not { } staging || picker is null)
                return;
            var lifecycle = ownedSession.Lifecycle;
            if (lifecycle?.State != SessionState.Running || lifecycle.Target != connectedSession)
            {
                model.ShowRefusal(model.UnavailableMessage, connectedSession);
                return;
            }
            var target = lifecycle.Target;
            // The dialog reads nothing until the person chooses Check file, measures the space after the check, and gives the
            // check away only with Load. This is what it asks of the window.
            var ports = new ImageLoadDialogPorts(
                (request, progress, cancellation) => staging.CheckAsync(request, progress, cancellation),
                (check, cancellation) => ownedSession.MeasureDiskSpaceAsync(staging, check, cancellation),
                () => !closing && !closePending && ImageLoadAvailable() &&
                    ownedSession.Lifecycle is { State: SessionState.Running } current &&
                    ReferenceEquals(current, lifecycle) && current.Target == target && target == connectedSession,
                () => viewModel.Containers.InventoryState == ContainerInventoryState.Ready ? inventory?.Images : null);
            if (await ChooseImageArchiveAsync(picker, model, target, ports, token) is not { } choice)
                return;
            try
            {
                // The consent covers the file, the facts and the session that the dialog showed. Read the owner again so that a
                // change since the dialog closed is refused.
                if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed ||
                    !ReferenceEquals(confirmed, lifecycle) || confirmed.Target != target || target != connectedSession ||
                    !ImageLoadAvailable())
                {
                    model.ShowRefusal(model.StaleMessage, connectedSession);
                    return;
                }
                var request = new ImageLoadRequest(choice.Pick.Path, choice.Pick.FileName, choice.Pick.Length);
                var before = viewModel.Containers.InventoryState == ContainerInventoryState.Ready ? inventory : null;
                await model.RunAsync(
                    target,
                    (progress, cancellation) => ownedSession.LoadImageAsync(
                        choice.Handover.Check, choice.Handover.Space, request, target, staging, progress, cancellation),
                    cancellation => RefreshAfterLoadAsync(confirmed, target, before, cancellation),
                    token);
            }
            finally
            {
                // The file stays open until the load is over, and is let go of here on every way out.
                choice.Handover.Check.Dispose();
            }
        }, validation: false);
    }

    private sealed record ArchiveChoice(ImageArchivePick Pick, ImageLoadHandover Handover);

    // Asks for a file and shows its dialog. A file is asked for again only when the person chooses another one after a refusal.
    // What comes back is the file and what the person agreed to load: the caller disposes its check when the load is over. The
    // dialog's model is the window's, so the open file is let go of when the dialog has closed, whichever way it closed.
    private async Task<ArchiveChoice?> ChooseImageArchiveAsync(
        IImageArchivePicker picker, ImageLoadViewModel model, RuntimeSession target, ImageLoadDialogPorts ports,
        CancellationToken token)
    {
        while (true)
        {
            if (await picker.PickAsync(token) is not { } pick)
                return null;
            if (pick.Length <= 0)
            {
                model.ShowRefusal(strings.GetString("ImageLoadSourceRejected"), target);
                return null;
            }
            if (pick.Length > ImageLoadLimits.MaximumArchiveBytes)
            {
                model.ShowRefusal(model.TooLargeMessage, target);
                return null;
            }
            using var dialogModel = model.CreateDialog(pick, target, ports, token, DoubleClickGuard.Create());
            var shown = await ContentDialogPresenter.ShowOwnedAsync(
                Root.XamlRoot, () => new ImageLoadDialog(dialogModel), null, token,
                kind: ContentDialogPresentationKind.ImageMutation);
            if (dialogModel.TakeHandover() is { } handover)
                return new(pick, handover);
            token.ThrowIfCancellationRequested();
            if (!shown || dialogModel.Result != ImageLoadDialogResult.ChooseAnother)
                return null;
        }
    }

    // Runs inside the load operation (busy is still held) so it never re-enters RunOperationAsync. The read is only
    // issued and applied while the same running owner is still connected.
    private async Task<ImageLoadRefresh> RefreshAfterLoadAsync(
        SessionLifecycle confirmed, RuntimeSession target, Inventory? before, CancellationToken token)
    {
        bool SameOwner() =>
            !closing && !closePending && !token.IsCancellationRequested &&
            ReferenceEquals(ownedSession.Lifecycle, confirmed) && confirmed.State == SessionState.Running &&
            confirmed.Target == target && connectedSession == target;
        if (connectedSession == target && ReferenceEquals(confirmed, ownedSession.Lifecycle))
        {
            viewModel.Containers.Invalidate(InventoryStaleReason.ImageLoad);
            viewModel.EnvironmentPage.ApplyInventory(
                connectedSession, inventory, viewModel.Containers.InventoryState);
        }
        var refresh = await TryReadResultInventoryAsync(target, SameOwner, token);
        return refresh == InventoryRefresh.Succeeded
            ? new(refresh, ImageLoadInventoryComparison.Compare(before, inventory))
            : new(refresh);
    }

    private async Task PullImageAsync()
    {
        await RunOperationAsync(async token =>
        {
            var model = viewModel.Images.Pull;
            var request = new ImagePullRequest(model.Reference, model.AllTags);
            request.Validate();
            if (!channelCapabilities.SupportsImagePull)
                throw new ImagePullRefusedException(model.UnavailableMessage);
            var lifecycle = ownedSession.Lifecycle;
            if (lifecycle?.State != SessionState.Running || lifecycle.Target != connectedSession)
                throw new ImagePullRefusedException(model.UnavailableMessage);
            var target = lifecycle.Target;
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                RequestedTheme = DialogTheme.Of(Root.XamlRoot),
                Title = model.ConfirmationTitle,
                Content = model.ConfirmationMessage(request, target),
                PrimaryButtonText = model.ConfirmButton,
                CloseButtonText = model.CancelButton,
                DefaultButton = ContentDialogButton.Close
            };
            if (await ContentDialogPresenter.ShowAsync(dialog, token) != ContentDialogResult.Primary)
                return;
            token.ThrowIfCancellationRequested();
            // Consent covers only the request and owner shown in the dialog. Re-read both so a
            // change while it was open is refused instead of pulling into a different state.
            var current = new ImagePullRequest(model.Reference, model.AllTags);
            if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed ||
                confirmed.Target != target || target != connectedSession)
                throw new ImagePullRefusedException(model.UnavailableMessage);
            CloseStalePullFailureNotice();
            viewModel.Containers.Invalidate(InventoryStaleReason.ImagePull);
            viewModel.EnvironmentPage.ApplyInventory(
                connectedSession, inventory, viewModel.Containers.InventoryState);
            await model.RunAsync(target, (progress, cancellation) =>
                ownedSession.PullImageAsync(current, request, target, progress, cancellation), token);
        }, validation: true);
    }

    private async Task ReadResourceUsageAsync()
    {
        try
        {
            UpdateResourceUsageContext();
            if (!await resourceUsage.ReadWithConsentAsync(
                    (content, token) => ContentDialogPresenter.ConfirmAsync(
                        Root.XamlRoot, content, token, dialog =>
                            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
                                dialog, ContainerResourceUsageDialog.ConsentAutomationId)),
                    lifetime.Token) &&
                (!resourceUsage.HasRows || !resourceUsage.HasCapture))
                return;

            // What the person confirmed for live usage. The dialog that opens next starts it once it is on screen.
            RuntimeSession? confirmedLive = null;
            while (!lifetime.IsCancellationRequested)
            {
                ContainerResourceUsageDialog? completed = null;
                var startLive = confirmedLive;
                confirmedLive = null;
                if (!await ContentDialogPresenter.ShowOwnedAsync(
                        Root.XamlRoot,
                        () => completed = new(resourceUsage, startLive),
                        null, lifetime.Token))
                    return;
                if (lifetime.IsCancellationRequested)
                    return;
                if (completed is { LiveRequested: true })
                {
                    confirmedLive = await ConfirmLiveUsageStartAsync();
                    continue;
                }
                if (completed is not { RefreshRequested: true })
                    return;
                UpdateResourceUsageContext();
                if (!await resourceUsage.ReadWithConsentAsync(
                        (content, token) => ContentDialogPresenter.ConfirmAsync(
                            Root.XamlRoot, content, token, dialog =>
                                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
                                    dialog, ContainerResourceUsageDialog.ConsentAutomationId)),
                        lifetime.Token) &&
                    !resourceUsage.HasRows)
                    return;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            // The dialog is the only place that shows a live run and can stop it. When no dialog is left, the run ends.
            // When that is because PodWin is closing, a reading that hangs would hold the close for as long as a read may
            // take, because the close first waits for owner work. The reading gets a moment to end by itself, which a
            // normal one does, and is canceled if it has not. The person has not said yet that the session may go.
            resourceUsage.StopLive(LiveStopReason.DialogClosed,
                closePending ? ReadingCancellation.AfterGrace : ReadingCancellation.Never);
        }
    }

    // Live usage asks its own confirmation after the dialog stepped aside. It starts nothing: it returns the exact session
    // that the person confirmed, or nothing when they said no. The dialog that opens next starts the run when its status
    // line is on screen, for that session and the interval that the confirmation named.
    private async Task<RuntimeSession?> ConfirmLiveUsageStartAsync()
    {
        UpdateResourceUsageContext();
        return await resourceUsage.ConfirmLiveAsync(ConfirmLiveUsageAsync, lifetime.Token);
    }

    private async Task<bool> ConfirmLiveUsageAsync(ConsentContent content, CancellationToken token)
    {
        if (!await ContentDialogPresenter.ConfirmAsync(
                Root.XamlRoot, content, token, dialog =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
                        dialog, ContainerResourceUsageDialog.LiveConsentAutomationId)))
            return false;
        // The session may have changed while the confirmation was open. The run starts only if it still matches.
        UpdateResourceUsageContext();
        return true;
    }

    private void AppWindow_Changed(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        // A window that is closing has no run left to stop, and its AppWindow may already be going away.
        if (closing)
            return;
        if (IsMinimized(sender))
            resourceUsage.StopLive(LiveStopReason.WindowMinimized);
    }

    // The decision is WindowStates', which the unit tests move through every state of the presenter.
    private static bool IsMinimized(Microsoft.UI.Windowing.AppWindow window) =>
        window.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter &&
        WindowStates.IsMinimized(presenter.State);

    private async Task LogsAsync()
    {
        if (!viewModel.Containers.CanReadLogs || connectedSession is null ||
            viewModel.Containers.SelectedContainer is not { } container)
            return;
        await ContentDialogPresenter.ShowOwnedAsync(Root.XamlRoot, () => new ContainerDetailsDialog(
            strings,
            viewModel.Containers,
            new(strings, token => InspectContainerAsync(container, token),
                viewModel.Containers.CreateInspectReporter(container), container),
            pages.CreatePortLinks(),
            container,
            (options, token) => CreateLogSourceAsync(container, options, token),
            AppWindow.Id, lifetime.Token)
        {
            RequestedTheme = DialogTheme.Of(Root.XamlRoot)
        }, dialog => dialog.SelectLogsTab(), lifetime.Token);
        if (viewModel.Containers.TakeRequestedShell(container) &&
            !lifetime.IsCancellationRequested &&
            viewModel.Containers.CanOpenShell(container))
            await OpenShellAsync(container, Root.XamlRoot);
        if (viewModel.Containers.TakeRequestedMutation(container) is { } action &&
            !lifetime.IsCancellationRequested &&
            viewModel.Containers.CanMutate(container, action))
            await MutateContainerAsync(container, action, Root.XamlRoot);
    }

    private Task<IContainerLogSource> CreateLogSourceAsync(
        ContainerSummary container, ContainerLogOptions options, CancellationToken cancellationToken)
    {
        if (connectedSession is not { } session || !viewModel.Containers.CanUseIdentity(container))
            throw new InvalidOperationException("Connect to the exact session and select a current container before following logs.");
        return connection.CreateLogSourceAsync(session, container,
#if PODWIN_UI_SMOKE
            () => NativeSmokeRuntime.Instance.CreateLogSource(options),
#else
            () => new WslcContainerLogSource(AppServices.WslcExecutable, session, container.Id, options),
#endif
            cancellationToken);
    }

    private Task<string> InspectContainerAsync(ContainerSummary container, CancellationToken cancellationToken)
    {
        if (connectedSession is not { } session || !viewModel.Containers.CanUseIdentity(container))
            throw new InvalidOperationException("Connect to the exact session and select a current container before inspecting it.");
        return connection.ReadInspectJsonAsync(session, container, cancellationToken);
    }

    private Task<ImageInspect> InspectImageAsync(ImageSummary image, CancellationToken cancellationToken)
    {
        if (connectedSession is not { } session || !viewModel.Images.CanUseIdentity(image))
            throw new InvalidOperationException("Connect to the exact session and select a current image before inspecting it.");
        return connection.ReadImageInspectAsync(session, image, cancellationToken);
    }

    private Task<VolumeInspect> InspectVolumeAsync(
        VolumeSummary volume, CancellationToken cancellationToken)
    {
        var row = viewModel.Volumes.SelectedVolume;
        if (connectedSession is not { } session || row is null ||
            !ReferenceEquals(row.Volume, volume) || !viewModel.Volumes.CanUseIdentity(row))
            throw new InvalidOperationException("Connect to the exact session and select a current volume before inspecting it.");
        return connection.ReadVolumeInspectAsync(session, volume, cancellationToken);
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task> operation, bool discovery = false,
        bool validation = false)
    {
#if PODWIN_DIRECT
        if (pages.Updates.IsBusy)
        {
            SetNotice(InfoBarSeverity.Warning, strings.GetString("ShellUpdateBusyTitle"), strings.GetString("ShellUpdateBusyMessage"));
            return;
        }
#endif
        if (closing || closePending)
            return;
        if (busy)
        {
            ShowOperationFailureNotice(new InvalidOperationException());
            return;
        }
        busy = true;
        UpdateControls();
        try
        {
            await OperationErrorBoundary.RunAsync(() => operation(lifetime.Token), ex =>
            {
                var notice = ex is RuntimePrerequisiteException prerequisite
                    ? DiscoveryNotice.FromPrerequisites(strings, prerequisite.Report)
                    : discovery ? OperationErrorBoundary.DiscoveryFailureNotice(viewModel.Discovery, ex, strings) : null;
                if (notice is not null)
                    viewModel.SetDiscoveryNotice(notice);
                var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation);
                SetNotice(notice is { IsError: false } ? InfoBarSeverity.Informational : InfoBarSeverity.Error,
                    notice?.Title ?? failureNotice.Title,
                    notice?.Message ?? failureNotice.Message, discoveryNotice: notice is not null);
                noticeIsPullFailure = validation && notice is null;
                if (discovery || ex is RuntimePrerequisiteException)
                    discoveryFailed = true;
                if (discovery)
                {
                    sessionFlow.FailDiscovery();
                    SetRuntimeVersion(null);
                    viewModel.EnvironmentPage.ApplyDiscovery(null, failed: true,
                        ex is RuntimePrerequisiteException prerequisiteFailure
                            ? prerequisiteFailure.Report.Issues.Select(issue => issue.Failure).ToArray()
                            : null);
                    viewModel.NativeRuntime.Invalidate();
                    viewModel.EnvironmentPage.ApplyNativeRuntime(null);
                }
                viewModel.EnvironmentPage.ApplyInventory(
                    connectedSession, inventory, viewModel.Containers.InventoryState);
            });
        }
        catch (OperationCanceledException) when (closing)
        {
            // Window closure cancels only this window's in-flight CLI operations.
        }
        finally
        {
            busy = false;
            if (!closing)
                UpdateControls();
            close.NotifyIdle();
        }
    }

    private void ApplyInventory(Inventory snapshot)
    {
        var previousSnapshotText = SnapshotText.Text;
        var confirmed = footerConfirmsRead;
        inventory = snapshot;
        // The session goes first, so a result that waits for this read can tell whose list it is.
        viewModel.Containers.SetMutationContext(
            connectedSession, connectedSession, ContainerCapabilityContext());
        viewModel.Containers.Apply(snapshot.Containers, snapshot.CapturedAt);
        viewModel.Images.SetMutationContext(snapshot, connectedSession!, VolumeCapabilityContext());
        viewModel.Images.Apply(snapshot.Images, snapshot.Containers, snapshot.CapturedAt);
        viewModel.Volumes.SetSessionConnected(true, connectedSession);
        viewModel.Networks.SetSessionConnected(connectedSession);
        viewModel.EnvironmentPage.ApplyInventory(
            connectedSession, snapshot, viewModel.Containers.InventoryState);
        ApplySessionStatus();
        SetNotice(InfoBarSeverity.Success, string.Format(System.Globalization.CultureInfo.CurrentCulture, strings.GetString("ShellConnectedTitle"), connectedSession!.Name),
            snapshot.Containers.Count == 0
                ? strings.GetString("ShellConnectedEmpty")
                : strings.GetString("ShellConnectedMessage"));
        var snapshotText = SnapshotText.Text;
        if (viewModel.Containers.InventoryState == ContainerInventoryState.Ready &&
            (confirmed || !string.Equals(previousSnapshotText, snapshotText, StringComparison.Ordinal)))
            ScheduleSnapshotAnnouncement(snapshotText);
    }

    private void ApplyContainerMutationInventory(Inventory snapshot)
    {
        var previousSnapshotText = SnapshotText.Text;
        inventory = snapshot;
        viewModel.Images.SetMutationContext(
            snapshot, connectedSession!, VolumeCapabilityContext());
        viewModel.Images.Apply(
            snapshot.Images, snapshot.Containers, snapshot.CapturedAt);
        viewModel.EnvironmentPage.ApplyInventory(
            connectedSession, snapshot, viewModel.Containers.InventoryState);
        ApplySessionStatus();
        var snapshotText = SnapshotText.Text;
        if (viewModel.Containers.InventoryState == ContainerInventoryState.Ready &&
            !string.Equals(previousSnapshotText, snapshotText, StringComparison.Ordinal))
            ScheduleSnapshotAnnouncement(snapshotText);
    }

    private static string CurrentPodWinVersion(RuntimeChannel channel)
    {
#if PODWIN_STORE
        return AboutVersionFormatter.Format(AboutVersionChannel.Store, null, StorePackage.Version()) ?? string.Empty;
#else
        var informationalVersion = typeof(MainWindow).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return AboutVersionFormatter.Format(AboutVersionChannel.Direct, informationalVersion, null) ?? string.Empty;
#endif
    }

    private void ClearConnection()
    {
        connection.Disconnect();
        connectedSession = null;
        inventory = null;
        viewModel.Containers.Apply(null);
        viewModel.Containers.SetMutationContext(null, null, null);
        viewModel.Images.Apply(null);
        viewModel.Volumes.SetSessionConnected(false);
        viewModel.Networks.SetSessionConnected(null);
        viewModel.EnvironmentPage.ApplyInventory(null, null, viewModel.Containers.InventoryState);
    }

    private void ReportSessionFlow(SessionLaunchFlowState state)
    {
        // A request that PodWin refused while it compacts the disk of its session changed nothing, and the flow's own text
        // is about something else. The notice says why and what to do, and it opens, because the person asked.
        if (state == SessionLaunchFlowState.DiskCompacting)
        {
            SetNotice(InfoBarSeverity.Informational, strings.GetString("OwnedSessionStateNotice"),
                sessionFlow.StartBlockedText, alwaysOpen: true);
            return;
        }
        if (state == SessionLaunchFlowState.Stopped &&
            connectedSession is { } session &&
            session == sessionFlow.Target)
            viewModel.Containers.MarkSessionStopped(DateTimeOffset.Now);
        // WSLc refused Create session because the organization turned off WSL containers. That is its answer, so the setup
        // card says it now and offers no session action, instead of keeping an older "accepted" until Check again.
        if (sessionFlow.RefusedByPolicy)
        {
            viewModel.Policy.NoteAnswer(WslcContainersAnswer.Refused);
            ApplyFirstRunSetup();
        }
        var severity = state switch
        {
            SessionLaunchFlowState.Running => InfoBarSeverity.Success,
            SessionLaunchFlowState.OutcomeUnknown => InfoBarSeverity.Warning,
            SessionLaunchFlowState.Failed => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational
        };
        var title = state == SessionLaunchFlowState.Failed
            ? strings.GetString("OwnedSessionUnavailable")
            : strings.GetString("OwnedSessionStateNotice");
        SetNotice(severity, title, sessionFlow.StatusText);
        var canRepair = sessionFlow is
        {
            FlowState: SessionLaunchFlowState.Failed,
            RepairableStoragePath: not null
        };
        NoticeRepairAccessButton.Visibility = canRepair ? Visibility.Visible : Visibility.Collapsed;
        NoticeUserGuideLink.Visibility = canRepair ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReportObservedSessionFlow(SessionLaunchFlowState state)
    {
        ReportSessionFlow(state);
        if (state is SessionLaunchFlowState.Running or SessionLaunchFlowState.Stopped)
            Notice.IsOpen = true;
    }

    private async void NoticeRepairAccess_Click(object sender, RoutedEventArgs e) =>
        await RepairStorageAccessAsync();

    private async Task RepairStorageAccessAsync(string? repairPath = null)
    {
        var path = repairPath ?? sessionFlow.RepairableStoragePath;
        if (path is null || closing)
            return;
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            Root.XamlRoot,
            SessionConsentText.RepairStorage(strings, path, PrivateStorageRepairPolicy.GetCurrentUserName()),
            lifetime.Token);
        if (!accepted)
            return;
        await RunOperationAsync(async token =>
        {
            var result = await storageRepairer.RepairAsync(path, token);
            if (result.Succeeded)
            {
                sessionFlow.StorageRepairSucceeded();
                SetNotice(
                    InfoBarSeverity.Success,
                    strings.GetString("SessionStorageRepairSucceededTitle"),
                    strings.GetString("SessionStorageRepairSucceededMessage"));
                noticeIsStorageRepairSuccess = true;
                Notice.IsOpen = true;
                ApplySessionStatus();
                UpdateControls();
                return;
            }

            var (title, message) = StorageRepairFailureText(path, result);
            SetNotice(InfoBarSeverity.Warning, title, message);
        });
        await sessionFlyout.RefreshRetainedSessionAsync(lifetime.Token);
    }

    private async void FirstRunCheckAgain_Click(object sender, RoutedEventArgs e) =>
        await DiscoverAsync();

    private async void FirstRunStorageAction_Click(object sender, RoutedEventArgs e)
    {
        if (firstRun.StorageAction == FirstRunSetupAction.Repair)
            await RepairStorageAccessAsync(
                sessionFlyout.RetainedSessionRepairPath ?? sessionFlow.RepairableStoragePath);
        else if (firstRun.StorageAction == FirstRunSetupAction.CheckAgain)
            await sessionFlyout.RefreshRetainedSessionAsync(lifetime.Token);
    }

    private void FirstRunCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (firstRun.BlockingStoragePath is not { } path)
            return;
        var package = new DataPackage();
        package.SetText(path);
        Clipboard.SetContent(package);
    }

    private async void FirstRunSessionAction_Click(object sender, RoutedEventArgs e)
    {
        switch (firstRun.SessionAction)
        {
            case FirstRunSetupAction.Create:
                await sessionFlyout.CreateOwnedSessionAsync();
                break;
            case FirstRunSetupAction.RemoveEmptyRoot:
                await sessionFlyout.RemoveEmptySessionRootAsync();
                break;
            case FirstRunSetupAction.Reconnect:
                await sessionFlyout.ReconnectOwnedSessionAsync();
                break;
            case FirstRunSetupAction.CheckAndConnect:
                await sessionFlyout.CheckAndConnectOwnedSessionAsync();
                break;
            case FirstRunSetupAction.Connect:
                await ConnectSessionAsync();
                break;
            case FirstRunSetupAction.Guide:
                await OpenUserGuideAsync();
                break;
            case FirstRunSetupAction.CheckAgain:
                await sessionFlyout.CheckAgainAsync();
                break;
        }
    }

    private (string Title, string Message) StorageRepairFailureText(
        string path, PrivateStorageRepairResult result)
    {
        if (result.Failure == PrivateStorageRepairFailure.DifferentOwner)
            return (
                strings.GetString("SessionStorageRepairOwnerTitle"),
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    strings.GetString("SessionStorageRepairOwnerMessage"),
                    path,
                    result.Owner ?? strings.GetString("ConsentValueNotConfirmed")));
        var key = result.Failure switch
        {
            PrivateStorageRepairFailure.ReparsePoint => "SessionStorageRepairReparseMessage",
            PrivateStorageRepairFailure.NotDirectory => "SessionStorageRepairNotDirectoryMessage",
            PrivateStorageRepairFailure.UnapprovedPath => "SessionStorageRepairUnapprovedMessage",
            PrivateStorageRepairFailure.Missing => "SessionStorageRepairMissingMessage",
            _ => "SessionStorageRepairFailedMessage"
        };
        return (
            strings.GetString("SessionStorageRepairFailedTitle"),
            string.Format(System.Globalization.CultureInfo.CurrentCulture,
                strings.GetString(key), path));
    }

    private async void WatchEvents_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await WatchEventsCoreAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ShowOperationFailureNotice(error);
        }
    }

    private async Task WatchEventsCoreAsync()
    {
        if (ownedSession.Lifecycle is not { State: SessionState.Running } owner ||
            owner.Target != connectedSession || Root.XamlRoot is not { } root)
            return;
        var target = owner.Target;
#if PODWIN_UI_SMOKE
        var source = NativeSmokeRuntime.Instance.CreateEventSource();
#else
        var source = ownedTelemetry.CreateEventSource(target);
#endif
        SessionEventsDialog? active = null;
        void OwnerChanged(SessionState state)
        {
            if (ownedSession.Lifecycle is not { State: SessionState.Running } current ||
                current.Target != target)
                DispatcherQueue.TryEnqueue(async () =>
                {
                    try
                    {
                        if (active is not null)
                            await active.TargetChangedAsync();
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        ShowOperationFailureNotice(error);
                    }
                });
        }
        SessionEventsDialog CreateDialog()
        {
            var dialog = new SessionEventsDialog(root, target, source, strings);
            dialog.OperationFailed += ShowOperationFailureNotice;
            return active = dialog;
        }
        ownedSession.StateChanged += OwnerChanged;
        try
        {
            await ContentDialogPresenter.ShowOwnedAsync(
                root,
                CreateDialog,
                null,
                lifetime.Token);
        }
        finally
        {
            ownedSession.StateChanged -= OwnerChanged;
        }
    }

    private void UpdateControls()
    {
#if PODWIN_DIRECT
        pages.Updates.RestartCommand.NotifyCanExecuteChanged();
#endif
        var canUseRuntime = CanUseRuntime();
        sessionFlow.SetCanUseRuntime(canUseRuntime);
        DiscoverButton.IsEnabled = canUseRuntime;
        PrerequisiteCheckAgain.IsEnabled = DiscoverButton.IsEnabled;
        DisconnectButton.IsEnabled = canUseRuntime && connectedSession is not null;
        SwitchToPodWinSessionButton.IsEnabled = canUseRuntime && !sessionFlow.IsStartBlocked;
        ConnectButton.IsEnabled = canUseRuntime && viewModel.Environment?.MeetsBaseline == true && HasConnectTarget;
        SwitchSessionButton.IsEnabled = canUseRuntime &&
            viewModel.Environment?.MeetsBaseline == true && HasPendingSessionSwitch;
        var flowIdle = canUseRuntime && !sessionFlow.IsBusy;
        // While PodWin compacts the disk of its session, nothing that would open that disk is on: Create session, Reconnect
        // and Switch to PodWin session. The flyout and the setup card say why. The buttons return when the compaction ends,
        // and not after an end that PodWin couldn't tell: then they stay off until PodWin closes.
        var launchable = channelCapabilities.SupportsOwnedSessions && flowIdle &&
            sessionFlow.Target is null && viewModel.Environment?.MeetsBaseline == true &&
            !sessionFlow.IsStartBlocked;
        CreateOwnedSessionButton.IsEnabled = launchable &&
            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.None;
        RemoveEmptySessionRootButton.IsEnabled = launchable &&
            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.EmptyPrivateRoot;
        ReconnectOwnedSessionButton.IsEnabled = launchable &&
            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.Reusable;
        CheckAgainButton.IsEnabled = canUseRuntime;
        var hasTarget = flowIdle && sessionFlow.Target is not null;
        ObserveOwnedSessionButton.IsEnabled = hasTarget;
        TerminateOwnedSessionButton.IsEnabled = hasTarget && sessionFlow.State != SessionState.Stopped;
        WatchEventsButton.IsEnabled = canUseRuntime && CanWatchEvents;
        var canRefresh = canUseRuntime && connectedSession is not null;
        viewModel.Containers.CanRefresh = viewModel.Images.CanRefresh = canRefresh;
        viewModel.Containers.SetMutationContext(
            connectedSession, connectedSession, ContainerCapabilityContext());
        viewModel.Volumes.CanRefresh = canRefresh;
        // PodWin creates a volume only in the session that it created, and only while that session runs.
        viewModel.Volumes.IsOwnedSession = ownedSession.Lifecycle is { State: SessionState.Running } volumesOwner &&
            volumesOwner.Target == connectedSession;
        viewModel.Networks.IsOperationRunning = !canUseRuntime;
        viewModel.Images.Pull.IsOwnerRunning = channelCapabilities.SupportsImagePull &&
            ownedSession.Lifecycle is { State: SessionState.Running } owner &&
            owner.Target == connectedSession;
        viewModel.Images.Pull.HasRunningOwner = canUseRuntime && viewModel.Images.Pull.IsOwnerRunning;
        viewModel.Images.IsImageLoadAvailable = ImageLoadAvailable();
        UpdateResourceUsageContext();
        BusyRing.IsActive = busy;
        ApplySessionStatus();
        sessionFlyout.ApplyAccent();
        // Enabled state and visibility are final here; make sure focus still lives inside an open flyout.
        sessionFlyout.KeepFocus();
    }

    private bool CanWatchEvents =>
        ownedSession.Lifecycle is { State: SessionState.Running } owner &&
        owner.Target == connectedSession;

    private void UpdateResourceUsageContext()
    {
        var owner = ownedSession.Lifecycle;
        var qualified = viewModel.Environment is not null &&
            RuntimeCapabilities.Evaluate(ContainerCapabilityContext(), RuntimeOperation.JsonStats).IsAvailable;
        var reason = connectedSession is null
            ? strings.GetString("ResourceUsageDisconnected")
            : owner is null || owner.Target != connectedSession
                ? strings.GetString("ResourceUsageExternal")
                : owner.State != SessionState.Running
                    ? strings.GetString("ResourceUsageOwnerNotRunning")
                    : !qualified
                        ? strings.GetString("ResourceUsageUnsupported")
                        : "";
        resourceUsage.UpdateContext(new(
            connectedSession, owner?.Target, owner?.State ?? SessionState.Unknown, qualified, reason));
    }

    private bool CanUseRuntime()
    {
        var canUseRuntime = !busy && !closing && !closePending;
#if PODWIN_DIRECT
        canUseRuntime &= !pages.Updates.IsBusy;
#endif
        return canUseRuntime;
    }

    private void ApplySessionStatus()
    {
        var owner = sessionFlow.Target;
        var flow = sessionFlow.FlowState;
        var input = new SessionStatusInput(
            connectedSession?.Name,
            connectedSession is not null && owner == connectedSession,
            viewModel.Containers.InventoryState,
            sessionFlyout.SelectedSession?.Name,
            owner is not null,
            sessionFlow.State,
            flow switch
            {
                SessionLaunchFlowState.Launching => SessionStatusOperation.Starting,
                SessionLaunchFlowState.Observing => SessionStatusOperation.Checking,
                SessionLaunchFlowState.Terminating => SessionStatusOperation.Terminating,
                _ => SessionStatusOperation.None
            },
            flow == SessionLaunchFlowState.OutcomeUnknown,
            flow == SessionLaunchFlowState.Failed,
            discoveryInProgress,
            discoveryFailed,
            viewModel.Environment?.MeetsBaseline == true,
            viewModel.Environment is not null,
            channelCapabilities.SupportsOwnedSessions,
            sessionFlyout.RetainedSessionState,
            HasPendingSessionSwitch,
            sessionFlyout.IsRetainedSessionProbeInFlight,
            sessionFlyout.RetainedSessionProbeExhausted,
            sessionFlow.SetupHold,
            sessionFlow.SetupHoldHeldByPodWin,
            sessionFlow.IsStartBlocked,
            sessionFlow.IsSessionDiskUnknown);
        sessionStatus.Update(input);
        sessionFlyout.ApplyState(input);
        // The pages that need the PodWin session read the same plan as the flyout, so every entry point agrees.
        sessionSwitch.Update(input);
        viewModel.Networks.IsSwitchOffered = sessionSwitch.IsOffered;
        viewModel.EnvironmentPage.ApplySessionActions(
            input, viewModel.Discovery.ActionLabel, CanUseRuntime(), owner);
        var status = sessionStatus.Summary;
        var compactStatus = status.Text == strings.GetString("SessionStatusRetainedUnusable")
            ? strings.GetString("SessionStatusRetainedUnusableCompact")
            : status.Text;
        SessionStatusText.Text = compactStatus;
        SnapshotText.Text = ShellFooterText.Compose(
            status, inventory, viewModel.Containers.InventoryState, strings,
            viewModel.Containers.StaleReason);
        ToolTipService.SetToolTip(SessionStatusButton, status.AutomationName);
        AutomationProperties.SetName(SessionStatusButton, status.AutomationName);
        SessionStatusNeutralGlyph.Visibility = status.Tone == SessionStatusTone.Neutral ? Visibility.Visible : Visibility.Collapsed;
        SessionStatusSuccessGlyph.Visibility = status.Tone == SessionStatusTone.Success ? Visibility.Visible : Visibility.Collapsed;
        SessionStatusCautionGlyph.Visibility = status.Tone == SessionStatusTone.Caution ? Visibility.Visible : Visibility.Collapsed;
        SessionStatusCriticalGlyph.Visibility = status.Tone == SessionStatusTone.Critical ? Visibility.Visible : Visibility.Collapsed;
        if (status.Tone == SessionStatusTone.Neutral)
            SessionStatusNeutralGlyph.Glyph = status.Glyph;
        ApplyFirstRunSetup();
        // One voice per moment: while the setup card is on screen it says the session, so the title bar stays silent, and
        // a failure is said once, by the notice that the operation ends with. The new name counts as read either way, so
        // the title bar doesn't repeat it later.
        if (titleBarVoice.Speaks(
                input, status.AutomationName, FirstRunSetupCard.Visibility == Visibility.Visible, OperationWorks,
                NoticeShowsFailure))
            (FrameworkElementAutomationPeer.FromElement(SessionStatusButton)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(SessionStatusButton))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // The result of an operation comes as a notice when it ends, so a failure that shows before that is covered.
    private bool OperationWorks => busy || sessionFlow.IsBusy;

    private bool NoticeShowsFailure =>
        Notice.IsOpen && Notice.Severity is InfoBarSeverity.Warning or InfoBarSeverity.Error;

    private void ApplyFirstRunSetup()
    {
        var prerequisites = discoveryInProgress
            ? FirstRunPrerequisiteState.Checking
            : viewModel.Environment?.MeetsBaseline == true
                ? FirstRunPrerequisiteState.Ready
                : FirstRunPrerequisiteState.NeedsAttention;
        // The organization may have turned off WSL containers. The first step says so, and no session action is offered.
        prerequisites = ManagedSetupNotice.Gate(prerequisites, viewModel.ManagedSetup.Update());
        var retained = sessionFlyout.RetainedSessionState;
        var retainedProbeUnknown = retained == RetainedSessionProbeResult.Unknown;
        var retainedProbeExhausted =
            retainedProbeUnknown && sessionFlyout.RetainedSessionProbeExhausted;
        var storage = sessionFlow.RepairableStoragePath is not null ||
            retainedProbeExhausted && sessionFlyout.RetainedSessionRepairPath is not null
            ? FirstRunStorageState.NeedsRepair
            : retainedProbeUnknown
                ? retainedProbeExhausted
                    ? FirstRunStorageState.CheckFailed
                    : FirstRunStorageState.Checking
                : FirstRunStorageState.Ready;
        var session = FirstRunSetupViewModel.SessionStateFrom(new()
        {
            IsConnected = connectedSession is not null,
            IsAwaitingConsent = sessionFlow.IsAwaitingConsent,
            IsBusy = sessionFlow.IsBusy,
            IsLaunchingOrObserving = sessionFlow.FlowState is
                SessionLaunchFlowState.Launching or SessionLaunchFlowState.Observing,
            HasTarget = sessionFlow.Target is not null,
            IsRunning = RunningOwnerTarget() is not null,
            IsStopped = sessionFlow.State == SessionState.Stopped,
            HasFailedOrUnknownOutcome = sessionFlow.FlowState is
                SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
            Retained = retained,
            IsRetainedProbeInFlight = sessionFlyout.IsRetainedSessionProbeInFlight,
            IsRetainedProbeExhausted = retainedProbeExhausted,
            Step = sessionFlow.SetupStep,
            FailedStep = sessionFlow.FailedStep,
            Hold = sessionFlow.SetupHold,
            HoldHeldByPodWin = sessionFlow.SetupHoldHeldByPodWin
        });
        var prerequisitePanelVisible = PrerequisiteNoticeVisibility.For(
            noticeIsDiscovery, viewModel.Discovery.HasChecklist,
            viewModel.Discovery.HasHelpLink, viewModel.Discovery.CanRetryPrerequisites).ShowActions;
        firstRun.Update(new(
            prerequisites,
            storage,
            session,
            connectedSession is not null,
            busy || sessionFlow.IsBusy,
            viewModel.Discovery.CanRetryPrerequisites,
            viewModel.Discovery.RuntimeAvailability,
            session == FirstRunSessionSetupState.Unusable
                ? sessionFlyout.RetainedSessionBlockingPath
                : null,
            PrerequisitePanelVisible: prerequisitePanelVisible,
            SessionName: sessionFlow.SetupHoldName,
            CheckReport: sessionFlow.SetupCheckReport,
            CheckSerial: sessionFlow.SetupCheckSerial,
            SessionStartBlocked: sessionFlow.IsStartBlocked,
            SessionDiskUnknown: sessionFlow.IsSessionDiskUnknown));
        viewModel.Containers.SuppressDisconnectedEmptyState = firstRun.SuppressDisconnectedEmptyState;
        viewModel.Containers.SuppressPrerequisiteBlockedEmptyState =
            firstRun.SuppressPrerequisiteBlockedEmptyState;
        if (noticeIsStorageRepairSuccess &&
            session is FirstRunSessionSetupState.EmptyPrivateRoot or FirstRunSessionSetupState.None)
        {
            Notice.IsOpen = false;
            noticeIsStorageRepairSuccess = false;
        }
        FirstRunSetupCard.Visibility =
            firstRun.ShowSetupCard && navigation.Current == NavigationDestination.Containers
                ? Visibility.Visible
                : Visibility.Collapsed;
        UpdateFirstRunFrameMargin();
        if (CurrentFirstRunStep()?.Step is { } step && step != shownFirstRunStep)
            QueueShowFirstRunStep();
    }

    private void FirstRunSetupCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFirstRunFrameMargin();
        QueueShowFirstRunStep();
    }

    private void FirstRunSetupContent_SizeChanged(object sender, SizeChangedEventArgs e) =>
        QueueShowFirstRunStep();

    private (FrameworkElement Step, FrameworkElement Button)? CurrentFirstRunStep() => firstRun switch
    {
        { PrerequisiteActionVisible: true } => (FirstRunPrerequisiteStep, FirstRunPrerequisiteButton),
        { StorageActionVisible: true } => (FirstRunStorageStep, FirstRunStorageButton),
        { SessionActionVisible: true } => (FirstRunSessionStep, FirstRunSessionButton),
        // While the steps run, the session step has no button. The step itself comes into view.
        { SessionStepWorking: true } => (FirstRunSessionStep, FirstRunSessionStep),
        _ => null
    };

    private void QueueShowFirstRunStep() =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowCurrentFirstRunStep);

    // A small window or large text can't show every step, so the card opens at the one that needs the user.
    private void ShowCurrentFirstRunStep()
    {
        if (closing || FirstRunSetupCard.Visibility != Visibility.Visible ||
            FirstRunSetupScrollViewer.ViewportHeight <= 0 || CurrentFirstRunStep() is not var (step, button))
            return;
        shownFirstRunStep = step;
        // Someone working elsewhere in the card keeps their place.
        if (FocusManager.GetFocusedElement(FirstRunSetupCard.XamlRoot) is DependencyObject focused &&
            focused != button && VisualTree.IsWithin(focused, FirstRunSetupContent))
            return;
        var stepTop = TopInCard(step);
        var buttonTop = TopInCard(button);
        FirstRunSetupScrollViewer.ChangeView(null, FirstRunCardLayout.OffsetToShow(
            Math.Min(stepTop, buttonTop),
            Math.Max(stepTop + step.ActualHeight, buttonTop + button.ActualHeight),
            FirstRunSetupScrollViewer.ViewportHeight,
            FirstRunSetupScrollViewer.VerticalOffset), null, disableAnimation: true);

        double TopInCard(FrameworkElement element) =>
            element.TransformToVisual(FirstRunSetupContent).TransformPoint(default).Y;
    }

    private void PageContentHost_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateFirstRunFrameMargin();

    private void ShellNoticeLayout_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateShellNoticeLayout();

    private void UpdateShellNoticeLayout()
    {
        var padding = PageLayoutGrid.Padding;
        var reservedHeight = PageHeader.ActualHeight + PageCommandLayout.ActualHeight +
            padding.Top + padding.Bottom + PageLayoutGrid.RowSpacing * 3;
        ShellActionNotices.MaxHeight =
            ShellNoticeLayout.MaximumHeight(PageLayoutGrid.ActualHeight, reservedHeight);
    }

    private void UpdateFirstRunFrameMargin()
    {
        FirstRunSetupCard.MaxHeight = FirstRunCardLayout.MaxCardHeight(PageContentHost.ActualHeight);
        ContentFrame.Margin = new Thickness(
            0,
            FirstRunSetupCard.Visibility == Visibility.Visible
                ? FirstRunSetupCard.ActualHeight
                : 0,
            0,
            0);
    }

    // The caption appears only for a version a successful discovery actually read; otherwise it stays collapsed.
    private void SetRuntimeVersion(string? version)
    {
        var known = !string.IsNullOrWhiteSpace(version);
        RuntimeText.Text = known
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, strings.GetString("ShellRuntimeVersion"), version)
            : "";
        RuntimeText.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        PaneFooterContext.Text = PaneFooterText.Compose(version, channelCapabilities.Channel, strings);
    }

    // The footer is the last voice. It waits until no operation runs and then for the pause that every status line waits,
    // so that a dialog or a result that the same operation ends in speaks first. Only the latest text is kept. A tick of a
    // window that is closing ends the timer and touches nothing.
    private void ScheduleSnapshotAnnouncement(string expectedText)
    {
        if (AppShutdown.HasBegun)
            return;
        footerAnnouncementText = expectedText;
        if (footerAnnouncement is null)
        {
            footerAnnouncement = DispatcherQueue.CreateTimer();
            footerAnnouncement.IsRepeating = false;
            footerAnnouncement.Tick += (_, _) => AppShutdown.Tick(AnnounceSnapshot, () => footerAnnouncement?.Stop());
        }
        footerAnnouncement.Stop();
        footerAnnouncement.Interval = StatusLineAnnouncement.Pause;
        footerAnnouncement.Start();
    }

    private void AnnounceSnapshot()
    {
        if (closing || inventory is null ||
            viewModel.Containers.InventoryState != ContainerInventoryState.Ready ||
            !string.Equals(SnapshotText.Text, footerAnnouncementText, StringComparison.Ordinal))
            return;
        if (busy)
        {
            footerAnnouncement!.Start();
            return;
        }
        // It stays silent when the page or a dialog says the same read. Any other dialog hides it, so it waits for that
        // dialog to close, and for the pause after it.
        var cover = VoiceOrder.FooterCover(
            viewModel.PageThatSpeaksForFooter(navigation.Current), ContentDialogPresenter.IsShowingOrJustClosed(Root.XamlRoot),
            ContentDialogPresenter.IsGivingResult(Root.XamlRoot));
        if (cover == StatusLineCover.Dialog)
        {
            footerAnnouncement!.Start();
            return;
        }
        if (cover == StatusLineCover.Said)
            return;
        SnapshotText.UpdateLayout();
        if (SnapshotText.ActualHeight <= 0)
            return;
        (FrameworkElementAutomationPeer.FromElement(SnapshotText)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(SnapshotText))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Containers_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (closing || args.PropertyName is not (nameof(ContainersViewModel.InventoryState) or
            nameof(ContainersViewModel.StaleReason)))
            return;
        pages.AgentSandboxes.IsSessionConnected = viewModel.Containers.InventoryState != ContainerInventoryState.Unknown;
        ApplySessionStatus();
    }

#if PODWIN_DIRECT
    Task<bool> DirectUpdates.IUpdateConsent.ConfirmDownloadAsync(string version, CancellationToken cancellationToken) =>
        busy || closing || closePending
            ? Task.FromResult(false)
            : ContentDialogPresenter.ConfirmAsync(
                Root.XamlRoot, DistributionConsentText.DirectDownload(strings, version), cancellationToken);

    async Task<bool> DirectUpdates.IUpdateConsent.ConfirmRestartAsync(string version, CancellationToken cancellationToken)
    {
        if (busy || closing || closePending || sessionFlow.IsBusy)
            return false;
        var target = ownedSession.Lifecycle?.Target;
        var confirmed = await ContentDialogPresenter.ConfirmAsync(
            Root.XamlRoot, DistributionConsentText.DirectRestart(strings, version, target), cancellationToken);
        if (confirmed)
            updateConfirmedTarget = target;
        return confirmed;
    }

    async Task<DirectUpdates.ConsentOutcome> DirectUpdates.IUpdateConsent.RequestDownloadAsync(
        string version, CancellationToken cancellationToken)
    {
        if (busy || closing || closePending || Root.XamlRoot is null)
            return DirectUpdates.ConsentOutcome.Refused;
        return await ((DirectUpdates.IUpdateConsent)this).ConfirmDownloadAsync(version, cancellationToken)
            ? DirectUpdates.ConsentOutcome.Accepted : DirectUpdates.ConsentOutcome.Declined;
    }

    async Task<DirectUpdates.ConsentOutcome> DirectUpdates.IUpdateConsent.RequestRestartAsync(
        string version, CancellationToken cancellationToken)
    {
        if (busy || closing || closePending || sessionFlow.IsBusy || Root.XamlRoot is null)
            return DirectUpdates.ConsentOutcome.Refused;
        return await ((DirectUpdates.IUpdateConsent)this).ConfirmRestartAsync(version, cancellationToken)
            ? DirectUpdates.ConsentOutcome.Accepted : DirectUpdates.ConsentOutcome.Declined;
    }

    async Task DirectUpdates.IUpdateConsent.ReportRestartFailedAsync(CancellationToken cancellationToken)
    {
        if (Root.XamlRoot is not { } root)
            return;
        var message = strings.GetString("ShellUpdateRestartFailedMessage");
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = DialogTheme.Of(root),
            Title = strings.GetString("ShellUpdateRestartFailedTitle"),
            Content = new RestartFailureDialogContent(message),
            CloseButtonText = strings.GetString("ShellUpdateRestartFailedClose"),
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetFullDescription(dialog, message);
        await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);
    }

    private async Task PrepareUpdateRestartAsync(CancellationToken token)
    {
        if (sessionFlow.IsBusy)
            throw new DirectUpdates.UpdateRestartRefusedException(
                DirectUpdates.UpdateRestartRefusalReason.SessionBusy);
        if (busy || closing || closePending || token.IsCancellationRequested ||
            ownedSession.Lifecycle?.Target != updateConfirmedTarget)
            throw new DirectUpdates.UpdateRestartRefusedException(
                DirectUpdates.UpdateRestartRefusalReason.NotReady);
        // Failures after teardown dispatch are unrecoverable; a busy rejection before dispatch keeps the app open.
        await DirectUpdates.UpdateRestartPreparation.PrepareAsync(ownedSession.Lifecycle, updateConfirmedTarget,
            async cancellation =>
            {
                await serviceLifetime.CloseSandboxesAsync(cancellation);
                await shutdown.ShutdownAsync(updateConfirmedTarget, cancellation);
            }, token);
        ClearConnection();
        closing = true;
        AppShutdown.Begin();
        UpdateControls();
        await CapturePlacementAsync();
        lifetime.Cancel();
        await serviceLifetime.ShutdownAsync(updateConfirmedTarget, CancellationToken.None);
        close.MarkClosed();
    }
#endif

    private bool noticeIsDiscovery;
    private bool noticeIsPullFailure;

    // A confirmed new pull supersedes only a still-current pull-failure notice; any later notice owns the bar.
    private void CloseStalePullFailureNotice()
    {
        if (!noticeIsPullFailure)
            return;
        noticeIsPullFailure = false;
        Notice.IsOpen = false;
    }

    // alwaysOpen: the person asked for something that changed nothing and must see why, so the notice opens although it is
    // informational. A notice that is open stays open, and the result that replaces it is said through the bar's peer.
    private void SetNotice(
        InfoBarSeverity severity, string title, string message, bool discoveryNotice = false,
        bool alwaysOpen = false)
    {
        noticeIsDiscovery = discoveryNotice;
        noticeIsPullFailure = false;
        noticeIsClose = false;
        noticeIsStorageRepairSuccess = false;
        NoticeRepairAccessButton.Visibility = Visibility.Collapsed;
        NoticeUserGuideLink.Visibility = Visibility.Collapsed;
        NoticeConnectPodWinSessionButton.Visibility = Visibility.Collapsed;
        ApplyNoticeChrome();
        ApplyFirstRunSetup();
        var wasOpen = Notice.IsOpen;
        Notice.Severity = severity;
        Notice.Title = title;
        Notice.Message = message;
        Notice.IsOpen = alwaysOpen || severity is InfoBarSeverity.Warning or InfoBarSeverity.Error ||
            discoveryNotice && viewModel.Discovery.RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc;
        // WinUI says a bar that opens and nothing for a result that replaces an open one, such as a second failed check.
        // That result is said through the bar's peer, as the result banner does.
        if (wasOpen && Notice.IsOpen)
            Controls.InfoBarVoice.SayChange(Notice, title, message, Controls.InfoBarVoice.ShellNotice);
        // The notice is the result banner of what the person just did, so it says a failure. The card shows the same
        // failure in its own words, and its line stays silent: what it shows counts as read.
        if (Notice.IsOpen && severity is InfoBarSeverity.Warning or InfoBarSeverity.Error &&
            FirstRunSetupCard.Visibility == Visibility.Visible)
            Controls.LiveText.ShowQuietly(FirstRunSessionStatusText, firstRun.SessionStatus);
        if (severity == InfoBarSeverity.Error)
            DispatcherQueue.TryEnqueue(() => Notice.StartBringIntoView(new BringIntoViewOptions
            {
                VerticalAlignmentRatio = 0
            }));
    }

    private void ShowOperationFailureNotice(Exception failure)
    {
        var notice = OperationErrorBoundary.OperationFailureNotice(failure, strings);
        SetNotice(InfoBarSeverity.Error, notice.Title, notice.Message);
    }

    private async Task OpenRuntimeUnavailableGuideAsync(Control opener)
    {
        var token = lifetime.Token;
        if (opener.XamlRoot is not { } xamlRoot || token.IsCancellationRequested)
            return;
        try
        {
            using var dialog = new UserGuideDialog(
                strings, UserGuideViewModel.LimitsSectionTitle)
            {
                XamlRoot = xamlRoot,
                RequestedTheme = DialogTheme.Of(xamlRoot)
            };
            await ContentDialogPresenter.ShowAsync(dialog, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        if (!token.IsCancellationRequested && opener.XamlRoot is not null)
            opener.Focus(FocusState.Programmatic);
    }

    private async void RuntimeUnavailableLearn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Control opener)
            await OpenRuntimeUnavailableGuideAsync(opener);
    }

    private void RuntimeUnavailableSettings_Click(object sender, RoutedEventArgs e) =>
        navigation.NavigateCommand.Execute(NavigationDestination.Settings);

    private async void UserGuide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Control opener)
            await OpenUserGuideAsync(opener);
    }

    private async Task OpenUserGuideAsync(Control? opener = null)
    {
        var token = lifetime.Token;
        if (Root.XamlRoot is not { } xamlRoot || token.IsCancellationRequested)
            return;
        try
        {
            using var dialog = new UserGuideDialog(strings)
            {
                XamlRoot = xamlRoot,
                RequestedTheme = DialogTheme.Of(xamlRoot)
            };
            await ContentDialogPresenter.ShowAsync(dialog, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        if (!token.IsCancellationRequested && opener?.XamlRoot is not null)
            opener.Focus(FocusState.Programmatic);
    }

    private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (PageTitle is null)
            return;
        if (args.IsSettingsSelected)
            navigation.NavigateCommand.Execute(NavigationDestination.Settings);
        else if (Enum.TryParse<NavigationDestination>(args.SelectedItemContainer?.Tag as string, true, out var destination))
            navigation.NavigateCommand.Execute(destination);
    }

    private async void Navigation_ItemInvoked(
        NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (ReferenceEquals(args.InvokedItemContainer, HelpNavigationItem))
        {
            await OpenUserGuideAsync(HelpNavigationItem);
            Navigation.SelectedItem = navigation.Current == NavigationDestination.Settings
                ? Navigation.SettingsItem
                : Navigation.MenuItems.OfType<NavigationViewItem>().Single(item =>
                    string.Equals(
                        item.Tag as string,
                        navigation.Current.ToString(),
                        StringComparison.OrdinalIgnoreCase));
        }
    }

    private void ApplyNavigation()
    {
        var page = navigation.Current;
        Navigation.SelectedItem = page == NavigationDestination.Settings
            ? Navigation.SettingsItem
            : Navigation.MenuItems.OfType<NavigationViewItem>().Single(item =>
                string.Equals(item.Tag as string, page.ToString(), StringComparison.OrdinalIgnoreCase));
        ShellTitleBar.IsBackButtonEnabled = navigation.CanGoBack;
        // NavigationService is the sole history authority, including keyboard Back.
        ContentFrame.Navigate(ShellPages.PageType(page), pages);
        PageTitle.Text = strings.GetString($"CommandPalette{page}");
        PageDescription.Text = page switch
        {
            NavigationDestination.Images => strings.GetString("ShellDescriptionImages"),
            NavigationDestination.Compose => strings.GetString("ShellDescriptionCompose"),
            NavigationDestination.Settings => strings.GetString("ShellDescriptionSettings"),
            NavigationDestination.AgentSandboxes => strings.GetString("AgentSandboxesDescription"),
            NavigationDestination.Volumes => strings.GetString("ShellDescriptionVolumes"),
            NavigationDestination.Networks => strings.GetString("ShellDescriptionNetworks"),
            NavigationDestination.Environment => strings.GetString("ShellDescriptionEnvironment"),
            _ => strings.GetString("ShellDescriptionContainers")
        };
        if (Navigation.DisplayMode == NavigationViewDisplayMode.Minimal)
            Navigation.IsPaneOpen = false;
        ApplyFirstRunSetup();
    }

    private void ShellTitleBar_BackRequested(TitleBar sender, object args) =>
        navigation.GoBackCommand.Execute(null);

    private void ShellTitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        Navigation.IsPaneOpen = !Navigation.IsPaneOpen;
        // The title bar names its pane toggle once and never reports the pane's state, so announce it.
        var announcement = Navigation.IsPaneOpen
            ? strings.GetString("ShellNavigationPaneOpened")
            : strings.GetString("ShellNavigationPaneClosed");
        var peer = FrameworkElementAutomationPeer.FromElement(sender)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(sender);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.MostRecent, announcement, "PodWin.NavigationPane");
    }

    private void NavigationAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = paletteHost.TryNavigateShortcut(
            (int)sender.Key - (int)Windows.System.VirtualKey.Number0);
    }

    private async void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var control = IsKeyDown(VirtualKey.Control);
        var menu = IsKeyDown(VirtualKey.Menu);
        var shift = IsKeyDown(VirtualKey.Shift);
        if (args.Key == (VirtualKey)188 && control && !menu && !shift)
        {
            args.Handled = paletteHost.TryNavigateShortcut(NavigationShortcutMap.CommaKeyCode);
            return;
        }
        if (!NavigationShortcuts.IsCommandPalette(args.Key == VirtualKey.K, control, menu, shift))
            return;

        args.Handled = true;
        await paletteHost.ShowAsync();
    }

    private static bool IsKeyDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private async void CommandPaletteAccelerator_Invoked(
        KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await paletteHost.ShowAsync();
    }

    private async void UserGuideAccelerator_Invoked(
        KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await OpenUserGuideAsync();
    }

    private void ShowContainer(ContainerSummary container)
    {
        navigation.NavigateCommand.Execute(NavigationDestination.Containers);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ContentFrame.Content is ContainersPage page)
                page.FocusPaletteResult(container);
        });
    }

    private async void CommandPaletteButton_Click(object sender, RoutedEventArgs e) =>
        await paletteHost.ShowAsync();

    private void BackAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        navigation.GoBackCommand.Execute(null);
        args.Handled = true;
    }

    private void Navigation_PaneChanged(NavigationView sender, object args)
    {
        if (PaneFooterContent is not null)
            PaneFooterContent.Visibility = sender.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TextScaleFactor_Changed(Windows.UI.ViewManagement.UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!closing)
            {
                ApplyNavigationPaneTextScale(sender.TextScaleFactor);
                ApplyTitleBarLayout();
                ScheduleTitleBarPassthroughRefresh();
            }
        });

    private void ApplyNavigationPaneTextScale(double textScaleFactor) =>
        Navigation.OpenPaneLength = NavigationPaneLayout.OpenPaneWidth(
            textScaleFactor,
            navigationPaneBaseWidth,
            navigationPaneMaximumWidth);

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Appearance))
            ApplyAppearance();
    }

    private async void Logs_Click(object sender, RoutedEventArgs e) => await ShowLogsAsync(null);

    /// <summary>
    /// Opens the log at an entry, or at the list. It only reads the log, so it works while an operation runs and without a session.
    /// </summary>
    private async Task ShowLogsAsync(LogEntryKey? entry)
    {
        var token = lifetime.Token;
        if (Root.XamlRoot is not { } xamlRoot || token.IsCancellationRequested)
            return;
#if PODWIN_UI_SMOKE
        ILogFiles files = NativeSmokeRuntime.Instance.LogFiles;
#else
        ILogFiles files = new LogFolder(diagnostics.DirectoryPath);
#endif
        try
        {
            await ContentDialogPresenter.ShowOwnedAsync(xamlRoot,
                () => new LogViewerDialog(new(new(files, diagnostics.Log?.Recent), strings, entry), strings,
                    TryOpenLogsFolderAsync, () => AppWindow.Id) { XamlRoot = xamlRoot },
                // Not before: when another dialog is open, this one doesn't come, and the errors stay new.
                prepare: _ => newLogErrors.Seen(), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Window closure cancels this dialog.
        }
    }

    private async Task OpenLogsFolderAsync()
    {
        if (!await TryOpenLogsFolderAsync())
            SetNotice(InfoBarSeverity.Error, strings.GetString("ShellLogsFolderTitle"),
                strings.GetString("ShellLogsFolderMessage"));
    }

    private async Task<bool> TryOpenLogsFolderAsync()
    {
        try
        {
            Directory.CreateDirectory(diagnostics.DirectoryPath);
            var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(diagnostics.DirectoryPath);
            return await Windows.System.Launcher.LaunchFolderAsync(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private void ApplyAppearance()
    {
        Root.RequestedTheme = settings.Appearance switch
        {
            Appearance.Light => ElementTheme.Light,
            Appearance.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        AppWindow.TitleBar.PreferredTheme = Root.RequestedTheme switch
        {
            ElementTheme.Light => Microsoft.UI.Windowing.TitleBarTheme.Light,
            ElementTheme.Dark => Microsoft.UI.Windowing.TitleBarTheme.Dark,
            _ => Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode
        };
    }
}
