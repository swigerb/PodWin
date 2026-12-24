using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

// One destination in a consent list: the name, and the mark as words with an icon. The words carry the meaning and the icon
// is decoration, so the host's accessible name holds the words and the words are not read a second time.
internal sealed partial class ConsentHostRow : UserControl
{
    public ConsentHostRow(int index, ConsentHost host)
    {
        InitializeComponent();
        HostText.Text = host.Host;
        AutomationProperties.SetAutomationId(HostText, $"ConsentHost{index}");
        AutomationProperties.SetName(HostText, host.AccessibleName.Length > 0 ? host.AccessibleName : host.Host);
        if (host.MarkText.Length > 0)
        {
            MarkText.Text = host.MarkText;
            MarkText.Visibility = Visibility.Visible;
            AutomationProperties.SetAutomationId(MarkText, $"ConsentHostMark{index}");
        }

        var icon = host.Mark switch
        {
            ConsentHostMark.Allowed => ("\uE73E", "ConsentHostAllowedIconStyle"),
            ConsentHostMark.NotAllowed => ("\uE711", "ConsentHostNotAllowedIconStyle"),
            ConsentHostMark.New => ("\uE710", "ConsentHostNewIconStyle"),
            _ => default
        };
        if (icon.Item1 is null)
            return;
        MarkIcon.Glyph = icon.Item1;
        MarkIcon.Style = (Style)Resources[icon.Item2];
        MarkIcon.Visibility = Visibility.Visible;
    }
}
