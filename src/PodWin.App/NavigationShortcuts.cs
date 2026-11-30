using PodWin.Presentation;

namespace PodWin.App;

internal static class NavigationShortcuts
{
    public static bool IsCommandPalette(bool isK, bool controlDown, bool menuDown, bool shiftDown) =>
        isK && controlDown && !menuDown && !shiftDown;

    public static bool TryNavigate(
        NavigationViewModel navigation,
        int number,
        Func<NavigationDestination, bool> isAvailable)
    {
        if (!NavigationShortcutMap.TryGetDestination(number, out var target) || !isAvailable(target))
            return false;
        navigation.NavigateCommand.Execute(target);
        return true;
    }
}
