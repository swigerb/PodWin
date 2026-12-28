using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.App.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal sealed partial class ConsentLayoutView : UserControl
{
    public ConsentLayoutView(ConsentContent content, UIElement? beforeExplanation = null)
    {
        InitializeComponent();
        ExplanationText.Text = content.Explanation;
        if (ConsentConsequence.ShowsLine(content))
            ConsequenceText.Text = content.Consequence;
        else
            RootPanel.Children.Remove(ConsequenceText);
        if (beforeExplanation is not null)
            RootPanel.Children.Insert(RootPanel.Children.IndexOf(ExplanationText), beforeExplanation);

        if (!content.RequiresReadingToEnd)
            RootPanel.Children.Remove(ReadToEndText);
        if (content.HostList is { } hostList)
            BuildHostList(hostList);
        else
            RootPanel.Children.Remove(HostListPanel);

        if (content.Fields.Length == 0)
        {
            RootPanel.Children.Remove(FieldsGrid);
            return;
        }

        var labelStyle = (Style)Resources["ConsentFieldLabelStyle"];
        var valueStyle = (Style)Resources["ConsentFieldValueStyle"];
        var monospaceValueStyle = (Style)Resources["ConsentFieldMonospaceValueStyle"];
        var monospaceValueWellStyle = (Style)Resources["ConsentFieldMonospaceValueWellStyle"];
        for (var n = 0; n < content.Fields.Length; n++)
        {
            var field = content.Fields[n];
            FieldsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = field.Label, Style = labelStyle };
            AutomationProperties.SetAutomationId(label, $"ConsentFieldLabel{n}");
            var value = new TextBlock { Text = field.Value, Style = field.Monospace ? monospaceValueStyle : valueStyle };
            AutomationProperties.SetAutomationId(value, $"ConsentFieldValue{n}");
            AutomationProperties.SetName(value, field.Value);
            AutomationProperties.SetLabeledBy(value, label);
            FrameworkElement valueContainer = field.Monospace
                ? new Border { Style = monospaceValueWellStyle, Child = value }
                : value;
            Grid.SetRow(label, n);
            Grid.SetRow(valueContainer, n);
            Grid.SetColumn(valueContainer, 1);
            FieldsGrid.Children.Add(label);
            FieldsGrid.Children.Add(valueContainer);
        }
    }

    // The last thing in the text, whatever it is: the last element of the layout. A person has seen the text to its end when
    // the bottom of this element is in view. It is chosen by its place and not by its name, so that the gate cannot measure
    // the end of an earlier part (the list of hosts) and leave what follows unseen.
    internal FrameworkElement EndOfText => (FrameworkElement)RootPanel.Children[RootPanel.Children.Count - 1];

    // The hint is what the person hears with the dialog that opens, so it is shown and not read again. The end of the text is a
    // change that nothing else says: it is read once, by the helper that reads every other status line. That second text is
    // shorter, and it comes while the scroll that reached the end can still run. The line keeps the height of the hint, so that
    // nothing under it moves and the end stays in view.
    internal void ShowReadToEnd(string text, bool announce = false)
    {
        ReadToEndText.MinHeight = ReadToEndText.ActualHeight;
        ReadToEndText.Visibility = Visibility.Visible;
        if (announce)
            LiveText.Say(ReadToEndText, text);
        else
            LiveText.ShowQuietly(ReadToEndText, text);
    }

    // The destinations: each one has an icon and words, in the order of the request.
    private void BuildHostList(ConsentHostList list)
    {
        HostListHeading.Text = list.Heading;
        if (list.Hosts.IsDefaultOrEmpty)
        {
            var none = new TextBlock
            {
                Text = list.EmptyText,
                Style = (Style)Resources["ConsentFieldValueStyle"]
            };
            AutomationProperties.SetAutomationId(none, "ConsentHostsNone");
            HostRows.Children.Add(none);
        }
        else
        {
            for (var n = 0; n < list.Hosts.Length; n++)
                HostRows.Children.Add(new ConsentHostRow(n, list.Hosts[n]));
        }

        if (list.Note.Length > 0)
            HostListNote.Text = list.Note;
        else
            HostListPanel.Children.Remove(HostListNote);
    }
}
