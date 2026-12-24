using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>How the removal of a staging folder ended.</summary>
/// <param name="Path">Where the folder is, when it could not be removed or when Windows did not confirm that it is gone.</param>
public sealed record ContainerCopyCleanup(bool Succeeded, string? Path = null)
{
    public static ContainerCopyCleanup Done { get; } = new(true);
}

/// <summary>
/// A new folder inside the chosen folder, where a copy from a container is written first. Nothing reaches its final
/// place until the whole stream has been read and checked, and the last step is a rename on the same drive.
/// Only the current user and the system can open it. PodWin holds it open from its creation until it is removed, so
/// that nothing can exchange it while the copy runs.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class StagingFolder : IDisposable
{
    internal const string NamePrefix = ".podwin-copy-";

    /// <summary>The waits between tries when something else holds an item for a moment: the cleanup and the final move use the same ones.</summary>
    internal static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    private readonly PinnedFolder parent;
    private readonly string name;
    private PinnedFolder? pin;

    private StagingFolder(PinnedFolder parent, PinnedFolder pin, string name, string path)
    {
        this.parent = parent;
        this.pin = pin;
        this.name = name;
        Identity = pin.Identity;
        Path = path;
    }

    /// <summary>Where the folder is, as a person reads it: the folder that they chose and the name of this one.</summary>
    public string Path { get; }

    public SourceIdentity Identity { get; }

    /// <summary>The open folder. It is there until the folder is removed.</summary>
    public PinnedFolder Pin => pin ?? throw new ObjectDisposedException(nameof(StagingFolder));

    /// <summary>
    /// Creates the folder with its private access list in one step, so that it is never open to anyone else, not even
    /// for a moment, and holds it open. A name that exists is never reused.
    /// </summary>
    /// <param name="parent">The chosen folder, held open.</param>
    /// <param name="parentText">The chosen folder as the person wrote it, for the places that PodWin names.</param>
    public static StagingFolder Create(PinnedFolder parent, string parentText)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(parentText);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("The current user could not be identified.");
        var descriptor = PrivateSecurity(user).GetSecurityDescriptorBinaryForm();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var name = NamePrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
            var folder = parent.CreateChild(name, descriptor, NativeFiles.DeleteAccess);
            if (folder is not null)
                return new StagingFolder(parent, folder, name, System.IO.Path.Combine(parentText, name));
        }
        throw new IOException("A new staging folder could not be created.");
    }

    /// <summary>
    /// Removes the folder in every outcome, by its handle. A file that something else holds is given a moment, then
    /// reported. It says that the folder is gone only when Windows says that nothing has its name any more and the folder
    /// around it still answers. Every other answer is reported with the place of the folder.
    /// </summary>
    public async Task<ContainerCopyCleanup> RemoveAsync(ContainerCopyDisk disk)
    {
        ArgumentNullException.ThrowIfNull(disk);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                disk.BeforeRemoveFolder(Path);
                if (TryRemove(disk))
                    return ContainerCopyCleanup.Done;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PinnedFolderException)
            {
            }

            if (attempt >= RetryDelays.Length)
                return new ContainerCopyCleanup(false, Path);
            await Task.Delay(RetryDelays[attempt]).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        pin?.Dispose();
        pin = null;
    }

    private bool TryRemove(ContainerCopyDisk disk)
    {
        if (pin is null)
        {
            try
            {
                // An earlier attempt let go of the folder. It is the same folder, or it is not touched.
                pin = parent.OpenChild(name, Identity, NativeFiles.DeleteAccess);
            }
            catch (PinnedFolderException exception) when (exception.Problem == PinProblem.Missing)
            {
            }
        }

        if (pin is not null)
        {
            FolderRemoval.RemoveContents(pin);
            NativeFiles.MarkForDeletion(pin.Handle);
            // The folder goes when its last handle closes.
            pin.Dispose();
            pin = null;
        }

        return disk.ProbeFolder(parent.ChildPath(name)) == FolderPresence.Gone && parent.IsReachable();
    }

    private static DirectorySecurity PrivateSecurity(SecurityIdentifier user)
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        foreach (var identity in new[] { user, system })
        {
            security.AddAccessRule(new FileSystemAccessRule(
                identity,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
        return security;
    }
}

/// <summary>
/// Removes everything inside a folder that PodWin holds, by handle. Every item is opened itself and never through a
/// link. A link is deleted as a link and never entered. What goes is the item that is named, at the place where
/// Windows says it is.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class FolderRemoval
{
    /// <summary>Deletes what it can and then throws the first problem, so that a retry only has what is left.</summary>
    public static void RemoveContents(PinnedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        Exception? failure = null;
        foreach (var name in folder.ListNames().ToArray())
        {
            try
            {
                RemoveItem(folder, name);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PinnedFolderException)
            {
                failure ??= exception;
            }
        }

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void RemoveItem(PinnedFolder parent, string name)
    {
        var path = parent.ChildPath(name);
        FileFacts facts;
        using (var look = NativeFiles.OpenOrThrow(
            path, NativeFiles.FileReadAttributes, NativeFiles.ShareAll, NativeFiles.OpenExisting,
            NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint))
            facts = NativeFiles.Query(look);

        if (facts.IsDirectory && !facts.IsLink)
        {
            using var child = parent.OpenChild(name, null, NativeFiles.DeleteAccess | NativeFiles.FileWriteAttributes);
            RemoveContents(child);
            NativeFiles.MarkForDeletion(child.Handle);
            return;
        }

        // A file, or a link of any kind. The item itself is deleted. A link is not followed.
        using var item = NativeFiles.OpenOrThrow(
            path, NativeFiles.DeleteAccess | NativeFiles.FileReadAttributes | NativeFiles.FileWriteAttributes, NativeFiles.ShareAll,
            NativeFiles.OpenExisting, NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint);
        var now = NativeFiles.Query(item);
        if (now.IsDirectory && !now.IsLink || !parent.IsChildPath(NativeFiles.FinalPath(item), name))
            throw new PinnedFolderException(PinProblem.Changed);
        NativeFiles.MarkForDeletion(item);
    }
}

/// <summary>Windows treats a file with this stream as one that came from outside, so that it warns before it opens it.</summary>
[SupportedOSPlatform("windows")]
internal static class MarkOfTheWeb
{
    private static readonly byte[] content = "[ZoneTransfer]\r\nZoneId=3\r\n"u8.ToArray();

    /// <summary>
    /// Writes the mark into a file that PodWin created and holds open, so that nothing else can have replaced it. The
    /// stream is checked to belong to that file. False when it could not be written, so that PodWin can try again.
    /// </summary>
    /// <param name="file">The new file, open.</param>
    /// <param name="filePath">The full place of that file.</param>
    public static bool TryApply(SafeFileHandle file, string filePath)
    {
        try
        {
            using var stream = NativeFiles.Open(
                filePath + ":Zone.Identifier", NativeFiles.GenericWrite, NativeFiles.ShareAll, NativeFiles.CreateAlways, 0, out var error);
            if (error != 0 || !NativeFiles.Query(stream).Identity.SameFileAs(NativeFiles.Query(file).Identity))
                return false;
            RandomAccess.Write(stream, content, 0);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>
/// A moved item keeps the private access list of the staging folder. Resetting it makes the item inherit from the
/// folder it landed in, like any new file there.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class InheritedAccess
{
    /// <summary>False when the drive has no access lists, for example a FAT drive, or the reset failed.</summary>
    public static bool TryRestore(string path, bool isFolder)
    {
        try
        {
            if (isFolder)
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(false, false);
                new DirectoryInfo(path).SetAccessControl(security);
            }
            else
            {
                var security = new FileSecurity();
                security.SetAccessRuleProtection(false, false);
                new FileInfo(path).SetAccessControl(security);
            }
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }
}
