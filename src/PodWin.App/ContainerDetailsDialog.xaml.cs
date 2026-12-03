using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerDetailsDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly IUiStrings strings;
    private readonly DialogViewport viewport;

    public ContainerDetailsDialog(
        IUiStrings strings,
        ContainerDetailsViewModel viewModel,
        PublishedPortLinksViewModel portLinks,
        Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>>? createLogSource,
        WindowId windowId,
        CancellationToken appLifetime)
    {
        this.strings = strings;
        ViewModel = viewModel;
        PortLinks = portLinks;
        InitializeComponent();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, DetailsTabs, DialogSectionsRow);
        if (createLogSource is not null)
            LogsView.Initialize(createLogSource, windowId, strings, appLifetime);
#if PODWIN_UI_SMOKE
        LogsView.AttachNativeSmokeTimerProbe(HeaderCloseButton);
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
        OverviewSection.Visibility = VisibilityOf(selected, OverviewTab);
        InspectSection.Visibility = VisibilityOf(selected, InspectTab);
        LogsSection.Visibility = VisibilityOf(selected, LogsTab);
    }

    private static Visibility VisibilityOf(SelectorBarItem selected, SelectorBarItem tab) =>
        ReferenceEquals(selected, tab) ? Visibility.Visible : Visibility.Collapsed;

    // Dismisses exactly like Escape: Hide() completes ShowAsync with None, so the owner's DisposeAsync teardown runs
    // from there. It asks for no confirmation and reads nothing from the runtime.
    private void HeaderClose_Click(object sender, RoutedEventArgs args) => Hide();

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
    }

    private void CopyJson_Click(object sender, RoutedEventArgs args)
    {
#if PODWIN_UI_SMOKE
        Copy(() => JsonNode.Parse(ViewModel.CopyJson())!.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true
        }));
#else
        Copy(ViewModel.CopyJson);
#endif
    }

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

    private void Overview_CopyRequested(object? sender, PropertyRow row) =>
        Copy(() => ContainerDetailsViewModel.CopyOverviewValue(row));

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

    private void Copy(Func<string> getText)
    {
        bool copied;
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CopyInspectText(getText());
        copied = true;
#else
        copied = ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, getText,
            ClipboardCopy.ForInspect());
#endif
        if (copied)
            ViewModel.SetActionStatus(strings.GetString("ContainerDetailsCopied"));
        else
            ViewModel.SetActionStatus(strings.GetString("ContainerDetailsClipboardUnavailable"));
    }
}
