namespace PodWin.Core.Archives;

/// <summary>The layouts of image archives that PodWin reads.</summary>
public enum ImageArchiveFormat
{
    /// <summary>A <c>manifest.json</c> with the config and the layers in the root: go-containerregistry, crane.</summary>
    Flat,

    /// <summary>A <c>manifest.json</c> that names files under <c>blobs/sha256/</c>: Docker 25 and later, buildx with <c>type=docker</c>.</summary>
    DockerBlobs,

    /// <summary>A <c>manifest.json</c> with a <c>&lt;hash&gt;.json</c> config: Docker before 25, Podman and skopeo.</summary>
    DockerLegacy,

    /// <summary>An OCI image layout without a <c>manifest.json</c>: <c>podman save --format oci-archive</c>, buildx with <c>type=oci</c>.</summary>
    OciLayout
}

[Flags]
public enum ImageArchiveCompression
{
    None = 0,

    /// <summary>The whole archive is a gzip file.</summary>
    Archive = 1,

    /// <summary>At least one layer is gzip.</summary>
    Layers = 2
}

/// <summary>What the check learned about the one image in an archive.</summary>
/// <param name="Tags">All tags of the image, at most 8, in a fixed order.</param>
/// <param name="System">The operating system the image is for. It is always <c>linux</c> for an accepted archive.</param>
/// <param name="ThisPc">Whether the image runs on this PC. Another architecture can be stored but not run.</param>
/// <param name="UnpackedBytes">The size of all layers unpacked.</param>
/// <param name="SourceBytes">The size of the file that was checked.</param>
public sealed record ImageArchiveFacts(
    ImageArchiveFormat Format,
    ImageArchiveCompression Compression,
    IReadOnlyList<string> Tags,
    string System,
    string Architecture,
    string? Variant,
    ArchitectureSupport ThisPc,
    int LayerCount,
    long UnpackedBytes,
    long SourceBytes);

/// <summary>
/// An archive that passed the check. It keeps the source file open with a sharing mode that stops everyone else from
/// writing, moving or deleting it. Dispose it to let go of the file.
/// </summary>
public interface IImageArchiveCheck : IDisposable
{
    ImageLoadRequest Request { get; }
    ImageArchiveFacts Facts { get; }
}

/// <param name="Failure">None when the archive was accepted. UnsupportedFormat for a named refusal, TooLarge for a file over the file limit.</param>
/// <param name="Check">The open check, when the archive was accepted. The caller disposes it.</param>
/// <param name="Refusal">The named reason, when <paramref name="Failure"/> is UnsupportedFormat or TooLarge.</param>
/// <param name="StalePlan">The file is not the one that the person confirmed: its size changed.</param>
public sealed record ImageArchiveCheckResult(
    ArchiveStageFailure Failure,
    IImageArchiveCheck? Check = null,
    ImageArchiveRefusalInfo? Refusal = null,
    bool StalePlan = false)
{
    public bool Accepted => Check is not null;
}
