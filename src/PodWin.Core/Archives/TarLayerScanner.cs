namespace PodWin.Core.Archives;

/// <summary>
/// The check of one layer. It is a format check, not a trust check: it counts entries and refuses names with a <c>..</c> part.
/// Links, long names and devices are normal in real layers. WSLc unpacks the layer inside its VM, as after a pull.
/// </summary>
internal static class TarLayerScanner
{
    /// <summary>
    /// True when the first 512 bytes of a stream are a tar header: a good checksum and a tar magic. A stream of empty blocks
    /// is an empty tar, which is a valid layer when it is large enough to hold the end marker.
    /// </summary>
    public static bool LooksLikeTar(ReadOnlySpan<byte> block, long length) =>
        LooksLikeHeader(block) || (block.Length >= 512 && length >= 1024 && length % 512 == 0 && !block.ContainsAnyExcept((byte)0));

    /// <summary>True when the first 512 bytes of a stream are a tar header: a good checksum and a tar magic.</summary>
    public static bool LooksLikeHeader(ReadOnlySpan<byte> block)
    {
        if (block.Length < 512 || !TarHeaderReader.HasValidChecksum(block))
            return false;
        var magic = block.Slice(257, 5);
        return magic.SequenceEqual("ustar"u8) || !block.Slice(257, 8).ContainsAnyExcept((byte)0);
    }

    /// <summary>Reads the layer to its end and returns the number of entries.</summary>
    public static long Scan(Stream unpacked, ImageArchiveLimits limits, ScanBudget budget, CancellationToken token)
    {
        var reader = new TarHeaderReader(unpacked, limits, token);
        long entries = 0;
        while (reader.ReadNext() is { } entry)
        {
            budget.AddEntry();
            entries++;
            if (HasParentPart(entry.Name))
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsafeName);
        }
        return entries;
    }

    internal static bool HasParentPart(ReadOnlySpan<byte> name)
    {
        while (true)
        {
            var slash = name.IndexOf((byte)'/');
            var part = slash < 0 ? name : name[..slash];
            if (part.SequenceEqual(".."u8))
                return true;
            if (slash < 0)
                return false;
            name = name[(slash + 1)..];
        }
    }
}
