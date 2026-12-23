using PodWin.Core.Archives;

namespace PodWin.Core;

/// <summary>Reports on the calling thread, so that the order of the reports is the order of the calls.</summary>
internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

/// <summary>
/// The order of a load on a screen that asks the person once: check the file, measure the disk space, and only then load.
/// Each step is a call of its own, and the call that loads (<c>OwnedSessionService.LoadImageAsync</c> with a check) refuses
/// without the results of the first two, so a screen that shows the facts in between calls the same three steps. The check,
/// and with it the open source file, is released when the load is over.
/// </summary>
public static class ImageLoadFlow
{
    public static async Task<ImageLoadResult> RunAsync(
        OwnedSessionService session, IImageLoadStaging staging, ImageLoadRequest request, RuntimeSession target,
        IProgress<ImageLoadProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(staging);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(progress);
        var notNeeded = new ArchiveCleanupResult(ArchiveCleanupState.NotNeeded);
        ImageLoadResult Ended(ImageLoadOutcome outcome, ArchiveStageFailure failure, ImageArchiveRefusalInfo? archive = null) =>
            new(outcome, ImageLoadRefusal.None, failure, null, notNeeded, Archive: archive);

        // A session that is gone is found before the file is read, not after.
        if (session.Lifecycle?.Target != target)
            return new(ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan, ArchiveStageFailure.None, null, notNeeded);
        if (cancellationToken.IsCancellationRequested)
            return Ended(ImageLoadOutcome.Canceled, ArchiveStageFailure.Canceled);

        var checkResult = await staging.CheckAsync(request,
            new InlineProgress<ArchiveCopyProgress>(p => progress.Report(
                new(ImageLoadPhase.Checking, p.BytesCopied, p.TotalBytes, null))), cancellationToken)
            .ConfigureAwait(false);
        if (checkResult.StalePlan)
            return new(ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan, ArchiveStageFailure.None, null, notNeeded);
        if (checkResult.Check is not { } check)
        {
            var failure = checkResult.Failure == ArchiveStageFailure.None ? ArchiveStageFailure.Failed : checkResult.Failure;
            return Ended(
                failure == ArchiveStageFailure.Canceled ? ImageLoadOutcome.Canceled : ImageLoadOutcome.Failed, failure,
                checkResult.Refusal);
        }

        using (check)
        {
            // An owner that was shut down after the person confirmed holds no folder any more.
            if (session.SessionDataFolder is not { } sessionDataFolder)
                return new(ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan, ArchiveStageFailure.None, null, notNeeded);
            ImageLoadDiskSpace space;
            try
            {
                space = await staging.MeasureDiskSpaceAsync(check, sessionDataFolder, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Ended(ImageLoadOutcome.Canceled, ArchiveStageFailure.Canceled);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Without the numbers nothing is written, and the result says so and not that the disk is full.
                return Ended(ImageLoadOutcome.Failed, ArchiveStageFailure.SpaceUnknown);
            }
            return await session.LoadImageAsync(check, space, request, target, staging, progress, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
