using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ContainerRunResultDialog
{
    public static async Task PresentAsync(
        XamlRoot? xamlRoot,
        IUiStrings strings,
        ContainerRunFlowResult flow,
        Func<Uri, CancellationToken, Task<PortLinkLaunchResult>> launch,
        CancellationToken cancellationToken)
    {
        if (flow.Result is not { } result)
            return;
        var presentation = ContainerRunOutcomePresenter.Present(strings, result);
        var message = flow.PostRun == ContainerRunPostRun.RefreshFailed
            ? string.Concat(presentation.Message, " ", strings.GetString(ContainerRunOutcomePresenter.PostRunRefreshFailedKey))
            : presentation.Message;
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = presentation.Title,
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, status }
            },
            CloseButtonText = strings.GetString("ContainerRunResultClose"),
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetAutomationId(dialog, "ContainerRunResultDialog");
        if (presentation.CanCopyContainerId)
        {
            dialog.PrimaryButtonText = strings.GetString("ContainerDetailsCopyContainerId");
            dialog.PrimaryButtonClick += (_, args) =>
            {
                args.Cancel = true;
                ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance, () => presentation.ContainerId!, ClipboardWriteOptions.Private);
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
                    if (await launch(url, cancellationToken) != PortLinkLaunchResult.Opened)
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
        await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);
    }
}
