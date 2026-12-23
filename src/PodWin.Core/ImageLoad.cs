using System.Runtime.Versioning;
using PodWin.Core.Archives;

namespace PodWin.Core;

public sealed record ImageLoadRequest(string SourcePath, string FileName, long Length);

public enum ImageLoadPhase { Staging, Loading }

public sealed record ImageLoadProgress(
    ImageLoadPhase Phase, long CopiedBytes, long TotalBytes, ImagePullProgress? Native);

public enum ImageLoadOutcome { Succeeded, Failed, Canceled, Refused }

public enum ImageLoadRefusal { None, StalePlan, OwnerBusy, Unavailable }

public sealed record ImageLoadResult(
    ImageLoadOutcome Outcome,
    ImageLoadRefusal Refusal,
    ArchiveStageFailure StageFailure,
    int? HResult,
    ArchiveCleanupResult Cleanup,
    bool Dispatched = false);

/// <summary>Dispatched is true only once the native load call returned an operation; pre-dispatch results are false.</summary>
public sealed record ImageLoadNativeResult(ImageLoadOutcome Outcome, int? HResult = null, bool Dispatched = true)
{
    public static ImageLoadNativeResult NotDispatched(ImageLoadOutcome outcome, int? hResult = null) =>
        new(outcome, hResult, false);

    public static ImageLoadNativeResult Succeeded() => new(ImageLoadOutcome.Succeeded);
    public static ImageLoadNativeResult Canceled(int? hResult = null) => new(ImageLoadOutcome.Canceled, hResult);
    public static ImageLoadNativeResult Failed(int hResult) => new(ImageLoadOutcome.Failed, hResult);
}

public interface IImageLoadOwner
{
    /// <summary>Recheck the owner after native preflight and retain the operation until it settles, even on cancellation.</summary>
    Task<ImageLoadNativeResult> LoadImageAsync(
        string stagedPath, IProgress<ImagePullProgress> progress, Func<bool> stillCurrent, CancellationToken cancellationToken);
}

public sealed record ImageLoadStageResult(
    ArchiveStageFailure Failure,
    IStagedArchive? Staged = null,
    bool StalePlan = false,
    ArchiveCleanupResult? Cleanup = null);

public interface IImageLoadStaging
{
    Task<ImageLoadStageResult> StageAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken);
}

public static class ImageLoadLimits
{
    public const long MaximumArchiveBytes = 16L * 1024 * 1024 * 1024;
}

public static class ImageLoadQualification
{
    /// <summary>
    /// The SDK that Load was last proven with on a real x64 host. Load stays off with any other SDK, so change this
    /// only after the same check passes with the SDK in <see cref="WslcSdk"/>.
    /// </summary>
    internal const string QualifiedSdkVersion = "3.0.3";

    // A minimum, not an exact match: a newer WSLc never turns a feature off.
    private static readonly Version minimumWslcVersion = new(3, 1, 0, 0);

    public static bool IsHostQualified(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        IsHostQualified(channel, architecture, build) && sdkVersion == QualifiedSdkVersion;

    internal static bool IsQualified(RuntimeCapabilityContext context, bool evaluateInstalledRuntime) =>
        IsHostQualified(context.Channel, context.Architecture, context.WindowsBuild, context.SdkPackageVersion) &&
        IsWslcQualified(context.ClientVersion) &&
        (!evaluateInstalledRuntime || IsWslcQualified(context.InstalledRuntimeVersion));

    internal static bool IsWslcQualified(string? version) => RuntimeCapabilities.IsAtLeast(version, minimumWslcVersion);

    internal static string UnavailableReason(RuntimeCapabilityContext context) =>
        IsHostQualified(context.Channel, context.Architecture, context.WindowsBuild) &&
        context.SdkPackageVersion != QualifiedSdkVersion
            ? $"Loading saved images is off until it is qualified with WSLc SDK {WslcSdk.PackageVersion}."
            : "Loading saved images requires Store on native x64, Windows build 26300 and WSLc client and runtime " +
              "3.1.0 or later.";

    private static bool IsHostQualified(RuntimeChannel channel, RuntimeArchitecture architecture, int? build) =>
        channel == RuntimeChannel.Store && architecture == RuntimeArchitecture.X64 &&
        build == RuntimeCapabilities.ImageLoadWindowsBuild;
}

/// <summary>Cancellation is a request; a known native success is never downgraded by a late cancel.</summary>
public static class ImageLoadCompletion
{
    public static async Task<ImageLoadNativeResult> SettleAsync(
        Task native, Action cancel, CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(() =>
        {
            try { cancel(); }
            catch (Exception) { /* The native task still settles and decides the outcome. */ }
        });
        try
        {
            await native.ConfigureAwait(false);
            return ImageLoadNativeResult.Succeeded();
        }
        catch (Exception ex)
        {
            return FromException(ex, cancellationToken);
        }
    }

    /// <summary>Maps a thrown failure to a fixed result: only the HResult crosses, never the message.</summary>
    public static ImageLoadNativeResult FromException(Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return cancellationToken.IsCancellationRequested
            ? ImageLoadNativeResult.Canceled(exception.HResult)
            : ImageLoadNativeResult.Failed(exception.HResult);
    }
}

/// <summary>Copies the user's picked archive into PodWin-owned private staging; WSLc never sees the source path.</summary>
[SupportedOSPlatform("windows")]
public sealed class PinnedImageLoadStaging(string stagingRoot) : IImageLoadStaging
{
    private bool IsStoreCache { get; init; }

    public static PinnedImageLoadStaging ForStore(string localCacheFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localCacheFolder);
        if (!Path.IsPathFullyQualified(localCacheFolder) || localCacheFolder.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("The package cache must be a local absolute path.", nameof(localCacheFolder));
        return new(Path.Combine(localCacheFolder, "cache", "ImageLoadStaging")) { IsStoreCache = true };
    }

    public async Task<ImageLoadStageResult> StageAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var source = ArchiveSourceHandle.Open(request.SourcePath);
        if (source.PinnedSource is not { } pinned)
            return new(source.Failure);
        long length;
        using (var stream = pinned.OpenReadStream())
            length = stream.Length;
        if (length != request.Length)
            return new(ArchiveStageFailure.None, StalePlan: true);
        var stager = new ArchiveStager(stagingRoot, ImageLoadLimits.MaximumArchiveBytes, progress)
        {
            ProvisionPrivateCache = IsStoreCache
        };
        var result = await stager
            .StageAsync(pinned, cancellationToken).ConfigureAwait(false);
        return new(result.Failure, result.StagedArchive, Cleanup: result.CleanupResult);
    }
}
