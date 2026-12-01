using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace PodWin.App.DirectUpdates;

internal sealed class VerifiedUpdateSource(VerifiedUpdateFeed feed) : IUpdateSource
{
    private readonly object gate = new();
    private UpdateManifestPayload? lastVerifiedManifest;

    public async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger,
        string? appId,
        string channel,
        Guid? stagingId = null,
        VelopackAsset? latestLocalRelease = null)
    {
        UpdateManifestPayload manifest = await feed.FetchManifestAsync(
            channel, CancellationToken.None).ConfigureAwait(false);
        lock (gate)
            lastVerifiedManifest = manifest;

        return new VelopackAssetFeed
        {
            Assets =
            [
                new VelopackAsset
                {
                    Type = VelopackAssetType.Full,
                    PackageId = "PodWin",
                    Version = SemanticVersion.Parse(manifest.Version),
                    FileName = manifest.FileName,
                    Size = manifest.Size,
                    SHA1 = string.Empty,
                    SHA256 = manifest.Sha256.ToUpperInvariant(),
                    NotesMarkdown = string.Empty,
                    NotesHTML = string.Empty,
                },
            ],
        };
    }

    public Task DownloadReleaseEntry(
        IVelopackLogger logger,
        VelopackAsset releaseEntry,
        string localFile,
        Action<int> progress,
        CancellationToken cancelToken = default)
    {
        UpdateManifestPayload manifest = RequireManifest(releaseEntry);
        return feed.DownloadPackageAsync(manifest, localFile, progress, cancelToken);
    }

    public UpdateManifestPayload RequireManifest(VelopackAsset releaseEntry)
    {
        UpdateManifestPayload? manifest;
        lock (gate)
            manifest = lastVerifiedManifest;
        if (manifest is null ||
            !string.Equals(releaseEntry.FileName, manifest.FileName, StringComparison.Ordinal) ||
            !string.Equals(releaseEntry.Version.ToString(), manifest.Version, StringComparison.Ordinal) ||
            releaseEntry.Size != manifest.Size ||
            !string.Equals(releaseEntry.SHA256, manifest.Sha256.ToUpperInvariant(),
                StringComparison.Ordinal))
            throw new UpdateVerificationException(
                "The requested update package does not match the verified manifest.");
        return manifest;
    }
}
