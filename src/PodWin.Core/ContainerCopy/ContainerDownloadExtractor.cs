using System.Diagnostics;
using System.Runtime.Versioning;

namespace PodWin.Core.ContainerCopy;

/// <param name="TopLevelName">The one name that the copy created in the staging folder.</param>
/// <param name="IsFolder">True when that name is a folder, false when it is a single file.</param>
/// <param name="MarksMissing">The files that could not get the mark of the web.</param>
internal sealed record ExtractedDownload(
    string TopLevelName, bool IsFolder, int Files, int Folders, long Bytes, int MarksMissing);

/// <summary>
/// Writes what a container sent into a staging folder, entry by entry, and decides about every entry before it writes
/// anything for it. The stream, every name, every size and the end of the stream can be hostile. A refusal throws and
/// the caller removes the staging folder, so that the chosen folder is the way it was.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ContainerDownloadExtractor(
    string stagingRoot,
    string expectedTopLevelName,
    ContainerCopyLimits limits,
    ContainerCopyDisk disk,
    IProgress<ContainerCopyProgress>? progress = null)
{
    private const long recheckAfterBytes = 64L * 1024 * 1024;
    private static readonly long progressInterval = Stopwatch.Frequency / 10;

    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal);
    private TarReader? reader;
    private long freeBytes = -1;
    private long writtenSinceProbe;

    /// <summary>True when the stream ended, however early. A refusal after that is how a failed process looks, so the exit code decides.</summary>
    public bool StreamEnded => reader is { EndOfStreamReached: true };

    public async Task<ExtractedDownload> ExtractAsync(Stream tar, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tar);
        reader = new TarReader(tar, limits);
        var buffer = new byte[81_920];
        var files = 0;
        var folders = 0;
        var marksMissing = 0;
        long bytes = 0;
        var lastReport = Stopwatch.GetTimestamp();
        RequireSpace(0);

        while (await reader.ReadNextAsync(cancellationToken).ConfigureAwait(false) is { } entry)
        {
            switch (entry.Kind)
            {
                case TarEntryKind.Symlink:
                    throw Refuse(ContainerCopyRefusal.Symlink);
                case TarEntryKind.Hardlink:
                    throw Refuse(ContainerCopyRefusal.Hardlink);
                case TarEntryKind.CharacterDevice or TarEntryKind.BlockDevice:
                    throw Refuse(ContainerCopyRefusal.Device);
                case TarEntryKind.Fifo:
                    throw Refuse(ContainerCopyRefusal.SpecialFile);
            }

            var isFolder = entry.Kind == TarEntryKind.Directory;
            if (ContainerCopyNames.TrySplit(entry.Name, isFolder, limits.MaxComponentLength, out var parts) is { } refusal)
                throw Refuse(refusal);
            // The review named one path, so the copy is one item with that item's name. A container does not get to
            // name anything else.
            if (!string.Equals(parts[0], expectedTopLevelName, StringComparison.Ordinal))
                throw Refuse(ContainerCopyRefusal.UnexpectedTopLevel);
            if (ContainerCopyNames.StagedPathLength(stagingRoot, parts) > limits.MaxPathLength)
                throw Refuse(ContainerCopyRefusal.PathTooLong);

            folders += Register(parts, isFolder);
            if (nodes.Count > limits.MaxEntries)
                throw Refuse(ContainerCopyRefusal.TooManyEntries);

            var path = System.IO.Path.Combine(stagingRoot, string.Join('\\', parts));
            if (isFolder)
                continue;

            files++;
            if (entry.Size > limits.MaxBytes - bytes)
                throw Refuse(ContainerCopyRefusal.TooManyBytes);
            RequireSpace(entry.Size);
            await WriteFileAsync(reader, path, buffer, written =>
            {
                bytes += written;
                if (Stopwatch.GetTimestamp() - lastReport >= progressInterval)
                {
                    lastReport = Stopwatch.GetTimestamp();
                    progress?.Report(new ContainerCopyProgress(bytes, files));
                }
            }, cancellationToken).ConfigureAwait(false);
            // The mark is a second stream of the file and changes its time, so the time of the container comes last.
            if (!MarkOfTheWeb.TryApply(path))
                marksMissing++;
            SetModified(path, entry.Modified);
        }

        if (nodes.Count == 0)
            throw Refuse(ContainerCopyRefusal.NoEntries);
        progress?.Report(new ContainerCopyProgress(bytes, files));
        return new ExtractedDownload(
            expectedTopLevelName, nodes[ContainerCopyNames.Fold(expectedTopLevelName)].IsFolder,
            files, folders, bytes, marksMissing);
    }

    // Registers the entry and every folder above it. A name that an earlier entry already took, whatever its letter
    // case, is refused. Returns the folders that are new.
    private int Register(string[] parts, bool isFolder)
    {
        var created = 0;
        var exact = "";
        var folded = "";
        for (var index = 0; index < parts.Length; index++)
        {
            var last = index == parts.Length - 1;
            exact = index == 0 ? parts[0] : exact + "/" + parts[index];
            folded = index == 0 ? ContainerCopyNames.Fold(parts[0]) : folded + "/" + ContainerCopyNames.Fold(parts[index]);
            var node = new Node(exact, !last || isFolder, last);
            if (!nodes.TryGetValue(folded, out var existing))
            {
                nodes[folded] = node;
                if (node.IsFolder)
                {
                    Directory.CreateDirectory(System.IO.Path.Combine(stagingRoot, string.Join('\\', parts[..(index + 1)])));
                    created++;
                }
                continue;
            }

            if (!string.Equals(existing.Exact, exact, StringComparison.Ordinal))
                throw Refuse(ContainerCopyRefusal.CaseCollision);
            if (!last)
            {
                // A file can't hold a folder's content.
                if (!existing.IsFolder)
                    throw Refuse(ContainerCopyRefusal.NameConflict);
                continue;
            }

            if (existing.IsFolder != node.IsFolder)
                throw Refuse(ContainerCopyRefusal.NameConflict);
            // A folder that was only implied by an earlier name may be named now, once. Anything else repeats a name.
            if (!(node.IsFolder && !existing.Explicit))
                throw Refuse(ContainerCopyRefusal.DuplicateName);
            nodes[folded] = existing with { Explicit = true };
        }
        return created;
    }

    private async Task WriteFileAsync(
        TarReader tarReader, string path, byte[] buffer, Action<int> wrote, CancellationToken cancellationToken)
    {
        Stream file;
        try
        {
            file = disk.CreateFile(path);
        }
        catch (IOException exception) when (IsDiskFull(exception))
        {
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
        }

        try
        {
            await using (file.ConfigureAwait(false))
            {
                int count;
                while ((count = await tarReader.ReadDataAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    RequireSpace(count);
                    await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    writtenSinceProbe += count;
                    wrote(count);
                }
            }
        }
        catch (IOException exception) when (IsDiskFull(exception))
        {
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
        }
    }

    private static void SetModified(string path, DateTimeOffset? modified)
    {
        if (modified is not { } time)
            return;
        try
        {
            File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // The time is a courtesy. The file is complete without it.
        }
    }

    // The free space is read once, and again after a large write or when the next write would leave too little.
    private void RequireSpace(long upcoming)
    {
        if (freeBytes < 0 || writtenSinceProbe >= recheckAfterBytes ||
            freeBytes - writtenSinceProbe - upcoming < limits.MinFreeBytes)
        {
            freeBytes = disk.FreeBytes(stagingRoot);
            writtenSinceProbe = 0;
        }

        if (freeBytes - upcoming < limits.MinFreeBytes)
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
    }

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL.
    private static bool IsDiskFull(IOException exception) => (exception.HResult & 0xFFFF) is 0x70 or 0x27;

    private static ContainerCopyRefusedException Refuse(ContainerCopyRefusal reason) => new(reason);

    private sealed record Node(string Exact, bool IsFolder, bool Explicit);
}
