using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class ImagesPage : Page, ICommandPaletteInventoryRefresh, IStarterLaunchPage
{
    private ShellPages pages = null!;
    private bool synchronizingRows;
    private readonly HumanSandboxTrialEntryPoint trialEntryPoint = new();
    private readonly HumanSandboxTrialResultState trialResult = new();
    private readonly UISettings uiSettings = new();
    private readonly FocusRestoration pullFocus = new();
    private readonly FocusRestoration emptyStateReadFocus = new();
    private readonly ImagesControlsCapState imagesControlsCap = new();
    private readonly InventoryRows rows;
    private readonly RefreshPlaceKeeper refreshPlace;
    public ImagesViewModel ViewModel { get; private set; } = null!;
    public SessionSwitchViewModel SessionSwitch { get; private set; } = null!;
    public bool ShowsImagePull { get; private set; }
    public bool ShowsImageLoad { get; private set; }
    public static bool Both(bool first, bool second) => first && second;

    public static Visibility KnownUsageVisibility(bool unknown) =>
        unknown ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility UnknownUsageVisibility(bool unknown) =>
        unknown ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ImagePullOpenVisibility(bool supported, EmptyStateActionKind emptyStateAction) =>
        supported && emptyStateAction is not (EmptyStateActionKind.Connect or EmptyStateActionKind.Unavailable)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public static Visibility ImagePullVisibility(bool supported, bool otherwiseVisible) =>
        supported && otherwiseVisible ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Invert(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    // An empty line would still take up the space that a result needs at large text sizes.
    public static Visibility VisibleWithText(string text) =>
        string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    public static string FormatImageSize(string size) => ImagesViewModel.FormatSize(size);
    public ImagesPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        RefreshFocusReturn.Attach(RefreshButton);
        InventoryColumnHeaders.Attach(ImageInventoryHeader, ImageList);
        rows = new(ImageInventoryHeader, ImageList, InventoryRowLayout.ImagesColumnsWidth,
            item => InventoryRowIdentity.For((ImageListItem)item, pages.Strings));
        // Images keep their place only when a refresh brings the same rows, as Volumes and Networks do.
        refreshPlace = new(this, ImageList, item => InventoryRowIdentity.KeyOf((ImageListItem)item),
            RefreshRowsPolicy.SameRowsOnly);
        // Rows settle first, because stacked rows leave more of the page to the controls.
        ImagesLayout.SizeChanged += (_, _) => UpdateImagesControlsCap();
        // An open result takes the room that it needs, so the cap follows it as it opens, closes and wraps. A result that
        // closes is collapsed, which skips the layout step that raises SizeChanged, so the bar says so itself. Without
        // that, the larger cap would stay until the next resize.
        ImagesOutcomeBar.RevealWith = ImagesToolbar;
        // The toolbar wraps with the width of the page and the length of the labels, so the line of the Pull and Load buttons
        // is not always its last one.
        ImagesOutcomeBar.RevealButtons = [ImagesPullOpenButton, ImagesLoadOpenButton];
        // Everything above the list is one stack: the toolbar, which wraps with the width of the page, the length of its labels
        // and the style of its buttons, the bar that tells that the session changed, and the result. When any of them opens,
        // closes, wraps or grows, the result moves or changes size, and the room that the controls need goes with it. So the
        // cap follows the stack, and a result whose reveal already ran out is brought into view again.
        ImagesControlsStack.SizeChanged += (_, _) =>
        {
            UpdateImagesControlsCap();
            ImagesOutcomeBar.Reframe();
        };
        ImagesOutcomeBar.ResultChanged += (_, _) =>
        {
            ImagesOutcomeBar.UpdateLayout();
            UpdateImagesControlsCap();
        };
        // The cap that the page gives its controls changes after the reveal of a result ran out: a result that opens in a
        // layout that is not final, a toolbar that wraps, a window that resizes. The reveal looked at the layout before. So
        // the result is brought into view again whenever its room changes, and when the page is back with its viewer at the
        // start, unless the person took over.
        ImagesOutcomeBar.ReframesResult = true;
        ImagesControlsViewport.SizeChanged += (_, _) => ImagesOutcomeBar.Reframe();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        MarkShown();
        ImageRowText.Use(pages.Strings);
        ShowsImagePull = pages.ChannelCapabilities.ShowsImagePull;
        ShowsImageLoad = pages.ChannelCapabilities.ShowsImageLoad;
        ViewModel = pages.Main.Images;
        SessionSwitch = pages.SessionSwitch;
        ViewModel.PropertyChanged += Images_PropertyChanged;
        ViewModel.Pull.PropertyChanged += Pull_PropertyChanged;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        UpdateTrialResultAffordance();
        UpdatePullOpenAccent();
        Bindings.Update();
        SynchronizeRows();
        UpdateImagesControlsCap();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        isShown = false;
        pullFocus.Cancel();
        ViewModel.Pull.PropertyChanged -= Pull_PropertyChanged;
        updatesFocus.Cancel();
        emptyStateReadFocus.Cancel();
        ViewModel.PropertyChanged -= Images_PropertyChanged;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        base.OnNavigatedFrom(e);
    }

    private void TextScaleFactor_Changed(UISettings sender, object args)
    {
        var newScale = uiSettings.TextScaleFactor;
        if (!imagesControlsCap.ShouldRecompute(newScale))
            return;
        DispatcherQueue.TryEnqueue(UpdateImagesControlsCap);
    }

    private void UpdateRows() => rows.Update(ImagesLayout.ActualWidth, uiSettings.TextScaleFactor);

    private void UpdateImagesControlsCap()
    {
        UpdateRows();
        var cap = imagesControlsCap.TryApply(
            ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked, ImagesOutcomeBar.MeasureSpace());
        if (cap is { } appliedCap && Math.Abs(ImagesControlsViewport.MaxHeight - appliedCap) >= 0.5)
        {
            // The list changes height with the controls. The person's place in it stays.
            rows.KeepPlace(() => ImagesControlsViewport.MaxHeight = appliedCap);
        }
#if PODWIN_UI_SMOKE
        PublishSplit();
#endif
    }

#if PODWIN_UI_SMOKE
    // For the smoke harness: where the page split its height between the controls and the list. Cap is what the controls
    // got, Usual what they get with no result open at this height, and Result whether one is open. After a result has
    // closed the two have to be the same. Room is one whole stacked row with the gap above it, and Floor half of that: what
    // the list keeps, by the rule on ImagesVerticalBudget. Viewer, Port, Extent and Offset are what the viewer of the controls
    // measured for itself: its own height, the height of what it shows, its content and where it is scrolled. Clips says
    // for each parent up to the page its type, its height, the height of its Clip and how far the bottom of the viewer
    // reaches past it. A run that fails prints them, so that it says whether the viewer is laid out taller than what shows.
    private void PublishSplit()
    {
        if (!viewerWatched)
        {
            viewerWatched = true;
            ImagesControlsViewport.SizeChanged += (_, _) => PublishSplit();
            ImagesControlsViewport.ViewChanged += (_, args) =>
            {
                if (!args.IsIntermediate)
                    PublishSplit();
            };
        }
        var usual = ImagesVerticalBudget.ControlCap(ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked);
        var room = ImagesVerticalBudget.ListRoom(uiSettings.TextScaleFactor, rows.IsStacked);
        var floor = ImagesVerticalBudget.ListRoomAtFloor(uiSettings.TextScaleFactor, rows.IsStacked);
        var result = ImagesOutcomeBar.Visibility == Visibility.Visible ? "open" : "closed";
        AutomationProperties.SetItemStatus(ImagesLayout, FormattableString.Invariant(
            $"NativeSmokeImagesSplit;Cap={ImagesControlsViewport.MaxHeight};Usual={usual};Host={ImagesLayout.ActualHeight};Room={room};Floor={floor};Result={result};Viewer={ImagesControlsViewport.ActualHeight};Port={ImagesControlsViewport.ViewportHeight};Extent={ImagesControlsViewport.ExtentHeight};Offset={ImagesControlsViewport.VerticalOffset};Clips={ViewerClips()}"));
    }

    private bool viewerWatched;

    private string ViewerClips()
    {
        try
        {
            var clips = new List<string>();
            for (var node = VisualTreeHelper.GetParent(ImagesControlsViewport); node is not null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is not FrameworkElement parent)
                    continue;
                var past = ImagesControlsViewport.TransformToVisual(parent)
                    .TransformPoint(new Windows.Foundation.Point(0, ImagesControlsViewport.ActualHeight)).Y - parent.ActualHeight;
                var clip = parent.Clip is { } geometry
                    ? geometry.Rect.Height.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                    : "none";
                clips.Add(FormattableString.Invariant($"{(parent.Name.Length > 0 ? parent.Name : "-")}:{parent.ActualHeight:0.#}:{clip}:{past:0.#}"));
                if (parent is Page)
                    break;
            }
            return string.Join('|', clips);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return "unknown";
        }
    }
