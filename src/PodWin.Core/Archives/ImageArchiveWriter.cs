using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PodWin.Core.Archives;

internal enum OutputKind { Config, Layer, Manifest }

/// <param name="Offset">Where the 512-byte header starts. The data follows.</param>
internal sealed record OutputMember(OutputKind Kind, string Name, long Length, long Offset, PlannedLayer? Layer = null)
{
    public long DataOffset => Offset + 512;
}

/// <summary>
/// The one layout that PodWin hands to WSLc, whatever archive came in: <c>sha256:</c> and the hash of the config, one
/// <c>.tar</c> per distinct layer named by its unpacked hash, and <c>manifest.json</c>, in this order, with plain USTAR
/// headers, mode 0644, owner 0, and time 0. Every offset is known after the first pass.
/// </summary>
internal sealed class OutputLayout
{
    private const int blockSize = 512;

    public required IReadOnlyList<OutputMember> Members { get; init; }
    public required long Length { get; init; }
    public required byte[] ManifestBytes { get; init; }

    public static OutputLayout Create(ImageArchivePlan plan)
    {
        var members = new List<OutputMember>();
        long offset = 0;
        void Add(OutputKind kind, string name, long length, PlannedLayer? layer = null)
        {
            members.Add(new(kind, name, length, offset, layer));
            offset += blockSize + (length + blockSize - 1) / blockSize * blockSize;
        }

        Add(OutputKind.Config, "sha256:" + plan.ConfigSha256, plan.ConfigBytes.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in plan.Layers)
        {
            if (seen.Add(layer.DiffId))
                Add(OutputKind.Layer, LayerName(layer), layer.UnpackedBytes, layer);
        }
        var manifest = ManifestFor(plan);
        Add(OutputKind.Manifest, "manifest.json", manifest.Length);
        return new() { Members = members, Length = offset + 2 * blockSize, ManifestBytes = manifest };
    }

    internal static string LayerName(PlannedLayer layer) => layer.DiffId + ".tar";

    private static byte[] ManifestFor(ImageArchivePlan plan)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteString("Config", "sha256:" + plan.ConfigSha256);
            writer.WriteStartArray("RepoTags");
            foreach (var tag in plan.Facts.Tags)
                writer.WriteStringValue(tag);
            writer.WriteEndArray();
            writer.WriteStartArray("Layers");
            foreach (var layer in plan.Layers)
                writer.WriteStringValue(LayerName(layer));
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
        }
        return stream.ToArray();
    }
}

internal static class UstarHeader
{
    public static byte[] Create(string name, long size)
    {
        var block = new byte[512];
        Encoding.ASCII.GetBytes(name, block.AsSpan(0, 100));
        WriteOctal(block.AsSpan(100, 8), 0b110_100_100);
        WriteOctal(block.AsSpan(108, 8), 0);
        WriteOctal(block.AsSpan(116, 8), 0);
        WriteOctal(block.AsSpan(124, 12), size);
        WriteOctal(block.AsSpan(136, 12), 0);
        block[156] = (byte)'0';
        "ustar\000"u8.CopyTo(block.AsSpan(257, 8));
        WriteOctal(block.AsSpan(329, 8), 0);
        WriteOctal(block.AsSpan(337, 8), 0);
        block.AsSpan(148, 8).Fill((byte)' ');
        var sum = 0;
        foreach (var value in block)
            sum += value;
        var text = Convert.ToString(sum, 8).PadLeft(6, '0');
        Encoding.ASCII.GetBytes(text, block.AsSpan(148, 6));
        block[154] = 0;
        block[155] = (byte)' ';
        return block;
    }

    // Zeros, the octal digits, and a NUL at the end, as GNU tar and Go write them.
    private static void WriteOctal(Span<byte> field, long value)
    {
        var digits = Convert.ToString(value, 8);
        field.Clear();
        var start = field.Length - 1 - digits.Length;
        for (var i = 0; i < start; i++)
            field[i] = (byte)'0';
        Encoding.ASCII.GetBytes(digits, field[start..]);
    }
}

/// <summary>The second pass: writes the private archive from the plan, and checks the file again once it is pinned.</summary>
internal static class ImageArchiveWriter
{
    private const int bufferSize = 256 * 1024;

