using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(ConsentLayout.Build(prompt.Content));
        if (prompt.ShowForce)
        {
            force = CreateOption(
                "ContainerDeleteForce",
                strings.GetString("ContainersDeleteForce"));
            layout.Children.Add(force);
        }
        if (prompt.ShowRemoveVolumes)
        {
            volumes = CreateOption(
                "ContainerDeleteVolumes",
                strings.GetString("ContainersDeleteVolumes"));
            layout.Children.Add(volumes);
        }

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
        dialog.Opened += async (_, _) =>
        {
            await Task.Delay(50);
            if (force is not null)
                force.IsTabStop = true;
            if (volumes is not null)
                volumes.IsTabStop = true;
            FocusClose(dialog);
        };
        var result = await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);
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
