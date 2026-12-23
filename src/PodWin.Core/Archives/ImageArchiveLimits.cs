namespace PodWin.Core.Archives;

/// <summary>
/// The bounds for reading one image archive. Every value is an inclusive maximum. The defaults are the product
/// limits; tests lower them so that no test needs a big file.
/// </summary>
internal sealed record ImageArchiveLimits
{
    public static ImageArchiveLimits Default { get; } = new();

    /// <summary>The archive file as the person picked it.</summary>
    public long MaxFileBytes { get; init; } = ImageLoadLimits.MaximumArchiveBytes;

    /// <summary>All layers together, unpacked.</summary>
    public long MaxUnpackedBytes { get; init; } = 32L * 1024 * 1024 * 1024;

    /// <summary>One unpacked layer. PodWin writes USTAR headers, which cannot hold 8 GiB or more.</summary>
    public long MaxLayerBytes { get; init; } = 8L * 1024 * 1024 * 1024 - 1;

    public int MaxLayers { get; init; } = 128;

    /// <summary>Entries in all layers together.</summary>
    public long MaxLayerEntries { get; init; } = 1_000_000;

    /// <summary>Members of the outer archive.</summary>
    public int MaxOuterMembers { get; init; } = 4096;

    public int MaxTags { get; init; } = 8;

    public int MaxJsonBytes { get; init; } = 1024 * 1024;

    public int MaxJsonDepth { get; init; } = 32;

    /// <summary>One PAX or GNU extension record, checked before it is read.</summary>
    public int MaxExtensionRecordBytes { get; init; } = 1024 * 1024;

    /// <summary>
    /// The target of a link in the outer archive. A longer one is not kept: <c>LinkTarget</c> of the resolver refuses a target
    /// of more than 4,096 characters anyway, and nothing else reads it.
    /// </summary>
    public int MaxLinkTargetBytes { get; init; } = 4096;

    /// <summary>
    /// The names and link targets of the members of the outer archive that stay in memory until the check is over, counted as
    /// two bytes for each character. Real archives use a few hundred kilobytes. See the worst case in <see cref="ImageArchiveScanner"/>.
    /// </summary>
    public long MaxMemberTextBytes { get; init; } = 8L * 1024 * 1024;

    /// <summary>
    /// A gzip stream is stopped when it gives out more than this and more than <see cref="GzipRatio"/> times its input. A layer
    /// with a file of 300 MiB of zeros is real, so the ratio is not asked about anything smaller than 1 GiB.
    /// </summary>
    public long GzipRatioFloorBytes { get; init; } = 1024L * 1024 * 1024;

    public int GzipRatio { get; init; } = 200;

    /// <summary>
    /// The blocks of dynamic codes that a gzip stream may have before each further block has to bring output with it. Such a block
    /// costs the work of building its tables, and it can be 12 bytes long and give out nothing.
    /// </summary>
    public int GzipDynamicBlockAllowance { get; init; } = 1024;

    /// <summary>
    /// The output that each dynamic block over <see cref="GzipDynamicBlockAllowance"/> has to bring on average. The stream is
    /// stopped when it has given out less than this for each block over the allowance.
    /// </summary>
    public int GzipBytesPerDynamicBlock { get; init; } = 1024;

    /// <summary>
    /// What a gzip file may unpack to: all layers, and a little more. The ratio alone would let a file of 16 GiB give out
    /// terabytes.
    /// </summary>
    public long MaxOuterBytes { get; init; } = 33L * 1024 * 1024 * 1024;

    /// <summary>All JSON documents of one archive that are held in memory at once.</summary>
    public long MaxJsonBufferBytes { get; init; } = 8L * 1024 * 1024;
}