    /// <summary>
    /// Writes the archive. It reads the source once, from its start, and writes each layer to its place. It hashes the
    /// unpacked bytes again and stops at the first difference to the first pass.
    /// </summary>
    public static void Write(
        Stream output, ImageArchivePlan plan, OutputLayout layout, Stream source, ImageArchiveLimits limits,
        IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
    {
        output.SetLength(layout.Length);
        var total = layout.Length;
        long written = 0, reported = 0;
        void Advance(long bytes, bool force = false)
        {
            written += bytes;
            if (progress is null || (!force && written - reported < 1024 * 1024))
                return;
            reported = written;
            progress.Report(new(Math.Min(written, total), total));
        }

        foreach (var member in layout.Members)
        {
            output.Position = member.Offset;
            output.Write(UstarHeader.Create(member.Name, member.Length));
            if (member.Kind == OutputKind.Config)
                output.Write(plan.ConfigBytes);
            else if (member.Kind == OutputKind.Manifest)
                output.Write(layout.ManifestBytes);
            Advance(512 + (member.Kind == OutputKind.Layer ? 0 : member.Length), force: true);
        }
        var wanted = new Dictionary<int, OutputMember>();
        foreach (var member in layout.Members)
        {
            if (member.Layer is { } layer)
                wanted.Add(layer.SourceIndex, member);
        }

        // This pass has a budget of its own. It reads the same bytes as the check, in the same order, and only some of its layers,
        // and its streams share the budget for the same reason as the streams of the check do.
        var gzipBlocks = new GzipBlockBudget(limits);
        var (outer, _) = ImageArchiveInput.OpenOuter(source, limits, gzipBlocks, token);
        var reader = new TarHeaderReader(outer, limits, token);
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            while (wanted.Count > 0 && reader.ReadNext() is { } entry)
            {
                if (!wanted.Remove((int)entry.Number - 1, out var target))
                    continue;
                var layer = target.Layer!;
                if (entry.Kind != TarKind.Regular || entry.Size != layer.SourceSize ||
                    ImageArchiveScanner.OuterName(Encoding.UTF8.GetString(entry.Name), directory: false, out _) != layer.SourceName)
                    throw Changed();
                output.Position = target.DataOffset;
                using var data = reader.OpenData();
                Stream unpacked = data;
                if (layer.Compression == StoredCompression.Gzip)
                    unpacked = ImageArchiveInput.OpenGzip(data, limits, gzipBlocks, token);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long copied = 0;
                int read;
                while ((read = unpacked.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    copied += read;
                    if (copied > target.Length)
                        throw Changed();
                    hash.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                    Advance(read);
                }
                if (copied != target.Length || Convert.ToHexStringLower(hash.GetHashAndReset()) != layer.DiffId)
                    throw Changed();
            }
            if (wanted.Count > 0)
                throw Changed();
        }
        catch (ImageArchiveRefusedException exception) when (exception.Reason != ImageArchiveRefusal.SourceChanged)
        {
            // The first pass accepted these bytes, so any refusal now means the bytes are not the same.
            throw Changed();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        output.Flush();
        progress?.Report(new(total, total));
    }

    /// <summary>
    /// Reads the pinned private archive once more and compares it with what was written: headers, config, manifest, the hash
    /// of every layer, and the end of the archive. Throws <see cref="InvalidDataException"/> at the first difference. The
    /// progress it reports is a step of its own (<see cref="ArchiveCopyProgress.ReadingBack"/>), counted from nothing against
    /// the length of the file, so that the bytes that it reads are never added to the bytes that were copied.
    /// </summary>
    public static void Verify(
        Stream archive, ImageArchivePlan plan, OutputLayout layout, IProgress<ArchiveCopyProgress>? progress,
        CancellationToken token)
    {
        if (archive.Length != layout.Length)
            throw new InvalidDataException("The private archive has another size.");
        var total = layout.Length;
        var header = new byte[512];
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            long reported = 0;
            progress?.Report(new(0, total, ReadingBack: true));
            foreach (var member in layout.Members)
            {
                ReadExactly(archive, header);
                if (!header.AsSpan().SequenceEqual(UstarHeader.Create(member.Name, member.Length)))
                    throw new InvalidDataException("A header of the private archive changed.");
                if (member.Layer is { } layer)
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var remaining = member.Length;
                    while (remaining > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        var chunk = archive.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (chunk == 0)
                            throw new InvalidDataException("The private archive ended early.");
                        hash.AppendData(buffer, 0, chunk);
                        remaining -= chunk;
                        if (progress is not null && archive.Position - reported >= 1024 * 1024)
                        {
                            reported = archive.Position;
                            progress.Report(new(Math.Min(reported, total), total, ReadingBack: true));
                        }
                    }
                    if (Convert.ToHexStringLower(hash.GetHashAndReset()) != layer.DiffId)
                        throw new InvalidDataException("A layer of the private archive changed.");
                }
                else
                {
                    var expected = member.Kind == OutputKind.Config ? plan.ConfigBytes : layout.ManifestBytes;
                    var actual = new byte[expected.Length];
                    ReadExactly(archive, actual);
                    if (!actual.AsSpan().SequenceEqual(expected))
                        throw new InvalidDataException("A file of the private archive changed.");
                }
                var padding = (int)((512 - member.Length % 512) % 512);
                if (padding > 0)
                {
                    ReadExactly(archive, buffer.AsSpan(0, padding));
                    if (buffer.AsSpan(0, padding).ContainsAnyExcept((byte)0))
                        throw new InvalidDataException("The padding of the private archive changed.");
                }
            }
            ReadExactly(archive, buffer.AsSpan(0, 1024));
            if (buffer.AsSpan(0, 1024).ContainsAnyExcept((byte)0) || archive.ReadByte() != -1)
                throw new InvalidDataException("The end of the private archive changed.");
            progress?.Report(new(total, total, ReadingBack: true));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = stream.Read(buffer[filled..]);
            if (read == 0)
                throw new InvalidDataException("The private archive ended early.");
            filled += read;
        }
    }

    private static ImageArchiveRefusedException Changed() => new(ImageArchiveRefusal.SourceChanged);
}
