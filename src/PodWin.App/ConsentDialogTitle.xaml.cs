using Microsoft.UI.Xaml.Controls;

namespace PodWin.App;

internal sealed partial class ConsentDialogTitle : UserControl
{
    public ConsentDialogTitle(string title)
    {
        InitializeComponent();
        TitleText.Text = title;
    }
}
