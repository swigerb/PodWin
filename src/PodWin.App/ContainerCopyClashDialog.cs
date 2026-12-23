using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.App;

// The question that a copy from a container asks when the chosen folder already has the name. Keep both is the default
// and loses nothing. Replace is offered only when the copy says that it is allowed, and the reply of the dialog is
// Cancel for everything else, including a dialog that could not be shown.
internal static class ContainerCopyClashDialog
{
    public static async Task<ContainerCopyClashChoice> AskAsync(
        XamlRoot? xamlRoot, IUiStrings strings, ContainerCopyClash clash, string folder, CancellationToken cancellationToken)
    {
        if (xamlRoot is null)
            return ContainerCopyClashChoice.Cancel;
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = ContainerCopyText.ClashMessage(strings, clash, folder),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        content.Children.Add(new TextBlock
        {
            Text = ContainerCopyText.ClashExplanation(strings, clash),
            TextWrapping = TextWrapping.Wrap
        });
        var dialog = new ClashDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = new TextBlock { Text = strings.GetString("ContainerCopyClashTitle"), TextWrapping = TextWrapping.Wrap },
            Content = content,
            PrimaryButtonText = strings.GetString("ContainerCopyClashKeepBoth"),
            SecondaryButtonText = clash.CanReplace ? strings.GetString("ContainerCopyClashReplace") : "",
            CloseButtonText = strings.GetString("ContainerCopyClashCancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        AutomationProperties.SetAutomationId(dialog, "ContainerCopyClashDialog");
        return await ContentDialogPresenter.ShowAsync(dialog, cancellationToken) switch
        {
            ContentDialogResult.Primary => ContainerCopyClashChoice.KeepBoth,
            ContentDialogResult.Secondary when clash.CanReplace => ContainerCopyClashChoice.Replace,
            _ => ContainerCopyClashChoice.Cancel
        };
    }

    private sealed class ClashDialog : ContentDialog
    {
        public ClashDialog() => Opened += (_, _) =>
        {
            SetId("PrimaryButton", "ContainerCopyClashKeepBoth");
            SetId("SecondaryButton", "ContainerCopyClashReplace");
            SetId("CloseButton", "ContainerCopyClashCancel");
        };

        private void SetId(string templatePart, string automationId)
        {
            if (GetTemplateChild(templatePart) is { } element)
                AutomationProperties.SetAutomationId(element, automationId);
        }
    }
}
