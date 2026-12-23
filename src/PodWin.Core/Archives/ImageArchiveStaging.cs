using System.Runtime.Versioning;

namespace PodWin.Core.Archives;

/// <summary>The second call: writes the private archive, then pins it and reads it once more before WSLc may see it.</summary>
[SupportedOSPlatform("windows")]
internal static class ImageArchiveStaging
{
    /// <summary>
    /// The space that loading the checked archive needs, measured on the drive of the private folder and on the drive of the
    /// session's data. Throws <see cref="IOException"/> when Windows cannot say which drive a folder is on.
    /// </summary>
    public static Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(
        string stagingRoot, IImageArchiveCheck check, string sessionDataFolder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDataFolder);
        return Task.Run(
            () => ImageLoadDiskSpace.Calculate(
                check.Facts.UnpackedBytes, VolumeProbe.Measure(stagingRoot), VolumeProbe.Measure(sessionDataFolder)),
            cancellationToken);
    }

    public static async Task<ImageLoadStageResult> StageAsync(
        string stagingRoot, bool provisionPrivateCache, IImageArchiveCheck check, ImageLoadDiskSpace diskSpace,
        Func<PinnedArchiveSource, Stream> openSource, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(diskSpace);
        if (check is not ImageArchiveCheck accepted)
            throw new ArgumentException("The check did not come from this staging.", nameof(check));
        if (cancellationToken.IsCancellationRequested)
            return new(ArchiveStageFailure.Canceled);
        // Nothing is written before the drives are known to hold the load, and the result has to be for this archive.
        if (!diskSpace.IsEnough || diskSpace.UnpackedBytes != accepted.Facts.UnpackedBytes)
            return new(ArchiveStageFailure.NotEnoughSpace);

        var layout = OutputLayout.Create(accepted.Plan);
        var guarded = progress is null ? null : new GuardedProgress(progress);
        var stager = new ArchiveStager(stagingRoot, layout.Length)
        {
            ProvisionPrivateCache = provisionPrivateCache
        };
        var result = await stager.StageAsync(
                (output, token) => Task.Run(() => Write(output, accepted, layout, openSource, guarded, token), CancellationToken.None),
                cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded || result.StagedArchive is not { } staged)
        {
            return new(
                result.Failure,
                Cleanup: result.CleanupResult,
                Refusal: result.Failure == ArchiveStageFailure.SourceChanged
                    ? new ImageArchiveRefusalInfo(ImageArchiveRefusal.SourceChanged)
                    : null);
        }
        return await PinAndVerifyAsync(staged, accepted, layout, guarded, cancellationToken).ConfigureAwait(false);
    }

    private static ArchiveStageFailure Write(
        FileStream output, ImageArchiveCheck check, OutputLayout layout, Func<PinnedArchiveSource, Stream> openSource,
        IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
    {
        try
        {
            using var source = openSource(check.Source);
            ImageArchiveWriter.Write(output, check.Plan, layout, source, check.Limits, progress, token);
            return ArchiveStageFailure.None;
        }
        catch (ImageArchiveRefusedException exception) when (exception.Reason == ImageArchiveRefusal.SourceChanged)
        {
            return ArchiveStageFailure.SourceChanged;
        }
    }

    // The file that WSLc reads is pinned with a sharing mode that denies writing and deleting, and then it is read once more.
    // The pinned bytes are the verified bytes.
    private static async Task<ImageLoadStageResult> PinAndVerifyAsync(
        IStagedArchive staged, ImageArchiveCheck check, OutputLayout layout, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken token)
    {
        ArchiveSourceHandle? pin = null;
        var transferred = false;
        ArchiveCleanupResult? cleanup = null;
        var failure = ArchiveStageFailure.Failed;
        try
        {
            token.ThrowIfCancellationRequested();
            pin = ArchiveSourceHandle.Open(staged.Path);
            failure = pin.Failure;
            if (pin.PinnedSource is { } pinned)
            {
                await Task.Run(() =>
                {
                    using var stream = pinned.OpenReadStream();
                    ImageArchiveWriter.Verify(stream, check.Plan, layout, progress, token);
                }, CancellationToken.None).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                transferred = true;
                return new(ArchiveStageFailure.None, new VerifiedArchive(staged, pin));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            failure = ArchiveStageFailure.Canceled;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            failure = ArchiveStageFailure.Failed;
        }
        finally
        {
            if (!transferred)
            {
                pin?.Dispose();
                cleanup = staged.Cleanup();
                staged.Dispose();
            }
        }
        return new(failure, Cleanup: cleanup);
    }

    // Keep deny-write/delete sharing on the validated bytes until WSLc has finished reading the path.
    private sealed class VerifiedArchive(IStagedArchive archive, ArchiveSourceHandle pin) : IStagedArchive
    {
        public string Path => archive.Path;
        public ArchiveCleanupResult CleanupResult => archive.CleanupResult;

        public ArchiveCleanupResult Cleanup()
        {
            pin.Dispose();
            return archive.Cleanup();
        }

        public void Dispose()
        {
            pin.Dispose();
            archive.Dispose();
        }
    }
}

/// <summary>A reporter that throws must end the check or the copy like any other failed read or write.</summary>
internal sealed class GuardedProgress(IProgress<ArchiveCopyProgress> inner) : IProgress<ArchiveCopyProgress>
{
    public void Report(ArchiveCopyProgress value)
    {
        try { inner.Report(value); }
        catch (Exception exception) { throw new IOException("Reporting progress failed.", exception); }
    }
}
