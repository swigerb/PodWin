using PodWin.Core;

namespace PodWin.Presentation;

public static class AgentSandboxLogsNavigation
{
    public static ContainerSummary? ResolveContainer(
        ContainersViewModel containers, string? containerId)
    {
        ArgumentNullException.ThrowIfNull(containers);
        if (string.IsNullOrEmpty(containerId) ||
            containers.InventoryState != ContainerInventoryState.Ready)
            return null;
        var matches = containers.InventoryItems?
            .Where(row => string.Equals(row.Id, containerId, StringComparison.Ordinal))
            .ToArray();
        return matches is { Length: 1 } ? matches[0] : null;
    }

    public static async Task OpenAsync(
        ContainersViewModel containers, ContainerSummary target, Func<Task> openAsync,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(containers);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(openAsync);
        token.ThrowIfCancellationRequested();

        var searchText = containers.SearchText;
        var onlyRunning = containers.OnlyRunning;
        containers.SearchText = "";
        containers.OnlyRunning = false;
        containers.SelectedContainer = target;
        try
        {
            await openAsync();
        }
        finally
        {
            containers.SearchText = searchText;
            containers.OnlyRunning = onlyRunning;
        }
    }
}
