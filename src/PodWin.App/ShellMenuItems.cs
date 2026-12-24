using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Puts the state of Open shell on the items of a menu. The row menu and the Details menu both use it, and the state comes
/// from <see cref="ContainersViewModel.ShellMenu"/>, so the menus decide nothing and can't differ.
/// </summary>
internal static class ShellMenuItems
{
    public static void Apply(MenuFlyoutItem item, MenuFlyoutItem? reasonItem, ShellMenuState state)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Visibility = state.Visible ? Visibility.Visible : Visibility.Collapsed;
        item.IsEnabled = state.Enabled;
        AutomationProperties.SetHelpText(item, state.Reason);
        if (reasonItem is null)
            return;
        reasonItem.Text = state.Reason;
        // The reason is the name that a screen reader speaks, not the fixed text of the resource.
        AutomationProperties.SetName(reasonItem, state.Reason);
        reasonItem.Visibility = state.Reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
