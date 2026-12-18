namespace PodWin.Core.Archives;

public interface IArchiveStager
{
    Task<ArchiveStageResult> StageAsync(string sourcePath, CancellationToken cancellationToken);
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
