using System.Security.Cryptography;
using System.Text;

namespace PodWin.Core.Archives;

internal enum StoredCompression { None, Gzip, Zstd, Bzip2, Xz }

/// <summary>What the check learned about one layer: its size and hash as stored, and unpacked.</summary>
internal sealed class LayerScan
{
    public StoredCompression Compression { get; init; }

    /// <summary>The hash of the unpacked bytes. It is what the image config lists as the layer.</summary>
    public string DiffId { get; set; } = "";

    public long UnpackedBytes { get; init; }
    public long Entries { get; init; }
}

/// <summary>One member of the outer archive as the first pass saw it.</summary>
internal sealed class OuterMember
{
    /// <summary>0 for the first entry of the archive.</summary>
    public int Index { get; init; }

    public required string Name { get; init; }
    public TarKind Kind { get; init; }
    public long Size { get; init; }
    public string? LinkName { get; init; }

    /// <summary>The hash of the bytes as they are stored in the archive.</summary>
    public string? StoredSha256 { get; set; }

    /// <summary>A JSON document that is small enough to be held in memory.</summary>
    public byte[]? Json { get; set; }

    /// <summary>The member looks like JSON but was not held in memory.</summary>
    public bool JsonSkipped { get; set; }

    public StoredCompression Compression { get; set; }
    public LayerScan? Layer { get; set; }

    /// <summary>Why the member is not a usable layer. Kept until a manifest names the member. Not the exception: it holds a stack trace.</summary>
    public ImageArchiveRefusalInfo? LayerFailure { get; set; }
}

internal sealed class ArchiveScan
{
    private readonly Dictionary<string, OuterMember> byName = new(StringComparer.Ordinal);

    public List<OuterMember> Members { get; } = [];
    public bool OuterGzip { get; init; }

    /// <summary>Names that look like a root file system, such as <c>etc/</c> or <c>usr/bin</c>.</summary>
    public bool LooksLikeRootFilesystem { get; set; }

    /// <summary>
    /// A limit that all layers share was reached, and the layers after it were not read. The resolver tells the reason, because
    /// what else the archive holds decides how it is told.
    /// </summary>
    public ImageArchiveRefusalInfo? Tripped { get; set; }

    public void Add(OuterMember member)
    {
        Members.Add(member);
        byName[member.Name] = member;
    }

    public OuterMember? Find(string name) => byName.GetValueOrDefault(name);
}

/// <summary>The sums that all layers of one archive share, so that many small layers cannot get around a limit.</summary>
internal sealed class ScanBudget(ImageArchiveLimits limits)
{
    private long unpacked;
    private long entries;
    private long text;

