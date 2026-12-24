using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core;

/// <summary>What one open file looks like to the file system. It is read from a handle, so it can't change between reads.</summary>
internal readonly record struct DiskFileState(
    uint Attributes, uint VolumeSerial, ulong FileIndex, long AllocatedBytes, uint Links, bool DeletePending,
    DateTimeOffset LastWrite)
{
    public bool IsDirectory => (Attributes & (uint)FileAttributes.Directory) != 0;

    /// <summary>A reparse point, or a file that has another name. PodWin never works on either.</summary>
    public bool IsLink => (Attributes & (uint)FileAttributes.ReparsePoint) != 0 || Links != 1;
}

/// <summary>
/// Opens one file without following a link and reads what the file system says about it. The compaction of a disk uses it
/// for the exclusive open that proves nothing else has the disk, and for the identity that it checks right before the call.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DiskFileProbe
{
    /// <summary>FILE_READ_ATTRIBUTES. An open with only this right is never refused because another program shares the file.</summary>
    public const uint ReadAttributes = 0x80;

    /// <summary>FILE_READ_DATA. With sharing of reads and writes, and not of deletes, nobody can delete or rename the file.</summary>
    public const uint ReadData = 0x1;

    /// <summary>GENERIC_READ and GENERIC_WRITE. With no sharing, this open succeeds only if nothing else has the file open.</summary>
    public const uint ReadWrite = 0xC0000000;

    // FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT: a link is opened itself and never followed.
    private const uint safeFlags = 0x02200000;

    /// <summary>Opens the file, or returns null with the Windows error in <paramref name="error"/>.</summary>
    public static SafeFileHandle? Open(string path, uint access, FileShare share, out int error)
    {
        var handle = CreateFileW(path, access, share, IntPtr.Zero, FileMode.Open, safeFlags, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            error = 0;
            return handle;
        }
        error = Marshal.GetLastWin32Error();
        handle.Dispose();
        return null;
    }

    /// <exception cref="Win32Exception">Windows refused to describe the open file.</exception>
    public static DiskFileState Describe(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var information))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!GetFileInformationByHandleEx(handle, 1, out var standard, Marshal.SizeOf<FileStandardInformation>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(information.Attributes, information.Volume,
            ((ulong)information.IndexHigh << 32) | information.IndexLow, standard.AllocationSize, standard.NumberOfLinks,
            standard.DeletePending != 0,
            new DateTimeOffset(DateTime.FromFileTimeUtc(
                ((long)information.Write.dwHighDateTime << 32) | (uint)information.Write.dwLowDateTime)));
    }

    /// <summary>The HRESULT of a Windows error code. A code that is an HRESULT already stays as it is.</summary>
    public static int HResult(uint error) =>
        error is > 0 and < 0x10000 ? unchecked((int)(0x80070000u | error)) : unchecked((int)error);

    /// <summary>
    /// The HRESULT that an exception stands for. A <see cref="Win32Exception"/> always has E_FAIL as its HResult and keeps the
    /// code of Windows in NativeErrorCode, so that is the code to show.
    /// </summary>
    public static int HResult(Exception exception) =>
        exception is Win32Exception win32 ? HResult(unchecked((uint)win32.NativeErrorCode)) : exception.HResult;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInformation
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, FileShare share, IntPtr security, FileMode disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileStandardInformation information, int bufferSize);
}
