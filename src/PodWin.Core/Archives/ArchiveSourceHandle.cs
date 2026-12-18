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
    private const int errorFileNotFound = 2;
    private const int errorPathNotFound = 3;
    private const int errorAccessDenied = 5;
    private const int errorSharingViolation = 32;
    private const int errorLockViolation = 33;

    private ArchiveSourceHandle(SafeFileHandle? handle, ArchiveStageFailure failure)
    {
        Handle = handle;
        Failure = failure;
    }

    public SafeFileHandle? Handle { get; }
    public ArchiveStageFailure Failure { get; }

    public static ArchiveSourceHandle Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new(null, ArchiveStageFailure.InvalidPath);

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(null, ArchiveStageFailure.InvalidPath);
        }

        string? root = Path.GetPathRoot(fullPath);
        if (root is null)
            return new(null, ArchiveStageFailure.InvalidPath);
        if (GetDriveTypeW(root) == driveRemote)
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
        if (!GetFileInformationByHandleEx(
                handle,
                fileAttributeTagInfo,
                out var information,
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

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDriveTypeW(string root);
}
