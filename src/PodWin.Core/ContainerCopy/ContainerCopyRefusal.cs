namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Why PodWin refused to keep what a container sent. Everything that comes out of a container is untrusted, so the
/// reasons are fixed names. They never carry a file name, a path or any text from the container.
/// </summary>
public enum ContainerCopyRefusal
{
    // The stream is not a TAR that PodWin can read.
    TarDamaged,
    TarTruncated,
    NoEndMarker,
    TrailingData,
    NoEntries,
    HeaderTooLarge,
    UnsupportedEntry,

    // The kind of an entry. Only files and folders are kept.
    Symlink,
    Hardlink,
    Device,
    SpecialFile,

    // The name of an entry.
    AbsoluteName,
    ParentFolder,
    InvalidName,
    ReservedName,
    UnstorableName,
    NameNotUtf8,
    NameTooLong,
    PathTooLong,
    CaseCollision,
    DuplicateName,
    NameConflict,
    UnexpectedTopLevel,

    // The size of the copy.
    TooManyEntries,
    TooManyBytes,
    NotEnoughSpace,

    // The folder that the person chose.
    TargetMissing,
    TargetInPodWinStorage,

    /// <summary>
    /// The mark of the web could not be written into a file on a drive that keeps it, also after PodWin tried again, so
    /// PodWin keeps nothing. A drive that can't keep the mark at all is no refusal: the review says so before the copy.
    /// </summary>
    MarkNotSaved,

    /// <summary>
    /// A folder that PodWin was writing into, or the folder that it chose, was exchanged or moved while the copy ran, or
    /// something was put into PodWin's temporary folder. PodWin stops and keeps nothing.
    /// </summary>
    FolderChanged,

    /// <summary>
    /// The review did not say that the drive of the folder can't keep the mark of the web, and the copy found that it
    /// can't: the folder could not be read during the review, or a link in its path now leads to another drive. PodWin
    /// refuses before it starts, so that the copy is what the person confirmed.
    /// </summary>
    DriveChangedSinceReview
}

/// <summary>PodWin stopped a copy from a container and kept nothing of it. The message is the fixed reason, never data.</summary>
public sealed class ContainerCopyRefusedException(ContainerCopyRefusal reason)
    : Exception(reason.ToString())
{
    public ContainerCopyRefusal Reason { get; } = reason;
}

/// <summary>Why PodWin refused to copy something from this PC into a container.</summary>
public enum ContainerUploadRefusal
{
    SourceMissing,
    SourceUnreadable,
    SourceIsLink,
    SourceSpecialFile,
    SourceNotOnThisPc,
    DriveRoot,
    PodWinStorage,
    TooManyEntries,
    FileTooLarge,
    NameNotRepresentable,
    SourceChanged,

    /// <summary>All the names of the files and folders together are longer than PodWin keeps for one copy.</summary>
    NamesTooLong,

    /// <summary>
    /// PodWin first packs the files into a temporary file on this PC, and the drive of that file would keep less free than
    /// PodWin leaves, or is full. Nothing was sent.
    /// </summary>
    NotEnoughSpace,

    /// <summary>PodWin could not create or write its temporary file. Nothing was sent.</summary>
    TemporaryFileFailed
}

/// <summary>PodWin stopped a copy into a container. The message is the fixed reason, never data.</summary>
public sealed class ContainerUploadRefusedException(ContainerUploadRefusal reason)
    : Exception(reason.ToString())
{
    public ContainerUploadRefusal Reason { get; } = reason;
}
