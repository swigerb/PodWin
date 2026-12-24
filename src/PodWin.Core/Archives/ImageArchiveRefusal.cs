namespace PodWin.Core.Archives;

/// <summary>Why PodWin does not accept an archive. Every refusal has exactly one of these names.</summary>
public enum ImageArchiveRefusal
{
    None = 0,

    // The file itself.

    /// <summary>The file is neither a tar archive nor a gzip file.</summary>
    NotAnArchive,

    /// <summary>zstd, bzip2 or xz. The detail names it.</summary>
    UnsupportedCompression,

    /// <summary>A gzip header, the compressed data, the checksum or the length is wrong, or the data ends early.</summary>
    GzipDamaged,

    /// <summary>Data follows the end of the gzip stream.</summary>
    GzipTrailingData,

    /// <summary>The file holds more than one gzip stream.</summary>
    GzipSeveralMembers,

    /// <summary>A gzip stream gave out more than the expansion limit allows for its size.</summary>
    ExpansionTooLarge,

    /// <summary>A tar header checksum, field, extension record or order is wrong.</summary>
    TarDamaged,

    /// <summary>The data ends inside a tar header or a file.</summary>
    TarTruncated,

    /// <summary>The tar ends without its two empty blocks.</summary>
    TarNoEndMarker,

    /// <summary>Data follows the end marker of a tar.</summary>
    TarTrailingData,

    /// <summary>A PAX or GNU extension record is larger than the limit. It is not read.</summary>
    ExtensionRecordTooLarge,

    // The members of the outer archive.

    TooManyMembers,

    /// <summary>An absolute name, a name with <c>..</c>, a backslash, a colon or an empty part, or a name that is not valid UTF-8.</summary>
    UnsafeName,

    /// <summary>Two members have the same name, also when only upper and lower case differ.</summary>
    DuplicateName,

    /// <summary>The names and link targets of the members of the outer archive are larger together than PodWin keeps in memory.</summary>
    MemberTextTooLarge,

    /// <summary>A device, a pipe or another kind of member that an image archive never holds.</summary>
    UnsupportedMemberType,

    /// <summary>The image files use a link where only a regular file is allowed.</summary>
    LinkNotAllowed,

    /// <summary>A link points outside the archive, to a member that is missing, or to another link.</summary>
    LinkOutsideArchive,

    // What the archive says about the image.

    /// <summary>The archive has neither a manifest.json nor an OCI layout.</summary>
    NotAnImageArchive,

    /// <summary>A tar of a whole root file system, not an image archive.</summary>
    RootFilesystemExport,

    /// <summary>The files are not named in one of the layouts that PodWin reads.</summary>
    UnsupportedLayout,

    ManifestInvalid,
    ConfigInvalid,

    /// <summary>A JSON document is larger than the limit.</summary>
    JsonTooLarge,

    /// <summary>The archive holds more than one image.</summary>
    SeveralImages,

    NoImageName,
    InvalidTag,
    TooManyTags,

    /// <summary>A file that the manifest names is not in the archive.</summary>
    MissingMember,

    /// <summary>A hash in a file name or a descriptor does not match the bytes, or a size does not match.</summary>
    HashMismatch,

    /// <summary>The image config lists another unpacked layer hash than the layer has.</summary>
    DiffIdMismatch,

    LayerCountMismatch,

    /// <summary>A layer that is not in the archive and is fetched from a URL.</summary>
    ForeignLayer,

    WindowsImage,

    /// <summary>The image is for an operating system other than Linux.</summary>
    UnsupportedSystem,

    /// <summary>The archive holds images for several platforms, and none is for this PC. The detail lists them.</summary>
    NoPlatformForThisPc,

    // The limits.

    FileTooLarge,
    UnpackedTooLarge,
    LayerTooLarge,
    TooManyLayers,
    TooManyEntries,

    /// <summary>
    /// A limit that all layers share was reached, and the archive holds an index of images for several platforms. Each image may
    /// fit alone, and together they do not.
    /// </summary>
    SeveralPlatformsTooLarge,

    // Between the check and the copy.

    /// <summary>The bytes read while copying differ from the bytes read while checking.</summary>
    SourceChanged
}

/// <summary>One refusal: its name, the layer it was found in (1 for the first), and a short detail.</summary>
/// <param name="Detail">
/// A fixed token such as <c>zstd</c>, a limit as digits, or for a platform list the platforms found, such as
/// <c>linux/arm64, linux/s390x</c>. Never a member name or free text from the archive: a platform is made of short tokens
/// of lowercase letters and digits that were checked, and at most a few are listed.
/// </param>
public sealed record ImageArchiveRefusalInfo(ImageArchiveRefusal Reason, int? Layer = null, string? Detail = null);

internal sealed class ImageArchiveRefusedException(ImageArchiveRefusal reason, int? layer = null, string? detail = null)
    : Exception(reason.ToString())
{
    public ImageArchiveRefusal Reason { get; } = reason;
    public int? Layer { get; } = layer;
    public string? Detail { get; } = detail;

    public ImageArchiveRefusalInfo ToInfo() => new(Reason, Layer, Detail);
}
