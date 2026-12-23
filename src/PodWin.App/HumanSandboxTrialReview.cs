using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The first control of the review of a sandbox trial: which of the fixed commands the trial runs. The fields below it always
/// show the exact command of the choice that is on screen, and the choice that is on screen when the person accepts is the one
/// that runs. Nothing that a person types reaches the command.
/// </summary>
internal static class HumanSandboxTrialReview
{
    internal const string ProbeAutomationId = "HumanSandboxTrialProbe";

    internal static void Attach(ContentDialog dialog, HumanSandboxTrialReviewChoice choice, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(choice);
        var header = HumanSandboxTrialText.ProbeHeader(strings);
        var probes = new ComboBox
        {
            Header = header,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // The review opens on Cancel. A control that could take the focus first stays out of the Tab order until the dialog
            // is open.
            IsTabStop = false,
            ItemsSource = choice.Options.Select(option => HumanSandboxTrialText.ProbeChoice(strings, option.Probe!)).ToList(),
            SelectedIndex = choice.CurrentIndex
        };
        AutomationProperties.SetAutomationId(probes, ProbeAutomationId);
        AutomationProperties.SetName(probes, header);

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(probes);
        layout.Children.Add(ConsentLayout.Build(choice.Current.Confirmation));
        probes.SelectionChanged += (_, _) =>
        {
            if (choice.TrySelect(probes.SelectedIndex))
                layout.Children[1] = ConsentLayout.Build(choice.Current.Confirmation);
        };
        dialog.Content = layout;
        dialog.Opened += (_, _) => probes.IsTabStop = true;
    }
}
