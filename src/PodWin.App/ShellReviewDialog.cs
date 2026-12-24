using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The review before a shell opens: the session, the container, its full ID and the user, then the shell to run, then what a
/// shell can do. <b>Cancel</b> has the focus, and the button that opens the shell waits for a valid path.
/// </summary>
internal static class ShellReviewDialog
{
    public static async Task<bool> ConfirmAsync(
        XamlRoot? xamlRoot,
        ConsentContent content,
        ShellReviewModel model,
        IUiStrings strings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(strings);
        if (xamlRoot is null)
            return false;

        var choice = new ShellChoiceView(model, strings);
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            Title = new ConsentDialogTitle(content.Title),
            Content = ConsentLayout.Build(content, choice),
            PrimaryButtonText = content.PrimaryButton,
            CloseButtonText = content.CloseButton,
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = model.IsValid
        };
        AutomationProperties.SetName(dialog, content.Title);
        AutomationProperties.SetAutomationId(dialog, "ContainerShellReviewDialog");
        choice.Changed += (_, _) => dialog.IsPrimaryButtonEnabled = model.IsValid;
        // A path that can't be used never reaches Open shell, whatever way the button was pressed.
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !model.IsValid;
        return await ContentDialogPresenter.ShowAsync(
            dialog, ContentDialogPresentationKind.Consent, cancellationToken) == ContentDialogResult.Primary;
    }
}
