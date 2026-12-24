using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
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
}
