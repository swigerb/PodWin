using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace PodWin.Core.ContainerCopy;

/// <summary>How the removal of a staging folder ended.</summary>
/// <param name="Path">Where the folder is, when it could not be removed.</param>
public sealed record ContainerCopyCleanup(bool Succeeded, string? Path = null)
{
    public static ContainerCopyCleanup Done { get; } = new(true);
}

/// <summary>
/// A new folder inside the chosen folder, where a copy from a container is written first. Nothing reaches its final
/// place until the whole stream has been read and checked, and the last step is a rename on the same drive.
/// Only the current user and the system can open it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class StagingFolder
{
    internal const string NamePrefix = ".podwin-copy-";
    private static readonly TimeSpan[] retryDelays =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    private StagingFolder(string path) => Path = path;

    public string Path { get; }

    /// <summary>
    /// Creates the folder with its private access list in one step, so that it is never open to anyone else, not even
    /// for a moment. A name that exists is never reused.
    /// </summary>
    public static StagingFolder Create(string parentFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentFolder);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("The current user could not be identified.");
        var descriptor = PrivateSecurity(user).GetSecurityDescriptorBinaryForm();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var path = System.IO.Path.Combine(
                parentFolder, NamePrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
            if (TryCreate(path, descriptor))
                return new StagingFolder(path);
        }
        throw new IOException("A new staging folder could not be created.");
    }

    /// <summary>Removes the folder in every outcome. A file that something else holds is given a moment, then reported.</summary>
    public async Task<ContainerCopyCleanup> DeleteAsync(Action<string> deleteFolder)
    {
        ArgumentNullException.ThrowIfNull(deleteFolder);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (Directory.Exists(Path))
                    deleteFolder(Path);
                if (!Directory.Exists(Path))
                    return ContainerCopyCleanup.Done;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            if (attempt >= retryDelays.Length)
                return new ContainerCopyCleanup(false, Path);
            await Task.Delay(retryDelays[attempt]).ConfigureAwait(false);
        }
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

    private static bool TryCreate(string path, byte[] descriptor)
    {
        var handle = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = handle.AddrOfPinnedObject()
            };
            if (CreateDirectoryW(ToExtendedPath(path), ref attributes))
                return true;
            var error = Marshal.GetLastWin32Error();
            // The name exists: try another one. Never use a folder that was already there.
            if (error == 183)
                return false;
            if (error == 5)
                throw new UnauthorizedAccessException("The staging folder could not be created.", new Win32Exception(error));
            throw new IOException("The staging folder could not be created.", Marshal.GetHRForLastWin32Error());
        }
        finally
        {
            handle.Free();
        }
    }

    internal static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool InheritHandle;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, ref SecurityAttributes attributes);
}

/// <summary>Windows treats a file with this stream as one that came from outside, so that it warns before it opens it.</summary>
[SupportedOSPlatform("windows")]
internal static class MarkOfTheWeb
{
    private static readonly byte[] content = "[ZoneTransfer]\r\nZoneId=3\r\n"u8.ToArray();

    /// <summary>False when the drive can't hold the mark, for example a FAT drive. The file is still copied.</summary>
    public static bool TryApply(string filePath)
    {
        try
        {
            using var stream = new FileStream(
                StagingFolder.ToExtendedPath(filePath) + ":Zone.Identifier",
                FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(content);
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
