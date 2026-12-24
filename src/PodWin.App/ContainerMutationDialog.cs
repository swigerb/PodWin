using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ContainerMutationDialog
{
    public static async Task<ContainerMutationOptions?> ConfirmAsync(
        XamlRoot? xamlRoot,
        ContainerMutationPrompt prompt,
        IUiStrings strings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (xamlRoot is null)
            return null;

        CheckBox? force = null;
        CheckBox? volumes = null;
        List<FrameworkElement> options = [];
        if (prompt.ShowForce)
        {
            force = CreateOption(
                "ContainerDeleteForce",
                strings.GetString("ContainersDeleteForce"));
            options.Add(force);
        }
        if (prompt.ShowRemoveVolumes)
        {
            volumes = CreateOption(
                "ContainerDeleteVolumes",
                strings.GetString("ContainersDeleteVolumes"));
            options.Add(volumes);
        }
        var layout = ConsentLayout.Around(prompt.Content, null, [.. options]);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = prompt.Content.Tone == ConsentTone.Caution
                ? new ConsentDialogTitle(prompt.Content.Title)
                : new TextBlock
                {
                    Text = prompt.Content.Title,
                    TextWrapping = TextWrapping.Wrap
                },
            Content = layout,
            PrimaryButtonText = prompt.Content.PrimaryButton,
            CloseButtonText = prompt.Content.CloseButton,
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, prompt.Content.Title);
        dialog.Opened += (_, _) =>
        {
            if (force is not null)
                force.IsTabStop = true;
            if (volumes is not null)
                volumes.IsTabStop = true;
        };
        var result = await ContentDialogPresenter.ShowAsync(
            dialog, ContentDialogPresentationKind.ContainerMutation, cancellationToken);
        if (result != ContentDialogResult.Primary)
            return null;
        return new(force?.IsChecked == true, volumes?.IsChecked == true);
    }

    private static CheckBox CreateOption(string automationId, string text)
    {
        var checkBox = new CheckBox
        {
            Content = text,
            IsChecked = false,
            IsTabStop = false
        };
        AutomationProperties.SetAutomationId(checkBox, automationId);
        AutomationProperties.SetName(checkBox, text);
        return checkBox;
    }
}
