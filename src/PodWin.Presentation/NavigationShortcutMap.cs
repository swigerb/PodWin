namespace PodWin.Presentation;

public static class NavigationShortcutMap
{
    private static readonly NavigationDestination[] ordered =
    [
        NavigationDestination.Containers,
        NavigationDestination.Images,
        NavigationDestination.Volumes,
        NavigationDestination.Networks,
        NavigationDestination.Compose,
        NavigationDestination.Environment,
        NavigationDestination.Settings,
        NavigationDestination.AgentSandboxes
    ];

    public static bool TryGetDestination(int number, out NavigationDestination destination)
    {
        if (number >= 1 && number <= ordered.Length)
        {
            destination = ordered[number - 1];
            return true;
        }
        destination = default;
        return false;
    }

    public static int? NumberFor(NavigationDestination destination)
    {
        var index = Array.IndexOf(ordered, destination);
        return index < 0 ? null : index + 1;
    }
}
