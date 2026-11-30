using Microsoft.UI.Xaml;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ConsentLayout
{
    public static UIElement Build(ConsentContent content) => new ConsentLayoutView(content);
}
