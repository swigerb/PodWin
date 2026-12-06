using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
        dialog.Opened += async (_, _) =>
        {
            await Task.Delay(50);
            if (force is not null)
                force.IsTabStop = true;
            FocusClose(dialog);
        };
        var result = await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);
        return new(result == ContentDialogResult.Primary,
            ImageMutationResultMapping.ForceSelected(force?.IsChecked));
    }

    private static void FocusClose(ContentDialog dialog) =>
        dialog.DispatcherQueue.TryEnqueue(() =>
        {
            DependencyObject root = dialog;
            while (VisualTreeHelper.GetParent(root) is { } parent)
                root = parent;
            FindClose(root)?.Focus(FocusState.Programmatic);
        });

    private static FrameworkElement? FindClose(DependencyObject parent)
    {
        if (parent is FrameworkElement element &&
            AutomationProperties.GetAutomationId(element) == "CloseButton")
            return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            if (FindClose(VisualTreeHelper.GetChild(parent, index)) is { } match)
                return match;
        return null;
    }
}
