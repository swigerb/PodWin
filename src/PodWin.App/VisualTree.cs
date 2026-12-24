using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace PodWin.App;

internal static class VisualTree
{
    public static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current == ancestor)
                return true;
        return false;
    }
}
