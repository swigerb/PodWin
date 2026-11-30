using Windows.ApplicationModel;

namespace PodWin.App.StoreStartup;

internal sealed class WindowsStartupTaskSource : IStartupTaskSource
{
    public async Task<IStartupTask> OpenAsync(string taskId, CancellationToken cancellationToken) =>
        new WindowsStartupTask(await StartupTask.GetAsync(taskId).AsTask(cancellationToken));
}

internal sealed class WindowsStartupTask(StartupTask task) : IStartupTask
{
    public LaunchAtSignInState State => Map(task.State);

    public async Task<LaunchAtSignInState> RequestEnableAsync(CancellationToken cancellationToken) =>
        Map(await task.RequestEnableAsync().AsTask(cancellationToken));

    public void Disable() => task.Disable();

    private static LaunchAtSignInState Map(StartupTaskState state) => state switch
    {
        StartupTaskState.Disabled => LaunchAtSignInState.Disabled,
        StartupTaskState.DisabledByUser => LaunchAtSignInState.DisabledByUser,
        StartupTaskState.DisabledByPolicy => LaunchAtSignInState.DisabledByPolicy,
        StartupTaskState.Enabled => LaunchAtSignInState.Enabled,
        StartupTaskState.EnabledByPolicy => LaunchAtSignInState.EnabledByPolicy,
        _ => LaunchAtSignInState.Unknown
    };
}
