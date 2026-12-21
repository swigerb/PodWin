using System.Runtime.Versioning;
using System.Text.Json;
using PodWin.Core.Archives;

namespace PodWin.Core;

[SupportedOSPlatform("windows")]
public sealed class StoreImageLoadStaging(Func<string> localCacheFolder) : IImageLoadStaging
{
    public static bool IsLocalTarPath(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).ContainsAny(':', '/') || !path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ||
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

    public Task<ImageLoadStageResult> StageAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => CopyAndCheckAsync(request, progress, cancellationToken), CancellationToken.None);

    private async Task<ImageLoadStageResult> CopyAndCheckAsync(
        ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return new(ArchiveStageFailure.Canceled);
        if (!IsLocalTarPath(request.SourcePath) || Path.GetFileName(request.SourcePath) != request.FileName)
            return new(ArchiveStageFailure.InvalidPath);
        var copy = PinnedImageLoadStaging.ForStore(localCacheFolder());
        var result = await copy.StageAsync(request, progress, token).ConfigureAwait(false);
        if (result.Staged is not { } staged)
            return result;

        ArchiveSourceHandle? pin = null;
        var transferred = false;
        ArchiveCleanupResult? cleanup = null;
        ArchiveStageFailure failure;
        try
        {
            token.ThrowIfCancellationRequested();
            pin = ArchiveSourceHandle.Open(staged.Path);
            failure = pin.Failure;
            if (pin.PinnedSource is { } source)
            {
                bool supported;
                using (var stream = source.OpenReadStream())
                    supported = stream.Length == request.Length &&
                        await SavedImageArchive.IsSupportedAsync(stream, token).ConfigureAwait(false);
                if (supported)
                {
                    token.ThrowIfCancellationRequested();
                    var verified = result with { Staged = new VerifiedArchive(staged, pin) };
                    transferred = true;
                    return verified;
                }
                failure = ArchiveStageFailure.UnsupportedFormat;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            failure = ArchiveStageFailure.Canceled;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or JsonException or
            FormatException or OverflowException or ArgumentException)
        {
            failure = ArchiveStageFailure.UnsupportedFormat;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
