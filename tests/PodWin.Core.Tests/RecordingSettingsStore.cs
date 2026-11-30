using PodWin.Presentation;

namespace PodWin.Core.Tests;

internal sealed class RecordingSettingsStore(SettingsLoadResult? initial = null) : ISettingsStore
{
    private readonly SettingsLoadResult loadResult = initial ?? new(new());

    public List<AppSettings> Saves { get; } = [];
    public Exception? SaveError { get; set; }

    public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(loadResult);
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SaveError is not null)
            throw SaveError;
        Saves.Add(settings);
        return Task.CompletedTask;
    }
}
