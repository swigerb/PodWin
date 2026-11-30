using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ComposePage : Page
{
    private ShellPages pages = null!;
    public ComposeViewModel ViewModel { get; private set; } = null!;
    public ComposePage() { InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Required; }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Main.Compose;
        Bindings.Update();
    }

    private async void RuntimeUnavailableGuide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Control opener)
            await pages.OpenRuntimeUnavailableGuide(opener);
    }
}
