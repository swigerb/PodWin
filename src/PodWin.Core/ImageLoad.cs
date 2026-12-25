using System.Runtime.Versioning;
using PodWin.Core.Archives;

namespace PodWin.Core;

public sealed record ImageLoadRequest(string SourcePath, string FileName, long Length);

/// <summary>
/// The steps that report progress once the person has chosen Load. <see cref="Staging"/> writes PodWin's copy of the archive, and
/// <see cref="Verifying"/> reads that copy once more to compare it. Each counts bytes of the file from nothing, so a count never
/// says more than its length. The check of the file came before and is the dialog's.
/// </summary>
public enum ImageLoadPhase { Staging, Loading, Verifying }

public sealed record ImageLoadProgress(
    ImageLoadPhase Phase, long CopiedBytes, long TotalBytes, ImagePullProgress? Native);

public enum ImageLoadOutcome { Succeeded, Failed, Canceled, Refused }

public enum ImageLoadRefusal
{
    None,
    StalePlan,
    OwnerBusy,
    Unavailable,

    /// <summary>The load came without a check of the archive and a disk-space result that was measured for it.</summary>
    NotChecked,

    /// <summary>The disk-space result says that a drive does not have what the load needs. Nothing was written.</summary>
    NotEnoughSpace
}

public sealed record ImageLoadResult(
    ImageLoadOutcome Outcome,
    ImageLoadRefusal Refusal,
    ArchiveStageFailure StageFailure,
    int? HResult,
    ArchiveCleanupResult Cleanup,
    bool Dispatched = false,
    ImageArchiveRefusalInfo? Archive = null,
    ImageLoadDiskSpace? Space = null);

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
    ArchiveCleanupResult? Cleanup = null,
    ImageArchiveRefusalInfo? Refusal = null);

/// <summary>
/// Three calls, so that nothing is read before the person agrees, nothing is written before the disk space is known to be
/// enough, and nothing is loaded before the person knows what it is.
/// </summary>
public interface IImageLoadStaging
{
    /// <summary>
    /// Reads the archive once, in full, and says what image it holds. An accepted archive keeps the source file open with a
    /// sharing mode that stops everyone else from writing, moving or deleting it until the check is disposed.
    /// </summary>
    Task<ImageArchiveCheckResult> CheckAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Measures the free space of the drive of PodWin's private folder and of the drive of the data of the session, and says
    /// what loading this archive needs on each. Throws <see cref="IOException"/> when Windows cannot say.
    /// </summary>
    Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(
        IImageArchiveCheck check, string sessionDataFolder, CancellationToken cancellationToken);

    /// <summary>
    /// Writes PodWin's own archive into the private folder from an accepted check. It asks for the disk-space result so that a
    /// caller cannot forget it: nothing is written unless the result was measured for this check and is enough. The unpacked
    /// bytes are hashed again while they are written, and the file is deleted at the first difference to the check.
    /// </summary>
    Task<ImageLoadStageResult> StageAsync(
        IImageArchiveCheck check, ImageLoadDiskSpace diskSpace, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken cancellationToken);
}

public static class ImageLoadLimits
{
    public const long MaximumArchiveBytes = 16L * 1024 * 1024 * 1024;
}

/// <summary>
/// A kind of PC on which something is on: the type of the PC, the oldest build of Windows and the WSLc SDK. A newer build of
/// Windows is on too, as a newer WSLc version is. A combination that has no row is off, also when each of its parts is in
/// another row.
/// </summary>
public sealed record QualifiedHost(RuntimeArchitecture Architecture, int WindowsBuild, string SdkVersion)
{
    /// <summary>True when the PC is of this type, its build of Windows is not older, and the SDK is the same.</summary>
    internal bool Matches(RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        Architecture == architecture && HasBuild(build) && SdkVersion == sdkVersion;

    /// <summary>False also for a build that is not known.</summary>
    internal bool HasBuild(int? build) => build >= WindowsBuild;
}

/// <summary>The first thing that keeps Load off, in the order in which a person could fix it. None when Load is on.</summary>
public enum ImageLoadUnavailableReason
{
    None,

    /// <summary>The direct build has no Load. Only the Store app has.</summary>
    NotTheStoreApp,

    /// <summary>No row of the table has this type of PC.</summary>
    PcTypeNotQualified,

    /// <summary>A row has this type of PC, and this build of Windows is older than it, or not known.</summary>
    WindowsBuildNotQualified,

    /// <summary>A row has this type of PC and this build of Windows, and none has the WSLc SDK of this version of PodWin.</summary>
    NotYetProvenWithThisSdk,

    /// <summary>The WSLc client or the installed runtime is older than the first one that Load was proven with.</summary>
    WslcTooOld
}

public static class ImageLoadQualification
{
    // Where Load is on, in the Store app: a row for each type of PC, with the oldest Windows build and the WSLc SDK. Load passed
    // on a real x64 PC with build 26300 and the SDK of these rows. The owner turned it on for the other PCs that WSLc supports on
    // 2026-12-25 (.squad/decisions.md): WSLc hands an archive to its engine in the same way on every build from 26100 on, on x64
    // and on ARM64. A new SDK needs a check on a real host first.
    private static readonly QualifiedHost[] hosts =
    [
        new(RuntimeArchitecture.X64, RuntimeCapabilities.FirstWslcWindowsBuild, "3.1.0"),
        new(RuntimeArchitecture.Arm64, RuntimeCapabilities.FirstWslcWindowsBuild, "3.1.0")
    ];

    // A minimum, not an exact match: a newer WSLc never turns a feature off.
    private static readonly Version minimumWslcVersion = new(3, 1, 0, 0);

    public static IReadOnlyList<QualifiedHost> QualifiedHosts => hosts;

