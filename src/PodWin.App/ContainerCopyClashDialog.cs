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
            Prepare("PrimaryButton", "ContainerCopyClashKeepBoth");
            Prepare("SecondaryButton", "ContainerCopyClashReplace");
            Prepare("CloseButton", "ContainerCopyClashCancel");
        };

        // The three buttons share the footer. A word that is longer in another language or at a larger text size has to
        // wrap in its button and not be cut off, as it does in the other buttons of PodWin that share a row.
        private void Prepare(string templatePart, string automationId)
        {
            if (GetTemplateChild(templatePart) is not { } element)
                return;
            AutomationProperties.SetAutomationId(element, automationId);
            if (element is Button button &&
                Application.Current.Resources.TryGetValue("PodWinWrappedButtonContentTemplate", out var template) &&
                template is DataTemplate wrapped)
                button.ContentTemplate = wrapped;
        }
    }
}
