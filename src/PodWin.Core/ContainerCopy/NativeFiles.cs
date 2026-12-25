using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>What Windows says about an open file or folder: its kind, its link tag and which one it is.</summary>
/// <param name="ModifiedUnixSeconds">The time of the last write, in seconds since 1970, never below 0.</param>
[SupportedOSPlatform("windows")]
internal readonly record struct FileFacts(
    uint Attributes, uint ReparseTag, SourceIdentity Identity, long Size, long ModifiedUnixSeconds = 0)
{
    public bool IsDirectory => (Attributes & NativeFiles.AttributeDirectory) != 0;

    public bool IsReparsePoint => (Attributes & NativeFiles.AttributeReparsePoint) != 0;

    /// <summary>A cloud placeholder, as OneDrive makes them. It is a normal file or folder for a person.</summary>
    public bool IsCloud => IsReparsePoint && NativeFiles.IsCloudTag(ReparseTag);

    /// <summary>A link of any other kind: a symbolic link, a junction, a mount point or something that a filter driver handles.</summary>
    public bool IsLink => IsReparsePoint && !IsCloud;

    /// <summary>A placeholder whose content is not on this PC yet, so reading it makes Windows download it.</summary>
    public bool IsOnlineOnly => (Attributes & (NativeFiles.AttributeOffline | NativeFiles.AttributeRecallOnDataAccess)) != 0;
}

/// <summary>Whether a folder is there, as Windows answered when it was asked by its name.</summary>
internal enum FolderPresence
{
    Present,

    /// <summary>Windows said that nothing has this name (file or path not found).</summary>
    Gone,

    /// <summary>Any other answer: access denied, a lost network drive, a delete that is pending. It is not "gone".</summary>
    Unknown
}

