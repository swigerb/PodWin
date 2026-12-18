namespace PodWin.Core.Archives;

public interface IArchiveStager
{
    /// <summary>
    /// Stages a validated, pinned archive source without reopening its path.
    /// </summary>
    /// <remarks>
    /// The stager borrows <paramref name="source"/> and must not dispose its owner.
    /// The caller that opened the source retains ownership, keeps it alive until
    /// the returned task completes, and then disposes it.
    /// </remarks>
    Task<ArchiveStageResult> StageAsync(
        PinnedArchiveSource source,
        CancellationToken cancellationToken);
}

public sealed record ArchiveStageResult(
    ArchiveStageFailure Failure,
    string? StagedPath = null)
{
    public bool Succeeded => Failure == ArchiveStageFailure.None;
}

public enum ArchiveStageFailure
{
    None,
    Missing,
    AccessDenied,
    SharingViolation,
    InvalidPath,
    ReparsePoint,
    NotFile,
    NotDisk,
    Failed
}
