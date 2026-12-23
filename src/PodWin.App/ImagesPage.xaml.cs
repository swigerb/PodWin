using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Core;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class ImagesPage : Page, ICommandPaletteInventoryRefresh
{
    private const double wideContentWidth = 880;
    private ShellPages pages = null!;
    private bool synchronizingRows;
    private readonly HumanSandboxTrialEntryPoint trialEntryPoint = new();
    private readonly HumanSandboxTrialResultState trialResult = new();
    private readonly UISettings uiSettings = new();
    private readonly FocusRestoration pullFocus = new();
    private readonly ImagesControlsCapState imagesControlsCap = new();
    public ImagesViewModel ViewModel { get; private set; } = null!;
    public bool ShowsImagePull { get; private set; }
    public bool ShowsImageLoad { get; private set; }
    public static InfoBarSeverity LoadSeverity(ImageLoadViewOutcome outcome) => outcome switch
    {
        ImageLoadViewOutcome.Succeeded => InfoBarSeverity.Success,
        ImageLoadViewOutcome.Canceled => InfoBarSeverity.Warning,
        ImageLoadViewOutcome.Failed => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };
    public static InfoBarSeverity OutcomeSeverity(ImagePullOutcome outcome) => outcome switch
    {
        ImagePullOutcome.Succeeded => InfoBarSeverity.Success,
        ImagePullOutcome.Canceled => InfoBarSeverity.Warning,
        ImagePullOutcome.Failed => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };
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
        RefreshFocusReturn.Attach(ImagePullRefresh);
        BoundedViewport.Attach(ImagesControlsViewport, ImagesLayout,
            hostHeight => imagesControlsCap.TryApply(
                hostHeight, uiSettings.TextScaleFactor));
        InventoryColumnHeaders.Attach(ImageInventoryHeader, ImageList);
        ImagesLayout.SizeChanged += (_, _) => UpdateToolbarLayout();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ImageRowText.Use(pages.Strings);
        ShowsImagePull = pages.ChannelCapabilities.ShowsImagePull;
        ShowsImageLoad = pages.ChannelCapabilities.ShowsImageLoad;
        ViewModel = pages.Main.Images;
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
        pullFocus.Cancel();
        ViewModel.Pull.PropertyChanged -= Pull_PropertyChanged;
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

    private void UpdateImagesControlsCap()
    {
        UpdateToolbarLayout();
        var cap = imagesControlsCap.TryApply(
            ImagesLayout.ActualHeight, uiSettings.TextScaleFactor);
        if (cap is { } appliedCap)
            ImagesControlsViewport.MaxHeight = appliedCap;
    }

    private void UpdateToolbarLayout()
    {
        var narrow = ViewModel?.IsImageLoadAvailable == true &&
            ImagesLayout.ActualWidth < wideContentWidth * Math.Max(1, uiSettings.TextScaleFactor);
        VisualStateManager.GoToState(this, narrow ? nameof(NarrowImages) : nameof(WideImages), false);
    }

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) => action switch
    {
        EmptyStateActionKind.Connect => "ImagesConnectSession",
        EmptyStateActionKind.ClearFilters => "ImagesClearFilters",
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
        }
    }

    private void EmptyStateConnect_Click(object sender, RoutedEventArgs e) => pages.ConnectOrOpenSession();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();

    private void ImagePullOutcome_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        // Only the close button dismisses; the binding also closes the bar when the outcome clears.
        if (args.Reason == InfoBarCloseReason.CloseButton)
            ViewModel.Pull.DismissOutcome();
    }
    private void ImageLoadOutcome_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
            ViewModel.Load.DismissOutcome();
    }

    // The picker, consent dialog and dispatch all live in pages.LoadImageAsync; this only drives progress and focus.
    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!ShowsImageLoad || !ViewModel.IsImageLoadAvailable)
            return;
        var lifetime = pages.AppLifetimeToken;
        pullFocus.Cancel();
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
        FocusRestorer.Restore(pullFocus, ImagesLoadOpenButton);
    }

    public bool CanExecute => ViewModel?.CanRefresh == true;
    public Task ExecuteAsync() => pages.RefreshAsync();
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
        if (e.PropertyName == nameof(ImagesViewModel.IsImageLoadAvailable))
            UpdateToolbarLayout();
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
        if (focus != FocusState.Unfocused)
            ImagesPullOpenButton.Focus(focus);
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
            if (item.Tag is not ImageListItem row || !ViewModel.CanUseIdentity(row))
            {
                item.IsEnabled = false;
                continue;
            }
            item.IsEnabled = AutomationProperties.GetAutomationId(item) switch
            {
                var id when id == row.CopyReferenceAutomationId => !IsDangling(row),
                var id when id == row.UsedByAutomationId => row.ContainerCount > 0,
                var id when id == row.AddTagAutomationId => ShowsImageTag(row),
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
            var model = pages.CreateContainerRunViewModel(row);
            ContainerRunDialog? dialog = null;
            await ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => dialog = new ContainerRunDialog(model) { RequestedTheme = ActualTheme },
                prepare: null, pages.AppLifetimeToken);
            if (dialog?.Accepted != true)
                return;
            var flow = await pages.RunContainerAsync(model, XamlRoot);
            if (flow.Status == ContainerRunFlowStatus.Completed && !pages.AppLifetimeToken.IsCancellationRequested)
                await ContainerRunResultDialog.PresentAsync(
                    XamlRoot, pages.Strings, flow, pages.LaunchPortLinkAsync, pages.AppLifetimeToken);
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
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } || !ShowsImageTag(row))
            return;
        ImagesActionStatus.Text = "";
        var model = pages.CreateImageTagViewModel(row);
        ImageTagDialog? dialog = null;
        var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot,
            () => dialog = new ImageTagDialog(model) { RequestedTheme = ActualTheme },
            prepare: null, pages.AppLifetimeToken);
        if (!shown || dialog?.AcceptedPlan is not { } plan)
            return;
        var result = await pages.TagImageAsync(model, plan, XamlRoot);
        ImagesActionStatus.Text = model.OutcomeText(result);
    }

    private async void TryInSandbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ImageListItem row } ||
            !ViewModel.CanUseIdentity(row))
            return;
        if (trialResult.CanStop)
        {
            ImagesActionStatus.Text = pages.Strings.GetString("ImagesTrialResultStillLive");
            UpdateTrialResultAffordance();
            return;
        }
        if (!await trialEntryPoint.TryRunAsync(() => TryInSandboxAsync(row)))
        {
            ImagesActionStatus.Text = pages.Strings.GetString("ImagesTrialRunInProgress");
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
                () => ImagesActionStatus.Text = pages.Strings.GetString("ImagesTrialResolvingReference"),
                _ => pages.InspectImageAsync(row.Image, lifetime), lifetime);
            if (unavailable is not null || resolved is not { } image)
            {
                ImagesActionStatus.Text = unavailable;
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
            ImagesActionStatus.Text = outcome == HumanSandboxTrialLaunchOutcome.Presented
                ? trial.Status
                : pages.Strings.GetString(
                    HumanSandboxTrialLaunchFlow.InlineStatusKey(outcome));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure)
        {
            ImagesActionStatus.Text = trial is not null && trialResult.Contains(trial)
                ? pages.Strings.GetString("ImagesTrialResultNotPresented")
                : OperationErrorBoundary.OperationFailureNotice(failure, pages.Strings).Message;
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
            ImagesActionStatus.Text = shown
                ? shownTrial!.Status
                : pages.Strings.GetString("ImagesTrialResultNotPresented");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure)
        {
            ImagesActionStatus.Text = OperationErrorBoundary
                .OperationFailureNotice(failure, pages.Strings).Message;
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
            pages.AppLifetimeToken);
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
        ImagesActionStatus.Text = ViewModel.MutationStatus;
    }

    private async void Prune_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanPruneImages)
            return;
        await pages.MutateImagesAsync(null, XamlRoot);
        ImagesActionStatus.Text = ViewModel.MutationStatus;
    }

    private void Copy(string text, string successKey)
    {
        var copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => text,
            ClipboardWriteOptions.Private);
        ImagesActionStatus.Text = pages.Strings.GetString(
            copied ? successKey : "ImagesActionClipboardUnavailable");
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

    // Pull image… opens a dialog that only collects the reference. A pull is dispatched solely by
    // pages.PullImageAsync, which shows its own safe-default consent dialog after this one has closed,
    // so accepting the text alone never starts a download and dialogs never stack.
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
        try
        {
            var shown = await ContentDialogPresenter.ShowOwnedAsync(XamlRoot,
                () => dialog = new ImagePullDialog(ViewModel.Pull) { RequestedTheme = ActualTheme },
                prepare: null, lifetime);
            if (shown && dialog is { Accepted: true })
            {
                timer.Start();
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
            pullFocus.Cancel();
            pages.OpenSessionControls();
            return;
        }
        // Dismissed, declined, finished or failed: the launcher is where the user started, but it
        // was disabled while the operation ran, so return focus explicitly.
        FocusRestorer.Restore(pullFocus, ImagesPullOpenButton);
    }
}
