using System.Reflection;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace PodWin.App.DirectUpdates;

internal sealed class VelopackUpdateBackend : IUpdateBackend
{
    private readonly UpdateManager manager = new(new GithubSource(
        GetRepositoryUrl(), accessToken: null, prerelease: false),
        new UpdateOptions { MaximumDeltasBeforeFallback = -1 });
    private UpdateInfo? update;

    public bool IsInstalled => manager.IsInstalled;

    public async Task<string?> CheckAsync(CancellationToken cancellationToken)
    {
        update = null;
        cancellationToken.ThrowIfCancellationRequested();
        // This pinned API has no check cancellation token. Drain it before accepting
        // cancellation so a second check cannot race the first.
        UpdateInfo? candidate = null;
        await RunAsync(async () => { candidate = await manager.CheckForUpdatesAsync(); });
        cancellationToken.ThrowIfCancellationRequested();
        update = candidate;
        return candidate?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken) =>
        RunAsync(() => manager.DownloadUpdatesAsync(update ?? throw new InvalidOperationException("Check for updates first."),
            progress.Report, cancellationToken));

    public void ApplyOnExit()
    {
        try
        {
            manager.WaitExitThenApplyUpdates(
                update?.TargetFullRelease ?? throw new InvalidOperationException("No selected update."),
                silent: false, restart: true);
        }
        catch (Exception ex) when (IsUpdateFailure(ex))
        {
            throw new IOException("The update could not be scheduled.", ex);
        }
    }

    private static async Task RunAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception ex) when (IsUpdateFailure(ex))
        {
            throw new IOException("The update operation failed.", ex);
        }
    }

    private static string GetRepositoryUrl()
    {
        var metadata = typeof(VelopackUpdateBackend).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "PodWinUpdateRepositoryUrl");
        return metadata?.Value ??
            throw new InvalidOperationException("The Direct update repository URL is missing from assembly metadata.");
    }

    private static bool IsUpdateFailure(Exception exception) => exception is
        AcquireLockFailedException or ChecksumFailedException or NotInstalledException or
        System.Text.Json.JsonException or FormatException;
}
