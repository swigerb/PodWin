using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>Which file a path names: the drive and the file's own number on it. Two names for one file share it.</summary>
internal readonly record struct SourceIdentity(ulong Volume, ulong FileIdLow, ulong FileIdHigh)
{
    /// <summary>False when the file system gives no file number, as some network shares don't. Such a number says nothing.</summary>
    public bool IsKnown => FileIdLow != 0 || FileIdHigh != 0;

    /// <summary>True when both name the same file, or when one of them can't say which file it is.</summary>
    public bool SameFileAs(SourceIdentity other) => !IsKnown || !other.IsKnown || this == other;
}

internal sealed record SourceInfo(bool IsFolder, long Size, long ModifiedUnixSeconds, SourceIdentity Identity);

/// <summary>
/// Opens something on this PC for a copy into a container. It opens the name itself and never follows a link, then asks
/// the open handle what it is, so that what is checked is what is read. A link, a device or a file on another PC is
/// refused with a fixed reason.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LocalSources
{
    private const uint genericRead = 0x80000000;
    private const uint fileReadAttributes = 0x80;
    private const uint fileFlagBackupSemantics = 0x02000000;
    private const uint fileFlagOpenReparsePoint = 0x00200000;
    private const uint fileFlagSequentialScan = 0x08000000;
    private const uint fileAttributeDirectory = 0x10;
    private const uint fileAttributeDevice = 0x40;
    private const uint fileAttributeReparsePoint = 0x400;
    private const uint fileTypeDisk = 1;
    private const uint driveRemote = 4;
    private const int fileIdInfo = 18;
    private const long windowsToUnixSeconds = 11_644_473_600;

    /// <summary>
    /// Opens a file for reading, so that nobody can write to it while it is read, or a folder or file only to ask about it.
    /// </summary>
    public static SafeFileHandle Open(string path, bool forRead, out SourceInfo info)
    {
        var flags = fileFlagBackupSemantics | fileFlagOpenReparsePoint | (forRead ? fileFlagSequentialScan : 0);
        var handle = CreateFileW(
            NativeFiles.ToExtendedPath(path), forRead ? genericRead : fileReadAttributes, forRead ? 1u : 7u,
            IntPtr.Zero, 3, flags, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new ContainerUploadRefusedException(
                error is 2 or 3 ? ContainerUploadRefusal.SourceMissing : ContainerUploadRefusal.SourceUnreadable);
        }

        try
        {
            if (GetFileType(handle) != fileTypeDisk)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceSpecialFile);
            if (!GetFileInformationByHandle(handle, out var raw))
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceUnreadable);
            if ((raw.FileAttributes & fileAttributeReparsePoint) != 0)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceIsLink);
            if ((raw.FileAttributes & fileAttributeDevice) != 0)
                throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceSpecialFile);

            var identity = new SourceIdentity(
                raw.VolumeSerialNumber, raw.FileIndexLow | ((ulong)raw.FileIndexHigh << 32), 0);
            // The 128-bit number is the one that ReFS keeps unique. Older file systems only have the 64-bit one.
            if (GetFileInformationByHandleEx(handle, fileIdInfo, out var wide, Marshal.SizeOf<FileIdInformation>()))
                identity = new SourceIdentity(wide.VolumeSerialNumber, wide.FileIdLow, wide.FileIdHigh);
            var modified = (((long)raw.LastWriteTime.dwHighDateTime << 32) | (uint)raw.LastWriteTime.dwLowDateTime)
                / 10_000_000 - windowsToUnixSeconds;
            info = new SourceInfo(
                (raw.FileAttributes & fileAttributeDirectory) != 0,
                ((long)raw.FileSizeHigh << 32) | raw.FileSizeLow,
                Math.Max(0, modified),
                identity);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>True when the path is on a network drive or a UNC share. PodWin copies from the drives of this PC only.</summary>
    public static bool IsOnAnotherPc(string fullPath)
    {
        // A UNC path is another PC whatever its server answers, so no request goes to the network to find out.
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) &&
            (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                !fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) && !fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)))
            return true;
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
            return true;
        return GetDriveTypeW(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar) == driveRemote;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInformation
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileIdInformation information, int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDriveTypeW(string root);
}
