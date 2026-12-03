using PodWin.Core;

namespace PodWin.Presentation;

public static class AgentSandboxLogsNavigation
{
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
