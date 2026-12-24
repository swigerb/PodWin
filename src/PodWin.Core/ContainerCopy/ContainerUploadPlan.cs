using System.Runtime.Versioning;
using System.Text;

namespace PodWin.Core.ContainerCopy;

public sealed record ContainerUploadLimits
{
    public const long DefaultMaxFileBytes = 8_589_934_591;

    /// <summary>All the names of a plan together, in UTF-8 bytes. See <see cref="MaxTotalNameBytes"/>.</summary>
    public const long DefaultMaxTotalNameBytes = 64L * 1024 * 1024;

    public int MaxEntries { get; init; } = ContainerCopyLimits.DefaultMaxEntries;

    /// <summary>The largest file whose size fits the 11 octal digits of a TAR header.</summary>
    public long MaxFileBytes { get; init; } = DefaultMaxFileBytes;

    /// <summary>
    /// The longest name of one entry in the container, the folder that the person chose not counted: the path from the
    /// top-level name down, in UTF-8 bytes. Linux stops at 4,096 bytes for a whole path.
    /// </summary>
    public int MaxPathBytes { get; init; } = ContainerCopyCommandBuilder.MaxLinuxPathBytes;

    /// <summary>
    /// The names of all entries together, in UTF-8 bytes. The plan keeps every name until the copy ends, so this bounds its
    /// memory: 100,000 entries with names of 4,096 bytes would need about 0.8 GB as text. The walk stops before it keeps
    /// the name that goes over.
    /// </summary>
    public long MaxTotalNameBytes { get; init; } = DefaultMaxTotalNameBytes;
}

/// <summary>One file or folder of a copy into a container.</summary>
/// <param name="Name">The path in the TAR: the top-level name first, parts separated by slashes.</param>
public sealed record ContainerUploadEntry(string Name, bool IsFolder, long Size, long ModifiedUnixSeconds)
{
    /// <summary>Which file the plan saw. Opening it later has to find the same one.</summary>
    internal SourceIdentity Identity { get; init; }

    /// <summary>A file that a cloud service keeps and that is not on this PC yet. Windows downloads it when it is read.</summary>
    internal bool OnlineOnly { get; init; }
}

/// <summary>
/// What a walk of the source found, once: the files and folders, how many and how large. The review shows it, and
/// the copy opens each file again against it. The copy never walks the source a second time.
/// </summary>
public sealed class ContainerUploadPlan
{
    internal ContainerUploadPlan(string sourcePath, string topLevelName, bool isFolder, IReadOnlyList<ContainerUploadEntry> entries)
    {
        SourcePath = sourcePath;
        TopLevelName = topLevelName;
        IsFolder = isFolder;
        Entries = entries;
        FileCount = entries.Count(entry => !entry.IsFolder);
        FolderCount = entries.Count - FileCount;
        TotalBytes = entries.Sum(entry => entry.Size);
        OnlineOnlyFiles = entries.Count(entry => !entry.IsFolder && entry.OnlineOnly);
        LongestNameBytes = entries.Count == 0 ? 0 : entries.Max(entry => Encoding.UTF8.GetByteCount(entry.Name));
    }

    /// <summary>The place of the source on this PC: the full path of what the person chose, as the picker gave it. No link and no short name is resolved.</summary>
    public string SourcePath { get; }

    public string TopLevelName { get; }

    public bool IsFolder { get; }

    public IReadOnlyList<ContainerUploadEntry> Entries { get; }

    public int FileCount { get; }

    public int FolderCount { get; }

    public long TotalBytes { get; }

    /// <summary>
    /// How many of the files are only online: a cloud service such as OneDrive keeps them, and Windows downloads each one
    /// while it is read. The review says it, because the copy then takes as long as the downloads.
    /// </summary>
    public int OnlineOnlyFiles { get; }

    /// <summary>The longest name of an entry in UTF-8 bytes. With the folder of the container it has to fit one Linux path.</summary>
    public int LongestNameBytes { get; }

    /// <summary>
    /// Where an entry is on this PC. It is worked out from the source and the name, so that the plan keeps no path for
    /// each of up to 100,000 entries: the top-level name is the source itself, and the rest of the name goes below it.
    /// </summary>
    internal string PathOf(ContainerUploadEntry entry)
    {
        var slash = entry.Name.IndexOf('/');
        return slash < 0 ? SourcePath : Path.Combine(SourcePath, entry.Name[(slash + 1)..].Replace('/', '\\'));
    }
}

