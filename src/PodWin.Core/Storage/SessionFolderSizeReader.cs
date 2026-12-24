using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core;

/// <summary>
/// Reads the size on disk of the PodWin session's folder. Every file is opened for its attributes only, so it never
/// conflicts with how a running session shares its disk, never reads a byte of content and never opens a virtual disk. A
/// link, a folder that holds something else, or a failed read is reported with its reason instead of a size.
/// </summary>
/// <param name="rootPath">The session's folder. Empty when the storage is unavailable on this launch.</param>
/// <param name="ancestors">Folders above <paramref name="rootPath"/> that must not be links, outermost first.</param>
[SupportedOSPlatform("windows")]
public sealed class SessionFolderSizeReader(string rootPath, IReadOnlyList<string>? ancestors = null) : ISessionStorageMeter
{
    // FILE_READ_ATTRIBUTES. An open with only this right is never refused because another program shares the file.
    private const uint readAttributes = 0x80;
    // FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT: a link is opened itself and never followed.
    private const uint safeFlags = 0x02200000;
    private const string recordName = "owner-v2.json", storageName = "storage";
    private static readonly string[] storageFiles = ["storage.vhdx", "swap.vhdx"];

    public StorageItem MeasureSession(CancellationToken token)
    {
        if (string.IsNullOrEmpty(rootPath))
            return Item(StorageItemState.Unavailable);
        try { return Read(token); }
        catch (Failure failure) { return Item(failure.State, failure.Issue, failure.ErrorCode); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return Item(StorageItemState.Unreadable, errorCode: DiskFileProbe.HResult(ex));
        }
    }

    private StorageItem Read(CancellationToken token)
    {
        foreach (var ancestor in ancestors ?? [])
            OpenDirectory(ancestor).Dispose();
        using var root = OpenDirectory(rootPath);
        var names = Names(rootPath);
        if (names.Any(name => name != recordName && name != storageName))
            throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.UnexpectedContent);
        if (names.Length > 0 && !names.Contains(recordName, StringComparer.Ordinal))
            throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.OwnershipRecord);
        List<Probe> files = [];
        if (names.Contains(recordName, StringComparer.Ordinal) &&
            ProbeFile(Path.Combine(rootPath, recordName), required: true) is { } record)
            files.Add(record);
        if (names.Contains(storageName, StringComparer.Ordinal))
        {
            var storagePath = Path.Combine(rootPath, storageName);
            using var storage = OpenDirectory(storagePath);
            var inner = Names(storagePath);
            if (inner.Any(name => !storageFiles.Contains(name, StringComparer.Ordinal)))
                throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.UnexpectedContent);
            foreach (var name in inner)
            {
                token.ThrowIfCancellationRequested();
                // swap.vhdx lives only while the session runs, so it can vanish between the listing and the read.
                if (ProbeFile(Path.Combine(storagePath, name), required: name == storageFiles[0]) is { } file)
                    files.Add(file);
            }
        }
        token.ThrowIfCancellationRequested();
        return new(StorageItemKind.Session, null, StorageItemState.Measured, RetainedSandboxStorageIssue.None,
            files.Sum(file => file.AllocatedBytes), null,
            files.Count == 0 ? null : files.Max(file => file.LastWrite), null);
    }

    private static string[] Names(string folder)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path))];
        }
        catch (DirectoryNotFoundException) { throw new Failure(StorageItemState.NotPresent); }
    }

    // A file that is no longer there, or is on its way out, adds nothing, unless it must be there.
    private static Probe? ProbeFile(string path, bool required)
    {
        using var handle = Open(path, out var error);
        if (handle is null)
            return error is 2 or 3 && !required ? null : throw FailureFor(error);
        var info = Information(handle);
        if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
            throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.Link);
        if ((info.Attributes & (uint)FileAttributes.Directory) != 0)
            throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.UnexpectedContent);
        var standard = Standard(handle);
        if (standard.NumberOfLinks != 1)
            throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.Link);
        if (standard.DeletePending != 0 && !required)
            return null;
        return new(standard.AllocationSize,
            new DateTimeOffset(DateTime.FromFileTimeUtc(((long)info.Write.dwHighDateTime << 32) |
                (uint)info.Write.dwLowDateTime)));
    }

    private static SafeFileHandle OpenDirectory(string path)
    {
        var handle = Open(path, out var error) ?? throw FailureFor(error);
        try
        {
            var info = Information(handle);
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
                throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.Link);
            if ((info.Attributes & (uint)FileAttributes.Directory) == 0)
                throw new Failure(StorageItemState.Unverifiable, RetainedSandboxStorageIssue.UnexpectedContent);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle? Open(string path, out int error)
    {
        var handle = CreateFileW(path, readAttributes, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
            FileMode.Open, safeFlags, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            error = 0;
            return handle;
        }
        error = Marshal.GetLastWin32Error();
        handle.Dispose();
        return null;
    }

    private static Failure FailureFor(int error) => error switch
    {
        2 or 3 => new(StorageItemState.NotPresent),
        32 or 33 => new(StorageItemState.InUse),
        _ => new(StorageItemState.Unreadable, RetainedSandboxStorageIssue.None, HResult(error))
    };

    private static FileInformation Information(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var information)
            ? information
            : throw new Win32Exception(Marshal.GetLastWin32Error());

    private static FileStandardInformation Standard(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, 1, out var information, Marshal.SizeOf<FileStandardInformation>())
            ? information
            : throw new Win32Exception(Marshal.GetLastWin32Error());

    private static int HResult(int error) => unchecked((int)(0x80070000u | (uint)error));

    private static StorageItem Item(
        StorageItemState state, RetainedSandboxStorageIssue issue = RetainedSandboxStorageIssue.None, int? errorCode = null) =>
        StorageItem.Failed(StorageItemKind.Session, null, state, issue, errorCode);

    private readonly record struct Probe(long AllocatedBytes, DateTimeOffset LastWrite);

    private sealed class Failure(
        StorageItemState state, RetainedSandboxStorageIssue issue = RetainedSandboxStorageIssue.None, int? errorCode = null)
        : Exception("The session folder could not be measured.")
    {
        public StorageItemState State { get; } = state;
        public RetainedSandboxStorageIssue Issue { get; } = issue;
        public int? ErrorCode { get; } = errorCode;
    }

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
