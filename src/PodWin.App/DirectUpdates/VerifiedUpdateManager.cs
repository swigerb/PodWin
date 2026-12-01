using Velopack;
using Velopack.Sources;

namespace PodWin.App.DirectUpdates;

internal sealed class VerifiedUpdateManager : UpdateManager
{
    private readonly VerifiedUpdateSource verifiedSource;

    public VerifiedUpdateManager(
        VerifiedUpdateSource source,
        UpdateOptions? options = null,
        Velopack.Locators.IVelopackLocator? locator = null)
        : base(source, options, locator)
        => verifiedSource = source;

    public override async Task DownloadUpdatesAsync(
        UpdateInfo updates,
        Action<int>? progress = null,
        CancellationToken cancelToken = default)
    {
        UpdateManifestPayload manifest = verifiedSource.RequireManifest(updates.TargetFullRelease);
        await base.DownloadUpdatesAsync(updates, progress, cancelToken).ConfigureAwait(false);
        ReverifyPackage(manifest);
    }

    public void ReverifyPackageBeforeApply(VelopackAsset releaseEntry)
    {
        UpdateManifestPayload manifest = verifiedSource.RequireManifest(releaseEntry);
        ReverifyPackage(manifest);
    }

    private void ReverifyPackage(UpdateManifestPayload manifest)
    {
        string packagesDirectory = Locator.PackagesDir ??
            throw new UpdateVerificationException("The update package directory is unavailable.");
        string path = Path.Combine(packagesDirectory, manifest.FileName);
        try
        {
            VerifiedUpdateFeed.VerifyFile(path, manifest);
        }
        catch
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Preserve the verification failure.
            }
            throw;
        }
    }
}
