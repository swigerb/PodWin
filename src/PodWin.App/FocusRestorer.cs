using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PodWin.App;

internal static class FocusRestorer
{
    // Keyboard focus shows the focus rectangle; the user reached the opener by keyboard and returns from a dialog.
    public static void Restore(FocusRestoration state, Control target)
    {
        var token = state.Begin();
        target.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            var root = target.XamlRoot;
            var loaded = target.IsLoaded && root is not null;
            var dialogOpen = root is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .Any(popup => popup.Child is ContentDialog);
            var usable = target.IsEnabled && target.IsTabStop && target.Visibility == Visibility.Visible;
            if (state.ShouldRestore(token, loaded, usable, dialogOpen))
                target.Focus(FocusState.Keyboard);
        });
    }
}
