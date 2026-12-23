namespace PodWin.Core;

/// <summary>
/// A volume and the space that is free on it. The root names the volume: <c>C:\</c>, or the root of a share. Two roots that
/// differ only by upper and lower case, or by a closing backslash, are the same volume.
/// </summary>
public readonly record struct VolumeSpace(string Root, long FreeBytes);

/// <summary>What one volume needs for a load, and what it has.</summary>
public sealed record VolumeRequirement(string Root, long NeededBytes, long FreeBytes)
{
    public bool IsEnough => FreeBytes >= NeededBytes;

    public long MissingBytes => IsEnough ? 0 : NeededBytes - FreeBytes;
}

/// <summary>
/// The disk space that a load needs once the check knows the exact unpacked size. PodWin writes a private copy of the image,
/// and the session unpacks the image again into its own data, and each copy is as large as the layers unpacked. Both can be
/// on one volume, and then that volume needs both. Each volume also needs <see cref="HeadroomBytes"/> that nothing of the load
/// uses, so that the load does not fill the volume up.
/// </summary>
public sealed record ImageLoadDiskSpace(IReadOnlyList<VolumeRequirement> Volumes)
{
    public const long HeadroomBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>True when every volume has what it needs. This is what turns Load on.</summary>
    public bool IsEnough => Volumes.All(volume => volume.IsEnough);

    /// <summary>One entry when both folders are on one volume, otherwise the private folder first and then the session data.</summary>
    public static ImageLoadDiskSpace Calculate(long unpackedBytes, VolumeSpace privateFolder, VolumeSpace sessionData)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(unpackedBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateFolder.Root);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionData.Root);
        var sameVolume = string.Equals(
            privateFolder.Root.TrimEnd('\\'), sessionData.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        if (sameVolume)
        {
            // The two folders see one volume, and so one number of free bytes: the smaller one is the safe one.
            var free = Math.Min(privateFolder.FreeBytes, sessionData.FreeBytes);
            return new([new(privateFolder.Root, Needed(unpackedBytes, 2), free)]);
        }
        return new([
            new(privateFolder.Root, Needed(unpackedBytes, 1), privateFolder.FreeBytes),
            new(sessionData.Root, Needed(unpackedBytes, 1), sessionData.FreeBytes)
        ]);
    }

    // The copies and the headroom, without a number that wraps around.
    private static long Needed(long unpackedBytes, int copies)
    {
        var total = (decimal)unpackedBytes * copies + HeadroomBytes;
        return total > long.MaxValue ? long.MaxValue : (long)total;
    }
}
