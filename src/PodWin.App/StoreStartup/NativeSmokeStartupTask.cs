namespace PodWin.App.StoreStartup;

// The smoke build is unpackaged, so it never opens the test user's Windows startup task. The task lives in memory, starts
// Disabled as it does on a fresh Store install, answers the same requests as Windows does, and records each one so a
// test can prove what was asked.
public sealed class NativeSmokeStartupTaskSource : IStartupTaskSource
{
    private readonly Lock gate = new();
    private readonly List<string> requests = [];
    private LaunchAtSignInState state = LaunchAtSignInState.Disabled;

    // Every open and change, oldest first.
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (gate)
                return [.. requests];
        }
    }

    public Task<IStartupTask> OpenAsync(string taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Windows rejects a task the manifest does not declare.
        if (taskId != StartupTaskService.TaskId)
            throw new ArgumentException("The startup task is not declared by the package.", nameof(taskId));
        Record($"open:{taskId}");
        return Task.FromResult<IStartupTask>(new NativeSmokeStartupTask(this));
    }

    internal LaunchAtSignInState State
    {
        get
        {
            lock (gate)
                return state;
        }
    }

    internal LaunchAtSignInState Enable()
    {
        lock (gate)
        {
            requests.Add("enable");
            return state = LaunchAtSignInState.Enabled;
        }
    }

    internal void Disable()
    {
        lock (gate)
        {
            requests.Add("disable");
            state = LaunchAtSignInState.Disabled;
        }
    }

    private void Record(string request)
    {
        lock (gate)
            requests.Add(request);
    }
}

internal sealed class NativeSmokeStartupTask(NativeSmokeStartupTaskSource source) : IStartupTask
{
    public LaunchAtSignInState State => source.State;

    public Task<LaunchAtSignInState> RequestEnableAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(source.Enable());
    }

    public void Disable() => source.Disable();
}