/// <summary>
/// The Win32 calls that a copy makes on folders and files of this PC, in one place. A path is only used to open
/// something. What is checked and changed afterwards is the open handle: its kind, its file ID, the place that Windows
/// says it has, and every change that is made through it.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class NativeFiles
{
    internal const uint FileListDirectory = 0x1;
    internal const uint FileReadAttributes = 0x80;
    internal const uint FileWriteAttributes = 0x100;
    internal const uint DeleteAccess = 0x10000;
    internal const uint ReadControl = 0x20000;
    internal const uint GenericRead = 0x80000000;
    internal const uint GenericWrite = 0x40000000;

    internal const uint ShareNone = 0;
    internal const uint ShareRead = 1;
    internal const uint ShareWrite = 2;
    internal const uint ShareDelete = 4;
    internal const uint ShareAll = ShareRead | ShareWrite | ShareDelete;

    internal const uint CreateNew = 1;
    internal const uint CreateAlways = 2;
    internal const uint OpenExisting = 3;

    internal const uint FlagBackupSemantics = 0x02000000;
    internal const uint FlagOpenReparsePoint = 0x00200000;
    internal const uint FlagOverlapped = 0x40000000;
    internal const uint FlagSequentialScan = 0x08000000;

    internal const uint AttributeReadOnly = 0x1;
    internal const uint AttributeDirectory = 0x10;
    internal const uint AttributeDevice = 0x40;
    internal const uint AttributeOffline = 0x1000;
    internal const uint AttributeReparsePoint = 0x400;
    internal const uint AttributeRecallOnDataAccess = 0x400000;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorSharingViolation = 32;
    internal const int ErrorHandleDiskFull = 39;
    internal const int ErrorFileExists = 80;
    internal const int ErrorInvalidParameter = 87;
    internal const int ErrorDiskFull = 112;
    internal const int ErrorNotSupported = 50;
    internal const int ErrorAlreadyExists = 183;

    private const int fileRenameInfo = 3;
    private const int fileDispositionInfo = 4;
    private const int fileAttributeTagInfo = 9;
    private const int fileIdInfo = 18;
    private const int fileDispositionInfoEx = 21;
    private const uint dispositionDelete = 0x1;
    private const uint dispositionIgnoreReadOnly = 0x10;
    private const uint volumeNamedStreams = 0x00040000;
    private const uint volumePersistentAcls = 0x8;
    private const uint volumeNameGuid = 0x1;
    private const int filePositionInformation = 14;

    // The reparse tags of OneDrive and the other sync providers that use the Cloud Files API: 0x9000001A, with the
    // provider's number in the bits 12 to 15.
    private const uint cloudTag = 0x9000001A;
    private const uint cloudTagProviderBits = 0x0000F000;
    private const long windowsToUnixSeconds = 11_644_473_600;

    /// <summary>True for a reparse tag of a cloud placeholder.</summary>
    internal static bool IsCloudTag(uint tag) => (tag & ~cloudTagProviderBits) == cloudTag;

    /// <summary>
    /// The path in the form that opens anything that Windows can store, whatever its length or its last character. Only
    /// a full path is changed, and a path that has the prefix already is not changed again.
    /// </summary>
    internal static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    /// <summary>The path as a person writes it: without the prefix of the long form.</summary>
    internal static string ToDisplayPath(string extendedPath)
    {
        if (extendedPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + extendedPath[8..];
        return extendedPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? extendedPath[4..] : extendedPath;
    }

    /// <summary>
    /// Opens a file or folder by a full path. The handle is invalid when it failed, and <paramref name="error"/> says
    /// why. Without <see cref="FlagOpenReparsePoint"/> a link in the last part of the path is followed.
    /// </summary>
    internal static SafeFileHandle Open(string path, uint access, uint share, uint disposition, uint flags, out int error)
    {
        var handle = CreateFileW(ToExtendedPath(path), access, share, IntPtr.Zero, disposition, flags, IntPtr.Zero);
        error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        return handle;
    }

    /// <summary>Opens or creates something and throws what <see cref="ToException"/> says when Windows refuses.</summary>
    internal static SafeFileHandle OpenOrThrow(string path, uint access, uint share, uint disposition, uint flags)
    {
        var handle = Open(path, access, share, disposition, flags, out var error);
        if (error != 0)
        {
            handle.Dispose();
            throw ToException(error, "A file or folder could not be opened.");
        }
        return handle;
    }

    /// <summary>True when Windows says that the item can't be reached for the moment but is not a different one: access denied or a sharing violation.</summary>
    internal static bool IsBusy(int error) => error is ErrorAccessDenied or ErrorSharingViolation;

    /// <summary>The exception for a Win32 error. An exception of the disk or the file system is an <see cref="IOException"/> that carries the error as its HRESULT.</summary>
    internal static Exception ToException(int error, string message) => error == ErrorAccessDenied
        ? new UnauthorizedAccessException(message, new Win32Exception(error))
        : new IOException(message, HResultOf(error));

    internal static int HResultOf(int error) => unchecked((int)(0x80070000u | (uint)error));

    /// <summary>The Win32 error that an exception from this class carries, or 0.</summary>
    internal static int ErrorOf(Exception exception) =>
        exception is IOException io && (io.HResult & 0xFFFF0000) == 0x80070000 ? io.HResult & 0xFFFF : 0;

    /// <summary>Asks the open handle what it is. The handle decides, never the name that it was opened by.</summary>
    internal static FileFacts Query(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var raw))
            throw ToException(Marshal.GetLastWin32Error(), "A file or folder could not be read.");
        var identity = new SourceIdentity(
            raw.VolumeSerialNumber, raw.FileIndexLow | ((ulong)raw.FileIndexHigh << 32), 0);
        // The 128-bit number is the one that ReFS keeps unique. Older file systems only have the 64-bit one.
        if (GetFileInformationByHandleEx(handle, fileIdInfo, out FileIdInformation wide, Marshal.SizeOf<FileIdInformation>()))
            identity = new SourceIdentity(wide.VolumeSerialNumber, wide.FileIdLow, wide.FileIdHigh);
        uint tag = 0;
        if ((raw.FileAttributes & AttributeReparsePoint) != 0 &&
            GetFileInformationByHandleEx(handle, fileAttributeTagInfo, out FileAttributeTagInformation tagInfo,
                Marshal.SizeOf<FileAttributeTagInformation>()))
            tag = tagInfo.ReparseTag;
        return new FileFacts(
            raw.FileAttributes, tag, identity, ((long)raw.FileSizeHigh << 32) | raw.FileSizeLow,
            Math.Max(0, ((((long)raw.LastWriteTime.dwHighDateTime << 32) | (uint)raw.LastWriteTime.dwLowDateTime) / 10_000_000) -
                windowsToUnixSeconds));
    }

    /// <summary>The place that Windows says the open handle has now: no short names, no links, no drive substitution.</summary>
    internal static string FinalPath(SafeFileHandle handle)
    {
        var error = 0;
        // A volume that has no drive letter, only a folder to be mounted in, is named by its ID instead.
        foreach (var flags in new[] { 0u, volumeNameGuid })
        {
            var buffer = new char[1024];
            var length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, flags);
            if (length > buffer.Length)
            {
                buffer = new char[length];
                length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, flags);
            }
            if (length != 0 && length <= buffer.Length)
                return new string(buffer, 0, (int)length);
            error = Marshal.GetLastWin32Error();
        }
        throw ToException(error, "The place of a file or folder could not be read.");
    }

    /// <summary>True when the drive keeps named streams, which the mark of the web needs.</summary>
    internal static bool SupportsNamedStreams(SafeFileHandle handle) => (VolumeFlags(handle) & volumeNamedStreams) != 0;

    /// <summary>True when the drive keeps an access list for each file. A FAT drive does not.</summary>
    internal static bool SupportsAccessLists(SafeFileHandle handle) => (VolumeFlags(handle) & volumePersistentAcls) != 0;

    private static uint VolumeFlags(SafeFileHandle handle)
    {
        if (!GetVolumeInformationByHandleW(handle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out var flags, IntPtr.Zero, 0))
            throw ToException(Marshal.GetLastWin32Error(), "The drive could not be read.");
        return flags;
    }

    /// <summary>
    /// Asks whether a folder is there. Only "file not found" and "path not found" say that it is gone: every other
    /// answer means that PodWin does not know.
    /// </summary>
    internal static FolderPresence Probe(string path)
    {
        using var handle = Open(path, FileReadAttributes, ShareAll, OpenExisting, FlagBackupSemantics | FlagOpenReparsePoint, out var error);
        if (error == 0)
            return FolderPresence.Present;
        return error is ErrorFileNotFound or ErrorPathNotFound ? FolderPresence.Gone : FolderPresence.Unknown;
    }

    /// <summary>
    /// Creates a folder with a security descriptor, in one step, so that it is never open to anyone else. False when the
    /// name exists. The path is the full path of the new folder.
    /// </summary>
    internal static bool TryCreateFolder(string path, byte[]? descriptor)
    {
        if (descriptor is null)
            return CreateFolder(path, IntPtr.Zero);
        var pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = pinned.AddrOfPinnedObject()
            };
            var memory = Marshal.AllocHGlobal(attributes.Length);
            try
            {
                Marshal.StructureToPtr(attributes, memory, false);
                return CreateFolder(path, memory);
            }
            finally
            {
                Marshal.FreeHGlobal(memory);
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    private static bool CreateFolder(string path, IntPtr attributes)
    {
        if (CreateDirectoryW(ToExtendedPath(path), attributes))
            return true;
        var error = Marshal.GetLastWin32Error();
        // The name exists: the caller tries another one or refuses. A folder that was already there is never reused.
        if (error is ErrorAlreadyExists or ErrorFileExists)
            return false;
        throw ToException(error, "A folder could not be created.");
    }

    /// <summary>
    /// Renames the open file or folder to a full path, in one step. Windows refuses when the name exists, unless
    /// <paramref name="replace"/> is set, and it never replaces a folder. Returns 0 or the Win32 error.
    /// </summary>
    internal static int Rename(SafeFileHandle handle, string destination, bool replace)
    {
        var name = System.Text.Encoding.Unicode.GetBytes(ToExtendedPath(destination));
        // FILE_RENAME_INFO on a 64-bit Windows: the flag at 0, the root folder handle at 8 (always null here, because
        // the name is a full path), the length of the name in bytes at 16 and the name itself at 20.
        const int nameOffset = 20;
        var size = nameOffset + name.Length + 2;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (var index = 0; index < size; index++)
                Marshal.WriteByte(buffer, index, 0);
            Marshal.WriteInt32(buffer, 0, replace ? 1 : 0);
            Marshal.WriteInt32(buffer, 16, name.Length);
            Marshal.Copy(name, 0, IntPtr.Add(buffer, nameOffset), name.Length);
            return SetFileInformationByHandle(handle, fileRenameInfo, buffer, size) ? 0 : Marshal.GetLastWin32Error();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Marks the open file, folder or link to be deleted when the last handle to it closes. A folder has to be empty
    /// by then. It is the item itself that goes, never what a link points to. Throws when Windows refuses.
    /// </summary>
    internal static void MarkForDeletion(SafeFileHandle handle)
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(buffer, 0, unchecked((int)(dispositionDelete | dispositionIgnoreReadOnly)));
            if (SetFileInformationByHandle(handle, fileDispositionInfoEx, buffer, 4))
                return;
            var error = Marshal.GetLastWin32Error();
            if (error is not (ErrorInvalidParameter or ErrorNotSupported))
                throw ToException(error, "A file or folder could not be deleted.");
            // The file system does not know the extended form.
            Marshal.WriteInt32(buffer, 0, 1);
            if (!SetFileInformationByHandle(handle, fileDispositionInfo, buffer, 1))
                throw ToException(Marshal.GetLastWin32Error(), "A file or folder could not be deleted.");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Sets the time of the last write through the open handle. False when the file system refuses.</summary>
    internal static bool TrySetLastWrite(SafeFileHandle handle, DateTime utc)
    {
        try
        {
            var time = utc.ToFileTimeUtc();
            return SetFileTime(handle, IntPtr.Zero, IntPtr.Zero, ref time);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// The position of the open file: where its next read goes. The processes that hold a duplicate of the handle share one
    /// file object, and so one position, when the handle is a synchronous one. It is read with a query and never with
    /// <c>SetFilePointerEx</c>: that call reads the position and writes it back, and a write that comes after a read of WSLc
    /// puts the position back to where it was. Throws an <see cref="IOException"/> when Windows refuses.
    /// </summary>
    internal static long Position(SafeFileHandle handle)
    {
        var status = NtQueryInformationFile(handle, out _, out var position, sizeof(long), filePositionInformation);
        if (status < 0)
            throw new IOException("The position of a file could not be read.", HResultOf((int)RtlNtStatusToDosError(status)));
        return position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool InheritHandle;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInformation
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public IntPtr Status;
        public IntPtr Information;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr attributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileIdInformation information, int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileAttributeTagInformation information, int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, IntPtr buffer, int size);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, int length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileTime(SafeFileHandle handle, IntPtr creation, IntPtr access, ref long lastWrite);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryInformationFile(
        SafeFileHandle handle, out IoStatusBlock ioStatus, out long information, int length, int informationClass);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint RtlNtStatusToDosError(int status);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandleW(
        SafeFileHandle handle, IntPtr volumeName, uint volumeNameSize, IntPtr serial, IntPtr maxComponent,
        out uint flags, IntPtr fileSystemName, uint fileSystemNameSize);
}
