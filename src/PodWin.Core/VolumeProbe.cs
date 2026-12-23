using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core;

/// <summary>
/// Measures the volume that a folder is really on. Windows says which volume that is, so a junction that leads to another
/// drive gives the identity of that drive, and other spellings of one path give one identity. The text of two paths cannot
/// tell: a junction, a mounted folder or a substituted drive makes it differ for one volume, or look alike for two. The
/// identity is the serial number of the volume. Two volumes that happen to share one are counted as one, which asks for more
/// space and never for less.
/// </summary>
[SupportedOSPlatform("windows")]
public static class VolumeProbe
{
    private const uint fileReadAttributes = 0x80;
    private const uint shareAll = 7;
    private const uint openExisting = 3;
    private const uint fileFlagBackupSemantics = 0x02000000;
    private const int pathBufferCharacters = 32768;

    /// <summary>
    /// The volume of a folder, and the bytes that are free on it for the person who runs PodWin. A folder that does not exist
    /// yet is measured on the nearest folder above it that does. Throws <see cref="IOException"/> when Windows cannot say.
    /// </summary>
    public static VolumeSpace Measure(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var existing = NearestExistingFolder(Path.GetFullPath(folder));

        // The handle follows a junction or a mounted folder to the folder that is really there.
        using var handle = CreateFileW(
            ToExtendedPath(existing), fileReadAttributes, shareAll, IntPtr.Zero, openExisting, fileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            throw Failed();
        if (!GetFileInformationByHandle(handle, out var information))
            throw Failed();
        if (!GetDiskFreeSpaceExW(existing.EndsWith('\\') ? existing : existing + '\\', out var freeBytes, out _, out _))
            throw Failed();

        return new(
            RootOf(handle, existing),
            (long)Math.Min(freeBytes, long.MaxValue),
            information.VolumeSerialNumber.ToString("x8", CultureInfo.InvariantCulture));
    }

    private static string NearestExistingFolder(string fullPath)
    {
        var folder = fullPath;
        while (!Directory.Exists(folder))
        {
            var parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
            folder = string.IsNullOrEmpty(parent) ? throw new DirectoryNotFoundException("No folder of the path exists.") : parent;
        }
        return folder;
    }

    // The root that a person knows the volume by, taken from the folder that is really there and not from the text that was
    // given: a junction to another drive reports the other drive.
    private static string RootOf(SafeFileHandle handle, string existing)
    {
        var path = new char[pathBufferCharacters];
        var length = GetFinalPathNameByHandleW(handle, path, pathBufferCharacters, 0);
        var real = length is > 0 and < pathBufferCharacters ? WithoutExtendedPrefix(new string(path, 0, (int)length)) : existing;
        var root = new char[pathBufferCharacters];
        if (!GetVolumePathNameW(real, root, pathBufferCharacters) && !GetVolumePathNameW(existing, root, pathBufferCharacters))
            throw Failed();
        var end = Array.IndexOf(root, '\0');
        return new string(root, 0, end < 0 ? root.Length : end);
    }

    private static string WithoutExtendedPrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            return @"\\" + path[8..];
        return path.Length >= 6 && path.StartsWith(@"\\?\", StringComparison.Ordinal) && path[5] == ':' ? path[4..] : path;
    }

    private static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    private static IOException Failed() =>
        new("Windows could not say which volume holds the folder.", new Win32Exception(Marshal.GetLastWin32Error()));

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public FILETIME CreationTime;
        public FILETIME LastAccessTime;
        public FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, int length, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string path, [Out] char[] volumePath, int length);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string folder, out ulong freeBytes, out ulong totalBytes, out ulong totalFreeBytes);
}
