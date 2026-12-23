using System.Runtime.Versioning;
using PodWin.Core.Archives;

namespace PodWin.Core;

[SupportedOSPlatform("windows")]
public sealed class StoreImageLoadStaging(Func<string> localCacheFolder) : IImageLoadStaging
{
    // A tar archive, or one that gzip packed: the file name only tells which of the two the person picked.
    private static readonly string[] archiveExtensions = [".tar", ".tar.gz", ".tgz"];

    public static bool IsLocalTarPath(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).ContainsAny(':', '/') ||
            !archiveExtensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ||
            Path.GetFullPath(path) != path)
            return false;
        if (new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            return false;
        // Walk from the drive down, not from the leaf up: don't follow a junction for picker metadata.
        for (int i = path.IndexOf('\\', 3); i >= 0; i = path.IndexOf('\\', i + 1))
        {
            if ((new DirectoryInfo(path[..i]).Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
        }
        return true;
    }

    // Test seams: the limits are lowered in tests, the architecture of this PC decides which platform an OCI archive gives, and
    // a test can read the source a second time from other bytes, which the open source handle does not allow.
    internal ImageArchiveLimits Limits { get; init; } = ImageArchiveLimits.Default;
    internal RuntimeArchitecture Host { get; init; } = HostArchitecture.Current();
    internal Func<PinnedArchiveSource, Stream> OpenSource { get; init; } = source => source.OpenReadStream();

    // Checking reads only the person's file. The package cache is resolved when the load is confirmed, never earlier.
    public Task<ImageArchiveCheckResult> CheckAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(new ImageArchiveCheckResult(ArchiveStageFailure.Canceled));
        if (!IsLocalTarPath(request.SourcePath) || Path.GetFileName(request.SourcePath) != request.FileName)
            return Task.FromResult(new ImageArchiveCheckResult(ArchiveStageFailure.InvalidPath));
        return ImageArchiveChecker.CheckAsync(request, Limits, Host, progress, cancellationToken);
    }

    public Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(
        IImageArchiveCheck check, string sessionDataFolder, CancellationToken cancellationToken) =>
        ImageArchiveStaging.MeasureDiskSpaceAsync(
            PinnedImageLoadStaging.StoreRoot(localCacheFolder()), check, sessionDataFolder, cancellationToken);

    public Task<ImageLoadStageResult> StageAsync(
        IImageArchiveCheck check, ImageLoadDiskSpace diskSpace, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(new ImageLoadStageResult(ArchiveStageFailure.Canceled));
        return ImageArchiveStaging.StageAsync(
            PinnedImageLoadStaging.StoreRoot(localCacheFolder()), provisionPrivateCache: true, check, diskSpace, OpenSource,
            progress, cancellationToken);
    }
}
