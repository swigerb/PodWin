using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class AgentSandboxesPage : Page
{
    internal const double WideConnectionWidth = 560;
    private readonly Uri criticalButtonResources =
        new("ms-appx:///Styles/CriticalButtonResources.xaml", UriKind.Absolute);
    private readonly UISettings uiSettings = new();
    private ShellPages pages = null!;
    private readonly FocusRestoration retainedFocus = new();
    public AgentSandboxesViewModel ViewModel { get; private set; } = null!;
    public AgentSandboxesPage()
    {
        InitializeComponent();
        // InfoBar says that it opened only if its automation peer exists. These two bars open with a result that nothing
        // else says, and a result that replaces an open one is said through the same shared voice. The peer comes when a bar
        // has loaded, so the old result that this page shows again when it is visited is not read again.
        InfoBarVoice.Prepare(AgentSandboxesLastAction);
        InfoBarVoice.Prepare(RetainedNotice);
        AgentConnectionCard.SizeChanged += (_, args) => UpdateConnectionLayout(args.NewSize.Width);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.AgentSandboxes;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.OpenResultChanged += LastAction_OpenResultChanged;
        pages.Main.Containers.PropertyChanged += Containers_PropertyChanged;
        if (ViewModel.RetainedStorage is { } retained)
        {
            retained.AttachConfirmation(new RetainedStorageConfirmation(this));
            retained.OperationEnded += RetainedStorage_OperationEnded;
            retained.SelectionEnded += RetainedStorage_SelectionEnded;
            retained.PropertyChanged += RetainedStorage_PropertyChanged;
            retained.OpenNoticeChanged += RetainedStorage_OpenNoticeChanged;
        }
        uiSettings.TextScaleFactorChanged += TextScaleFactorChanged;
        Bindings.Update();
#if PODWIN_UI_SMOKE
        PublishNativeSmokeActionSeverity();
#endif
        ViewModel.Activate();
        DispatcherQueue.TryEnqueue(UpdateLogsButtons);
        UpdateConnectionLayout(AgentConnectionCard.ActualWidth);
    }

    private void TextScaleFactorChanged(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() => UpdateConnectionLayout(AgentConnectionCard.ActualWidth));

    private void UpdateConnectionLayout(double width)
    {
        var wide = width >= WideConnectionWidth * Math.Max(1, uiSettings.TextScaleFactor);
        VisualStateManager.GoToState(this, wide ? "WideConnection" : "NarrowConnection", false);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentSandboxesViewModel.ClientConfiguration))
            CopyConfigStatus.Visibility = Visibility.Collapsed;
#if PODWIN_UI_SMOKE
        if (e.PropertyName == nameof(AgentSandboxesViewModel.HasLastActionError))
            PublishNativeSmokeActionSeverity();
#endif
    }

#if PODWIN_UI_SMOKE
    private void PublishNativeSmokeActionSeverity() =>
        AutomationProperties.SetItemStatus(
            AgentSandboxesLastAction, ActionSeverity(ViewModel.HasLastActionError).ToString());