    public void AddEntry()
    {
        if (++entries > limits.MaxLayerEntries)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyEntries, detail: Digits(limits.MaxLayerEntries));
    }

    public void AddUnpacked(long bytes)
    {
        unpacked += bytes;
        if (unpacked > limits.MaxUnpackedBytes)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnpackedTooLarge, detail: Digits(limits.MaxUnpackedBytes));
    }

    /// <summary>A name or a link target of a member that stays in memory. A character is held as two bytes.</summary>
    public void AddText(int characters)
    {
        text += 2L * characters;
        if (text > limits.MaxMemberTextBytes)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.MemberTextTooLarge, detail: Digits(limits.MaxMemberTextBytes));
    }

    internal static string Digits(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The first pass. It reads the whole archive once, keeps only small JSON documents in memory, and records the name and
/// size of every member and the hash of the files that it reads to the end. A member that looks like a layer is also read
/// as a tar archive to count its entries and to hash the unpacked bytes.
/// </summary>
/// <remarks>
/// <para>
/// <b>Memory.</b> Whatever the input, the check needs less than 64 MiB. The limits are what bounds it, and a test adds up the
/// worst case from the values of <see cref="ImageArchiveLimits"/>, so that raising a limit cannot break this without a test
/// failing. What stays in memory until the check is over, at the product limits:
/// </para>
/// <list type="number">
/// <item>One record for each member, at most 4,096 of them: the record, the hash text, the facts of a layer, the refusal of a
/// damaged layer (the facts of it, not the exception, which holds a stack trace) and the entries of the two indexes that find
/// a member by name. About 260 bytes were measured; 1 KiB is counted. 4 MiB.</item>
/// <item>The names and the link targets: 8 MiB together (<see cref="ImageArchiveLimits.MaxMemberTextBytes"/>, two bytes for
/// each character). A link target of more than 4,096 bytes is not kept: nothing can follow it, and keeping it let 4,096 links
/// with a PAX record of almost 1 MiB each take 8 GiB from a file of 21 MB.</item>
/// <item>The JSON documents: 8 MiB together, and 1 MiB for one.</item>
/// </list>
/// <para>
/// That is 20 MiB when the scan is over. For a moment more: while layers are read, one entry of the reader of the layer holds
/// its extension records (the record and its path, the GNU long name and long link, and copies of them: 8 MiB), the decoded
/// name (2 MiB) and the entry of the outer reader that waits (2 MiB): 13 MiB with the buffers of gzip, so 33 MiB. While the
/// manifest is resolved, the JSON parser keeps 12 bytes for each token of a document in an array that it rents in steps of
/// powers of two, which is 8 MiB for a document of 1 MiB; three documents are open at once in an OCI layout; and the check for
/// repeated property names holds up to 10 MiB of names. That is 34 MiB for 20 MiB that stay, so 54 MiB.
/// </para>
/// <para>
/// A list in a document does not grow with the size of the document. The parser knows how long an array is before one element
/// of it is read, so the resolver refuses a list of layers of more than 128 names, and a list of entries of an index of more
/// than 4,096 entries, without reading them, and the loop over the tags stops at the ninth different one. What it keeps of them
/// is a few thousand small objects at the most.
/// </para>
/// <para>
/// <b>Time.</b> The outer gzip file and every gzip layer share one allowance of blocks that give out nothing (see
/// <see cref="GzipBlockBudget"/>), so that the blocks of a check are bounded by the output that all its streams gave, and not
/// one allowance for each of thousands of streams.
/// </para>
/// </remarks>
internal sealed class ImageArchiveScanner(
    ImageArchiveLimits limits, IProgress<ArchiveCopyProgress>? progress, CancellationToken token, TimeProvider? clock = null)
{
    private static readonly UTF8Encoding strictUtf8 = new(false, true);

    private static readonly HashSet<string> rootFilesystemNames = new(StringComparer.Ordinal)
    {
        "bin", "boot", "dev", "etc", "home", "lib", "lib32", "lib64", "media", "mnt", "opt", "proc", "root", "run", "sbin",
        "srv", "sys", "tmp", "usr", "var"
    };

    private readonly ScanBudget budget = new(limits);
    // The blocks of the outer gzip file and of every gzip layer that this check reads, as one: see GzipBlockBudget.
    private readonly GzipBlockBudget gzipBlocks = new(limits);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private ImageArchiveRefusalInfo? tripped;
    private long jsonBuffered;
    private long lastReported;
    private long lastReportedAt;

    public ArchiveScan Scan(Stream source)
    {
        var length = source.Length;
        if (length > limits.MaxFileBytes)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.FileTooLarge, detail: ScanBudget.Digits(limits.MaxFileBytes));
        source.Position = 0;
        lastReportedAt = time.GetTimestamp();
        // Progress moves with every read of the source, and not only when a member starts, so it also moves while one layer of
        // many gigabytes is read.
        using var reporting = progress is null ? null : new ReportingStream(source, () => Report(source, length));
        var (outer, gzip) = ImageArchiveInput.OpenOuter(reporting ?? source, limits, gzipBlocks, token);
        var scan = new ArchiveScan { OuterGzip = gzip };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reader = new TarHeaderReader(outer, limits, token);
        while (reader.ReadNext() is { } entry)
        {
            if (entry.Number > limits.MaxOuterMembers)
            {
                if (scan.LooksLikeRootFilesystem)
                    throw new ImageArchiveRefusedException(ImageArchiveRefusal.RootFilesystemExport);
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyMembers, detail: ScanBudget.Digits(limits.MaxOuterMembers));
            }

            var decoded = DecodeName(entry.Name, out var nameProblem);
            if (decoded is null)
                throw nameProblem ?? new ImageArchiveRefusedException(ImageArchiveRefusal.UnsafeName);
            var name = OuterName(decoded, entry.Kind == TarKind.Directory, out var isFolder);
            // The folder itself, which `tar -C folder .` writes first, is no member.
            if (isFolder)
                continue;
            // The name tells what the tar is even when it is no safe name of an image archive: the lists of dpkg in a Debian root
            // file system have a colon. Then the person hears that it is a root file system, and not that one name is unsafe.
            NoteRootFilesystem(scan, WithoutFolderPrefix(decoded));
            if (name is null)
            {
                throw new ImageArchiveRefusedException(
                    scan.LooksLikeRootFilesystem ? ImageArchiveRefusal.RootFilesystemExport : ImageArchiveRefusal.UnsafeName);
            }
            if (entry.Kind == TarKind.Directory)
                name = name.TrimEnd('/');
            if (!names.Add(name))
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.DuplicateName);

            string? linkName = null;
            if (entry.Kind is TarKind.Symlink or TarKind.Hardlink && entry.LinkNameLength <= limits.MaxLinkTargetBytes)
                linkName = TryDecode(entry.LinkName);
            budget.AddText(name.Length + (linkName?.Length ?? 0));
            var member = new OuterMember
            {
                Index = (int)entry.Number - 1,
                Name = name,
                Kind = entry.Kind,
                Size = entry.Size,
                LinkName = linkName
            };
            if (entry.Kind == TarKind.Regular)
                ReadRegular(reader, entry, member);
            scan.Add(member);
        }

        scan.Tripped = tripped;
        Report(source, length, force: true);
        return scan;
    }

    private void ReadRegular(TarHeaderReader reader, TarHeader entry, OuterMember member)
    {
        using var data = reader.OpenData();
        if (entry.Size == 0)
        {
            member.StoredSha256 = Convert.ToHexStringLower(SHA256.HashData([]));
            return;
        }
        if (tripped is not null)
        {
            // Nothing is hashed or unpacked any more, but the small documents are still read.
            SkimDocument(data, entry.Size, member);
            return;
        }

        using var stored = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var hashing = new HashingReadStream(data, stored);
        var prefix = new byte[(int)Math.Min(entry.Size, 512)];
        var prefixLength = ReadUpTo(hashing, prefix);
        member.Compression = ImageArchiveInput.DetectCompression(prefix.AsSpan(0, prefixLength));

        if (TarLayerScanner.LooksLikeTar(prefix.AsSpan(0, prefixLength), entry.Size) && ImageArchiveNames.IsLayerCandidate(member.Name))
        {
            if (!ScanLayer(prefix.AsMemory(0, prefixLength), hashing, member))
                return;
        }
        else if (IsJsonStart(prefix.AsSpan(0, prefixLength)))
        {
            if (entry.Size <= limits.MaxJsonBytes && jsonBuffered + entry.Size <= limits.MaxJsonBufferBytes)
            {
                var json = new byte[entry.Size];
                prefix.AsSpan(0, prefixLength).CopyTo(json);
                ReadExactly(hashing, json.AsSpan(prefixLength));
                member.Json = json;
                jsonBuffered += json.Length;
            }
            else
                member.JsonSkipped = true;
        }
        else if (member.Compression == StoredCompression.Gzip && ImageArchiveNames.IsLayerCandidate(member.Name))
        {
            if (!ScanLayer(prefix.AsMemory(0, prefixLength), hashing, member))
                return;
        }

        DrainThrough(hashing);
        member.StoredSha256 = Convert.ToHexStringLower(stored.GetHashAndReset());
        if (member.Layer is { Compression: StoredCompression.None } layer)
            layer.DiffId = member.StoredSha256;
    }

    /// <summary>
    /// Reads the member as a layer. A layer that is damaged is not a failure of the archive yet: only the member that a
    /// manifest names has to be good. False when the rest of the member was left unread.
    /// </summary>
    private bool ScanLayer(ReadOnlyMemory<byte> prefix, Stream hashing, OuterMember member)
    {
        IncrementalHash? unpackedHash = null;
        MeasuringReadStream? measuring = null;
        try
        {
            var input = new PrefixedStream(prefix, hashing);
            Stream unpacked = input;
            if (member.Compression == StoredCompression.Gzip)
            {
                unpacked = ImageArchiveInput.OpenGzip(input, limits, gzipBlocks, token);
                unpackedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                // What comes out has to start like a tar archive, as a layer that is not packed has to.
                var head = new byte[512];
                var headLength = ReadUpTo(unpacked, head);
                if (!TarLayerScanner.LooksLikeHeader(head.AsSpan(0, headLength)) &&
                    !(headLength == head.Length && !head.AsSpan().ContainsAnyExcept((byte)0)))
                    throw new ImageArchiveRefusedException(ImageArchiveRefusal.NotAnArchive);
                unpacked = new PrefixedStream(head.AsMemory(0, headLength), unpacked);
            }
            else if (member.Compression != StoredCompression.None)
                return true;

            measuring = new MeasuringReadStream(unpacked, unpackedHash, limits.MaxLayerBytes, ImageArchiveRefusal.LayerTooLarge);
            var entries = TarLayerScanner.Scan(measuring, limits, budget, token);
            AddUnpacked(measuring.BytesRead);
            member.Layer = new LayerScan
            {
                Compression = member.Compression,
                UnpackedBytes = measuring.BytesRead,
                Entries = entries,
                DiffId = unpackedHash is null ? "" : Convert.ToHexStringLower(unpackedHash.GetHashAndReset())
            };
            return true;
        }
        catch (ImageArchiveRefusedException exception) when (
            exception.Reason is ImageArchiveRefusal.TooManyEntries or ImageArchiveRefusal.UnpackedTooLarge)
        {
            Trip(exception);
            return false;
        }
        catch (ImageArchiveRefusedException exception)
        {
            member.LayerFailure = exception.ToInfo();
            // What a damaged layer gave out before it failed was still unpacked, and counts against the total, so that many
            // small streams that each expand far cannot be used to keep PodWin busy.
            if (measuring is not null)
                AddUnpacked(measuring.BytesRead);
            // The rest of the member is skipped, so a damaged layer cannot have a hash.
            return false;
        }
        finally { unpackedHash?.Dispose(); }
    }

    private void AddUnpacked(long bytes)
    {
        try { budget.AddUnpacked(bytes); }
        catch (ImageArchiveRefusedException exception) { Trip(exception); }
    }

    // A limit that all layers share was reached. Layers are not read any more, because what else the archive holds decides how
    // the refusal is told (see ImageArchiveResolver): the scan goes on for the names and the small documents only.
    private void Trip(ImageArchiveRefusedException exception) => tripped ??= exception.ToInfo();

    // The first bytes of a member, and the whole member when it is a small JSON document. The rest is skipped by the reader.
    private void SkimDocument(Stream data, long size, OuterMember member)
    {
        var prefix = new byte[(int)Math.Min(size, 512)];
        var prefixLength = ReadUpTo(data, prefix);
        if (!IsJsonStart(prefix.AsSpan(0, prefixLength)))
            return;
        if (size > limits.MaxJsonBytes || jsonBuffered + size > limits.MaxJsonBufferBytes)
        {
            member.JsonSkipped = true;
            return;
        }
        var json = new byte[size];
        prefix.AsSpan(0, prefixLength).CopyTo(json);
        ReadExactly(data, json.AsSpan(prefixLength));
        member.Json = json;
        jsonBuffered += json.Length;
    }

    private static bool IsJsonStart(ReadOnlySpan<byte> prefix)
    {
        foreach (var value in prefix)
        {
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                continue;
            return value is (byte)'{' or (byte)'[';
        }
        return false;
    }

    private static string? DecodeName(ReadOnlySpan<byte> bytes, out ImageArchiveRefusedException? problem)
    {
        problem = null;
        try { return strictUtf8.GetString(bytes); }
        catch (DecoderFallbackException)
        {
            problem = new(ImageArchiveRefusal.UnsafeName);
            return null;
        }
    }

    private static string? TryDecode(ReadOnlySpan<byte> bytes)
    {
        try { return strictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return null; }
    }

    private static void NoteRootFilesystem(ArchiveScan scan, string name)
    {
        var slash = name.IndexOf('/');
        var first = slash < 0 ? name : name[..slash];
        if (rootFilesystemNames.Contains(first))
            scan.LooksLikeRootFilesystem = true;
    }

    // `tar -C folder .` starts every name with ./, and that one prefix is not part of the name.
    private static string WithoutFolderPrefix(string name) => name.StartsWith("./", StringComparison.Ordinal) ? name[2..] : name;

    /// <summary>
    /// The name of a member as the rest of the check knows it, or null when it is no safe name. <c>tar -C folder .</c> starts
    /// every name with <c>./</c>, and that one prefix is taken off when what is left is a safe name. The folder itself, written
    /// as <c>./</c> or <c>.</c>, has no name: <paramref name="isFolder"/> is set and the result is null.
    /// </summary>
    internal static string? OuterName(string name, bool directory, out bool isFolder)
    {
        isFolder = directory && name is "." or "./";
        if (isFolder)
            return null;
        name = WithoutFolderPrefix(name);
        return IsSafeOuterName(name, directory) ? name : null;
    }

    /// <summary>
    /// A name that can be one part of an image archive: relative, with no empty, <c>.</c> or <c>..</c> part, with no
    /// backslash, and with a colon only in the name <c>sha256:</c> plus 64 hex digits.
    /// </summary>
    internal static bool IsSafeOuterName(string name, bool directory)
    {
        if (name.Length is 0 or > 4096 || name[0] == '/')
            return false;
        foreach (var character in name)
        {
            if (character < ' ' || character == '\u007f' || character == '\\')
                return false;
        }
        if (name.Contains(':') && !ImageArchiveNames.IsPrefixedHash(name))
            return false;
        var trimmed = name;
        if (name[^1] == '/')
        {
            if (!directory)
                return false;
            trimmed = name[..^1];
        }
        foreach (var part in trimmed.Split('/'))
        {
            if (part is "" or "." or "..")
                return false;
        }
        return true;
    }

    private void Report(Stream source, long length, bool force = false)
    {
        if (progress is null)
            return;
        var position = Math.Min(source.Position, length);
        if (!force)
        {
            // Every MiB or every 250 ms, whichever comes first, and only when there is something new to say.
            if (position <= lastReported)
                return;
            if (position - lastReported < 1024 * 1024 && time.GetElapsedTime(lastReportedAt) < TimeSpan.FromMilliseconds(250))
                return;
        }
        lastReported = position;
        lastReportedAt = time.GetTimestamp();
        progress.Report(new(position, length));
    }

    private static int ReadUpTo(Stream stream, byte[] buffer)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = stream.Read(buffer, filled, buffer.Length - filled);
            if (read == 0)
                break;
            filled += read;
        }
        return filled;
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = stream.Read(buffer[filled..]);
            if (read == 0)
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.TarTruncated);
            filled += read;
        }
    }

    private void DrainThrough(Stream stream)
    {
        var buffer = new byte[64 * 1024];
        while (stream.Read(buffer, 0, buffer.Length) > 0)
            token.ThrowIfCancellationRequested();
    }

    /// <summary>Gives the bytes of the source through, and says after every read or skip that the position has moved.</summary>
    private sealed class ReportingStream(Stream inner, Action moved) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            moved();
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer);
            moved();
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var position = inner.Seek(offset, origin);
            moved();
            return position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
