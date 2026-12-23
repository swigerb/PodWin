using System.Runtime.Versioning;
using System.Text;

namespace PodWin.Core.ContainerCopy;

public sealed record ContainerUploadLimits
{
    public const long DefaultMaxFileBytes = 8_589_934_591;

    public int MaxEntries { get; init; } = ContainerCopyLimits.DefaultMaxEntries;

    /// <summary>The largest file whose size fits the 11 octal digits of a TAR header.</summary>
    public long MaxFileBytes { get; init; } = DefaultMaxFileBytes;
}

/// <summary>One file or folder of a copy into a container.</summary>
/// <param name="Name">The path in the TAR: the top-level name first, parts separated by slashes.</param>
public sealed record ContainerUploadEntry(string Name, bool IsFolder, long Size, long ModifiedUnixSeconds)
{
    internal string FullPath { get; init; } = "";

    /// <summary>Which file the plan saw. Opening it later has to find the same one.</summary>
    internal SourceIdentity Identity { get; init; }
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
    }

    /// <summary>The real place of the source on this PC.</summary>
    public string SourcePath { get; }

    public string TopLevelName { get; }

    public bool IsFolder { get; }

    public IReadOnlyList<ContainerUploadEntry> Entries { get; }

    public int FileCount { get; }

    public int FolderCount { get; }

    public long TotalBytes { get; }
}

/// <summary>
/// Walks the file or folder that a person chose, once. It opens every name without following a link and refuses links
/// and special files, a whole drive, a file on another PC, and PodWin's own session and sandbox storage, also when
/// the chosen folder only holds that storage.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ContainerUploadPlanner
{
    private static readonly UTF8Encoding strictUtf8 = new(false, true);

    public static ContainerUploadPlan Plan(
        string sourcePath, PodWinStorageGuard storage, ContainerUploadLimits? limits = null,
        CancellationToken cancellationToken = default)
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
                FullPath = full,
                Identity = rootInfo.Identity
            }
        };
        if (!rootInfo.IsFolder)
        {
            if (rootInfo.Size > rule.MaxFileBytes)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.FileTooLarge);
            return new ContainerUploadPlan(full, name, false, entries);
        }

        var pending = new Stack<(string Path, string Name)>();
        pending.Push((full, name));
        while (pending.Count > 0)
        {
            var (folder, relative) = pending.Pop();
            foreach (var child in Children(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var childName = Path.GetFileName(child);
                if (!IsRepresentable(childName))
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.NameNotRepresentable);
                using var handle = LocalSources.Open(child, forRead: false, out var info);
                if (entries.Count >= rule.MaxEntries)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.TooManyEntries);
                if (!info.IsFolder && info.Size > rule.MaxFileBytes)
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.FileTooLarge);

                var childRelative = relative + "/" + childName;
                entries.Add(new ContainerUploadEntry(
                    childRelative, info.IsFolder, info.IsFolder ? 0 : info.Size, info.ModifiedUnixSeconds)
                {
                    FullPath = child,
                    Identity = info.Identity
                });
                if (info.IsFolder)
                    pending.Push((child, childRelative));
            }
        }
        return new ContainerUploadPlan(full, name, true, entries);
    }

    private static string[] Children(string folder)
    {
        try
        {
            var children = Directory.GetFileSystemEntries(folder);
            Array.Sort(children, StringComparer.Ordinal);
            return children;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceUnreadable);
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