#endif

    private void LastAction_OpenResultChanged(object? sender, EventArgs e) =>
        InfoBarVoice.SayChange(
            AgentSandboxesLastAction, ViewModel.LastActionTitle, ViewModel.LastAction, InfoBarVoice.AgentSandboxesAction);

    private void RetainedStorage_OpenNoticeChanged(object? sender, EventArgs e) =>
        InfoBarVoice.SayChange(
            RetainedNotice, "", ViewModel.RetainedStorage!.Notice, InfoBarVoice.RetainedStorageNotice);

    private async void RuntimeUnavailableGuide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Control unavailableOpener &&
            ViewModel.RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc)
        {
            await pages.OpenRuntimeUnavailableGuide(unavailableOpener);
            return;
        }
        var token = pages.AppLifetimeToken;
        if (XamlRoot is not { } xamlRoot || token.IsCancellationRequested)
            return;
        try
        {
            using var dialog = new UserGuideDialog(
                pages.Strings, UserGuideViewModel.AgentSandboxesSectionTitle)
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

        if (!token.IsCancellationRequested && sender is Control opener && opener.XamlRoot is not null)
            opener.Focus(FocusState.Programmatic);
    }

    private void CopyJson_Click(object sender, RoutedEventArgs e) => CopyClientConfiguration(McpClientFormat.Json);

    private void CopyRaw_Click(object sender, RoutedEventArgs e) => CopyClientConfiguration(McpClientFormat.RawCommand);

    private void CopyForGitHubCopilot_Click(object sender, RoutedEventArgs e) =>
        CopyClientConfiguration(McpClientFormat.GitHubCopilot);

    private void CopyForVisualStudioCode_Click(object sender, RoutedEventArgs e) =>
        CopyClientConfiguration(McpClientFormat.VisualStudioCode);

    private void CopyForClaudeDesktop_Click(object sender, RoutedEventArgs e) =>
        CopyClientConfiguration(McpClientFormat.ClaudeDesktop);

    private void CopyClientConfiguration(McpClientFormat format)
    {
        // Every press is confirmed, also when the result is the same as the last one.
#if PODWIN_UI_SMOKE
        LiveText.Say(CopyConfigStatus, ViewModel.CopyClientConfiguration(format, NativeSmokeRuntime.Instance));
        AutomationProperties.SetItemStatus(CopyConfigStatus, NativeSmokeRuntime.Instance.ConfigurationClipboardText);
#else
        LiveText.Say(CopyConfigStatus, ViewModel.CopyClientConfiguration(format, WindowsClipboardWriter.Instance));
#endif
        CopyConfigStatus.Visibility = Visibility.Visible;
    }

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AgentSandboxItemViewModel item })
            return;
        ViewModel.ReportIdCopied(ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => item.IdText,
            ClipboardWriteOptions.Private));
    }

    private void CopyContainerId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AgentSandboxItemViewModel item })
            return;
        ViewModel.ReportContainerIdCopied(ClipboardCopy.TryCopy(
            WindowsClipboardWriter.Instance, () => item.ContainerId, ClipboardWriteOptions.Private));
    }

    private void KillButton_Loading(FrameworkElement sender, object args) =>
        AddCriticalButtonResources(sender);

    private void AddCriticalButtonResources(FrameworkElement sender)
    {
        if (sender is not Button button ||
            button.Resources.MergedDictionaries.Any(dictionary =>
                dictionary.Source == criticalButtonResources))
            return;
        button.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = criticalButtonResources
        });
    }

    private void CopyRetainedPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RetainedSandboxStorageItemViewModel item })
            return;
        ViewModel.RetainedStorage?.CopyPath(item, WindowsClipboardWriter.Instance);
    }

    // Ticking a box runs the checks of the removal first. A sandbox that fails one is left unticked, with the reason.
    private async void RetainedSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: RetainedSandboxStorageItemViewModel item } box)
            return;
        await item.RequestSelectionAsync(box.IsChecked == true);
    }

    // While a removal of several sandboxes runs, Remove selected is off. Its Cancel takes the focus, so that a person who
    // started it by keyboard stays in the section and can stop it.
    private void RetainedStorage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RetainedSandboxStorageViewModel.IsBatchRunning) ||
            ViewModel.RetainedStorage is not { IsBatchRunning: true })
            return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this,
            () => FocusRestorer.Restore(retainedFocus, RetainedStorageBatchCancel)));
    }

    // A check that turns the check boxes off ends: the focus goes back to the box that was ticked, or to Select all.
    private void RetainedStorage_SelectionEnded(Guid id)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () =>
        {
            RetainedStorageList.UpdateLayout();
            var box = id == Guid.Empty ? null : FindCheckBox(
                RetainedStorageList, RetainedSandboxStorageItemViewModel.SelectAutomationId(id));
            Control target = box is not null && box.IsEnabled && box.Visibility == Visibility.Visible
                ? box : RetainedStorageSelectAll;
            FocusRestorer.Restore(retainedFocus, target);
        }));
    }

    private static CheckBox? FindCheckBox(DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is CheckBox box && AutomationProperties.GetAutomationId(box) == automationId)
                return box;
            if (FindCheckBox(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }

    private void LogsButton_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is Button button)
            button.Visibility = ResolveContainer(button.Tag as AgentSandboxItemViewModel) is null
                ? Visibility.Collapsed
                : Visibility.Visible;
    }

    private async void Logs_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AgentSandboxItemViewModel item } ||
            ResolveContainer(item) is not { } container)
            return;
        await AgentSandboxLogsNavigation.OpenAsync(
            pages.Main.Containers, container, pages.LogsAsync, pages.AppLifetimeToken);
    }

    private ContainerSummary? ResolveContainer(AgentSandboxItemViewModel? item)
        => AgentSandboxLogsNavigation.ResolveContainer(
            pages.Main.Containers, item?.ContainerId);

    private void Containers_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ContainersViewModel.InventoryItems) or
            nameof(ContainersViewModel.InventoryState))
            DispatcherQueue.TryEnqueue(UpdateLogsButtons);
    }

    private void UpdateLogsButtons()
    {
        if (!IsLoaded)
            return;
        UpdateLogsButtons(this);
    }

    private void UpdateLogsButtons(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button { Tag: AgentSandboxItemViewModel item } button &&
                AutomationProperties.GetAutomationId(button).StartsWith("AgentSandboxLogs_", StringComparison.Ordinal))
                button.Visibility = ResolveContainer(item) is null
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            UpdateLogsButtons(child);
        }
    }

    private void RetainedStorage_OperationEnded(Guid id)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () =>
        {
            RetainedStorageList.UpdateLayout();
            var removeId = RetainedSandboxStorageItemViewModel.RemoveAutomationId(id);
            var remove = FindButton(RetainedStorageList, removeId);
            // A review of several sandboxes that was canceled leaves them selected, so the focus goes back to the button
            // that opened it. Once they were removed nothing is selected, and Refresh is the nearest control.
            var target = remove is not null &&
                remove.IsEnabled && remove.Visibility == Visibility.Visible
                    ? remove
                    : id == Guid.Empty && RetainedStorageRemoveSelected.IsEnabled ? RetainedStorageRemoveSelected
                    : RetainedStorageRefresh;
            FocusRestorer.Restore(retainedFocus, target);
        }));
    }

    private static Button? FindButton(DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button && AutomationProperties.GetAutomationId(button) == automationId)
                return button;
            if (FindButton(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }

    public static InfoBarSeverity McpSeverity(
        AgentMcpState state, RuntimeAvailability availability) =>
        availability == RuntimeAvailability.UnavailableOnThisPc
            ? InfoBarSeverity.Informational
            : state switch
    {
        AgentMcpState.Serving => InfoBarSeverity.Success,
        AgentMcpState.Unavailable => InfoBarSeverity.Warning,
        _ => InfoBarSeverity.Informational
    };
    public static InfoBarSeverity ActionSeverity(bool hasError) =>
        hasError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
    public static bool CanKillSandbox(string state, bool isRunning) =>
        !isRunning && !string.Equals(state, SandboxState.Stopping.ToString(), StringComparison.Ordinal);
    public static Visibility ShowKillLabel(string state) =>
        string.Equals(state, SandboxState.Stopping.ToString(), StringComparison.Ordinal)
            ? Visibility.Collapsed
            : Visibility.Visible;
    public static Visibility ShowStoppingLabel(string state) =>
        string.Equals(state, SandboxState.Stopping.ToString(), StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;
    public static string LogsAutomationId(Guid id) => "AgentSandboxLogs_" + id.ToString("N");
    public static InfoBarSeverity RetainedSeverity(RetainedStorageNoticeKind kind) => kind switch
    {
        RetainedStorageNoticeKind.Success => InfoBarSeverity.Success,
        RetainedStorageNoticeKind.Warning => InfoBarSeverity.Warning,
        RetainedStorageNoticeKind.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational
    };

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        retainedFocus.Cancel();
        uiSettings.TextScaleFactorChanged -= TextScaleFactorChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.OpenResultChanged -= LastAction_OpenResultChanged;
        pages.Main.Containers.PropertyChanged -= Containers_PropertyChanged;
        if (ViewModel.RetainedStorage is { } retained)
        {
            retained.OperationEnded -= RetainedStorage_OperationEnded;
            retained.SelectionEnded -= RetainedStorage_SelectionEnded;
            retained.PropertyChanged -= RetainedStorage_PropertyChanged;
            retained.OpenNoticeChanged -= RetainedStorage_OpenNoticeChanged;
            retained.AttachConfirmation(null);
        }
        ViewModel.Deactivate();
    }
}

internal sealed class RetainedStorageConfirmation(FrameworkElement owner) : IRetainedStorageConfirmation
{
    public Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token) =>
        owner.XamlRoot is { } root
            ? ContentDialogPresenter.ConfirmAsync(root, content, token)
            : Task.FromResult(false);
}
