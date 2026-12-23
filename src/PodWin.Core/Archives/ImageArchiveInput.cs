namespace PodWin.Core.Archives;

/// <summary>How the bytes of an archive are opened: as a tar, or later through a decompressor.</summary>
internal static class ImageArchiveInput
{
    public static StoredCompression DetectCompression(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith(stackalloc byte[] { 0x1F, 0x8B }))
            return StoredCompression.Gzip;
        if (head.StartsWith(stackalloc byte[] { 0x28, 0xB5, 0x2F, 0xFD }))
            return StoredCompression.Zstd;
        if (head.Length >= 4 && head.StartsWith("BZh"u8) && head[3] is >= (byte)'1' and <= (byte)'9')
            return StoredCompression.Bzip2;
        if (head.StartsWith(stackalloc byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 }))
            return StoredCompression.Xz;
        return StoredCompression.None;
    }

    internal static string CompressionName(StoredCompression compression) => compression switch
    {
        StoredCompression.Gzip => "gzip",
        StoredCompression.Zstd => "zstd",
        StoredCompression.Bzip2 => "bzip2",
        StoredCompression.Xz => "xz",
        _ => "none"
    };

    internal static ImageArchiveRefusedException Unsupported(StoredCompression compression, int? layer = null) =>
        new(ImageArchiveRefusal.UnsupportedCompression, layer, CompressionName(compression));

    /// <summary>
    /// Opens the outer archive of an image. The returned stream is forward-only unless it is the source itself. The second
    /// value tells whether the file is a gzip file, which is read through its own decoder. The decoder shares
    /// <paramref name="blocks"/> with the streams of the layers, which belong to the same pass.
    /// </summary>
    public static (Stream Tar, bool Gzip) OpenOuter(
        Stream source, ImageArchiveLimits limits, GzipBlockBudget blocks, CancellationToken token)
    {
        // A stream over a duplicated handle starts where the shared file pointer is, so the start is set first.
        source.Position = 0;
        var head = ReadHead(source);
        source.Position = 0;
        var compression = DetectCompression(head);
        if (compression is StoredCompression.Zstd or StoredCompression.Bzip2 or StoredCompression.Xz)
            throw Unsupported(compression);
        if (compression == StoredCompression.None)
        {
            if (head.Length < 512 || !IsTarStart(head))
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.NotAnArchive);
            return (source, false);
        }

        // A gzip file holds one tar archive. What comes out must start like one, and it is not unpacked a second time.
        var decoder = new GzipDecoderStream(source, limits, blocks, token);
        var measured = new MeasuringReadStream(decoder, null, limits.MaxOuterBytes, ImageArchiveRefusal.UnpackedTooLarge);
        var unpackedHead = ReadHead(measured);
        if (unpackedHead.Length < 512 || !IsTarStart(unpackedHead))
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.NotAnArchive);
        return (new PrefixedStream(unpackedHead, measured), true);
    }

    private static byte[] ReadHead(Stream stream)
    {
        var head = new byte[512];
        var filled = 0;
        while (filled < head.Length)
        {
            var read = stream.Read(head, filled, head.Length - filled);
            if (read == 0)
                break;
            filled += read;
        }
        return filled == head.Length ? head : head[..filled];
    }

    /// <summary>Opens a gzip stream for a layer. It shares <paramref name="blocks"/> with the other streams of the pass.</summary>
    public static Stream OpenGzip(Stream input, ImageArchiveLimits limits, GzipBlockBudget blocks, CancellationToken token) =>
        new GzipDecoderStream(input, limits, blocks, token);

    // An empty archive starts with an empty block. A header with a tar magic but a wrong checksum is a damaged tar,
    // which the reader names; anything else is not an archive.
    private static bool IsTarStart(ReadOnlySpan<byte> head) =>
        TarLayerScanner.LooksLikeHeader(head) || !head.ContainsAnyExcept((byte)0) ||
        head.Slice(257, 5).SequenceEqual("ustar"u8);
}
