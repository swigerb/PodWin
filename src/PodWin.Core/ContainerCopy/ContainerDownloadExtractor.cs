using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <param name="TopLevelName">The one name that the copy created in the staging folder.</param>
/// <param name="IsFolder">True when that name is a folder, false when it is a single file.</param>
/// <param name="TopIdentity">Which file or folder that name is, as Windows numbered it when PodWin created it.</param>
/// <param name="MarksMissing">The files that could not get the mark of the web.</param>
internal sealed record ExtractedDownload(
    string TopLevelName, bool IsFolder, SourceIdentity TopIdentity, int Files, int Folders, long Bytes, int MarksMissing);

/// <summary>
/// Writes what a container sent into a staging folder, entry by entry, and decides about every entry before it writes
/// anything for it. The stream, every name, every size and the end of the stream can be hostile. A refusal throws and
/// the caller removes the staging folder, so that the chosen folder is the way it was.
/// </summary>
/// <remarks>
/// Every folder that PodWin writes into is held open while something is written in it, and every file and folder is
/// checked for the place that Windows says it has. PodWin remembers which file or folder each name is. A folder that
/// is used again later has to be that folder, and the finished tree is walked once more before it is moved: it has to
/// hold exactly what PodWin created. Something that exchanges a folder meanwhile ends the copy.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ContainerDownloadExtractor(
    StagingFolder staging,
    string expectedTopLevelName,
    ContainerCopyLimits limits,
    ContainerCopyDisk disk,
    bool markFiles,
    IProgress<ContainerCopyProgress>? progress = null)
{
    private const long recheckAfterBytes = 64L * 1024 * 1024;
    private static readonly long progressInterval = Stopwatch.Frequency / 10;

    // A mark that fails once, for example because a scanner has the new file for a moment, is tried again before the
    // copy is refused.
    private static readonly TimeSpan[] markRetryDelays =
        [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(400)];

    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal);

    // The names below each folder, so that the finished tree can be compared with what PodWin created.
    private readonly Dictionary<string, List<string>> children = new(StringComparer.Ordinal);

    // The folders of the entry that was written last, from the top-level name down, each one held open.
    private readonly List<(string Name, PinnedFolder Pin)> chain = [];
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

        try
        {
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
                if (ContainerCopyNames.StagedPathLength(staging.Path, parts) > limits.MaxPathLength)
                    throw Refuse(ContainerCopyRefusal.PathTooLong);

                var keys = Keys(parts);
                folders += Register(parts, keys, isFolder);
                if (nodes.Count > limits.MaxEntries)
                    throw Refuse(ContainerCopyRefusal.TooManyEntries);

                var folderParts = isFolder ? parts.Length : parts.Length - 1;
                EnsureFolders(parts, keys, folderParts);
                if (isFolder)
                    continue;

                files++;
                if (entry.Size > limits.MaxBytes - bytes)
                    throw Refuse(ContainerCopyRefusal.TooManyBytes);
                RequireSpace(entry.Size);
                var parent = folderParts == 0 ? staging.Pin : chain[folderParts - 1].Pin;
                var written = await WriteFileAsync(reader, parent, parts[^1], entry.Modified, buffer, count =>
                {
                    bytes += count;
                    if (Stopwatch.GetTimestamp() - lastReport >= progressInterval)
                    {
                        lastReport = Stopwatch.GetTimestamp();
                        progress?.Report(new ContainerCopyProgress(bytes, files));
                    }
                }, cancellationToken).ConfigureAwait(false);
                nodes[keys[^1]] = nodes[keys[^1]] with { Identity = written.Identity, Size = written.Bytes, Created = true };
                if (!written.Marked)
                    marksMissing++;
            }
        }
        finally
        {
            // The folders are complete or the copy is over. Nothing below the staging folder stays held.
            TrimChain(0);
        }

        if (nodes.Count == 0)
            throw Refuse(ContainerCopyRefusal.NoEntries);
        progress?.Report(new ContainerCopyProgress(bytes, files));
        var top = nodes[ContainerCopyNames.Fold(expectedTopLevelName)];
        return new ExtractedDownload(expectedTopLevelName, top.IsFolder, top.Identity, files, folders, bytes, marksMissing);
    }

    /// <summary>
    /// Walks what was written, once more, and refuses it unless it is exactly what PodWin created: every folder and file
    /// has the name, the kind and the file number that PodWin recorded, nothing is a link, nothing is missing and nothing
    /// else is there. Something that another program put into the staging folder never moves into the result.
    /// </summary>
    public void VerifyTree()
    {
        var key = ContainerCopyNames.Fold(expectedTopLevelName);
        if (!nodes.ContainsKey(key))
            throw new PinnedFolderException(PinProblem.Changed);
        VerifyItem(staging.Pin, expectedTopLevelName, key);
    }

    private void VerifyItem(PinnedFolder parent, string name, string key)
    {
        var node = nodes[key];
        if (!node.IsFolder)
        {
            VerifyFile(parent, name, node);
            return;
        }

        using var folder = parent.OpenChild(name, node.Identity);
        var expected = children.TryGetValue(key, out var names) ? names.Count : 0;
        var found = 0;
        foreach (var childName in folder.ListNames())
        {
            found++;
            var childKey = key + "/" + ContainerCopyNames.Fold(childName);
            if (!nodes.TryGetValue(childKey, out var child) || !string.Equals(child.Name, childName, StringComparison.Ordinal))
                throw new PinnedFolderException(PinProblem.Changed);
            VerifyItem(folder, childName, childKey);
        }

        if (found != expected)
            throw new PinnedFolderException(PinProblem.Changed);
    }

    private static void VerifyFile(PinnedFolder parent, string name, Node node)
    {
        using var file = NativeFiles.Open(
            parent.ChildPath(name), NativeFiles.FileReadAttributes, NativeFiles.ShareAll, NativeFiles.OpenExisting,
            NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint, out var error);
        if (error is NativeFiles.ErrorFileNotFound or NativeFiles.ErrorPathNotFound)
            throw new PinnedFolderException(PinProblem.Missing);
        if (error != 0)
            throw NativeFiles.ToException(error, "A file could not be checked.");
        var facts = NativeFiles.Query(file);
        // A file that a sync client turned into a placeholder while the copy ran is still the file that PodWin wrote.
        if (facts.IsDirectory || facts.IsLink || !facts.Identity.SameFileAs(node.Identity) || facts.Size != node.Size ||
            !parent.IsChildPath(NativeFiles.FinalPath(file), name))
            throw new PinnedFolderException(PinProblem.Changed);
    }

    // The key of every part of a name, from the top-level name down: the letters folded, as Windows compares them.
    private static string[] Keys(string[] parts)
    {
        var keys = new string[parts.Length];
        for (var index = 0; index < parts.Length; index++)
            keys[index] = index == 0 ? ContainerCopyNames.Fold(parts[0]) : keys[index - 1] + "/" + ContainerCopyNames.Fold(parts[index]);
        return keys;
    }

    // Registers the entry and every folder above it. A name that an earlier entry already took, whatever its letter
    // case, is refused. Returns the folders that are new. Nothing is created on disk here.
    private int Register(string[] parts, string[] keys, bool isFolder)
    {
        var created = 0;
        var exact = "";
        for (var index = 0; index < parts.Length; index++)
        {
            var last = index == parts.Length - 1;
            exact = index == 0 ? parts[0] : exact + "/" + parts[index];
            var node = new Node(exact, !last || isFolder, last);
            if (!nodes.TryGetValue(keys[index], out var existing))
            {
                nodes[keys[index]] = node;
                if (index > 0)
                    AddChild(keys[index - 1], parts[index]);
                if (node.IsFolder)
                    created++;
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
            nodes[keys[index]] = existing with { Explicit = true };
        }
        return created;
    }

    private void AddChild(string parentKey, string name)
    {
        if (!children.TryGetValue(parentKey, out var names))
            children[parentKey] = names = [];
        names.Add(name);
    }

    // Holds open the folders of this entry, from the top-level name down to the folder that the entry lives in. The
    // folders that the last entry already held are kept. A folder that is new is created, and a folder that was created
    // before is opened again and has to be the one that PodWin created.
    private void EnsureFolders(string[] parts, string[] keys, int folderParts)
    {
        var keep = 0;
        while (keep < folderParts && keep < chain.Count && string.Equals(chain[keep].Name, parts[keep], StringComparison.Ordinal))
            keep++;
        TrimChain(keep);
        for (var index = keep; index < folderParts; index++)
        {
            var parent = index == 0 ? staging.Pin : chain[index - 1].Pin;
            var node = nodes[keys[index]];
            PinnedFolder pin;
            if (!node.Created)
            {
                try
                {
                    pin = parent.CreateChild(parts[index]) ?? throw Refuse(ContainerCopyRefusal.NameConflict);
                }
                catch (IOException exception) when (IsDiskFull(exception))
                {
                    throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
                }
                nodes[keys[index]] = node with { Identity = pin.Identity, Created = true };
            }
            else
            {
                pin = parent.OpenChild(parts[index], node.Identity);
            }
            chain.Add((parts[index], pin));
        }
        TrimChain(folderParts);
    }

    private void TrimChain(int length)
    {
        for (var index = chain.Count - 1; index >= length; index--)
        {
            chain[index].Pin.Dispose();
            chain.RemoveAt(index);
        }
    }

    private async Task<WrittenFile> WriteFileAsync(
        TarReader tarReader, PinnedFolder parent, string name, DateTimeOffset? modified, byte[] buffer, Action<int> wrote,
        CancellationToken cancellationToken)
    {
        SafeFileHandle handle;
        try
        {
            handle = parent.CreateFile(name);
        }
        catch (IOException exception) when (IsDiskFull(exception))
        {
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
        }
        catch (PinnedFolderException exception) when (exception.Problem == PinProblem.Exists)
        {
            // Windows says that the name is taken, although no entry used it: it is a short name of another file.
            throw Refuse(ContainerCopyRefusal.NameConflict);
        }

        Stream file;
        SourceIdentity identity;
        bool marked;
        try
        {
            identity = NativeFiles.Query(handle).Identity;
            // The mark comes first, so that no file with data is ever without it when the drive can keep it.
            marked = await MarkAsync(handle, parent.ChildPath(name), cancellationToken).ConfigureAwait(false);
            file = disk.OpenWriter(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        long total = 0;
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
                    total += count;
                    wrote(count);
                }

                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                // The mark is a second stream of the file and the data changes its time, so the time of the container
                // is set last, through the handle of the file, before it closes. It is a courtesy: the file is
                // complete without it.
                if (modified is { } time)
                    _ = NativeFiles.TrySetLastWrite(handle, time.UtcDateTime);
            }
        }
        catch (IOException exception) when (IsDiskFull(exception))
        {
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
        }
        return new WrittenFile(identity, total, marked);
    }

    // False when the drive can't keep the mark at all, and the review said so. On a drive that can, the mark is written
    // or the copy is refused: a file without it would be a file that Windows trusts more than it should.
    private async Task<bool> MarkAsync(SafeFileHandle handle, string path, CancellationToken cancellationToken)
    {
        if (!markFiles)
            return false;
        if (disk.WriteMark(handle, path))
            return true;
        foreach (var delay in markRetryDelays)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            if (disk.WriteMark(handle, path))
                return true;
        }
        throw Refuse(ContainerCopyRefusal.MarkNotSaved);
    }

    // The free space is read once, and again after a large write or when the next write would leave too little.
    private void RequireSpace(long upcoming)
    {
        if (freeBytes < 0 || writtenSinceProbe >= recheckAfterBytes ||
            freeBytes - writtenSinceProbe - upcoming < limits.MinFreeBytes)
        {
            freeBytes = disk.FreeBytes(staging.Path);
            writtenSinceProbe = 0;
        }

        if (freeBytes - upcoming < limits.MinFreeBytes)
            throw Refuse(ContainerCopyRefusal.NotEnoughSpace);
    }

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL.
    private static bool IsDiskFull(IOException exception) => (exception.HResult & 0xFFFF) is 0x70 or 0x27;

    private static ContainerCopyRefusedException Refuse(ContainerCopyRefusal reason) => new(reason);

    private readonly record struct WrittenFile(SourceIdentity Identity, long Bytes, bool Marked);

    private sealed record Node(
        string Exact, bool IsFolder, bool Explicit, SourceIdentity Identity = default, long Size = 0, bool Created = false)
    {
        /// <summary>The last part of the name: the name of the file or folder itself.</summary>
        public string Name => Exact[(Exact.LastIndexOf('/') + 1)..];
    }
}