#endif

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) => action switch
    {
        EmptyStateActionKind.Connect => "ImagesConnectSession",
        EmptyStateActionKind.ClearFilters => "ImagesClearFilters",
        EmptyStateActionKind.Refresh => "ImagesEmptyStateRefresh",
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
                    ImagesSearch.Focus(FocusState.Programmatic);
                break;
            case EmptyStateActionKind.Refresh:
                RefreshFromEmptyState();
                break;
        }
    }

    // The read hides the button of the empty state while it has the focus, so the focus goes to the other button that reads the list.
    private async void RefreshFromEmptyState()
    {
        await ExecuteAsync();
        FocusRestorer.Return(emptyStateReadFocus, RefreshButton);
    }

    private void EmptyStateConnect_Click(object sender, RoutedEventArgs e) => pages.ConnectOrOpenSession();

    private void SessionSwitch_Click(object sender, RoutedEventArgs e) => RequestSessionSwitchAction();

    // One label and one command for the bar and the Pull dialog: the switch when it is offered, otherwise the
    // session controls, which already carry the text and action for that case.
    private void RequestSessionSwitchAction()
    {
        pullFocus.Cancel();
        if (SessionSwitch.Action == SessionSwitchAction.Switch)
            pages.SwitchToPodWinSession();
        else
            pages.OpenSessionControls();
    }

    // Load and Run need the PodWin session. While the connection can't serve them, one dialog says why, names the real
    // cause, and offers the same action as the bar and the Pull dialog. Cancel is the default and changes nothing. True
    // means that the person chose the action, which moves focus itself, so the caller must not restore it.
    private async Task<bool> ExplainSessionNeedAsync(string titleKey)
    {
        try
        {
            var chosen = await ContentDialogPresenter.ConfirmAsync(
                XamlRoot, SessionConsentText.SessionNeeded(pages.Strings, titleKey, SessionSwitch),
                pages.AppLifetimeToken,
                dialog => AutomationProperties.SetAutomationId(dialog, "SessionNeededDialog"));
            if (chosen)
                RequestSessionSwitchAction();
            return chosen;
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            return true;
        }
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();

    private async void Outcome_RefreshRequested(object? sender, EventArgs e)
    {
        if (ViewModel.Outcome.Session is { } session)
            await pages.RefreshResultAsync(session);
    }

    private void ImageLoadCleanupWarning_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        // Only the close button dismisses; the binding also closes the bar when the warning clears.
        if (args.Reason == InfoBarCloseReason.CloseButton)
            ViewModel.Load.DismissCleanupWarning();
    }

    // The picker, consent dialog and dispatch all live in pages.LoadImageAsync; this only drives progress and focus.
    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!ShowsImageLoad || !ViewModel.IsImageLoadAvailable)
            return;
        var lifetime = pages.AppLifetimeToken;
        pullFocus.Cancel();
        if (SessionSwitch.Need != SessionNeed.None)
        {
            if (!await ExplainSessionNeedAsync("SessionNeedLoadTitle"))
                FocusRestorer.Return(pullFocus, ImagesLoadOpenButton);
            return;
        }
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Tick += (_, _) => ViewModel.Load.UpdateProgress();
        timer.Start();
        try
        {
            await pages.LoadImageAsync();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            timer.Stop();
        }
        FocusRestorer.Return(pullFocus, ImagesLoadOpenButton);
    }

    public bool CanExecute => ViewModel?.CanRefresh == true;

    public Task ExecuteAsync() =>
        // The person asked for this read, so the lines that report it say it even when it reads the same as the last one,
        // for as long as the request lasts. The list is looked at first, and put back when the read brought the same rows.
        LiveText.Confirming(
            () => refreshPlace.KeepAsync(pages.RefreshAsync), ImagesInventoryStatusLine, ImagesPullInventoryStatusLine);
    internal void FocusPaletteResult(ImageListItem image)
    {
        ViewModel.SearchForPaletteResult(image);
        ImagesSearch.Focus(FocusState.Programmatic);
    }

    private void ImageList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is ImageListItem named ? ImagesViewModel.RowAccessibleName(named, pages.Strings) : "");
        // A recycled container must not keep the previous row's identifier.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(args.ItemContainer,
            !args.InRecycleQueue && args.Item is ImageListItem identified ? identified.RowAutomationId : "");
    }

    private void ImageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!synchronizingRows)
            ViewModel.SelectedImage = ImageList.SelectedItem as ImageListItem;
    }

    private void Images_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImagesViewModel.Items))
            SynchronizeRows();
        else if (e.PropertyName == nameof(ImagesViewModel.SelectedImage))
            SynchronizeSelection();
        if (e.PropertyName is nameof(ImagesViewModel.Items) or nameof(ImagesViewModel.InventoryState))
            ImagesActionStatus.Text = "";
    }

    private void Pull_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImagePullViewModel.IsOwnerRunning))
            UpdatePullOpenAccent();
        if (e.PropertyName == nameof(ImagePullViewModel.IsPulling))
            UpdatePullOpenAccent();
    }

    private void UpdatePullOpenAccent()
    {
        var key = ViewModel.Pull.IsOwnerRunning && ViewModel.Pull.IsIdle
            ? "ImagesPullOpenAccentStyle" : "ImagesPullOpenDefaultStyle";
        var style = (Style)Resources[key];
        if (ReferenceEquals(ImagesPullOpenButton.Style, style))
            return;
        var focus = ImagesPullOpenButton.FocusState;
        ImagesPullOpenButton.Style = style;
        // The button keeps the focus that it had, and the view stays where it is (see FocusRestorer.Return).
        if (focus != FocusState.Unfocused)
            ImagesPullOpenButton.Focus(FocusState.Programmatic);
    }

    // Replacing ItemsSource can clear the native selection; the view model decides what survives.
    private void SynchronizeRows()
    {
        synchronizingRows = true;
        try { ImageList.ItemsSource = ViewModel.Items; }
        finally { synchronizingRows = false; }
        SynchronizeSelection();
    }

    private void SynchronizeSelection()
    {
        if (!ReferenceEquals(ImageList.SelectedItem, ViewModel.SelectedImage))
            ImageList.SelectedItem = ViewModel.SelectedImage;
    }

    private void RowActions_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout menu)
            return;
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
        {
            if (item.Tag is ImageListItem tagged && AutomationProperties.GetAutomationId(item) == tagged.AddTagAutomationId)
            {
                ShowImageTagEntry(item, tagged);
                continue;
            }
            if (item.Tag is not ImageListItem row || !ViewModel.CanUseIdentity(row))
            {
                item.IsEnabled = false;
                continue;
            }
            item.IsEnabled = AutomationProperties.GetAutomationId(item) switch
            {
                var id when id == row.CopyReferenceAutomationId => !IsDangling(row),
                var id when id == row.UsedByAutomationId => row.ContainerCount > 0,
                var id when id == row.RunAutomationId => ShowsContainerRun(row),
                var id when id == row.RemoveAutomationId => ViewModel.CanRemove(row),
                var id when id == row.TryInSandboxAutomationId => TrialUnavailableReason() is null,
                _ => true
            };
            if (AutomationProperties.GetAutomationId(item) == row.RunAutomationId)
                item.Visibility = ShowsContainerRun(row) ? Visibility.Visible : Visibility.Collapsed;
            if (AutomationProperties.GetAutomationId(item) == row.TryInSandboxAutomationId)
            {
                var reason = TrialUnavailableReason();
                AutomationProperties.SetHelpText(item, reason ?? "");
                ToolTipService.SetToolTip(item, reason);
            }
            if (AutomationProperties.GetAutomationId(item) == row.RemoveAutomationId && !item.IsEnabled)
            {
                var reason = ViewModel.RemoveUnavailableReason(row);
                AutomationProperties.SetHelpText(item, reason);
                ToolTipService.SetToolTip(item, reason);
            }
        }
    }

    // The entry is hidden while no PC has a row to tag. On a PC that has one, it is off, with its reason, for any connection but the
    // running PodWin session: only that one has a route that can finish.
    private void ShowImageTagEntry(MenuFlyoutItem item, ImageListItem row)
    {
        var state = ImageTagMenuState.For(
            pages.ChannelCapabilities.ShowsImageTag, ViewModel.CanUseIdentity(row), pages.ImageTagUnavailableReason());
        item.Visibility = state.Visible ? Visibility.Visible : Visibility.Collapsed;
        item.IsEnabled = state.Enabled;
        AutomationProperties.SetHelpText(item, state.Reason ?? "");
        ToolTipService.SetToolTip(item, state.Reason);
    }

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanUseIdentity(row))
            return;
        await ShowDetailsAsync(row);
    }

    private async void ImageList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement source || IsInsideButton(source))
            return;
        if (source.DataContext is ImageListItem row && ViewModel.CanUseIdentity(row))
            await ShowDetailsAsync(row);
    }

    private static bool IsInsideButton(DependencyObject source)
    {
        for (DependencyObject? current = source; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is ButtonBase)
                return true;
        return false;
    }

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } || !ViewModel.CanUseIdentity(row))
            return;
        Copy(row.Id, "ImagesActionIdCopied");
    }

    private void CopyReference_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanUseIdentity(row) || IsDangling(row))
            return;
        Copy(row.Reference, "ImagesActionReferenceCopied");
    }

    private async void UsedBy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanUseIdentity(row) || row.ContainerCount is not > 0)
            return;
        await ShowDetailsAsync(row, selectUsedBy: true);
    }

    private bool ShowsImageTag(ImageListItem row) =>
        pages.ChannelCapabilities.ShowsImageTag && ViewModel.CanUseIdentity(row);

    private bool ShowsContainerRun(ImageListItem row) =>
        pages.ChannelCapabilities.ShowsContainerRun && ViewModel.CanUseIdentity(row) && !IsDangling(row);

    private int runInFlight;

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } || !ShowsContainerRun(row) ||
            Interlocked.CompareExchange(ref runInFlight, 1, 0) != 0)
            return;
        try
        {
            ImagesActionStatus.Text = "";
            if (SessionSwitch.Need != SessionNeed.None)
            {
                await ExplainSessionNeedAsync("SessionNeedRunTitle");
                return;
            }
            var model = pages.CreateContainerRunViewModel(row);
            await model.LoadStarterFactsAsync(pages.AppLifetimeToken);
            ContainerRunDialog? dialog = null;
            await ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => dialog = new ContainerRunDialog(model) { RequestedTheme = ActualTheme },
                prepare: null, pages.AppLifetimeToken);
            if (dialog?.Accepted != true)
                return;
            var flow = await pages.RunContainerAsync(model, XamlRoot);
            if (flow.Status == ContainerRunFlowStatus.Completed && !pages.AppLifetimeToken.IsCancellationRequested)
                await ContainerRunResultDialog.PresentAsync(XamlRoot, pages, model.Target, flow);
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            // Window closure cancels this dialog flow.
        }
        finally
        {
            Volatile.Write(ref runInFlight, 0);
        }
    }

    private async void AddTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } || !ShowsImageTag(row) ||
            pages.ImageTagUnavailableReason() is not null)
            return;
        ImagesActionStatus.Text = "";
        var model = pages.CreateImageTagViewModel(row);
        ImageTagDialog? dialog = null;
        var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot,
            () => dialog = new ImageTagDialog(model) { RequestedTheme = ActualTheme },
            prepare: null, pages.AppLifetimeToken);
        // The dialog was the consent: its second step names the exact image, the exact name and the session. Cancel adds nothing.
        if (!shown || dialog?.Accepted != true)
            return;
        var run = await pages.TagImageAsync(model);
        if (!pages.AppLifetimeToken.IsCancellationRequested)
            ViewModel.Outcome.Show(model.Report(run), model.TargetSession, run.Refresh);
    }

    private async void TryInSandbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanUseIdentity(row))
            return;
        await StartTrialAsync(row);
    }

    // The trial of one image, whether it starts from the menu of its row or from the link under a starter in the Pull image dialog.
    private async Task StartTrialAsync(ImageListItem row)
    {
        // The last trial's sandbox may have stopped by itself when its lifetime ended, so the registry is asked first. A sandbox
        // that is stopping or stopped is not live: the trial then names it in its review, which lets go of it first once confirmed.
        await trialResult.RefreshAsync(CancellationToken.None);
        if (trialResult.IsRunning)
        {
            LiveText.Say(ImagesActionStatus, pages.Strings.GetString("ImagesTrialResultStillLive"));
            UpdateTrialResultAffordance();
            return;
        }
        if (!await trialEntryPoint.TryRunAsync(() => TryInSandboxAsync(row)))
        {
            LiveText.Say(ImagesActionStatus, pages.Strings.GetString("ImagesTrialRunInProgress"));
        }
    }

    private string? TrialUnavailableReason() =>
        HumanSandboxTrialQualification.UnavailableText(pages.Strings, pages.HumanSandboxTrialAvailability);

    private async Task TryInSandboxAsync(ImageListItem row)
    {
        HumanSandboxTrialViewModel? trial = null;
        string? reference = null;
        var lifetime = pages.AppLifetimeToken;
        try
        {
            var (unavailable, resolved) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
                pages.Strings, pages.HumanSandboxTrialAvailability, row.Image,
                () => LiveText.Say(ImagesActionStatus, pages.Strings.GetString("ImagesTrialResolvingReference")),
                _ => pages.InspectImageAsync(row.Image, lifetime), lifetime);
            if (unavailable is not null || resolved is not { } image)
            {
                LiveText.Say(ImagesActionStatus, unavailable ?? "");
                return;
            }
            trial = pages.CreateHumanSandboxTrial();
            trial.SelectedImage = image;
            HumanSandboxTrialLaunchFlow.TrySelectReference(image, out reference);

            HumanSandboxTrialProgressContent.Content = new HumanSandboxTrialProgressView(trial);
            HumanSandboxTrialResultButton.Visibility = Visibility.Collapsed;
            HumanSandboxTrialProgressHost.Visibility = Visibility.Visible;
            var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
                trial,
                reference ?? pages.Strings.GetString("ImagesTrialReferenceUnavailable"),
                trialResult,
                () => XamlRoot is { } root && ContentDialogPresenter.IsShowing(root),
                ShowTrialResultAsync,
                lifetime);
            // The result dialog gave the status, so the line under the toolbar shows it without saying it again.
            if (HumanSandboxTrialLaunchFlow.DialogGaveTheStatus(outcome))
                LiveText.ShowQuietly(ImagesActionStatus, trial.Status);
            else
                LiveText.Say(ImagesActionStatus, pages.Strings.GetString(
                    HumanSandboxTrialLaunchFlow.InlineStatusKey(outcome)));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure)
        {
            LiveText.Say(ImagesActionStatus, trial is not null && trialResult.Contains(trial)
                ? pages.Strings.GetString("ImagesTrialResultNotPresented")
                : OperationErrorBoundary.OperationFailureNotice(failure, pages.Strings).Message);
        }
        finally
        {
            HumanSandboxTrialProgressContent.Content = null;
            UpdateTrialResultAffordance();
        }
        RestoreImageDetailsFocus(row);
    }

    private async void HumanSandboxTrialResult_Click(object sender, RoutedEventArgs e)
    {
        var lifetime = pages.AppLifetimeToken;
        try
        {
            HumanSandboxTrialViewModel? shownTrial = null;
            var shown = await trialResult.OpenAsync(async (trial, reference) =>
            {
                shownTrial = trial;
                return await ShowTrialResultAsync(trial, reference);
            });
            if (lifetime.IsCancellationRequested)
                return;
            if (shown)
                LiveText.ShowQuietly(ImagesActionStatus, shownTrial!.Status);
            else
                LiveText.Say(ImagesActionStatus, pages.Strings.GetString("ImagesTrialResultNotPresented"));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure)
        {
            LiveText.Say(ImagesActionStatus, OperationErrorBoundary
                .OperationFailureNotice(failure, pages.Strings).Message);
        }
    }

    private async Task<bool> ShowTrialResultAsync(
        HumanSandboxTrialViewModel trial, string reference)
    {
        var opened = false;
        var accepted = await ContentDialogPresenter.ShowOwnedAsync(
            XamlRoot,
            () => new HumanSandboxTrialDialog(trial, reference),
            dialog => dialog.Opened += (_, _) => opened = true,
            pages.AppLifetimeToken,
            givesResult: true);
        return HumanSandboxTrialLaunchFlow.WasPresented(accepted, opened);
    }

    private void UpdateTrialResultAffordance()
    {
        var visible = trialResult.HasTrial;
        HumanSandboxTrialResultButton.Visibility =
            visible ? Visibility.Visible : Visibility.Collapsed;
        HumanSandboxTrialProgressHost.Visibility =
            visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanRemove(row))
            return;
        await Task.Yield();
        await pages.MutateImagesAsync(row, XamlRoot);
    }

    private async void Prune_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanPruneImages)
            return;
        await pages.MutateImagesAsync(null, XamlRoot);
    }

    private void Copy(string text, string successKey)
    {
        var copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => text,
            ClipboardWriteOptions.Private);
        // Every press is confirmed, also for the same image again.
        LiveText.Say(ImagesActionStatus, pages.Strings.GetString(
            copied ? successKey : "ImagesActionClipboardUnavailable"));
    }

    private static bool IsDangling(ImageListItem row) =>
        row.IsDangling || row.Tag is "" or "<none>" || string.IsNullOrWhiteSpace(row.Repository);

    private async Task ShowDetailsAsync(ImageListItem row, bool selectUsedBy = false)
    {
        ContainerSummary? selected = null;
        var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => new ImageDetailsDialog(new(
                pages.Strings,
                token => pages.InspectImageAsync(row.Image, token),
                pages.Main.Images.FindContainersUsing,
                row.Image,
                pages.Main.Containers.CanUseRow), container => selected = container)
            {
                RequestedTheme = ActualTheme
            }, prepare: selectUsedBy ? details => details.SelectUsedByTab() : null,
            pages.AppLifetimeToken);
        RestoreImageDetailsFocus(row);
        if (shown && selected is { } container)
            pages.ShowContainer(container);
    }

    private void RestoreImageDetailsFocus(ImageListItem row)
    {
        if (!IsLoaded || XamlRoot is not { } root ||
            root.Content is not FrameworkElement content || content.XamlRoot != root)
            return;

        var target = ImagesFocusRestoration.SelectTarget(
            row,
            ViewModel.Items,
            current =>
                ImageList.ContainerFromItem(current) is Control actionContainer
                    ? FindDescendantByAutomationId<Button>(
                        actionContainer, current.ActionsAutomationId)
                    : null,
            current => ImageList.ContainerFromItem(current) as Control,
            ImagesSearch);
        FocusRestorer.RestoreAfterDialog(
            target, () => XamlRoot, () => pages.AppLifetimeToken.IsCancellationRequested);
    }

    private static T? FindDescendantByAutomationId<T>(
        DependencyObject root, string automationId) where T : Control
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T control &&
                AutomationProperties.GetAutomationId(control) == automationId)
                return control;
            if (FindDescendantByAutomationId<T>(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }

    // Pull image… opens a dialog that only chooses the reference. A pull is dispatched solely by
    // pages.PullImageAsync, or by the flow of Pull & run for a starter, and each of them shows its own safe-default consent dialog
    // after this one has closed, so accepting the text alone never starts a download and dialogs never stack.
    private async void Pull_Click(object sender, RoutedEventArgs e)
    {
        if (!ShowsImagePull)
            return;
        var lifetime = pages.AppLifetimeToken;
        pullFocus.Cancel();
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Tick += (_, _) => ViewModel.Pull.UpdateProgress();
        ImagePullDialog? dialog = null;
        using var picker = ViewModel.CreatePicker(
            () => HumanSandboxTrialQualification.IsQualified(pages.HumanSandboxTrialAvailability));
        picker.OffersRun = pages.ChannelCapabilities.ShowsContainerRun && pages.CanOfferPullAndRun();
        try
        {
            // Three local reads, so the dialog opens complete: the catalog, the saved lists and the policy.
            await picker.LoadAsync(lifetime);
            var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot,
                () => dialog = new ImagePullDialog(ViewModel.Pull, picker, SessionSwitch) { RequestedTheme = ActualTheme },
                prepare: opened => opened.FitToWindow(), lifetime);
            if (shown && dialog is { Accepted: true })
            {
                timer.Start();
                if (dialog.StarterToRun is { } starter)
                    await LaunchStarterAsync(starter);
                else
                    await pages.PullImageAsync();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The app is closing; there is nothing left to return focus to.
            return;
        }
        finally
        {
            timer.Stop();
        }
        if (dialog is { OpenSessionControlsRequested: true })
        {
            RequestSessionSwitchAction();
            return;
        }
        // The link under a starter whose image is already here: the dialog closed without a pull, and the trial starts from that
        // image, with its own review. Nothing is pulled.
        if (dialog is { TrialRequested: { } trialImage } && ViewModel.CanUseIdentity(trialImage.Image))
        {
            await StartTrialAsync(trialImage);
            return;
        }
        // Dismissed, declined, finished or failed: the launcher is where the user started, but it
        // was disabled while the operation ran, so return focus explicitly.
        FocusRestorer.Return(pullFocus, ImagesPullOpenButton);
    }

    private readonly FocusRestoration updatesFocus = new();

    // Check for updates… opens a dialog that names the registries first and asks them only after Check. Pull… in its results goes
    // through the same review as every other pull, after the dialog has closed.
    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanCheckForUpdates)
            return;
        var lifetime = pages.AppLifetimeToken;
        updatesFocus.Cancel();
        ImageUpdatesDialog? dialog = null;
        try
        {
            var model = ViewModel.CreateUpdateCheck(pages.InspectImageAsync, ShowsImagePull);
            var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot,
                () => dialog = new ImageUpdatesDialog(model, pages.Strings) { RequestedTheme = ActualTheme },
                prepare: null, lifetime, kind: ContentDialogPresentationKind.Consent);
            if (shown && dialog?.PullRequested is { } image && await PullUpdateAsync(image))
                return;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The app is closing; there is nothing left to return focus to.
            return;
        }
        FocusRestorer.Return(updatesFocus, ImagesUpdatesOpenButton);
    }

    // True when the person went to the session controls instead, which moves the focus itself.
    private async Task<bool> PullUpdateAsync(ImageListItem image)
    {
        if (SessionSwitch.Need != SessionNeed.None)
            return await ExplainSessionNeedAsync("SessionNeedPullTitle");
        if (!ViewModel.Pull.IsIdle)
            return false;
        ViewModel.Pull.AllTags = false;
        ViewModel.Pull.Reference = image.Reference;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Tick += (_, _) => ViewModel.Pull.UpdateProgress();
        timer.Start();
        try
        {
            await pages.PullImageAsync();
        }
        finally
        {
            timer.Stop();
        }
        return false;
    }

    private bool isShown;
    private TaskCompletionSource? shownAgain;
    private int launchInFlight;

    // The page is on screen, and a launch that waited for it goes on.
    private void MarkShown()
    {
        isShown = true;
        shownAgain?.TrySetResult();
        shownAgain = null;
    }

    // Pull & run: the flow belongs to the window, and the page shows what it asks for. The review of the pull and the review of the
    // run are each asked for by the flow, after this page's dialog has closed, so no dialog stacks on another.
    private async Task LaunchStarterAsync(StarterImageItem starter)
    {
        if (Interlocked.CompareExchange(ref launchInFlight, 1, 0) != 0)
            return;
        try
        {
            var result = await pages.RunStarterLaunchAsync(starter, this, XamlRoot, pages.AppLifetimeToken);
            await StarterLaunchPresenter.PresentAsync(XamlRoot, pages, ViewModel, result);
        }
        catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)
        {
            // Window closure ends the launch.
        }
        finally
        {
            Volatile.Write(ref launchInFlight, 0);
        }
    }

    public Task WaitUntilVisibleAsync(CancellationToken cancellationToken)
    {
        if (isShown)
            return Task.CompletedTask;
        shownAgain ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        return shownAgain.Task.WaitAsync(cancellationToken);
    }

    public async Task<bool> ShowRunFormAsync(ContainerRunViewModel model)
    {
        ContainerRunDialog? dialog = null;
        await ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => dialog = new ContainerRunDialog(model) { RequestedTheme = ActualTheme },
            prepare: null, pages.AppLifetimeToken);
        return dialog?.Accepted == true;
    }
}