    /// <summary>True when Load was proven with this SDK on at least one kind of PC. Releases of the next major version wait for it.</summary>
    public static bool IsProvenWith(string version) => hosts.Any(host => host.SdkVersion == version);

    public static bool IsHostQualified(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        WhyHostIsNotQualified(channel, architecture, build, sdkVersion, hosts) == ImageLoadUnavailableReason.None;

    internal static bool IsQualified(RuntimeCapabilityContext context, bool evaluateInstalledRuntime) =>
        WhyUnavailable(context, evaluateInstalledRuntime) == ImageLoadUnavailableReason.None;

    internal static bool IsWslcQualified(string? version) => RuntimeCapabilities.IsAtLeast(version, minimumWslcVersion);

    internal static ImageLoadUnavailableReason WhyUnavailable(RuntimeCapabilityContext context, bool evaluateInstalledRuntime) =>
        WhyUnavailable(context, evaluateInstalledRuntime, hosts);

    internal static ImageLoadUnavailableReason WhyUnavailable(
        RuntimeCapabilityContext context, bool evaluateInstalledRuntime, IReadOnlyList<QualifiedHost> table)
    {
        var host = WhyHostIsNotQualified(
            context.Channel, context.Architecture, context.WindowsBuild, context.SdkPackageVersion, table);
        if (host != ImageLoadUnavailableReason.None)
            return host;
        return IsWslcQualified(context.ClientVersion) &&
            (!evaluateInstalledRuntime || IsWslcQualified(context.InstalledRuntimeVersion))
            ? ImageLoadUnavailableReason.None
            : ImageLoadUnavailableReason.WslcTooOld;
    }

    internal static ImageLoadUnavailableReason WhyHostIsNotQualified(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion,
        IReadOnlyList<QualifiedHost> table)
    {
        if (channel != RuntimeChannel.Store)
            return ImageLoadUnavailableReason.NotTheStoreApp;
        if (table.Any(host => host.Matches(architecture, build, sdkVersion)))
            return ImageLoadUnavailableReason.None;
        if (!table.Any(host => host.Architecture == architecture))
            return ImageLoadUnavailableReason.PcTypeNotQualified;
        if (!table.Any(host => host.Architecture == architecture && host.HasBuild(build)))
            return ImageLoadUnavailableReason.WindowsBuildNotQualified;
        return ImageLoadUnavailableReason.NotYetProvenWithThisSdk;
    }

    internal static string UnavailableReason(RuntimeCapabilityContext context) =>
        WhyUnavailable(context, evaluateInstalledRuntime: false) == ImageLoadUnavailableReason.NotYetProvenWithThisSdk
            ? $"Loading saved images is off until it is qualified with WSLc SDK {WslcSdk.PackageVersion}."
            : $"Loading saved images requires Store on x64 or ARM64, Windows build {RuntimeCapabilities.FirstWslcWindowsBuild} " +
              "or later and WSLc client and runtime 3.1.0 or later.";
}

/// <summary>
/// Where tagging an image through the SDK passed on a real host, in the same way as <see cref="ImageLoadQualification"/>. The
/// table is empty: tagging has not passed anywhere, and the menu entry stays hidden. The interface-test build counts as proven.
/// </summary>
public static class ImageTagQualification
{
    private static readonly QualifiedHost[] hosts = [];

    public static IReadOnlyList<QualifiedHost> QualifiedHosts => hosts;

    public static bool IsHostQualified(RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        IsHostQualified(architecture, build, sdkVersion, hosts);

    internal static bool IsHostQualified(
        RuntimeArchitecture architecture, int? build, string? sdkVersion, IReadOnlyList<QualifiedHost> table) =>
        table.Any(host => host.Matches(architecture, build, sdkVersion));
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

/// <summary>
/// Writes PodWin's own archive for an accepted check into PodWin-owned private staging. WSLc never sees the source path and
/// never gets the person's file.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PinnedImageLoadStaging(string stagingRoot) : IImageLoadStaging
{
    private bool IsStoreCache { get; init; }

    // Test seams: the limits are lowered in tests, the architecture of this PC decides which platform an OCI archive gives, and
    // a test can read the source a second time from other bytes, which the open source handle does not allow.
    internal ImageArchiveLimits Limits { get; init; } = ImageArchiveLimits.Default;
    internal RuntimeArchitecture Host { get; init; } = HostArchitecture.Current();
    internal Func<PinnedArchiveSource, Stream> OpenSource { get; init; } = source => source.OpenReadStream();

    public static PinnedImageLoadStaging ForStore(string localCacheFolder) =>
        new(StoreRoot(localCacheFolder)) { IsStoreCache = true };

    /// <summary>The private folder of the Store package for the copies, below its local cache.</summary>
    internal static string StoreRoot(string localCacheFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localCacheFolder);
        if (!Path.IsPathFullyQualified(localCacheFolder) || localCacheFolder.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("The package cache must be a local absolute path.", nameof(localCacheFolder));
        return Path.Combine(localCacheFolder, "cache", "ImageLoadStaging");
    }

    public Task<ImageArchiveCheckResult> CheckAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken) =>
        ImageArchiveChecker.CheckAsync(request, Limits, Host, progress, cancellationToken);

    public Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(
        IImageArchiveCheck check, string sessionDataFolder, CancellationToken cancellationToken) =>
        ImageArchiveStaging.MeasureDiskSpaceAsync(stagingRoot, check, sessionDataFolder, cancellationToken);

    public Task<ImageLoadStageResult> StageAsync(
        IImageArchiveCheck check, ImageLoadDiskSpace diskSpace, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken cancellationToken) =>
        ImageArchiveStaging.StageAsync(
            stagingRoot, IsStoreCache, check, diskSpace, OpenSource, progress, cancellationToken);
}
