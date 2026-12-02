using System.Net.Http.Headers;
using System.Reflection;
using Velopack;
using Velopack.Exceptions;

namespace PodWin.App.DirectUpdates;

internal sealed class VelopackUpdateBackend : IUpdateBackend
{
    private static readonly SocketsHttpHandler httpHandler = new()
    {
        AllowAutoRedirect = true,
    };
    private static readonly HttpClient httpClient = CreateHttpClient();
    private readonly VerifiedUpdateManager manager;
    private UpdateInfo? update;

    public VelopackUpdateBackend()
    {
        var trustRoot = UpdateTrustRoot.FromBase64(GetMetadata("PodWinUpdatePublicKeys"));
        var feed = new VerifiedUpdateFeed(
            httpClient,
            new Uri(GetMetadata("PodWinUpdateRepositoryUrl"), UriKind.Absolute),
            trustRoot);
        manager = new(
            new VerifiedUpdateSource(feed),
            new UpdateOptions { MaximumDeltasBeforeFallback = -1 });
    }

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

    public void VerifyBeforeRestart()
    {
        try
        {
            manager.ReverifyPackageBeforeApply(update?.TargetFullRelease ??
                throw new InvalidOperationException("No selected update."));
        }
        catch (Exception ex) when (IsUpdateFailure(ex))
        {
            throw new IOException("The downloaded update could not be verified.", ex);
        }
    }

    public void ApplyOnExit()
    {
        try
        {
            VelopackAsset selected = update?.TargetFullRelease ??
                throw new InvalidOperationException("No selected update.");
            manager.ReverifyPackageBeforeApply(selected);
            manager.WaitExitThenApplyUpdates(
                selected,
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

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(httpHandler)
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        string version = typeof(VelopackUpdateBackend).Assembly.GetName().Version?.ToString() ?? "1";
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("PodWin", version));
        return client;
    }

    private static string GetMetadata(string key)
    {
        var metadata = typeof(VelopackUpdateBackend).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == key);
        return metadata?.Value ??
            throw new UpdateVerificationException(
                $"The Direct update {key} value is missing from assembly metadata.");
    }

    private static bool IsUpdateFailure(Exception exception) => exception is
        UpdateVerificationException or AcquireLockFailedException or ChecksumFailedException or NotInstalledException or
        System.Text.Json.JsonException or FormatException;
}
