using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ImageMutationDialog
{
    public static async Task<ImageMutationConsent> ConfirmAsync(
        XamlRoot? xamlRoot,
        ImageMutationPrompt prompt,
        IUiStrings strings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (xamlRoot is null)
            return new(false);

        CheckBox? force = null;
        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(ConsentLayout.Build(prompt.Content));
        if (prompt.ShowForce)
        {
            var text = ImageConsentText.RemoveForceOption(strings, prompt.TargetCount);
            force = new CheckBox
            {
                Content = text,
                IsChecked = false,
                IsTabStop = false
            };
            AutomationProperties.SetAutomationId(force, "ImageRemoveForce");
            AutomationProperties.SetName(force, text);
            layout.Children.Add(force);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = new ConsentDialogTitle(prompt.Content.Title),
            Content = layout,
            PrimaryButtonText = prompt.Content.PrimaryButton,
            CloseButtonText = prompt.Content.CloseButton,
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, prompt.Content.Title);
        if (force is not null)
        {
            void UpdateForceConsent(bool enabled)
            {
                var content = ImageConsentText.WithRemoveForce(strings, prompt.Content, enabled, prompt.TargetCount);
                layout.Children[0] = ConsentLayout.Build(content);
                dialog.PrimaryButtonText = content.PrimaryButton;
            }

            force.Checked += (_, _) => UpdateForceConsent(true);
            force.Unchecked += (_, _) => UpdateForceConsent(false);
        }
        dialog.Opened += (_, _) =>
        {
            if (force is not null)
                force.IsTabStop = true;
        };
        var result = await ContentDialogPresenter.ShowAsync(
            dialog, ContentDialogPresentationKind.ImageMutation, cancellationToken);
        return new(result == ContentDialogResult.Primary,
            ImageMutationResultMapping.ForceSelected(force?.IsChecked));
    }
}
