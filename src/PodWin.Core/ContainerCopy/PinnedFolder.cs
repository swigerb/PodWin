using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>What was wrong with a folder that PodWin had pinned or expected to find again.</summary>
internal enum PinProblem
{
    /// <summary>The name is not there any more.</summary>
    Missing,

    /// <summary>The name is there, but it is a file or something else, not a folder.</summary>
    NotAFolder,

    /// <summary>The name is a link: a symbolic link, a junction, a mount point or something that a filter driver handles.</summary>
    IsLink,

    /// <summary>The folder is not the one that PodWin saw before, or it is not where it was.</summary>
    Changed,

    /// <summary>A file that PodWin wanted to create is there already, for example because Windows gave another file a short name that matches.</summary>
    Exists
}

/// <summary>
/// A folder or file that was exchanged, or was never what PodWin expected. The reason is fixed, and no name is in it.
/// </summary>
internal sealed class PinnedFolderException(PinProblem problem) : Exception(problem.ToString())
{
    public PinProblem Problem { get; } = problem;
}

/// <summary>
/// A folder that PodWin holds open for as long as it works inside it, so that nothing can rename it, delete it or put
/// another folder in its place meanwhile. The folder is opened itself, never through a link, and checked: it is a
/// folder, it is not a link, and Windows says where it really is. Everything below it is opened by the real place of
/// the folder and the name, and checked the same way: the item has to be what it should be and has to be at exactly
/// that place. A name that leads anywhere else ends the copy.
/// </summary>
/// <remarks>
/// A folder that is held open can't be renamed or deleted, and neither can the folders above it. What a held folder
/// does not stop is another handle that changes an empty folder into a link in place. So a folder is asked again what
/// it is before something is created in it, and every file that is created in it is checked for its real place
/// afterwards.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class PinnedFolder : IDisposable
{
    private const uint pinAccess = NativeFiles.FileListDirectory | NativeFiles.FileReadAttributes;
    private const uint pinShare = NativeFiles.ShareRead | NativeFiles.ShareWrite;
    private const uint ownFlags = NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint;

    private PinnedFolder(SafeFileHandle handle, string finalPath, SourceIdentity identity)
    {
        Handle = handle;
        FinalPath = finalPath;
        Identity = identity;
    }

    /// <summary>The folder as an open handle. It lives until the folder is disposed.</summary>
    public SafeFileHandle Handle { get; }

    /// <summary>Where Windows says the folder is, in the long form that starts with <c>\\?\</c>. No short names, no links.</summary>
    public string FinalPath { get; }

    public SourceIdentity Identity { get; }

    /// <summary>True when the drive of this folder keeps an access list for each file. A FAT or exFAT drive does not.</summary>
    public bool SupportsAccessLists => NativeFiles.SupportsAccessLists(Handle);

    /// <summary>True when the drive of this folder keeps named streams, which the mark of the web needs. A FAT or exFAT drive does not.</summary>
    public bool SupportsNamedStreams => NativeFiles.SupportsNamedStreams(Handle);

    /// <summary>
    /// Pins the folder that a person chose. A link in the path leads to the folder that Windows resolves it to, and that
    /// folder is the one that is pinned. A folder of a cloud service is a normal folder. A file is not a folder.
    /// </summary>
    public static PinnedFolder OpenResolved(string path) =>
        Pin(path, NativeFiles.FlagBackupSemantics, 0, expectedPath: null, expected: null);

    /// <summary>
    /// Pins a folder by its own name. A link is refused, whatever it points at, and so is a file. A link in the path
    /// above it does not matter: Windows says where the folder really is.
    /// </summary>
    public static PinnedFolder OpenOwn(string path) => Pin(path, ownFlags, 0, expectedPath: null, expected: null);

    /// <summary>The full path of an item of this folder. A name that could lead anywhere else is refused.</summary>
    public string ChildPath(string name)
    {
        if (!IsPlainName(name))
            throw new ArgumentException("A name can't contain a path.", nameof(name));
        return FinalPath.TrimEnd('\\') + "\\" + name;
    }

    /// <summary>True when <paramref name="finalPath"/>, as Windows reports it, is exactly the item of this folder with this name.</summary>
    public bool IsChildPath(string finalPath, string name) =>
        string.Equals(finalPath, ChildPath(name), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Asks the folder again what it is. It has to be a folder, not a link, in the place where it was, and it has to
    /// be the folder that was pinned. This is how an in-place change of an empty folder into a link shows.
    /// </summary>
    public void EnsureUnchanged()
    {
        var facts = NativeFiles.Query(Handle);
        if (!facts.IsDirectory || facts.IsLink || !facts.Identity.SameFileAs(Identity) ||
            !string.Equals(NativeFiles.FinalPath(Handle), FinalPath, StringComparison.OrdinalIgnoreCase))
            throw new PinnedFolderException(PinProblem.Changed);
    }

    /// <summary>True when the folder still answers. A folder on a network drive that was lost does not, and neither does one that was let go.</summary>
    public bool IsReachable()
    {
        try
        {
            _ = NativeFiles.Query(Handle);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Pins a folder of this folder. A link, a file, a name that is not there, a folder that is not the one that PodWin
    /// recorded, or a folder that Windows puts somewhere else is refused. <paramref name="extraAccess"/> adds rights, for
    /// example to delete the folder or to rename it through its handle.
    /// </summary>
    public PinnedFolder OpenChild(string name, SourceIdentity? expected = null, uint extraAccess = 0)
    {
        var path = ChildPath(name);
        return Pin(path, ownFlags, extraAccess, path, expected);
    }

    /// <summary>
    /// Creates a folder in this folder and pins it. Null when the name exists, whatever it is. The new folder is opened
    /// with the right to delete it and is checked like any other. A folder that Windows put somewhere else, because a link
    /// took the place of this folder at that moment, is deleted again and refused, so that it never stays where the link
    /// leads.
    /// </summary>
    public PinnedFolder? CreateChild(string name, byte[]? descriptor = null, uint extraAccess = 0)
    {
        var path = ChildPath(name);
        EnsureUnchanged();
        BeforeCreate?.Invoke();
        return NativeFiles.TryCreateFolder(path, descriptor)
            ? Pin(path, ownFlags, extraAccess | NativeFiles.DeleteAccess, path, null, deleteIfRefused: true)
            : null;
    }

    /// <summary>
    /// For a test: runs after the folder was checked and right before something is created in it. That is the moment at
    /// which an empty folder can still be changed into a link where it stands, as a program that writes there could.
    /// </summary>
    internal Action? BeforeCreate { get; set; }

    /// <summary>
    /// Creates a file in this folder, which must not exist, and returns it open for writing and for deleting, shared with
    /// nobody. Windows is asked where the new file is, and a file anywhere but in this folder is deleted again and
    /// refused. Without that, a folder that became a link would send the file somewhere else.
    /// </summary>
    public SafeFileHandle CreateFile(string name)
    {
        var path = ChildPath(name);
        EnsureUnchanged();
        BeforeCreate?.Invoke();
        var handle = NativeFiles.Open(
            path, NativeFiles.GenericWrite | NativeFiles.DeleteAccess | NativeFiles.FileReadAttributes, NativeFiles.ShareNone,
            NativeFiles.CreateNew, NativeFiles.FlagOpenReparsePoint | NativeFiles.FlagOverlapped, out var error);
        if (error != 0)
        {
            handle.Dispose();
            // Windows answers "access denied" when the name is a folder. Anything that has the name counts as taken.
            if (error is NativeFiles.ErrorFileExists or NativeFiles.ErrorAlreadyExists ||
                error == NativeFiles.ErrorAccessDenied && NativeFiles.Probe(path) == FolderPresence.Present)
                throw new PinnedFolderException(PinProblem.Exists);
            throw NativeFiles.ToException(error, "A file could not be created.");
        }

        try
        {
            var facts = NativeFiles.Query(handle);
            if (facts.IsDirectory || facts.IsReparsePoint || !IsChildPath(NativeFiles.FinalPath(handle), name))
            {
                NativeFiles.MarkForDeletion(handle);
                throw new PinnedFolderException(PinProblem.Changed);
            }
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>The names of the items in this folder, one by one. Only a folder that is still the same one is listed.</summary>
    public IEnumerable<string> ListNames()
    {
        EnsureUnchanged();
        foreach (var entry in Directory.EnumerateFileSystemEntries(FinalPath))
            yield return Path.GetFileName(entry);
    }

    public void Dispose() => Handle.Dispose();

    /// <summary>A name is plain when it is one part of a path: not empty, not . or .., and without a separator or a colon.</summary>
    internal static bool IsPlainName(string name) =>
        name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['\\', '/', ':', '\0']) < 0;

    private static PinnedFolder Pin(
        string path, uint flags, uint extraAccess, string? expectedPath, SourceIdentity? expected, bool deleteIfRefused = false)
    {
        var handle = NativeFiles.Open(path, pinAccess | extraAccess, pinShare, NativeFiles.OpenExisting, flags, out var error);
        if (error != 0)
        {
            handle.Dispose();
            if (error is NativeFiles.ErrorFileNotFound or NativeFiles.ErrorPathNotFound)
                throw new PinnedFolderException(PinProblem.Missing);
            throw NativeFiles.ToException(error, "A folder could not be opened.");
        }

        try
        {
            var facts = NativeFiles.Query(handle);
            if (!facts.IsDirectory)
                throw new PinnedFolderException(PinProblem.NotAFolder);
            if (facts.IsLink)
                throw new PinnedFolderException(PinProblem.IsLink);
            var final = NativeFiles.FinalPath(handle);
            if (expectedPath is not null && !string.Equals(final, expectedPath, StringComparison.OrdinalIgnoreCase) ||
                expected is { } identity && !identity.SameFileAs(facts.Identity))
                throw new PinnedFolderException(PinProblem.Changed);
            return new PinnedFolder(handle, final, facts.Identity);
        }
        catch
        {
            if (deleteIfRefused)
                TryMarkForDeletion(handle);
            handle.Dispose();
            throw;
        }
    }

    // The caller made this folder a moment ago and refuses it. It goes when the handle closes, and nothing is left behind
    // where it landed. A folder that can't be deleted stays, and the refusal still ends the copy.
    private static void TryMarkForDeletion(SafeFileHandle handle)
    {
        try
        {
            NativeFiles.MarkForDeletion(handle);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
