namespace PodWin.Core.Archives;

public sealed record ArchiveStageResult(
    ArchiveStageFailure Failure,
    string? StagedPath = null,
    IStagedArchive? StagedArchive = null,
    ArchiveCleanupResult? CleanupResult = null)
{
    public bool Succeeded => Failure == ArchiveStageFailure.None;
}

public interface IStagedArchive : IDisposable
{
    string Path { get; }
    ArchiveCleanupResult CleanupResult { get; }
    ArchiveCleanupResult Cleanup();
}

/// <summary>
/// How far the writing of the private copy or the reading of the file has come. <see cref="ReadingBack"/> is set once the copy is
/// written and PodWin reads it again to compare it: that is a step of its own, counted against the same length, and it starts
/// from nothing again, so a count never says more than the length of the file.
/// </summary>
public sealed record ArchiveCopyProgress(long BytesCopied, long TotalBytes, bool ReadingBack = false);

public sealed record ArchiveCleanupResult(ArchiveCleanupState State, int? ErrorCode = null);

public enum ArchiveCleanupState
{
    NotNeeded,
    Succeeded,
    Failed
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
    Canceled,
    TooLarge,
    Failed,
    UnsupportedFormat,

    /// <summary>The bytes of the source were not the same on the second read as on the first.</summary>
    SourceChanged,

    /// <summary>The disk space result did not pass for this archive, so nothing was written.</summary>
    NotEnoughSpace,

    /// <summary>Windows could not say how much space is free, so nothing was written.</summary>
    SpaceUnknown
}
