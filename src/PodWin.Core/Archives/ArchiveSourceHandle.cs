using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.Archives;

[SupportedOSPlatform("windows")]
internal sealed class ArchiveSourceHandle : IDisposable
{
    private const uint genericRead = 0x80000000;
    private const uint fileFlagBackupSemantics = 0x02000000;
    private const uint fileFlagOpenReparsePoint = 0x00200000;
    private const uint fileAttributeDirectory = 0x00000010;
    private const uint fileAttributeReparsePoint = 0x00000400;
    private const uint fileTypeDisk = 1;
    private const uint driveRemote = 4;
    private const int fileAttributeTagInfo = 9;
    private const int fileRemoteProtocolInfo = 13;
    private const int errorInvalidFunction = 1;
    private const int errorFileNotFound = 2;
    private const int errorPathNotFound = 3;
    private const int errorAccessDenied = 5;
    private const int errorSharingViolation = 32;
    private const int errorLockViolation = 33;
    private const int errorNotSupported = 50;
    private const int errorInvalidParameter = 87;

    private ArchiveSourceHandle(SafeFileHandle? handle, ArchiveStageFailure failure)
    {
        Handle = handle;
        Failure = failure;
        PinnedSource = handle is null ? null : new(handle);
    }

    public SafeFileHandle? Handle { get; }
    public ArchiveStageFailure Failure { get; }
    public PinnedArchiveSource? PinnedSource { get; }

    public static ArchiveSourceHandle Open(string path) =>
        Open(path, GetDriveTypeW, ProbeRemoteFile);

    internal static ArchiveSourceHandle Open(
        string path,
        Func<string, uint> getDriveType,
        Func<SafeFileHandle, RemoteFileProbe> probeRemoteFile)
    {
        ArgumentNullException.ThrowIfNull(getDriveType);
        ArgumentNullException.ThrowIfNull(probeRemoteFile);

        if (string.IsNullOrWhiteSpace(path))
            return new(null, ArchiveStageFailure.InvalidPath);

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(null, ArchiveStageFailure.InvalidPath);
        }

        string? root = NormalizeDriveRoot(fullPath);
        if (root is null)
            return new(null, ArchiveStageFailure.InvalidPath);
        if (getDriveType(root) == driveRemote)
            return new(null, ArchiveStageFailure.NotDisk);

        var handle = CreateFileW(
            ToExtendedPath(fullPath),
            genericRead,
            FileShare.Read,
            IntPtr.Zero,
            FileMode.Open,
            fileFlagBackupSemantics | fileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var failure = ClassifyOpenFailure(Marshal.GetLastWin32Error());
            handle.Dispose();
            return new(null, failure);
        }

        if (GetFileType(handle) != fileTypeDisk)
        {
            handle.Dispose();
            return new(null, ArchiveStageFailure.NotDisk);
        }
        var remoteProbe = probeRemoteFile(handle);
        if (remoteProbe != RemoteFileProbe.Local)
        {
            handle.Dispose();
            return new(null, remoteProbe == RemoteFileProbe.Remote
                ? ArchiveStageFailure.NotDisk
                : ArchiveStageFailure.Failed);
        }
        if (!GetFileInformationByHandleEx(
                handle,
                fileAttributeTagInfo,
                out FileAttributeTagInfo information,
                Marshal.SizeOf<FileAttributeTagInfo>()))
        {
            handle.Dispose();
            return new(null, ArchiveStageFailure.Failed);
        }
        if ((information.FileAttributes & fileAttributeReparsePoint) != 0)
        {
            handle.Dispose();
            return new(null, ArchiveStageFailure.ReparsePoint);
        }
        if ((information.FileAttributes & fileAttributeDirectory) != 0)
        {
            handle.Dispose();
            return new(null, ArchiveStageFailure.NotFile);
        }

