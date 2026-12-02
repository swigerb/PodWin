using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using PodWin.Core;

namespace PodWin.App;

internal sealed partial class PrivateSessionStorage
{
    [SupportedOSPlatform("windows")]
    internal sealed class RetainedSandboxStore : IRetainedSandboxStore
    {
        private const uint readDirectory = 0x80000000, readFile = 0x00020081;
        private const uint acquireDirectory = 0x80010000, acquireFile = 0x00030081;
        private const uint safeFlags = 0x02200000;
        private static readonly string[] ownershipFields =
            "SchemaVersion,Installation,User,ChannelRoot,Name,CpuCount,MemorySizeInMB,StoragePath,Ready,DiskName,DiskVolume,DiskIndexHigh,DiskIndexLow,SessionId".Split(',');
        private readonly string root = "";
        private readonly PrivateSessionStorage? ancestorStorage;
        private readonly Action<string>? beforeOpen;

        public RetainedSandboxStore(
            string sandboxDirectory, string sessionDirectory, IReadOnlyList<string> privateAncestorPaths)
            : this(sandboxDirectory, sessionDirectory, privateAncestorPaths, null)
        {
        }

        internal RetainedSandboxStore(
            string sandboxDirectory, string sessionDirectory, IReadOnlyList<string> privateAncestorPaths,
            Action<string>? beforeOpen)
        {
            if (string.IsNullOrEmpty(sandboxDirectory)) return;
            ArgumentNullException.ThrowIfNull(sessionDirectory);
            ArgumentNullException.ThrowIfNull(privateAncestorPaths);
            root = Canonical(sandboxDirectory, nameof(sandboxDirectory));
            var sessions = Canonical(sessionDirectory, nameof(sessionDirectory));
            if (AtOrBelow(root, sessions) || AtOrBelow(sessions, root))
                throw new ArgumentException("Session and sandbox storage roots must not overlap.", nameof(sessionDirectory));
            var ancestors = privateAncestorPaths.Select(path =>
                Canonical(path, nameof(privateAncestorPaths))).ToArray();
            if (!ancestors.Contains(root, StringComparer.OrdinalIgnoreCase) ||
                ancestors.Any(path => !AtOrBelow(root, path)))
                throw new ArgumentException("Private sandbox ancestors must be approved ancestors of the sandbox root.",
                    nameof(privateAncestorPaths));
            ancestorStorage = new(root, ancestors);
            this.beforeOpen = beforeOpen;
        }

        public bool IsAvailable => root.Length != 0;

        public ImmutableArray<RetainedSandboxStorageEntry> Read(Guid? sandboxId, CancellationToken token)
        {
            if (!IsAvailable) return [];
            token.ThrowIfCancellationRequested();
            ImmutableArray<Guid> ids;
            if (sandboxId is { } requestedId)
            {
                try
                {
                    if ((File.GetAttributes(SandboxRoot(requestedId)) & FileAttributes.Directory) == 0) return [];
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return []; }
                ids = [requestedId];
            }
            else
            {
                if (!Directory.Exists(root)) return [];
                ids = Directory.EnumerateDirectories(root).Select(Path.GetFileName).Where(CanonicalId)
                    .Select(name => Guid.ParseExact(name!, "N")).ToImmutableArray();
            }
            List<RetainedSandboxStorageEntry> result = [];
            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                var entry = ReadOne(id);
                if (entry is not null) result.Add(entry);
            }
            return result.ToImmutableArray();
        }