/// <summary>What a test does while the walk of a source runs. A hook gets the full path of the name that is being walked.</summary>
/// <param name="AfterChildOpened">After the name was opened and checked, and before its folder is held. Only a handle that anyone may move holds the folder then.</param>
/// <param name="AfterChildClosed">After the handle of the name was closed again. Only the folders that the walk holds are open then.</param>
/// <param name="AfterNameListed">After a name was read from a folder. It gets the full path of the folder, so a test can count how many names the walk read.</param>
internal sealed record WalkHooks(
    Action<string>? AfterChildOpened = null, Action<string>? AfterChildClosed = null, Action<string>? AfterNameListed = null);

/// <summary>
/// Walks the file or folder that a person chose, once. It opens every name without following a link and refuses links
/// and special files, a whole drive, a file on another PC, and PodWin's own session and sandbox storage, also when
/// the chosen folder only holds that storage. A file or folder that a cloud service such as OneDrive keeps is allowed,
/// and the files in it that are only online are counted.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ContainerUploadPlanner
{
    private static readonly UTF8Encoding strictUtf8 = new(false, true);

    public static ContainerUploadPlan Plan(
        string sourcePath, PodWinStorageGuard storage, ContainerUploadLimits? limits = null,
        CancellationToken cancellationToken = default) =>
        Plan(sourcePath, storage, limits, hooks: null, cancellationToken);

    /// <summary>
    /// The walk with hooks for a test. They run while the walk is at the two moments where a folder is not held by
    /// every means: when a name has been opened and checked, before its folder is held, and when the handle of a name has
    /// been closed again. A test changes the folders right there, as a program that writes in the source could.
    /// </summary>
    internal static ContainerUploadPlan Plan(
        string sourcePath, PodWinStorageGuard storage, ContainerUploadLimits? limits, WalkHooks? hooks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var rule = limits ?? new ContainerUploadLimits();
        if (string.IsNullOrWhiteSpace(sourcePath) || !Path.IsPathFullyQualified(sourcePath))
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceMissing);
        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourcePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceMissing);
        }

        var name = Path.GetFileName(full);
        if (name.Length == 0)
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.DriveRoot);
        if (!IsRepresentable(name))
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.NameNotRepresentable);
        if (LocalSources.IsOnAnotherPc(full))
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceNotOnThisPc);
        if (storage.IsInsideOrHolds(full))
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.PodWinStorage);

        using var root = LocalSources.Open(full, forRead: false, out var rootInfo);
        var entries = new List<ContainerUploadEntry>
        {
            new(name, rootInfo.IsFolder, rootInfo.IsFolder ? 0 : rootInfo.Size, rootInfo.ModifiedUnixSeconds)
            {
                Identity = rootInfo.Identity,
                OnlineOnly = rootInfo.OnlineOnly
            }
        };
        if (!rootInfo.IsFolder)
        {
            if (rootInfo.Size > rule.MaxFileBytes)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.FileTooLarge);
            return new ContainerUploadPlan(full, name, false, entries);
        }

        // The folder that is walked is held open, and so is every folder above it, from its check until it has been
        // listed and its children have been opened. A folder that is exchanged meanwhile ends the plan.
        var frames = new Stack<WalkFrame>();
        long nameBytes = strictUtf8.GetByteCount(name);
        try
        {
            frames.Push(WalkFrame.OpenRoot(full, rootInfo.Identity, name, rule.MaxEntries - entries.Count, hooks));
            while (frames.Count > 0)
            {
                var frame = frames.Peek();
                if (!frame.TryNext(out var childName))
                {
                    frames.Pop().Dispose();
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (!IsRepresentable(childName))
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.NameNotRepresentable);
                // The name is as long as it is in the TAR and in the container, and nothing is kept for a longer one.
                var childRelative = frame.Relative + "/" + childName;
                var pathBytes = strictUtf8.GetByteCount(childRelative);
                if (pathBytes > rule.MaxPathBytes)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.NameNotRepresentable);
                // Every name is kept until the copy ends, so their total is limited too, before one more is kept.
                nameBytes += pathBytes;
                if (nameBytes > rule.MaxTotalNameBytes)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.NamesTooLong);
                var child = frame.Pin.ChildPath(childName);
                SourceInfo info;
                using (var handle = LocalSources.Open(child, forRead: false, out info))
                {
                    // The handle says where the child really is. It has to be in the folder that is held.
                    if (!frame.Pin.IsChildPath(NativeFiles.FinalPath(handle), childName))
                        throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
                    if (entries.Count >= rule.MaxEntries)
                        throw new ContainerUploadRefusedException(ContainerUploadRefusal.TooManyEntries);
                    if (!info.IsFolder && info.Size > rule.MaxFileBytes)
                        throw new ContainerUploadRefusedException(ContainerUploadRefusal.FileTooLarge);

                    entries.Add(new ContainerUploadEntry(
                        childRelative, info.IsFolder, info.IsFolder ? 0 : info.Size, info.ModifiedUnixSeconds)
                    {
                        Identity = info.Identity,
                        OnlineOnly = info.OnlineOnly
                    });
                    hooks?.AfterChildOpened?.Invoke(child);
                    if (info.IsFolder)
                    {
                        frames.Push(WalkFrame.OpenChild(
                            frame.Pin, childName, info.Identity, childRelative, rule.MaxEntries - entries.Count, hooks));
                    }
                }
                hooks?.AfterChildClosed?.Invoke(child);
            }
        }
        catch (PinnedFolderException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceUnreadable);
        }
        finally
        {
            while (frames.TryPop(out var open))
                open.Dispose();
        }
        return new ContainerUploadPlan(full, name, true, entries);
    }

    // A folder of the walk: held open, with the names that it has, in the order that they are visited.
    private sealed class WalkFrame : IDisposable
    {
        private readonly string[] names;
        private int next;

        private WalkFrame(PinnedFolder pin, string relative, int budget, WalkHooks? hooks)
        {
            Pin = pin;
            Relative = relative;
            names = Children(pin, budget, hooks);
        }

        public PinnedFolder Pin { get; }

        public string Relative { get; }

        public static WalkFrame OpenRoot(string path, SourceIdentity expected, string relative, int budget, WalkHooks? hooks)
        {
            var pin = PinnedFolder.OpenOwn(path);
            if (!pin.Identity.SameFileAs(expected))
            {
                pin.Dispose();
                throw new PinnedFolderException(PinProblem.Changed);
            }
            return Frame(pin, relative, budget, hooks);
        }

        public static WalkFrame OpenChild(
            PinnedFolder parent, string name, SourceIdentity expected, string relative, int budget, WalkHooks? hooks) =>
            Frame(parent.OpenChild(name, expected), relative, budget, hooks);

        public bool TryNext(out string name)
        {
            if (next < names.Length)
            {
                name = names[next++];
                return true;
            }
            name = "";
            return false;
        }

        public void Dispose() => Pin.Dispose();

        private static WalkFrame Frame(PinnedFolder pin, string relative, int budget, WalkHooks? hooks)
        {
            try
            {
                return new WalkFrame(pin, relative, budget, hooks);
            }
            catch
            {
                pin.Dispose();
                throw;
            }
        }

        // The names are read one by one, and the budget is the number of entries that the copy may still have. A folder
        // that alone has more items than that ends the plan before the rest of its names are read, so that a folder
        // with millions of items costs no more than one with 100,000.
        private static string[] Children(PinnedFolder pin, int budget, WalkHooks? hooks)
        {
            var children = new List<string>();
            var folder = NativeFiles.ToDisplayPath(pin.FinalPath);
            foreach (var name in pin.ListNames())
            {
                hooks?.AfterNameListed?.Invoke(folder);
                if (children.Count >= budget)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.TooManyEntries);
                children.Add(name);
            }
            children.Sort(StringComparer.Ordinal);
            return [.. children];
        }
    }

    // A name with a lone surrogate is a legal Windows name that has no UTF-8 form, so it can't be written to a TAR.
    private static bool IsRepresentable(string name)
    {
        try
        {
            _ = strictUtf8.GetByteCount(name);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
