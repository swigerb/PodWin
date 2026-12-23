using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The shell choice of the Open shell review: <c>/bin/sh</c> (the default), <c>/bin/bash</c>, or a path of the person's own.
/// What is valid is decided by <see cref="ShellReviewModel"/>, with the one rule of Core. The reason that a path can't be
/// used sits beside its field, and the review's button waits until the path is valid.
/// </summary>
internal sealed partial class ShellChoiceView : UserControl
{
    private readonly ShellReviewModel model;

    public ShellChoiceView(ShellReviewModel model, IUiStrings strings)
    {
        this.model = model;
        InitializeComponent();
        Choices.Header = strings.GetString("ContainerShellChoiceHeader");
        Choices.Items.Add(string.Format(
            CultureInfo.CurrentCulture, strings.GetString("ContainerShellChoiceSh"), ShellReviewModel.DefaultShell));
        Choices.Items.Add(ShellReviewModel.BashShell);
        Choices.Items.Add(strings.GetString("ContainerShellChoiceOther"));
        Choices.SelectedIndex = (int)model.Choice;
        PathBox.Header = strings.GetString("ContainerShellPathHeader");
        AutomationProperties.GetDescribedBy(PathBox).Add(PathMessage);
    }

    /// <summary>The choice or the path changed. The review decides from the model whether it can go on.</summary>
    public event EventHandler? Changed;

    private void Choices_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Choices.SelectedIndex < 0)
            return;
        model.Choice = (ShellChoice)Choices.SelectedIndex;
        PathBox.Visibility = model.Choice == ShellChoice.Other ? Visibility.Visible : Visibility.Collapsed;
        Update();
    }

    private void PathBox_TextChanged(object sender, TextChangedEventArgs args)
    {
        model.CustomPath = PathBox.Text;
        Update();
    }

    // A space at an end is never part of a shell path, and often comes with a paste. It goes when the person leaves the field,
    // so that the review shows exactly what runs. Control characters stay, and the model refuses them with their reason.
    private void PathBox_LostFocus(object sender, RoutedEventArgs args)
    {
        var tidy = ShellReviewModel.WithoutOuterSpaces(PathBox.Text);
        if (!string.Equals(tidy, PathBox.Text, StringComparison.Ordinal))
            PathBox.Text = tidy;
    }

    private void Update()
    {
        var message = model.PathMessage;
        PathMessage.Text = message;
        PathMessage.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
