using System.Runtime.InteropServices;

namespace PodWin.App.StoreStartup;

public interface IStartupTask
{
    LaunchAtSignInState State { get; }
    Task<LaunchAtSignInState> RequestEnableAsync(CancellationToken cancellationToken);
    void Disable();
}

public interface IStartupTaskSource
{
    Task<IStartupTask> OpenAsync(string taskId, CancellationToken cancellationToken);
}

public sealed class StartupTaskService(
    IStartupTaskSource source,
    Func<TimeSpan, CancellationToken, Task>? wait = null) : ILaunchAtSignInService
{
    // Must match the uap5:StartupTask TaskId declared in Package.appxmanifest.
    public const string TaskId = "PodWinStartup";
    private const int disableReadAttempts = 20;
    private static readonly TimeSpan disableReadInterval = TimeSpan.FromMilliseconds(250);
    private readonly Func<TimeSpan, CancellationToken, Task> delay = wait ?? Task.Delay;

    public Task<LaunchAtSignInState> GetStateAsync(CancellationToken cancellationToken) =>
        TranslateAsync(async () => (await source.OpenAsync(TaskId, cancellationToken)).State);

    public Task<LaunchAtSignInState> EnableAsync(CancellationToken cancellationToken) =>
        TranslateAsync(async () =>
        {
            var task = await source.OpenAsync(TaskId, cancellationToken);
            return await task.RequestEnableAsync(cancellationToken);
        });

    // StartupTask.Disable is synchronous, but a newly opened WinRT object can briefly retain its previous state.
    // Wait for Windows to report an off state before allowing the switch to settle.
    public Task<LaunchAtSignInState> DisableAsync(CancellationToken cancellationToken) =>
        TranslateAsync(async () =>
        {
            (await source.OpenAsync(TaskId, cancellationToken)).Disable();
            var state = (await source.OpenAsync(TaskId, cancellationToken)).State;
            for (var attempt = 1; attempt < disableReadAttempts && !IsOff(state); attempt++)
            {
                await delay(disableReadInterval, cancellationToken);
                state = (await source.OpenAsync(TaskId, cancellationToken)).State;
            }
            return state;
        });

    private static bool IsOff(LaunchAtSignInState state) => state is
        LaunchAtSignInState.Disabled or
        LaunchAtSignInState.DisabledByUser or
        LaunchAtSignInState.DisabledByPolicy;

    private static async Task<LaunchAtSignInState> TranslateAsync(Func<Task<LaunchAtSignInState>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or
            UnauthorizedAccessException or IOException or NotSupportedException)
        {
            throw new LaunchAtSignInException(ex.HResult, ex);
        }
    }
}
