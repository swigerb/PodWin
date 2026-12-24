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

    // A choice is its name and its exact command, which is longer than a line of the review at 200 percent text. The text wraps, so
    // that neither the choice on screen nor a choice in the open list is cut off. The harness measures the choice on screen. The
    // template is markup in the design resources, so the app build checks it. Markup that is parsed here would fail only when
    // somebody opens the review. Code of the app never reaches for the application-wide resources, so the template is taken from
    // a copy of the design resources that is loaded from its file, as a dialog loads the resources of its buttons.
    private static readonly Uri designResources = new("ms-appx:///Styles/DesignResources.xaml");
    private const string wrappedChoiceTemplateKey = "PodWinWrappedChoiceItemTemplate";

    private static DataTemplate WrappedChoiceTemplate() =>
        (DataTemplate)new ResourceDictionary { Source = designResources }[wrappedChoiceTemplateKey];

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
            ItemTemplate = WrappedChoiceTemplate(),
            ItemsSource = choice.Options.Select(option => HumanSandboxTrialText.ProbeChoice(strings, option.Probe!)).ToList(),
            SelectedIndex = choice.CurrentIndex
        };
        AutomationProperties.SetAutomationId(probes, ProbeAutomationId);
        AutomationProperties.SetName(probes, header);

        var panel = ConsentLayout.Around(choice.Current.Confirmation, above: probes);
        probes.SelectionChanged += (_, _) =>
        {
            if (choice.TrySelect(probes.SelectedIndex))
                panel.Show(choice.Current.Confirmation);
        };
        dialog.Content = panel;
        dialog.Opened += (_, _) => probes.IsTabStop = true;
    }
}
