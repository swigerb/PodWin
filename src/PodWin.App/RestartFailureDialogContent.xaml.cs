using Microsoft.UI.Xaml.Controls;

namespace PodWin.App;

public sealed partial class RestartFailureDialogContent : UserControl
{
    public RestartFailureDialogContent(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }
}
