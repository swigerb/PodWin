using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

internal static class ContainerRunResultDialog
{
    /// <returns>
    /// What the reads of the list in this dialog said, for the page that follows it: <see cref="InventoryRefresh.NotRun"/> when the
    /// person read nothing here.
    /// </returns>
    public static async Task<InventoryRefresh> PresentAsync(
        XamlRoot? xamlRoot,
        ShellPages pages,
        RuntimeSession target,
        ContainerRunFlowResult flow)
    {
        if (flow.Result is not { } result)
            return InventoryRefresh.NotRun;
        var strings = pages.Strings;
        var cancellationToken = pages.AppLifetimeToken;
        var outcome = new OutcomeBannerViewModel(strings);
        outcome.SetConnectedSession(pages.IsConnectedTo(target) ? target : null);
        outcome.Show(ContainerRunOutcomePresenter.Report(strings, result, flow.Trace), target,
            ContainerRunOutcomePresenter.Refresh(flow.PostRun));
        // The dialog title is the result title, so the bar shows the severity, the message and the refresh.
        var bar = new OutcomeBar
        {
            OutcomeId = "ContainerRunOutcome",
            IsClosable = false,
            ShowsTitle = false,
            Outcome = outcome,
            CanRead = true
        };
        // A page that shows its own result after this dialog needs to know what the person's reads here found.
        var readHere = InventoryRefresh.NotRun;
        Action offerContainer = () => { };
        bar.RefreshRequested += async (_, _) =>
        {
            bar.CanRead = false;
            var refresh = await pages.RefreshResultAsync(target);
            outcome.SetConnectedSession(pages.IsConnectedTo(target) ? target : null);
            readHere = InventoryRefreshReads.After(readHere, refresh);
            if (refresh == InventoryRefresh.Succeeded)
            {
                // The list that could not be read after the Run is here now, so it is compared like the first one would have been.
                flow = flow.WithLaterRead(pages.Main.Containers.InventoryItems);
                outcome.NoteRefreshed(target, DateTimeOffset.UtcNow,
                    ContainerRunOutcomePresenter.Report(strings, result, flow.Trace));
                offerContainer();
            }
            else if (refresh == InventoryRefresh.Failed)
                outcome.NoteRefreshFailed(target);
            bar.CanRead = true;
        };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var content = new StackPanel { Spacing = 8, Children = { bar, status } };
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = outcome.Title,
            Content = content,
            CloseButtonText = strings.GetString("ContainerRunResultClose"),
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetAutomationId(dialog, "ContainerRunResultDialog");
        outcome.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(OutcomeBannerViewModel.Title))
                dialog.Title = outcome.Title;
        };
        if (result.ContainerId is { Length: > 0 } containerId)
        {
            dialog.PrimaryButtonText = strings.GetString("ContainerDetailsCopyContainerId");
            dialog.PrimaryButtonClick += (_, args) =>
            {
                args.Cancel = true;
                ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => containerId, ClipboardWriteOptions.Private);
            };
        }
        if (flow.Link?.Url is { } url)
        {
            dialog.SecondaryButtonText = strings.GetString("ContainerRunResultOpenInBrowser");
            dialog.SecondaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                try
                {
                    if (await pages.LaunchPortLinkAsync(url, cancellationToken) != PortLinkLaunchResult.Opened)
                    {
                        status.Text = strings.GetString("PublishedPortLaunchFailed");
                        (FrameworkElementAutomationPeer.FromElement(status)
                            ?? FrameworkElementAutomationPeer.CreatePeerForElement(status))
                            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Window closure cancels the launch; the dialog closes with it.
                }
            };
        }
        // A Run that did not end cleanly leads to its container, to look at. A running one offers its link here instead.
        var viewsContainer = false;
        if (result.Outcome != OrdinaryContainerRunOutcome.Running)
        {
            dialog.SecondaryButtonClick += (_, _) => viewsContainer = true;
            offerContainer = () => dialog.SecondaryButtonText = flow.Trace.Container is null
                ? ""
                : strings.GetString("ContainerRunResultViewInContainers");
            offerContainer();
        }
        // The log says more about a Run that did not go well. A Run that never reached WSLc has no entry of its own there, and
        // the entry of an older Run must not stand in for it, so the log then opens at its list.
        var viewsLogs = false;
        LogEntryKey? logEntry = null;
        if (result.Outcome != OrdinaryContainerRunOutcome.Running)
        {
            logEntry = flow.Dispatched ? pages.LastRunFailure() : null;
#if PODWIN_UI_SMOKE
            logEntry = NativeSmokeRuntime.LogTarget(logEntry, result.Failure);
#endif
            var viewLogs = new Button { Content = strings.GetString("ContainerRunResultViewLogs") };
            AutomationProperties.SetAutomationId(viewLogs, "ContainerRunResultViewLogs");
            viewLogs.Click += (_, _) =>
            {
                viewsLogs = true;
                dialog.Hide();
            };
            content.Children.Add(viewLogs);
        }
        await ContentDialogPresenter.ShowAsync(dialog, ContentDialogPresentationKind.Result, cancellationToken);
        if (viewsLogs)
            await pages.ShowLogsAsync(logEntry);
        if (viewsContainer && flow.Trace.Container is { } container && pages.IsConnectedTo(target))
            pages.ShowContainer(container);
        return readHere;
    }
}
