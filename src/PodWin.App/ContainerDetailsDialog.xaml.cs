using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerDetailsDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly IUiStrings strings;
    private readonly DialogViewport viewport;
    private readonly ContainersViewModel containers;
    private readonly ContainerSummary? actionableRow;

    public ContainerDetailsDialog(
        IUiStrings strings,
        ContainersViewModel containers,
        ContainerDetailsViewModel viewModel,
        PublishedPortLinksViewModel portLinks,
        ContainerSummary row,
        Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>>? createLogSource,
        WindowId windowId,
        CancellationToken appLifetime)
    {
        this.strings = strings;
        this.containers = containers;
        actionableRow = row;
        ViewModel = viewModel;
        PortLinks = portLinks;
        InitializeComponent();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, DetailsTabs, DialogSectionsRow);
        if (createLogSource is not null)
            LogsView.Initialize(createLogSource, windowId, strings, appLifetime);
#if PODWIN_UI_SMOKE
        LogsView.AttachNativeSmokeTimerProbe(HeaderCloseButton);
#endif
#if PODWIN_UI_SMOKE
        NativeSmokeTextLayoutProbe.Attach(
            DialogBody,
            NativeSmokeTextLayoutProbe.ContainerDetailsRevealLabelAutomationId);
        NativeSmokeTextLayoutProbe.Attach(
            DialogBody,
            NativeSmokeTextLayoutProbe.ContainerDetailsCopyJsonLabelAutomationId);
