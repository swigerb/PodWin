using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.App;

// The question that a copy from a container asks when the chosen folder already has the name. What it offers and what
// each way of ending it means is in ContainerCopyClashQuestion, which has tests: Keep both is the default and loses
// nothing, Replace is offered only when the copy allows it, and everything else is Cancel, including a dialog that
// could not be shown.
internal static class ContainerCopyClashDialog
{
    public static async Task<ContainerCopyClashChoice> AskAsync(
        XamlRoot? xamlRoot, IUiStrings strings, ContainerCopyClash clash, string folder, CancellationToken cancellationToken)
    {
        if (xamlRoot is null)
            return ContainerCopyClashQuestion.Answer(null, clash);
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
            SecondaryButtonText = ContainerCopyClashQuestion.OffersReplace(clash) ? strings.GetString("ContainerCopyClashReplace") : "",
            CloseButtonText = strings.GetString("ContainerCopyClashCancel"),
            DefaultButton = ToDialog(ContainerCopyClashQuestion.DefaultButton)
        };
        AutomationProperties.SetAutomationId(dialog, "ContainerCopyClashDialog");
        var result = await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);
        return ContainerCopyClashQuestion.Answer(
            result switch
            {
                ContentDialogResult.Primary => ContainerCopyClashButton.Primary,
                ContentDialogResult.Secondary => ContainerCopyClashButton.Secondary,
                _ => ContainerCopyClashButton.Close
            },
            clash);
    }

    private static ContentDialogButton ToDialog(ContainerCopyClashButton button) => button switch
    {
        ContainerCopyClashButton.Primary => ContentDialogButton.Primary,
        ContainerCopyClashButton.Secondary => ContentDialogButton.Secondary,
        _ => ContentDialogButton.Close
    };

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