        return new(handle, ArchiveStageFailure.None);
    }

    public void Dispose() => Handle?.Dispose();

    internal static string? NormalizeDriveRoot(string path)
    {
        string? root = Path.GetPathRoot(path);
        return root is null || Path.EndsInDirectorySeparator(root)
            ? root
            : root + Path.DirectorySeparatorChar;
    }

    private static RemoteFileProbe ProbeRemoteFile(SafeFileHandle handle)
    {
        if (GetFileInformationByHandleEx(
                handle,
                fileRemoteProtocolInfo,
                out FileRemoteProtocolInfo _,
                Marshal.SizeOf<FileRemoteProtocolInfo>()))
        {
            return RemoteFileProbe.Remote;
        }

        return Marshal.GetLastWin32Error() is
            errorInvalidFunction or errorNotSupported or errorInvalidParameter
            ? RemoteFileProbe.Local
            : RemoteFileProbe.Failed;
    }

    private static ArchiveStageFailure ClassifyOpenFailure(int error) => error switch
    {
        errorFileNotFound or errorPathNotFound => ArchiveStageFailure.Missing,
        errorAccessDenied => ArchiveStageFailure.AccessDenied,
        errorSharingViolation or errorLockViolation => ArchiveStageFailure.SharingViolation,
        _ => ArchiveStageFailure.Failed
    };

    private static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + path[2..]
            : @"\\?\" + path;
    }

    internal enum RemoteFileProbe
    {
        Local,
        Remote,
        Failed
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileRemoteProtocolInfo
    {
        public ushort StructureVersion;
        public ushort StructureSize;
        public uint Protocol;
        public ushort ProtocolMajorVersion;
        public ushort ProtocolMinorVersion;
        public ushort ProtocolRevision;
        public ushort Reserved;
        public uint Flags;
        public uint ProtocolSpecific0;
        public uint ProtocolSpecific1;
        public uint ProtocolSpecific2;
        public uint ProtocolSpecific3;
        public uint ProtocolSpecific4;
        public uint ProtocolSpecific5;
        public uint ProtocolSpecific6;
        public uint ProtocolSpecific7;
        public uint ProtocolSpecific8;
        public uint ProtocolSpecific9;
        public uint ProtocolSpecific10;
        public uint ProtocolSpecific11;
        public uint ProtocolSpecific12;
        public uint ProtocolSpecific13;
        public uint ProtocolSpecific14;
        public uint ProtocolSpecific15;
        public uint ProtocolSpecific16;
        public uint ProtocolSpecific17;
        public uint ProtocolSpecific18;
        public uint ProtocolSpecific19;
        public uint ProtocolSpecific20;
        public uint ProtocolSpecific21;
        public uint ProtocolSpecific22;
        public uint ProtocolSpecific23;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path,
        uint access,
        FileShare share,
        IntPtr security,
        FileMode disposition,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle,
        int informationClass,
        out FileAttributeTagInfo information,
        int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle,
        int informationClass,
        out FileRemoteProtocolInfo information,
        int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDriveTypeW(string root);
}

/// <summary>
/// Provides non-owning read access to a validated, already-open archive source.
/// </summary>
/// <remarks>
/// This object borrows the underlying handle from <see cref="ArchiveSourceHandle"/>.
/// The handle owner must keep it alive until staging completes and must dispose it.
/// Disposing a stream returned by <see cref="OpenReadStream"/> does not close the
/// underlying handle.
/// </remarks>
public sealed class PinnedArchiveSource
{
    private const uint duplicateSameAccess = 2;

    private readonly SafeFileHandle handle;

    internal PinnedArchiveSource(SafeFileHandle handle)
    {
        this.handle = handle;
    }

    /// <summary>
    /// Opens a read-only borrowed stream over the pinned source.
    /// </summary>
    public Stream OpenReadStream()
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);

        IntPtr process = GetCurrentProcess();
        if (!DuplicateHandle(
                process,
                handle,
                process,
                out SafeFileHandle duplicate,
                0,
                false,
                duplicateSameAccess))
        {
            throw new IOException(
                "Could not create a read stream for the pinned archive source.",
                Marshal.GetHRForLastWin32Error());
        }

        try
        {
            return new FileStream(duplicate, FileAccess.Read, 81_920, isAsync: false);
        }
        catch
        {
            duplicate.Dispose();
            throw;
        }
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess,
        SafeFileHandle sourceHandle,
        IntPtr targetProcess,
        out SafeFileHandle targetHandle,
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint options);
}
