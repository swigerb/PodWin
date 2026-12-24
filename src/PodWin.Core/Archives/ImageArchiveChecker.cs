using System.Runtime.Versioning;

namespace PodWin.Core.Archives;

/// <summary>An accepted archive: the plan for the second pass, and the source file held open until this is disposed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class ImageArchiveCheck(
    ImageLoadRequest request, ArchiveSourceHandle source, ImageArchivePlan plan, ImageArchiveLimits limits) : IImageArchiveCheck
{
    private bool disposed;

    public ImageLoadRequest Request => request;
    public ImageArchiveFacts Facts => plan.Facts;
    internal ImageArchivePlan Plan => plan;
    internal ImageArchiveLimits Limits => limits;

    /// <summary>The pinned source. The check owns it, and the borrowed streams must not outlive the check.</summary>
    internal PinnedArchiveSource Source
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return source.PinnedSource!;
        }
    }

    public void Dispose()
    {
        disposed = true;
        source.Dispose();
    }
}

/// <summary>The first call: opens the source once, reads it in full, and decides what it holds.</summary>
[SupportedOSPlatform("windows")]
internal static class ImageArchiveChecker
{
    public static Task<ImageArchiveCheckResult> CheckAsync(
        ImageLoadRequest request, ImageArchiveLimits limits, RuntimeArchitecture host,
        IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Check(request, limits, host, progress, cancellationToken), CancellationToken.None);
    }

    private static ImageArchiveCheckResult Check(
        ImageLoadRequest request, ImageArchiveLimits limits, RuntimeArchitecture host,
        IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return new(ArchiveStageFailure.Canceled);
        var source = ArchiveSourceHandle.Open(request.SourcePath);
        var kept = false;
        try
        {
            if (source.PinnedSource is not { } pinned)
                return new(source.Failure);
            using var stream = pinned.OpenReadStream();
            if (stream.Length != request.Length)
                return new(ArchiveStageFailure.None, StalePlan: true);
            var guarded = progress is null ? null : new GuardedProgress(progress);
            var scan = new ImageArchiveScanner(limits, guarded, token).Scan(stream);
            var plan = new ImageArchiveResolver(limits, host).Resolve(scan, stream.Length);
            kept = true;
            return new(ArchiveStageFailure.None, new ImageArchiveCheck(request, source, plan, limits));
        }
        catch (ImageArchiveRefusedException exception)
        {
            return new(
                exception.Reason == ImageArchiveRefusal.FileTooLarge ? ArchiveStageFailure.TooLarge : ArchiveStageFailure.UnsupportedFormat,
                Refusal: exception.ToInfo());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(ArchiveStageFailure.Canceled);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(ArchiveStageFailure.Failed);
        }
        finally
        {
            if (!kept)
                source.Dispose();
        }
    }
}
