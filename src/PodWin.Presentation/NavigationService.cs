namespace PodWin.Presentation;

public enum NavigationDestination
{
    Containers,
    Images,
    Volumes,
    Networks,
    Compose,
    Environment,
    Settings,
    AgentSandboxes
}

public interface INavigationService
{
    NavigationDestination Current { get; }
    bool CanGoBack { get; }
    event EventHandler? Changed;
    bool Navigate(NavigationDestination destination);
    bool GoBack();
}

// UI-independent history; selecting a destination never activates the runtime.
public sealed class NavigationService : INavigationService
{
    private readonly Stack<NavigationDestination> history = new();

    public NavigationDestination Current { get; private set; } = NavigationDestination.Containers;
    public bool CanGoBack => history.Count > 0;
    public event EventHandler? Changed;

    public bool Navigate(NavigationDestination destination)
    {
        if (!Enum.IsDefined(destination))
            throw new ArgumentOutOfRangeException(nameof(destination));
        if (destination == Current)
            return false;
        history.Push(Current);
        Current = destination;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool GoBack()
    {
        if (!history.TryPop(out var destination))
            return false;
        Current = destination;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
