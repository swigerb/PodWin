using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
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
        AgentConnectionCard.SizeChanged += (_, args) => UpdateConnectionLayout(args.NewSize.Width);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.AgentSandboxes;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        if (ViewModel.RetainedStorage is { } retained)
        {
            retained.AttachConfirmation(new RetainedStorageConfirmation(this));
            retained.OperationEnded += RetainedStorage_OperationEnded;
        }
        uiSettings.TextScaleFactorChanged += TextScaleFactorChanged;
        Bindings.Update();
        ViewModel.Activate();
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
    }

    public static string EmptyStateActionAutomationId(EmptyStateActionKind action) => action switch
    {
        EmptyStateActionKind.Connect => "AgentMcpConnectSession",
        EmptyStateActionKind.Unavailable or EmptyStateActionKind.None => "",
        _ => ""
    };

    private void EmptyStateAction_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.EmptyStateAction == EmptyStateActionKind.Connect)
            Connect_Click(sender, e);
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => pages.ConnectOrOpenSession();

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

    private void CopyConfig_Click(object sender, RoutedEventArgs e)
    {
        var copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => ViewModel.ClientConfiguration,
            ClipboardWriteOptions.Private);
        CopyConfigStatus.Text = pages.Strings.GetString(copied
            ? "AgentSandboxesCopyConfigCopied" : "AgentSandboxesCopyConfigFailed");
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

    private void KillButton_Loading(FrameworkElement sender, object args)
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

    private void RetainedStorage_OperationEnded(Guid id)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsLoaded)
                return;
            RetainedStorageList.UpdateLayout();
            var removeId = RetainedSandboxStorageItemViewModel.RemoveAutomationId(id);
            var remove = FindButton(RetainedStorageList, removeId);
            var target = remove is not null &&
                remove.IsEnabled && remove.Visibility == Visibility.Visible
                    ? remove : RetainedStorageRefresh;
            FocusRestorer.Restore(retainedFocus, target);
        });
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
        if (ViewModel.RetainedStorage is { } retained)
        {
            retained.OperationEnded -= RetainedStorage_OperationEnded;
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
