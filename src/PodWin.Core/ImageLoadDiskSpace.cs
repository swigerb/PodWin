namespace PodWin.Core;

/// <summary>
/// A volume and the space that is free on it. The root is what a person sees: <c>C:\</c>, a folder where a volume is mounted,
/// or the root of a share. The identity is what Windows says the volume is, from <see cref="VolumeProbe"/>. When both
/// volumes have one, it alone decides whether they are the same, because a junction, a mounted folder or a substituted
/// drive gives two texts for one volume, and one text for two. Without it, two roots that differ only by upper and lower
/// case, or by a closing backslash, are the same volume.
/// </summary>
public readonly record struct VolumeSpace(string Root, long FreeBytes, string? Identity = null);

/// <summary>What one volume needs for a load, and what it has.</summary>
public sealed record VolumeRequirement(string Root, long NeededBytes, long FreeBytes)
{
    public bool IsEnough => FreeBytes >= NeededBytes;

    public long MissingBytes => IsEnough ? 0 : NeededBytes - FreeBytes;
}

/// <summary>
/// The disk space that a load needs once the check knows the exact unpacked size. PodWin writes a private copy of the image,
/// as large as the layers unpacked. The session needs twice that on the volume of its data, because Docker unpacks the archive
/// into a temporary folder before it applies the layers, and for a while it holds both. When the two folders are on one volume,
/// that volume needs all three copies. Each volume also needs <see cref="HeadroomBytes"/> that nothing of the load uses, so that
/// the load does not fill the volume up. Only <see cref="Calculate"/> makes one, and it is internal: the measuring of a staging
/// (<see cref="IImageLoadStaging.MeasureDiskSpaceAsync"/>) is the one place that calls it, so no other code can make a result
/// for an archive that nobody measured. It remembers the size that it was calculated for, so that a result for one archive
/// cannot stand for another.
/// </summary>
public sealed record ImageLoadDiskSpace
{
    public const long HeadroomBytes = 2L * 1024 * 1024 * 1024;

    private const int privateCopies = 1;
    private const int sessionCopies = 2;

    private ImageLoadDiskSpace(long unpackedBytes, IReadOnlyList<VolumeRequirement> volumes)
    {
        UnpackedBytes = unpackedBytes;
        Volumes = volumes;
    }

    /// <summary>The size of the layers unpacked that this was calculated for.</summary>
    public long UnpackedBytes { get; }

    /// <summary>One entry when both folders are on one volume, otherwise the private folder first and then the session data.</summary>
    public IReadOnlyList<VolumeRequirement> Volumes { get; }

    /// <summary>True when every volume has what it needs. A result without a volume is never enough.</summary>
    public bool IsEnough => Volumes.Count > 0 && Volumes.All(volume => volume.IsEnough);

    internal static ImageLoadDiskSpace Calculate(long unpackedBytes, VolumeSpace privateFolder, VolumeSpace sessionData)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(unpackedBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateFolder.Root);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionData.Root);
        if (SameVolume(privateFolder, sessionData))
        {
            // The two folders see one volume, and so one number of free bytes: the smaller one is the safe one.
            var free = Math.Min(privateFolder.FreeBytes, sessionData.FreeBytes);
            return new(unpackedBytes, [new(privateFolder.Root, Needed(unpackedBytes, privateCopies + sessionCopies), free)]);
        }
        return new(unpackedBytes, [
            new(privateFolder.Root, Needed(unpackedBytes, privateCopies), privateFolder.FreeBytes),
            new(sessionData.Root, Needed(unpackedBytes, sessionCopies), sessionData.FreeBytes)
        ]);
    }

    private static bool SameVolume(VolumeSpace first, VolumeSpace second) =>
        first.Identity is { } firstIdentity && second.Identity is { } secondIdentity
            ? string.Equals(firstIdentity, secondIdentity, StringComparison.Ordinal)
            : string.Equals(first.Root.TrimEnd('\\'), second.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // The copies and the headroom, without a number that wraps around.
    private static long Needed(long unpackedBytes, int copies)
    {
        var total = (decimal)unpackedBytes * copies + HeadroomBytes;
        return total > long.MaxValue ? long.MaxValue : (long)total;
    }
}
