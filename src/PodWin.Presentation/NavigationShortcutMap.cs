namespace PodWin.Presentation;

public static class NavigationShortcutMap
{
    public const int CommaKeyCode = 188;

    private static readonly NavigationDestination[] numbered =
    [
        NavigationDestination.Containers,
        NavigationDestination.Images,
        NavigationDestination.Volumes,
        NavigationDestination.Networks,
        NavigationDestination.Environment,
        NavigationDestination.AgentSandboxes
    ];

    public static bool TryGetDestination(int shortcut, out NavigationDestination destination)
    {
        if (shortcut >= 1 && shortcut <= numbered.Length)
        {
            destination = numbered[shortcut - 1];
            return true;
        }
        if (shortcut == CommaKeyCode)
        {
            destination = NavigationDestination.Settings;
            return true;
        }
        destination = default;
        return false;
    }

    public static int? NumberFor(NavigationDestination destination)
    {
        var index = Array.IndexOf(numbered, destination);
        if (index >= 0)
            return index + 1;
        return destination == NavigationDestination.Settings ? CommaKeyCode : null;
    }

}