        public IRetainedSandboxRemovalLock Acquire(RetainedSandboxStorageEntry confirmed)
        {
            ArgumentNullException.ThrowIfNull(confirmed);
            if (!IsAvailable) throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.StorageUnavailable);
            if (confirmed.State is not (RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved))
                throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.Changed);
            try
            {
                if (confirmed.Objects.IsDefaultOrEmpty) throw Changed();
                return new RemovalLock(Inspect(confirmed.SandboxId, true, confirmed));
            }
            catch (Failure ex)
            {
                throw new RetainedSandboxStorageRefusedException(ex.Refusal, ex.Issue, ex.ErrorCode);
            }
        }

        private RetainedSandboxStorageEntry? ReadOne(Guid id)
        {
            try { using var scan = Inspect(id, false, null); return scan.Entry; }
            catch (Failure ex) when (ex.Refusal == RetainedSandboxRemovalRefusal.NotFound) { return null; }
            catch (Failure ex)
            {
                var state = ex.Refusal == RetainedSandboxRemovalRefusal.InUse
                    ? RetainedSandboxStorageState.InUse
                    : ex.Issue == RetainedSandboxStorageIssue.None
                        ? RetainedSandboxStorageState.Unreadable
                        : RetainedSandboxStorageState.Unverifiable;
                return new(id, state, ex.Issue, [], ex.ErrorCode);
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                return new(id, RetainedSandboxStorageState.Unreadable, RetainedSandboxStorageIssue.None, [], ex.HResult);
            }
        }

        private Inspection Inspect(Guid id, bool acquire, RetainedSandboxStorageEntry? expected)
        {
            var sandbox = SandboxRoot(id);
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw FailureFor(RetainedSandboxStorageIssue.Permissions);
            List<IDisposable> handles = [];
            try
            {
                try { handles.AddRange(ancestorStorage!.PinAncestors(sandbox, user, false)); }
                catch (Exception ex)
                {
                    if (acquire && Missing(sandbox)) throw FailureFor(RetainedSandboxRemovalRefusal.NotFound);
                    if (ex is IOException invalid && invalid.HResult == invalidPrivateAncestorHResult)
                        throw FailureFor(RetainedSandboxStorageIssue.Link);
                    if (ex is Win32Exception win32 && win32.NativeErrorCode is 32 or 33)
                        throw FailureFor(RetainedSandboxRemovalRefusal.InUse, win32.NativeErrorCode);
                    if (ex is Win32Exception access && access.NativeErrorCode == 5)
                        throw FailureFor(RetainedSandboxStorageIssue.Permissions);
                    if (ex is IOException or UnauthorizedAccessException)
                        throw FailureFor(RetainedSandboxStorageIssue.Permissions);
                    throw;
                }
                var root = OpenChecked(sandbox, acquire ? acquireDirectory : readDirectory,
                    acquire ? FileShare.Read : FileShare.Read | FileShare.Write | FileShare.Delete,
                    acquire, root: true, beforeOpen: beforeOpen);
                handles.Add(root);
                var rootInfo = Information(root);
                RequireDirectory(rootInfo, sandbox, user);
                var rootNames = Names(sandbox);
                ValidateNames(rootNames, ["owner-v2.json", "storage"],
                    RetainedSandboxStorageIssue.UnexpectedContent);
                if (!rootNames.Contains("owner-v2.json", StringComparer.Ordinal))
                    throw FailureFor(RetainedSandboxStorageIssue.OwnershipRecord);
                var rootObject = Object("", sandbox, root, rootInfo, true);

                var recordPath = Path.Combine(sandbox, "owner-v2.json");
                var record = OpenChecked(recordPath, acquire ? 0x80010000u : 0x80000000u,
                    acquire ? FileShare.None : FileShare.Read, acquire, beforeOpen: beforeOpen);
                handles.Add(record);
                var recordInfo = Information(record);
                var recordStandard = RequireFile(record, recordInfo, recordPath, user);
                if (recordStandard.EndOfFile is <= 0 or > maximumOwnershipRecordBytes)
                    throw FailureFor(RetainedSandboxStorageIssue.OwnershipRecord);
                OwnershipRecord ownership;
                try
                {
                    using var borrowed = new SafeFileHandle(record.DangerousGetHandle(), false);
                    using var stream = new FileStream(borrowed, FileAccess.Read);
                    if (!ExactFields(stream)) throw new IOException();
                    stream.Position = 0;
                    ownership = ReadOwnershipRecord(stream);
                }
                catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException)
                {
                    throw FailureFor(RetainedSandboxStorageIssue.OwnershipRecord);
                }
                ValidateRecord(ownership, id, sandbox, user);
                var recordObject = Object("owner-v2.json", recordPath, record, recordInfo, false,
                    recordStandard.AllocationSize);

                var storagePath = Path.Combine(sandbox, "storage");
                Held? storageObject = null, diskObject = null, swapObject = null;
                if (rootNames.Contains("storage", StringComparer.Ordinal))
                {
                    var storage = OpenChecked(storagePath, acquire ? acquireDirectory : readDirectory,
                        acquire ? FileShare.Read : FileShare.Read | FileShare.Write | FileShare.Delete, acquire,
                        beforeOpen: beforeOpen);
                    handles.Add(storage);
                    var storageInfo = Information(storage);
                    RequireDirectory(storageInfo, storagePath, user);
                    var storageNames = Names(storagePath);
                    ValidateNames(storageNames, [runtimeDiskName, runtimeSwapName],
                        RetainedSandboxStorageIssue.UnexpectedContent);
                    storageObject = Object("storage", storagePath, storage, storageInfo, true);
                    if (storageNames.Contains(runtimeDiskName, StringComparer.Ordinal))
                    {
                        diskObject = RuntimeObject(storagePath, runtimeDiskName, acquire, user, handles, beforeOpen);
                        if (ownership.DiskName is not null &&
                            (diskObject.Description.VolumeSerialNumber != ownership.DiskVolume ||
                             (diskObject.Description.FileIndex >> 32) != ownership.DiskIndexHigh ||
                             (uint)diskObject.Description.FileIndex != ownership.DiskIndexLow))
                            throw FailureFor(RetainedSandboxStorageIssue.DiskIdentity);
                    }
                    if (storageNames.Contains(runtimeSwapName, StringComparer.Ordinal))
                    {
                        swapObject = RuntimeObject(storagePath, runtimeSwapName, acquire, null, handles, beforeOpen);
                    }
                }
                var objects = new[] { swapObject, diskObject, storageObject, recordObject, rootObject }
                    .OfType<Held>().ToList();
                if (expected is not null && !SameObjects(expected.Objects, objects)) throw Changed();
                var complete = storageObject is not null &&
                    (ownership.DiskName is null || diskObject is not null);
                return new(id, new(id, complete
                    ? RetainedSandboxStorageState.Removable : RetainedSandboxStorageState.PartiallyRemoved,
                    RetainedSandboxStorageIssue.None, objects.Select(item => item.Description).ToImmutableArray(), null),
                    objects, handles);
            }
            catch
            {
                DisposeReverse(handles);
                throw;
            }
        }

        private static Held RuntimeObject(
            string storage, string name, bool acquire, SecurityIdentifier? user, List<IDisposable> handles,
            Action<string>? beforeOpen)
        {
            var path = Path.Combine(storage, name);
            var handle = OpenChecked(path, acquire ? acquireFile : readFile,
                acquire ? FileShare.None : FileShare.Read | FileShare.Write | FileShare.Delete, acquire,
                beforeOpen: beforeOpen);
            handles.Add(handle);
            var info = Information(handle);
            var standard = RequireFile(handle, info, path, user);
            return Object(name == runtimeSwapName ? @"storage\swap.vhdx" : @"storage\storage.vhdx",
                path, handle, info, false, standard.AllocationSize);
        }

        private static Held Object(
            string relative, string path, SafeFileHandle handle, FileInformation info, bool directory,
            long allocated = 0) =>
            new(path, handle, new(relative, directory, info.Volume,
                (ulong)info.IndexHigh << 32 | info.IndexLow, allocated,
                new(DateTime.FromFileTimeUtc(((long)info.Write.dwHighDateTime << 32) |
                    (uint)info.Write.dwLowDateTime))));

        private static FileStandardInformation RequireFile(
            SafeFileHandle handle, FileInformation info, string path, SecurityIdentifier? user)
        {
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
                throw FailureFor(RetainedSandboxStorageIssue.Link);
            if ((info.Attributes & (uint)FileAttributes.Directory) != 0)
                throw FailureFor(RetainedSandboxStorageIssue.UnexpectedContent);
            var standard = Standard(handle);
            if (standard.NumberOfLinks != 1) throw FailureFor(RetainedSandboxStorageIssue.Link);
            if ((info.Attributes & (uint)FileAttributes.ReadOnly) != 0)
                throw FailureFor(RetainedSandboxStorageIssue.Permissions);
            if (standard.DeletePending != 0)
                throw FailureFor(RetainedSandboxStorageIssue.UnexpectedContent);
            try { RequireNoNamedStreams(handle); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
            { throw FailureFor(RetainedSandboxStorageIssue.Permissions); }
            catch (IOException) { throw FailureFor(RetainedSandboxStorageIssue.UnexpectedContent); }
            if (user is not null)
            {
                try
                {
                    if (Path.GetFileName(path) == "owner-v2.json") ValidatePrivateFile(path, user);
                    else ValidateRuntimeDisk(path, user);
                }
                catch (Exception ex) { throw AccessFailure(ex); }
            }
            return standard;
        }

        private static void RequireDirectory(FileInformation info, string path, SecurityIdentifier user)
        {
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
                throw FailureFor(RetainedSandboxStorageIssue.Link);
            if ((info.Attributes & (uint)FileAttributes.Directory) == 0)
                throw FailureFor(RetainedSandboxStorageIssue.UnexpectedContent);
            try { ValidatePrivateDirectory(path, user); }
            catch (Exception ex) { throw AccessFailure(ex); }
        }

        private static void ValidateRecord(
            OwnershipRecord record, Guid id, string sandbox, SecurityIdentifier user)
        {
            var name = id.ToString("N");
            var pending = !record.Ready && record.SessionId is null && record.DiskName is null &&
                record.DiskVolume is null && record.DiskIndexHigh is null && record.DiskIndexLow is null;
            var diskPending = record.DiskName is null && record.DiskVolume is null &&
                record.DiskIndexHigh is null && record.DiskIndexLow is null;
            var diskBound = record.DiskName == runtimeDiskName && record.DiskVolume is not null &&
                record.DiskIndexHigh is not null && record.DiskIndexLow is not null;
            var ready = record.Ready && record.SessionId is >= 0 && (diskPending || diskBound);
            if (record.SchemaVersion != 2 || record.Installation == Guid.Empty ||
                !Equals(record.User, user.Value) || !Equals(record.ChannelRoot, name) ||
                !Equals(record.Name, name) || !Equals(record.StoragePath, Path.Combine(sandbox, "storage")) ||
                (!pending && !ready))
                throw FailureFor(RetainedSandboxStorageIssue.OwnershipRecord);
            static bool Equals(string? left, string right) =>
                string.Equals(left, right, StringComparison.Ordinal);
        }

        private static void ValidateNames(
            string[] actual, string[] allowed, RetainedSandboxStorageIssue issue)
        {
            if (actual.Any(name => !allowed.Contains(name, StringComparer.Ordinal))) throw FailureFor(issue);
        }

        private static bool SameObjects(
            ImmutableArray<RetainedSandboxStorageObject> expected, List<Held> actual)
        {
            if (expected.Length != actual.Count) return false;
            for (var index = 0; index < actual.Count; index++)
            {
                var left = expected[index]; var right = actual[index].Description;
                if (left.RelativePath != right.RelativePath || left.IsDirectory != right.IsDirectory ||
                    left.VolumeSerialNumber != right.VolumeSerialNumber || left.FileIndex != right.FileIndex ||
                    (!left.IsDirectory &&
                     (left.AllocatedBytes != right.AllocatedBytes || left.LastWriteTime != right.LastWriteTime)))
                    return false;
            }
            return true;
        }

        private string SandboxRoot(Guid id)
        {
            var path = Path.Combine(root, id.ToString("N"));
            if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Sandbox storage escaped the approved channel root.");
            return path;
        }

        private static SafeFileHandle OpenChecked(
            string path, uint access, FileShare share, bool acquire, bool root = false,
            Action<string>? beforeOpen = null)
        {
            beforeOpen?.Invoke(path);
            var handle = CreateFile(path, access, share, IntPtr.Zero, FileMode.Open, safeFlags, IntPtr.Zero);
            if (!handle.IsInvalid) return handle;
            var error = Marshal.GetLastWin32Error(); handle.Dispose();
            if (error is 32 or 33) throw FailureFor(RetainedSandboxRemovalRefusal.InUse, error);
            if (error == 5) throw FailureFor(RetainedSandboxStorageIssue.Permissions);
            if (error is 2 or 3)
            {
                // A missing root is a removed candidate; a missing inner object
                // can be a TOCTOU after directory enumeration and must remain visible.
                if (!root && !acquire)
                    throw FailureFor(RetainedSandboxRemovalRefusal.Unreadable, error);
                throw FailureFor(acquire && !root
                    ? RetainedSandboxRemovalRefusal.Changed
                    : RetainedSandboxRemovalRefusal.NotFound, error);
            }
            throw new Win32Exception(error);
        }

        private static FileInformation Information(SafeFileHandle handle) =>
            GetFileInformationByHandle(handle, out var info) ? info :
                throw new Win32Exception(Marshal.GetLastWin32Error());
        private static FileStandardInformation Standard(SafeFileHandle handle) =>
            GetFileInformationByHandleEx(handle, 1, out var info, Marshal.SizeOf<FileStandardInformation>()) ? info :
                throw new Win32Exception(Marshal.GetLastWin32Error());

        private static string[] Names(string path)
        {
            try { return Directory.EnumerateFileSystemEntries(path).Select(Path.GetFileName).Select(name => name!).ToArray(); }
            catch (UnauthorizedAccessException) { throw FailureFor(RetainedSandboxStorageIssue.Permissions); }
            catch (Win32Exception ex) when (ex.NativeErrorCode is 32 or 33)
            { throw FailureFor(RetainedSandboxRemovalRefusal.InUse, ex.NativeErrorCode); }
        }

        private static Failure AccessFailure(Exception ex) =>
            ex is Win32Exception win32 && win32.NativeErrorCode is 32 or 33
                ? FailureFor(RetainedSandboxRemovalRefusal.InUse, win32.NativeErrorCode)
                : FailureFor(RetainedSandboxStorageIssue.Permissions);

        private static Failure FailureFor(RetainedSandboxStorageIssue issue) =>
            new(RetainedSandboxRemovalRefusal.Unverifiable, issue, null);
        private static Failure FailureFor(RetainedSandboxRemovalRefusal refusal, int? code = null) =>
            new(refusal, RetainedSandboxStorageIssue.None, code is { } value ? HResult(value) : null);
        private static Failure Changed() => FailureFor(RetainedSandboxRemovalRefusal.Changed);

        private static bool CanonicalId(string? value) =>
            Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty &&
            string.Equals(id.ToString("N"), value, StringComparison.Ordinal);
        private static bool Missing(string path)
        {
            try { _ = File.GetAttributes(path); return false; }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        private static bool ExactFields(Stream record)
        {
            using var json = JsonDocument.Parse(record);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
            var fields = json.RootElement.EnumerateObject().Select(item => item.Name).ToArray();
            return fields.Length == ownershipFields.Length &&
                new HashSet<string>(fields, StringComparer.Ordinal).SetEquals(ownershipFields);
        }
        private static string Canonical(string path, string parameter)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\\", StringComparison.Ordinal))
                throw new ArgumentException("Retained sandbox storage requires a fully qualified local path.", parameter);
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            if (Path.GetFullPath(trimmed) != trimmed)
                throw new ArgumentException("Retained sandbox storage requires a canonical path.", parameter);
            return trimmed;
        }
        private static bool AtOrBelow(string path, string parent)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        private static int HResult(int error) => unchecked((int)(0x80070000u | (uint)error));

        private sealed record Held(string Path, SafeFileHandle Handle, RetainedSandboxStorageObject Description);
        private sealed class Inspection(
            Guid id, RetainedSandboxStorageEntry entry, List<Held> objects, List<IDisposable> handles) : IDisposable
        {
            public Guid Id { get; } = id;
            public RetainedSandboxStorageEntry Entry { get; } = entry;
            public List<Held> Objects { get; } = objects;
            public void Dispose() => DisposeReverse(handles);
        }
        private sealed class RemovalLock(Inspection inspection) : IRetainedSandboxRemovalLock
        {
            public RetainedSandboxRemovalResult DeleteAndVerify()
            {
                long removed = 0; int deleted = 0; int? error = null;
                try
                {
                    foreach (var item in inspection.Objects)
                    {
                        long bytes = 0;
                        if (!item.Description.IsDirectory)
                        {
                            if (GetFileInformationByHandleEx(item.Handle, 1, out FileStandardInformation standard,
                                Marshal.SizeOf<FileStandardInformation>()))
                            {
                                if (standard.NumberOfLinks != 1)
                                { error = HResult(1142); break; }
                                bytes = standard.AllocationSize;
                            }
                            else { error = HResult(Marshal.GetLastWin32Error()); break; }
                        }
                        var disposition = new FileDispositionInformation { DeleteFile = 1 };
                        if (!SetFileInformationByHandle(item.Handle, 4, ref disposition,
                            Marshal.SizeOf<FileDispositionInformation>()))
                        { error = HResult(Marshal.GetLastWin32Error()); break; }
                        item.Handle.Dispose();
                        if (!Absent(item.Path, out error)) break;
                        deleted++; removed += bytes;
                    }
                }
                finally { inspection.Dispose(); }
                var complete = deleted == inspection.Objects.Count && error is null;
                return new(inspection.Id, complete ? RetainedSandboxRemovalOutcome.Removed :
                    deleted == 0 ? RetainedSandboxRemovalOutcome.Failed : RetainedSandboxRemovalOutcome.Incomplete,
                    RetainedSandboxRemovalRefusal.None, removed, complete ? 0 : Remaining(inspection.Objects), error);
            }
            public void Dispose() => inspection.Dispose();

            private static bool Absent(string path, out int? error)
            {
                var handle = CreateFile(path, 0x80, FileShare.Read | FileShare.Write | FileShare.Delete,
                    IntPtr.Zero, FileMode.Open, safeFlags, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    var code = Marshal.GetLastWin32Error(); handle.Dispose();
                    error = code is 2 or 3 ? null : HResult(code);
                    return code is 2 or 3;
                }
                handle.Dispose(); error = HResult(80); return false;
            }
            private static long? Remaining(IEnumerable<Held> objects)
            {
                long total = 0;
                foreach (var item in objects.Where(item => !item.Description.IsDirectory))
                {
                    var handle = CreateFile(item.Path, readFile,
                        FileShare.Read | FileShare.Write | FileShare.Delete,
                        IntPtr.Zero, FileMode.Open, safeFlags, IntPtr.Zero);
                    if (handle.IsInvalid)
                    {
                        var code = Marshal.GetLastWin32Error(); handle.Dispose();
                        if (code is 2 or 3) continue;
                        return null;
                    }
                    using (handle)
                    {
                        if (!GetFileInformationByHandleEx(handle, 1, out FileStandardInformation standard,
                            Marshal.SizeOf<FileStandardInformation>())) return null;
                        total += standard.AllocationSize;
                    }
                }
                return total;
            }
        }
        private sealed class Failure(
            RetainedSandboxRemovalRefusal refusal, RetainedSandboxStorageIssue issue, int? errorCode)
            : IOException("Retained sandbox storage could not be verified.")
        {
            public RetainedSandboxRemovalRefusal Refusal { get; } = refusal;
            public RetainedSandboxStorageIssue Issue { get; } = issue;
            public int? ErrorCode { get; } = errorCode;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInformation
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInformation { public byte DeleteFile; }
    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInformationEx { public uint Flags; }

    private void DeleteDirectoryThroughHandle(SafeFileHandle handle)
    {
        // FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfoEx.
        const int fileDispositionInfoExClass = 21;
        const uint delete = 1;
        const uint posixSemantics = 2;
        const int unsupportedParameter = 87;
        var extended = new FileDispositionInformationEx { Flags = delete | posixSemantics };
        observeRootDeletionDisposition?.Invoke("extended");
        var extendedSucceeded = setExtendedDisposition is null
            ? SetFileInformationByHandle(
                handle, fileDispositionInfoExClass, ref extended,
                Marshal.SizeOf<FileDispositionInformationEx>())
            : setExtendedDisposition(handle);
        if (extendedSucceeded)
            return;

        // The injected seam simulates ERROR_INVALID_PARAMETER from FileDispositionInfoEx.
        var error = setExtendedDisposition is null ? Marshal.GetLastWin32Error() : unsupportedParameter;
        if (error is not (1 or 50 or 87 or 120))
            throw new Win32Exception(error, "The empty private session root could not be removed.");
        observeRootDeletionDisposition?.Invoke("fallback");
        var disposition = new FileDispositionInformation { DeleteFile = 1 };
        var fallbackSucceeded = SetFileInformationByHandle(
            handle, 4, ref disposition, Marshal.SizeOf<FileDispositionInformation>());
        if (!fallbackSucceeded)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "The empty private session root could not be removed.");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileStandardInformation information, int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle handle, int informationClass, ref FileDispositionInformation information, int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle handle, int informationClass,
        ref FileDispositionInformationEx information, int bufferSize);
}
