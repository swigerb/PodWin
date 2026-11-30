using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App;

/// <summary>
/// A refresh button is disabled while it runs, which would drop keyboard focus onto an
/// unrelated next tab stop. Return focus to the element that held it before the button.
/// </summary>
internal static class RefreshFocusReturn
{
    public static void Attach(Button refresh)
    {
        Control? returnTo = null;
        refresh.GettingFocus += (_, args) =>
            returnTo = args.OldFocusedElement is Control previous && !ReferenceEquals(previous, refresh) ? previous : null;
        refresh.LosingFocus += (_, args) =>
        {
            if (!refresh.IsEnabled && returnTo is { IsLoaded: true, IsEnabled: true } target)
                args.TrySetNewFocusedElement(target);
        };
    }
}