#endif
        Bindings.Update();
        DetailsTabs.SelectedItem = OverviewTab;
    }

    public ContainerDetailsViewModel ViewModel { get; }
    public PublishedPortLinksViewModel PortLinks { get; }

    public static bool CanChooseScheme(bool hasInspect, bool canChooseScheme) =>
        hasInspect && canChooseScheme;
    public static Visibility CandidateMessageVisibility(PublishedPortLink? candidate) =>
        candidate?.DisabledReason == PortLinkDisabledReason.Unbound
            ? Visibility.Collapsed
            : Visibility.Visible;

    DialogViewport IDialogViewport.Viewport => viewport;

    private void PublishedPortCandidates_ContainerContentChanging(
        ListViewBase sender,
        ContainerContentChangingEventArgs args)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is PublishedPortLink named
                ? PublishedPortLinksViewModel.RowAccessibleName(named, strings)
                : "");
        var item = !args.InRecycleQueue ? args.Item as PublishedPortLink : null;

        if (args.ItemContainer is not ListViewItem
            { ContentTemplateRoot: FrameworkElement template } ||
            template.FindName("PublishedPortPrimaryText") is not TextBlock primary ||
            template.FindName("PublishedPortHostText") is not TextBlock host)
            return;

        primary.Text = item is null
            ? ""
            : PublishedPortLinksViewModel.RowPrimaryText(item, strings);
        var hostText = item is null
            ? ""
            : PublishedPortLinksViewModel.RowHostText(item, strings);
        host.Text = hostText;
        host.Visibility = string.IsNullOrEmpty(hostText) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SelectSection(ContainerDetailsSection section)
    {
        var item = section switch
        {
            ContainerDetailsSection.Inspect => InspectTab,
            ContainerDetailsSection.Logs => LogsTab,
            _ => OverviewTab
        };
        DetailsTabs.SelectedItem = item;
        ShowSection(item);
    }

    public void SelectLogsTab() => SelectSection(ContainerDetailsSection.Logs);

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await ViewModel.LoadAsync(cancellationToken);
            ViewModel.LoadPublishedPortLinks(PortLinks);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing discards the data; do not update the closed dialog.
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await LogsView.DisposeAsync();
        }
        finally
        {
            Dispose();
        }
    }

    private async void DetailsTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is not SelectorBarItem selected)
            return;
        ShowSection(selected);
        if (!ReferenceEquals(DetailsTabs.SelectedItem, LogsTab))
            await LogsView.ViewModel.StopForLifecycleAsync();
    }

    // One content host per section; only the selected one is visible. Logs content is created with the dialog but
    // only starts reading when the user presses Follow, so selecting it stays the lazy trigger it always was.
    private void ShowSection(SelectorBarItem selected)
    {
        ViewModel.ClearActionStatus();
        OverviewSection.Visibility = VisibilityOf(selected, OverviewTab);
        InspectSection.Visibility = VisibilityOf(selected, InspectTab);
        LogsSection.Visibility = VisibilityOf(selected, LogsTab);
    }

    private static Visibility VisibilityOf(SelectorBarItem selected, SelectorBarItem tab) =>
        ReferenceEquals(selected, tab) ? Visibility.Visible : Visibility.Collapsed;

    // Dismisses exactly like Escape: Hide() completes ShowAsync with None, so the owner's DisposeAsync teardown runs
    // from there. It asks for no confirmation and reads nothing from the runtime.
    private void HeaderClose_Click(object sender, RoutedEventArgs args) => Hide();

    private void Actions_Opening(object sender, object args)
    {
        if (sender is not MenuFlyout menu || actionableRow is not { } row)
            return;
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>())
        {
            if (!Enum.TryParse<ContainerMutationAction>(item.Tag as string, out var action))
                continue;
            var reason = containers.MutationUnavailableReason(row, action);
            item.IsEnabled = reason.Length == 0;
            AutomationProperties.SetHelpText(item, reason);
        }
        var combinedReason = containers.MutationUnavailableReasonText(row);
        ActionReasonItem.Text = combinedReason;
        ActionReasonItem.Visibility = combinedReason.Length > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        var shellShown = containers.ShowsShellAction;
        var shellReason = shellShown ? containers.ShellUnavailableText(row) : "";
        ShellItem.Visibility = shellShown ? Visibility.Visible : Visibility.Collapsed;
        ShellItem.IsEnabled = shellShown && shellReason.Length == 0;
        AutomationProperties.SetHelpText(ShellItem, shellReason);
        ShellReasonItem.Text = shellReason;
        // The reason is the name that a screen reader speaks, not the fixed text of the resource.
        AutomationProperties.SetName(ShellReasonItem, shellReason);
        ShellReasonItem.Visibility = shellReason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShellSeparator.Visibility = shellShown ? Visibility.Visible : Visibility.Collapsed;
    }

    // Like a mutation: the dialog closes first, and the page opens the review.
    private void Shell_Click(object sender, RoutedEventArgs args)
    {
        if (actionableRow is not { } row || !containers.CanOpenShell(row))
            return;
        containers.RequestShell(row);
        Hide();
    }

    private void Action_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not MenuFlyoutItem item ||
            !Enum.TryParse<ContainerMutationAction>(item.Tag as string, out var action) ||
            actionableRow is not { } row ||
            !containers.CanMutate(row, action))
            return;
        containers.RequestMutation(row, action);
        Hide();
    }

    private void Dispose()
    {
        lifetime.Cancel();
        ViewModel.Discard();
        PortLinks.Discard();
        InspectJson.Text = "";
        lifetime.Dispose();
    }

    private void Reveal_Click(object sender, RoutedEventArgs args)
    {
        ToolTipService.SetToolTip(ContainerDetailsReveal, null);
        ViewModel.RevealEnvironmentValues();
        EnvironmentVariablesList.Focus(FocusState.Programmatic);
    }

    private void CopyJson_Click(object sender, RoutedEventArgs args) => Copy(ViewModel.CopyJson);

    private void CopyVariable_Click(object sender, RoutedEventArgs args)
    {
        if (string.IsNullOrEmpty(ViewModel.SelectedEnvironmentVariable))
        {
            ViewModel.SetActionStatus(strings.GetString("ContainerDetailsNoEnvironment"));
            return;
        }
        Copy(ViewModel.CopyEnvironmentVariable);
    }

    private void CopyAll_Click(object sender, RoutedEventArgs args) => Copy(ViewModel.CopyAllEnvironmentVariables);

    private void Overview_CopyRequested(object? sender, PropertyRow row)
    {
        ViewModel.ReportOverviewCopy(row, TryCopy(() => ContainerDetailsViewModel.CopyOverviewValue(row)));
        AnnounceOverviewCopyStatus();
    }

    private void AnnounceOverviewCopyStatus() =>
        DispatcherQueue.TryEnqueue(() =>
        {
            OverviewCopyStatus.UpdateLayout();
            if (OverviewCopyStatus.Visibility != Visibility.Visible || OverviewCopyStatus.ActualHeight <= 0)
                return;
            (FrameworkElementAutomationPeer.FromElement(OverviewCopyStatus)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(OverviewCopyStatus))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });

    private async void OpenPublishedPort_Click(object sender, RoutedEventArgs args)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await PortLinks.OpenInBrowserAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the dialog cancels the browser activation request.
        }
    }

    private void Copy(Func<string> getText) =>
        ViewModel.SetActionStatus(strings.GetString(TryCopy(getText)
            ? "ContainerDetailsCopied"
            : "ContainerDetailsClipboardUnavailable"));

    private static bool TryCopy(Func<string> getText)
    {
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CopyInspectText(getText());
        return true;
#else
        return ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, getText,
            ClipboardCopy.ForInspect());
#endif
    }
}
