using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

[SupportedOSPlatform("windows")]
internal sealed partial class PrivateSessionStorage :
    ISessionStorage, IRetainedSessionProbeProvider, IEmptyPrivateSessionRootRemover
{
    // The 14-field version-2 record is normally well under 1 KiB; 4 KiB bounds path/name variation.
    private const int maximumOwnershipRecordBytes = 4 * 1024;
    private const int fileStreamInfoClass = 7;
    private const int fileIdBothDirectoryInformationClass = 37;
    private const int maximumStreamInfoBytes = 64 * 1024;
    private const int maximumDirectoryInfoBytes = 64 * 1024;
    private const string runtimeDiskName = "storage.vhdx";
    private const string runtimeSwapName = "swap.vhdx";
    private const string accessPolicyPathKey = "PodWin.PrivateSessionStorage.AccessPolicyPath";
    private const int invalidPrivateAncestorHResult = unchecked((int)0x80071128u);
    private const string invalidOwnershipRecordMessage = "The PodWin ownership record is invalid.";
    private const string defaultRetainedSessionExistsMessage =
        "A retained PodWin session already exists on this PC. Choose Reconnect to use it. " +
        "To start a new session instead, first remove the retained session; " +
        "see the Stored data section of the user guide.";

    private readonly string rootPath;
    private readonly string[] privateAncestorPaths;
    private readonly string? unavailableMessage;
    private readonly Func<string, string?>? privatePathUnavailableMessage;
    private readonly string retainedSessionExistsMessage;
    private readonly Action<string, SecurityIdentifier>? validateEmptyRoot;
    private readonly Func<string, SecurityIdentifier, bool>? emptyRootOwnedByCurrentUser;
    private readonly Action? beforeRemoveEmptyRoot;
    private readonly Func<SafeFileHandle, bool>? setExtendedDisposition;
    private readonly Action<string>? observeRootDeletionDisposition;
    private readonly Func<string, IEnumerable<string>> enumerateRoot;
    private readonly object storageAccessGate = new();

    public PrivateSessionStorage(
        string rootPath, IReadOnlyList<string>? privateAncestorPaths = null, string? unavailableMessage = null,
        Func<string, string?>? privatePathUnavailableMessage = null,
        string? retainedSessionExistsMessage = null,
        Action<string, SecurityIdentifier>? validateEmptyRoot = null,
        Func<string, SecurityIdentifier, bool>? emptyRootOwnedByCurrentUser = null,
        Action? beforeRemoveEmptyRoot = null,
        Func<SafeFileHandle, bool>? setExtendedDisposition = null,
        Action<string>? observeRootDeletionDisposition = null,
        Func<string, IEnumerable<string>>? enumerateRoot = null)
    {
        this.rootPath = rootPath;
        this.privateAncestorPaths = privateAncestorPaths?.ToArray() ?? [];
        this.unavailableMessage = unavailableMessage;
        this.privatePathUnavailableMessage = privatePathUnavailableMessage;
        this.retainedSessionExistsMessage = retainedSessionExistsMessage ?? defaultRetainedSessionExistsMessage;
        this.validateEmptyRoot = validateEmptyRoot;
        this.emptyRootOwnedByCurrentUser = emptyRootOwnedByCurrentUser;
        this.beforeRemoveEmptyRoot = beforeRemoveEmptyRoot;
        this.setExtendedDisposition = setExtendedDisposition;
        this.observeRootDeletionDisposition = observeRootDeletionDisposition;
        this.enumerateRoot = enumerateRoot ?? Directory.EnumerateFileSystemEntries;
    }

    public ISessionStorageLease CreateNew(SessionCreationRequest request)
    {
        lock (storageAccessGate)
            return ApplyAccessRepairMessage(() => CreateNewCore(request));
    }

    private Lease CreateNewCore(SessionCreationRequest request)
    {
        var root = GetRootPath();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var handles = PinAncestors(root, user, createMissingPrivateAncestors: true);
        try
        {
            var storagePath = Path.Combine(root, "storage");
            var initialRecord = new OwnershipRecord(
                2, Guid.NewGuid(), user.Value, Path.GetFileName(root),
                request.Name, request.CpuCount, request.MemorySizeInMB, storagePath,
                false, null, null, null, null, null);
            var initialRecordBytes = SerializeOwnershipRecord(initialRecord);
            var security = CreatePrivateDirectorySecurity(user);
            var descriptor = GCHandle.Alloc(security.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
            try
            {
                var attributes = new SecurityAttributes
                {
                    Length = Marshal.SizeOf<SecurityAttributes>(),
                    SecurityDescriptor = descriptor.AddrOfPinnedObject()
                };
                if (!CreateDirectory(root, ref attributes))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 183)
                        ThrowRetainedSessionExistsOrValidationFailure(request);
                    throw new Win32Exception(error, "Private session root creation failed.");
                }
                handles.Add(PinDirectory(root));
                ValidatePrivateDirectory(root, user);
                if (Directory.EnumerateFileSystemEntries(root).Any())
                {
                    ThrowRetainedSessionExistsOrValidationFailure(request);
                    throw new IOException("New session storage was unexpectedly populated.");
                }
                if (!CreateDirectory(storagePath, ref attributes))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 183)
                        ThrowRetainedSessionExistsOrValidationFailure(request);
                    throw new Win32Exception(error, "Private session disk directory creation failed.");
                }
                handles.Add(PinDirectory(storagePath));
                ValidatePrivateDirectory(storagePath, user);
                if (Directory.EnumerateFileSystemEntries(storagePath).Any())
                {
                    ThrowRetainedSessionExistsOrValidationFailure(request);
                    throw new IOException("New session disk storage was unexpectedly populated.");
                }
            }
            finally { descriptor.Free(); }

            var recordPath = Path.Combine(root, "owner-v2.json");
            var recordSecurity = CreatePrivateFileSecurity(user);
            var recordDescriptor = GCHandle.Alloc(recordSecurity.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
            try
            {
                var recordAttributes = new SecurityAttributes
                {
                    Length = Marshal.SizeOf<SecurityAttributes>(),
                    SecurityDescriptor = recordDescriptor.AddrOfPinnedObject()
                };
                SafeFileHandle recordHandle;
                try
                {
                    recordHandle = OpenFile(
                        recordPath, FileAccess.ReadWrite, FileShare.None, FileMode.CreateNew, recordAttributes);
                }
                catch (Win32Exception exception) when (exception.NativeErrorCode is 80 or 183)
                {
                    ThrowRetainedSessionExistsOrValidationFailure(request);
                    throw;
                }
                var record = new FileStream(recordHandle, FileAccess.ReadWrite);
                handles.Add(record);
                ValidatePrivateFile(recordPath, user);
                record.Write(initialRecordBytes);
                record.Flush(true);
            }
            finally { recordDescriptor.Free(); }
            return new Lease(storagePath, request, handles, ready: false, expectedSession: null);
        }
        catch
        {
            DisposeReverse(handles);
            throw;
        }
    }

    public ISessionStorageLease OpenExisting(SessionCreationRequest request)
    {
        lock (storageAccessGate)
            return ApplyAccessRepairMessage(
                () => OpenExistingCore(request, bindPendingDiskIdentity: true));
    }

    public SessionCreationRequest? ReadRetainedSessionRequest()
    {
        lock (storageAccessGate)
            return ApplyAccessRepairMessage(ReadRetainedSessionRequestCore);
    }

    private SessionCreationRequest? ReadRetainedSessionRequestCore()
    {
        var root = GetRootPath();
        if (!Directory.Exists(root))
            return null;
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var handles = PinAncestors(root, user, createMissingPrivateAncestors: false);
        try
        {
            handles.Add(PinDirectory(root));
            ValidatePrivateDirectory(root, user);
            var storagePath = Path.Combine(root, "storage");
            handles.Add(PinDirectory(storagePath));
            ValidatePrivateDirectory(storagePath, user);
            RequireExactEntries(root, ["owner-v2.json", "storage"]);

            var recordHandle = OpenFile(
                Path.Combine(root, "owner-v2.json"), FileAccess.Read, FileShare.None,
                FileMode.Open, allowDirectory: true);
            if (!GetFileInformationByHandle(recordHandle, out var recordInfo) ||
                (recordInfo.Attributes &
                    ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) != 0)
            {
                recordHandle.Dispose();
                throw new IOException(invalidOwnershipRecordMessage);
            }
            var record = new FileStream(recordHandle, FileAccess.Read);
            handles.Add(record);
            ValidatePrivateFile(Path.Combine(root, "owner-v2.json"), user);
            RequireNoNamedStreams(record.SafeFileHandle);
            var ownership = ReadOwnershipRecord(record);
            var request = new SessionCreationRequest(
                ownership.Name, ownership.CpuCount, ownership.MemorySizeInMB);
            if (ownership.SchemaVersion != 2 || ownership.Installation == Guid.Empty ||
                !SessionSetupValidator.IsStructurallyPersistable(request) ||
                !string.Equals(ownership.User, user.Value, StringComparison.Ordinal) ||
                !string.Equals(ownership.ChannelRoot, Path.GetFileName(root), StringComparison.Ordinal) ||
                !string.Equals(ownership.StoragePath, storagePath, StringComparison.Ordinal))
                throw new IOException(invalidOwnershipRecordMessage);
            return request;
        }
        finally
        {
            DisposeReverse(handles);
        }
    }

    public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request)
        => ProbeRetainedSessionWithRepairPath(request).State;

    public RetainedSessionProbeOutcome ProbeRetainedSessionWithRepairPath(
        SessionCreationRequest request)
    {
        lock (storageAccessGate)
        {
            string root = string.Empty;
            try
            {
                root = GetRootPath();
                var attributes = File.GetAttributes(root);
                if ((attributes & FileAttributes.Directory) == 0 ||
                    (attributes & FileAttributes.ReparsePoint) != 0)
                    return new(RetainedSessionProbeResult.Unusable, null);
                if (!enumerateRoot(root).Any())
                    return new(
                        ApplyAccessRepairMessage(() => ProbeEmptyPrivateRoot(root)),
                        null);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return new(RetainedSessionProbeResult.None, null);
            }
            catch (SessionStorageUnavailableException exception)
            {
                return new(RetainedSessionProbeResult.Unknown, exception.RepairablePath);
            }
            catch (UnauthorizedAccessException exception)
            {
                var accessException = AccessPolicyException(root, exception.Message);
                return TryGetAccessRepairMessage(
                    accessException, out _, out var repairPath)
                    ? new(RetainedSessionProbeResult.Unknown, repairPath)
                    : new(RetainedSessionProbeResult.Unknown, null);
            }
            catch (IOException exception) when (IsAccessPolicyException(exception))
            {
                return new(RetainedSessionProbeResult.Unusable, null);
            }
            catch (Exception exception) when (IsNonFatal(exception))
            {
                return new(RetainedSessionProbeResult.Unknown, null);
            }

            try
            {
                using var lease = ApplyAccessRepairMessage(
                    () => OpenExistingCore(request, bindPendingDiskIdentity: false));
                return new(lease.ExpectedSession is not null
                    ? RetainedSessionProbeResult.Reusable
                    : RetainedSessionProbeResult.Unusable, null);
            }
            catch (SessionStorageUnavailableException exception)
            {
                return new(RetainedSessionProbeResult.Unknown, exception.RepairablePath);
            }
            catch (IOException exception) when (IsAccessPolicyException(exception))
            {
                return new(RetainedSessionProbeResult.Unknown, null);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode is 32 or 33)
            {
                return new(RetainedSessionProbeResult.Unknown, null);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or
                Win32Exception or ArgumentException or NotSupportedException)
            {
                return new(RetainedSessionProbeResult.Unusable, null);
            }
            catch (Exception exception) when (IsNonFatal(exception))
            {
                return new(RetainedSessionProbeResult.Unknown, null);
            }
        }
    }

    public string GetEmptyPrivateSessionRootPath() => Path.GetFullPath(GetRootPath());

    public void RemoveEmptyPrivateSessionRoot()
    {
        lock (storageAccessGate)
        {
            var root = GetRootPath();
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A user identity is required.");
            var handles = PinAncestors(root, user, createMissingPrivateAncestors: false);
            try
            {
                using (var handle = OpenEmptyRootForDeletion(root))
                {
                    if (!GetFileInformationByHandle(handle, out var information) ||
                        (information.Attributes &
                            ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) !=
                            (uint)FileAttributes.Directory ||
                        !RequireEmptyDirectory(handle))
                        throw new IOException("The private session root is no longer a private empty directory.");
                    var security = ReadDirectorySecurity(handle);
                    if (!(emptyRootOwnedByCurrentUser is null
                            ? security.Owner?.Equals(user) == true
                            : emptyRootOwnedByCurrentUser(root, user)))
                        throw new IOException("The private session root is no longer owned by the current user.");
                    if (validateEmptyRoot is null)
                        ValidatePrivateDirectory(security, root, user);
                    else
                        validateEmptyRoot(root, user);
                    beforeRemoveEmptyRoot?.Invoke();
                    DeleteDirectoryThroughHandle(handle);
                }
            }
            finally
            {
                DisposeReverse(handles);
            }
        }
    }

    private RetainedSessionProbeResult ProbeEmptyPrivateRoot(string root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var handles = PinAncestors(root, user, createMissingPrivateAncestors: false);
        try
        {
            try
            {
                handles.Add(PinDirectory(root));
                (validateEmptyRoot ?? ValidatePrivateDirectory)(root, user);
                if (!(emptyRootOwnedByCurrentUser ?? IsDirectoryOwnedBy)(root, user) ||
                    Directory.EnumerateFileSystemEntries(root).Any())
                    return RetainedSessionProbeResult.Unusable;
            }
            catch (IOException exception) when (
                IsAccessPolicyException(exception) &&
                !(emptyRootOwnedByCurrentUser ?? IsDirectoryOwnedBy)(root, user))
            {
                return RetainedSessionProbeResult.Unusable;
            }
            return RetainedSessionProbeResult.EmptyPrivateRoot;
        }
        finally
        {
            DisposeReverse(handles);
        }
    }

    private static bool IsDirectoryOwnedBy(string path, SecurityIdentifier user) =>
        user.Equals(new DirectoryInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));

    private static RawSecurityDescriptor ReadDirectorySecurity(SafeFileHandle handle)
    {
        const int ownerSecurityInformation = 1;
        const int daclSecurityInformation = 4;
        var result = GetSecurityInfo(
            handle, 1, ownerSecurityInformation | daclSecurityInformation,
            out _, out _, out _, out _, out var securityDescriptor);
        if (result != 0)
            throw new Win32Exception(result, "The private session root security could not be verified.");
        try
        {
            var length = GetSecurityDescriptorLength(securityDescriptor);
            if (length == 0 || length > maximumDirectoryInfoBytes)
                throw new IOException("The private session root security descriptor is invalid.");
            var bytes = new byte[length];
            Marshal.Copy(securityDescriptor, bytes, 0, bytes.Length);
            return new RawSecurityDescriptor(bytes, 0);
        }
        finally
        {
            LocalFree(securityDescriptor);
        }
    }

    private static bool IsNonFatal(Exception exception) =>
        exception is not OutOfMemoryException and not AccessViolationException and not StackOverflowException;

    private T ApplyAccessRepairMessage<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (IOException exception)
            when (TryGetAccessRepairMessage(exception, out var message, out var repairablePath))
        {
            throw new SessionStorageUnavailableException(message, repairablePath);
        }
    }

    private Lease OpenExistingCore(
        SessionCreationRequest request, bool bindPendingDiskIdentity)
    {
        var root = GetRootPath();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var handles = PinAncestors(root, user, createMissingPrivateAncestors: false);
        try
        {
            handles.Add(PinDirectory(root));
            ValidatePrivateDirectory(root, user);
            var storagePath = Path.Combine(root, "storage");
            handles.Add(PinDirectory(storagePath));
            ValidatePrivateDirectory(storagePath, user);
            RequireExactEntries(root, ["owner-v2.json", "storage"]);

            var recordPath = Path.Combine(root, "owner-v2.json");
            var recordAccess = bindPendingDiskIdentity ? FileAccess.ReadWrite : FileAccess.Read;
            var recordHandle = OpenFile(
                recordPath, recordAccess, FileShare.None, FileMode.Open, allowDirectory: true);
            if (!GetFileInformationByHandle(recordHandle, out var recordInfo) ||
                (recordInfo.Attributes & ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) != 0)
            {
                recordHandle.Dispose();
                throw new IOException(invalidOwnershipRecordMessage);
            }
            var record = new FileStream(recordHandle, recordAccess);
            handles.Add(record);
            ValidatePrivateFile(recordPath, user);
            RequireNoNamedStreams(record.SafeFileHandle);
            var ownership = ReadOwnershipRecord(record);
            ValidateOwnership(ownership, request, root, storagePath, user);

            // swap.vhdx is runtime-transient: it is checked as an ordinary file but never locked or ACL-checked.
            var hasDisk = RequireStorageEntries(storagePath);
            var diskPath = Path.Combine(storagePath, runtimeDiskName);
            if (ownership.DiskName is not null)
            {
                if (!hasDisk)
                    throw new IOException("The retained session disk does not match the recorded disk identity.");
                var disk = PinFile(diskPath, FileShare.Read | FileShare.Write);
                handles.Add(disk);
                var diskInfo = GetFileInformation(disk);
                ValidateRuntimeDisk(diskPath, user);
                if (diskInfo.Volume != ownership.DiskVolume ||
                    diskInfo.IndexHigh != ownership.DiskIndexHigh ||
                    diskInfo.IndexLow != ownership.DiskIndexLow ||
                    ((ulong)diskInfo.SizeHigh << 32 | diskInfo.SizeLow) == 0)
                    throw new IOException("The retained session disk does not match the recorded disk identity.");
            }
            else if (hasDisk)
            {
                // Identity was pending: the runtime has since created the disk. Reconnect binds it under
                // the locked record; a local-only probe validates it without changing retained data.
                var disk = PinFile(diskPath, FileShare.Read | FileShare.Write);
                var bound = false;
                try
                {
                    var diskInfo = GetFileInformation(disk);
                    if (((ulong)diskInfo.SizeHigh << 32 | diskInfo.SizeLow) != 0)
                    {
                        ValidateRuntimeDisk(diskPath, user);
                        if (bindPendingDiskIdentity)
                        {
                            WriteOwnershipRecord(record, ownership with
                            {
                                DiskName = runtimeDiskName,
                                DiskVolume = diskInfo.Volume,
                                DiskIndexHigh = diskInfo.IndexHigh,
                                DiskIndexLow = diskInfo.IndexLow
                            });
                        }
                        handles.Add(disk);
                        bound = true;
                    }
                }
                finally { if (!bound) disk.Dispose(); }
            }

            return new Lease(storagePath, request, handles, ready: true,
                new RuntimeSession(ownership.SessionId!.Value, ownership.Name));
        }
        catch
        {
            DisposeReverse(handles);
            throw;
        }
    }

    private void ThrowRetainedSessionExistsOrValidationFailure(SessionCreationRequest request)
    {
        using var retained = OpenExistingCore(request, bindPendingDiskIdentity: false);
        throw new RetainedSessionStorageExistsException(retainedSessionExistsMessage);
    }

    private string GetRootPath()
    {
        if (unavailableMessage is not null)
            throw new SessionStorageUnavailableException(unavailableMessage);
        var root = Path.GetFullPath(rootPath);
        if (!Path.IsPathFullyQualified(rootPath) || root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Session storage requires a local canonical path.");
        return root;
    }

    private List<IDisposable> PinAncestors(
        string root, SecurityIdentifier user, bool createMissingPrivateAncestors)
    {
        var handles = new List<IDisposable>();
        try
        {
            var privatePaths = privateAncestorPaths
                .Select(path =>
                {
                    var fullPath = Path.GetFullPath(path);
                    if (!Path.IsPathFullyQualified(path) || fullPath.StartsWith(@"\\", StringComparison.Ordinal) ||
                        !root.StartsWith(
                            Path.TrimEndingDirectorySeparator(fullPath) + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Session storage requires approved local private ancestors.");
                    return fullPath;
                })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ancestors = new Stack<string>();
            for (var parent = Directory.GetParent(root); parent is not null; parent = parent.Parent)
                ancestors.Push(parent.FullName);
            foreach (var ancestor in ancestors)
            {
                if (privatePaths.Remove(ancestor))
                {
                    PinPrivateAncestor(ancestor, user, createMissingPrivateAncestors, handles,
                        privatePathUnavailableMessage?.Invoke(ancestor));
                    continue;
                }
                handles.Add(PinDirectory(ancestor));
            }
            if (privatePaths.Count != 0)
                throw new IOException("Session storage requires approved ancestry.");
            return handles;
        }
        catch
        {
            DisposeReverse(handles);
            throw;
        }
    }

    private static void PinPrivateAncestor(
        string path, SecurityIdentifier user, bool createMissing, List<IDisposable> handles,
        string? unavailableMessage)
    {
        if (!Directory.Exists(path))
        {
            if (!createMissing)
                throw new IOException("Private session storage ancestry is missing.");
            CreatePrivateAncestor(path, user);
        }
        handles.Add(PinDirectory(path));
        try
        {
            ValidatePrivateDirectory(path, user);
        }
        catch (IOException exception) when (
            unavailableMessage is not null && IsAccessPolicyException(exception))
        {
            throw new SessionStorageUnavailableException(
                unavailableMessage, Path.GetFullPath(path));
        }
    }

    private static void CreatePrivateAncestor(string path, SecurityIdentifier user)
    {
        var security = CreatePrivateDirectorySecurity(user);
        var descriptor = GCHandle.Alloc(security.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = descriptor.AddrOfPinnedObject()
            };
            if (!CreateDirectory(path, ref attributes))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 183)
                    throw new Win32Exception(error, "Private session storage parent creation failed.");
            }
        }
        finally { descriptor.Free(); }
    }

    private static DirectorySecurity CreatePrivateDirectorySecurity(SecurityIdentifier user)
    {
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static void ValidateOwnership(
        OwnershipRecord ownership, SessionCreationRequest request, string root, string storagePath, SecurityIdentifier user)
    {
        if (ownership.SchemaVersion != 2 || !ownership.Ready || ownership.Installation == Guid.Empty ||
            !string.Equals(ownership.User, user.Value, StringComparison.Ordinal) ||
            !string.Equals(ownership.ChannelRoot, Path.GetFileName(root), StringComparison.Ordinal) ||
            !string.Equals(ownership.Name, request.Name, StringComparison.Ordinal) ||
            ownership.CpuCount != request.CpuCount || ownership.MemorySizeInMB != request.MemorySizeInMB ||
            !string.Equals(ownership.StoragePath, storagePath, StringComparison.Ordinal) ||
            ownership.SessionId is null or < 0)
            throw new IOException(invalidOwnershipRecordMessage);

        // Disk identity is either entirely pending (runtime disk not created yet) or entirely bound.
        var pending = ownership.DiskName is null && ownership.DiskVolume is null &&
            ownership.DiskIndexHigh is null && ownership.DiskIndexLow is null;
        var bound = string.Equals(ownership.DiskName, runtimeDiskName, StringComparison.Ordinal) &&
            ownership.DiskVolume is not null && ownership.DiskIndexHigh is not null &&
            ownership.DiskIndexLow is not null;
        if (!pending && !bound)
            throw new IOException(invalidOwnershipRecordMessage);
    }

    /// <summary>
    /// Requires storage.vhdx and swap.vhdx to be ordinary files, and nothing in the storage folder to be a link.
    /// Returns whether storage.vhdx is present.
    /// </summary>
    /// <remarks>
    /// The folder is WSLc's own. The first VHD volume adds a folder "volumes", which stays when the volume is deleted
    /// (src/windows/wslcsession/WSLCVhdVolume.cpp at tag 3.1.0), and a later WSLc may keep more there. A name that PodWin
    /// doesn't know is no reason to refuse the session: that locks the person out of every container in it.
    /// </remarks>
    private static bool RequireStorageEntries(string storagePath)
    {
        var hasDisk = false;
        foreach (var entry in Directory.EnumerateFileSystemEntries(storagePath))
        {
            var name = Path.GetFileName(entry);
            var isDisk = string.Equals(name, runtimeDiskName, StringComparison.OrdinalIgnoreCase);
            var isKnownFile = isDisk || string.Equals(name, runtimeSwapName, StringComparison.OrdinalIgnoreCase);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(entry); }
            catch (FileNotFoundException) when (!isDisk) { continue; } // transient swap deleted at idle teardown
            if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                (isKnownFile && (attributes & FileAttributes.Directory) != 0))
                throw new IOException("Session storage files must be ordinary files without reparse points.");
            if (!isKnownFile && (attributes & FileAttributes.Directory) != 0)
                RequireNoLinks(entry);
            hasDisk |= isDisk;
        }
        return hasDisk;
    }

    private static void RequireNoLinks(string folder)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(entry); }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Session storage must not contain reparse points.");
            if ((attributes & FileAttributes.Directory) != 0)
                RequireNoLinks(entry);
        }
    }

    private static void ValidateRuntimeDisk(string path, SecurityIdentifier user)
    {
        var security = new FileInfo(path).GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().ToArray();
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var userRules = rules.Where(rule => user.Equals(rule.IdentityReference)).ToArray();
        var otherRules = rules.Where(rule => !user.Equals(rule.IdentityReference)).ToArray();
        if (!security.AreAccessRulesProtected || !user.Equals(security.GetOwner(typeof(SecurityIdentifier))) ||
            rules.Any(rule => rule.AccessControlType != AccessControlType.Allow) ||
            userRules.Length != 1 || userRules[0].FileSystemRights != FileSystemRights.FullControl ||
            otherRules.Length > 1 ||
            otherRules.Any(rule => !administrators.Equals(rule.IdentityReference)))
            throw AccessPolicyException(
                path, "Session storage file does not have the required private access policy.");
    }

    private static OwnershipRecord ReadOwnershipRecord(FileStream record)
    {
        if (record.Length is <= 0 or > maximumOwnershipRecordBytes)
            throw new IOException(invalidOwnershipRecordMessage);
        record.Position = 0;
        try
        {
            return JsonSerializer.Deserialize<OwnershipRecord>(record)
                ?? throw new IOException(invalidOwnershipRecordMessage);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new IOException(invalidOwnershipRecordMessage);
        }
    }

    private static byte[] SerializeOwnershipRecord(OwnershipRecord ownership)
    {
        byte[] bytes;
        try
        {
            bytes = JsonSerializer.SerializeToUtf8Bytes(ownership);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new IOException(invalidOwnershipRecordMessage);
        }
        if (bytes.Length > maximumOwnershipRecordBytes)
            throw new IOException(invalidOwnershipRecordMessage);
        return bytes;
    }

    private static void WriteOwnershipRecord(FileStream record, OwnershipRecord ownership)
    {
        var bytes = SerializeOwnershipRecord(ownership);
        record.SetLength(0);
        record.Position = 0;
        record.Write(bytes);
        record.Flush(true);
    }

    private static void RequireNoNamedStreams(SafeFileHandle handle)
    {
        var buffer = Marshal.AllocHGlobal(maximumStreamInfoBytes);
        try
        {
            if (!GetFileInformationByHandleEx(handle, fileStreamInfoClass, buffer, maximumStreamInfoBytes))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "The PodWin ownership record streams could not be verified.");

            var offset = 0;
            while (true)
            {
                if (offset > maximumStreamInfoBytes - 24)
                    throw new IOException("The PodWin ownership record stream list is invalid.");
                var nextOffset = Marshal.ReadInt32(buffer, offset);
                var nameLength = Marshal.ReadInt32(buffer, offset + 4);
                if (nameLength < 0 || (nameLength & 1) != 0 || nameLength > maximumStreamInfoBytes - offset - 24)
                    throw new IOException("The PodWin ownership record stream list is invalid.");
                var streamName = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset + 24), nameLength / 2)
                    ?? throw new IOException("The PodWin ownership record stream list is invalid.");
                if (!string.Equals(streamName, "::$DATA", StringComparison.Ordinal))
                    throw new IOException("The PodWin ownership record has an unexpected named stream.");
                if (nextOffset == 0)
                    return;
                if (nextOffset < 24 + nameLength || nextOffset > maximumStreamInfoBytes - offset)
                    throw new IOException("The PodWin ownership record stream list is invalid.");
                offset += nextOffset;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void RequireExactEntries(string path, IReadOnlyCollection<string> expected)
    {
        var entries = Directory.EnumerateFileSystemEntries(path)
            .Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        if (!entries.SetEquals(expected))
            throw new IOException("Session storage contains unexpected or missing entries.");
    }

    internal static void ValidatePrivateDirectory(string path, SecurityIdentifier user)
    {
        var security = new DirectoryInfo(path).GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().ToArray();
        if (!security.AreAccessRulesProtected || !user.Equals(security.GetOwner(typeof(SecurityIdentifier))) ||
            rules.Length != 1 || !user.Equals(rules[0].IdentityReference) ||
            rules[0].AccessControlType != AccessControlType.Allow ||
            rules[0].FileSystemRights != FileSystemRights.FullControl ||
            rules[0].InheritanceFlags !=
                (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) ||
            rules[0].PropagationFlags != PropagationFlags.None)
            throw AccessPolicyException(
                path, "Session storage does not have the required private access policy.");
    }

    private static void ValidatePrivateDirectory(
        RawSecurityDescriptor security, string path, SecurityIdentifier user)
    {
        if (security.Owner?.Equals(user) != true ||
            (security.ControlFlags & ControlFlags.DiscretionaryAclProtected) == 0 ||
            security.DiscretionaryAcl is not { Count: 1 } rules ||
            rules[0] is not CommonAce rule ||
            !user.Equals(rule.SecurityIdentifier) ||
            rule.AceType != AceType.AccessAllowed ||
            rule.AccessMask != (int)FileSystemRights.FullControl ||
            rule.AceFlags != (AceFlags.ContainerInherit | AceFlags.ObjectInherit))
            throw AccessPolicyException(
                path, "Session storage does not have the required private access policy.");
    }

    private static void ValidatePrivateFile(string path, SecurityIdentifier user)
    {
        var security = new FileInfo(path).GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().ToArray();
        if (!security.AreAccessRulesProtected || !user.Equals(security.GetOwner(typeof(SecurityIdentifier))) ||
            rules.Length != 1 || !user.Equals(rules[0].IdentityReference) ||
            rules[0].AccessControlType != AccessControlType.Allow ||
            rules[0].FileSystemRights != FileSystemRights.FullControl)
            throw AccessPolicyException(
                path, "Session storage file does not have the required private access policy.");
    }

    private static FileSecurity CreatePrivateFileSecurity(SecurityIdentifier user)
    {
        var security = new FileSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private static SafeFileHandle PinDirectory(string path)
    {
        var handle = CreateFile(path, 0x80000000, FileShare.Read | FileShare.Write, IntPtr.Zero,
            FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, "Session storage ancestry could not be locked.");
        }
        if (!GetFileInformationByHandle(handle, out var information) ||
            (information.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ||
            (information.Attributes & (uint)FileAttributes.Directory) == 0)
        {
            handle.Dispose();
            throw new IOException(
                "Session storage ancestry must contain only ordinary directories.",
                invalidPrivateAncestorHResult);
        }
        return handle;
    }

    private static SafeFileHandle OpenEmptyRootForDeletion(string path)
    {
        const uint delete = 0x00010000;
        const uint readControl = 0x00020000;
        const uint fileListDirectory = 1;
        var handle = CreateFile(
            path, delete | readControl | fileListDirectory,
            FileShare.Read | FileShare.Write | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, "The empty private session root could not be opened safely.");
        }
        return handle;
    }

    private static bool RequireEmptyDirectory(SafeFileHandle handle)
    {
        var buffer = Marshal.AllocHGlobal(maximumDirectoryInfoBytes);
        try
        {
            var status = NtQueryDirectoryFile(
                handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var ioStatus,
                buffer, maximumDirectoryInfoBytes, fileIdBothDirectoryInformationClass,
                0, IntPtr.Zero, 1);
            if (status == unchecked((int)0x80000006u))
                return true;
            if (status < 0)
                throw new Win32Exception(
                    status, "The private session root contents could not be verified.");
            var populated = Math.Min(
                checked((int)ioStatus.Information.ToUInt64()), maximumDirectoryInfoBytes);
            var offset = 0;
            while (offset < populated)
            {
                if (offset > populated - 104)
                    throw new IOException("The private session root directory list is invalid.");
                var nextOffset = Marshal.ReadInt32(buffer, offset);
                var nameLength = Marshal.ReadInt32(buffer, offset + 60);
                if (nameLength < 0 || nameLength > populated - offset - 104 ||
                    (nameLength & 1) != 0)
                    throw new IOException("The private session root directory list is invalid.");
                var name = Marshal.PtrToStringUni(
                    IntPtr.Add(buffer, offset + 104), nameLength / 2);
                if (name is not "." and not "..")
                    return false;
                if (nextOffset == 0)
                    break;
                if (nextOffset < 104 + nameLength ||
                    nextOffset > populated - offset)
                    throw new IOException("The private session root directory list is invalid.");
                offset += nextOffset;
            }
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static SafeFileHandle PinFile(string path, FileShare share)
    {
        var handle = OpenFile(path, FileAccess.Read, share, FileMode.Open);
        if (!GetFileInformationByHandle(handle, out var information) ||
            (information.Attributes & ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) != 0)
        {
            handle.Dispose();
            throw new IOException("Session storage files must be ordinary files without reparse points.");
        }
        return handle;
    }

    private static SafeFileHandle OpenFile(
        string path, FileAccess access, FileShare share, FileMode mode,
        SecurityAttributes? securityAttributes = null, bool allowDirectory = false)
    {
        var desiredAccess = access == FileAccess.ReadWrite ? 0xC0000000u : 0x80000000u;
        var attributesPointer = IntPtr.Zero;
        if (securityAttributes is not null)
        {
            attributesPointer = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityAttributes>());
        }
        SafeFileHandle handle;
        try
        {
            if (securityAttributes is not null)
                Marshal.StructureToPtr(securityAttributes.Value, attributesPointer, false);
            var flags = 0x00200000u | (allowDirectory ? 0x02000000u : 0u);
            handle = CreateFile(path, desiredAccess, share, attributesPointer, mode, flags, IntPtr.Zero);
        }
        finally
        {
            if (attributesPointer != IntPtr.Zero)
                Marshal.FreeHGlobal(attributesPointer);
        }
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, "Session storage file could not be opened safely.");
        }
        return handle;
    }

    private static string Win32Path(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath[2..]
            : @"\\?\" + fullPath;
    }

    private static bool CreateDirectory(string path, ref SecurityAttributes attributes) =>
        CreateDirectoryW(Win32Path(path), ref attributes);

    private static SafeFileHandle CreateFile(
        string path, uint access, FileShare share, IntPtr attributes, FileMode disposition,
        uint flags, IntPtr template) =>
        CreateFileW(Win32Path(path), access, share, attributes, disposition, flags, template);

    private static FileInformation GetFileInformation(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var information))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Session storage file identity could not be read.");
        return information;
    }

    private static void DisposeReverse(List<IDisposable> handles)
    {
        foreach (var handle in handles.AsEnumerable().Reverse())
            handle.Dispose();
        handles.Clear();
    }

    private bool TryGetAccessRepairMessage(
        IOException exception, out string message, out string? repairablePath)
    {
        repairablePath = null;
        message = string.Empty;
        if (exception.Data[accessPolicyPathKey] is not string path)
            return false;
        message = privatePathUnavailableMessage?.Invoke(path) ?? string.Empty;
        if (string.IsNullOrEmpty(message))
            return false;
        var approved = privateAncestorPaths.Append(rootPath);
        if (IsSamePath(path, approved))
            repairablePath = Path.GetFullPath(path);
        return !string.IsNullOrEmpty(message);
    }

    private static bool IsSamePath(string path, IEnumerable<string> approvedPaths) =>
        approvedPaths.Any(candidate =>
        {
            try
            {
                return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate)),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (
                exception is ArgumentException or IOException or NotSupportedException)
            {
                return false;
            }
        });

    private static bool IsAccessPolicyException(IOException exception) =>
        exception.Data[accessPolicyPathKey] is string;

    private static IOException AccessPolicyException(string path, string message)
    {
        var exception = new IOException(message);
        exception.Data[accessPolicyPathKey] = path;
        return exception;
    }

    private sealed class Lease : ISessionStorageLease
    {
        private readonly SessionCreationRequest request;
        private readonly List<IDisposable> handles;
        private readonly FileStream record;
        private bool ready;
        public RuntimeSession? ExpectedSession { get; private set; }

        public Lease(
            string storagePath, SessionCreationRequest request, List<IDisposable> handles,
            bool ready, RuntimeSession? expectedSession)
        {
            StoragePath = storagePath;
            this.request = request;
            this.handles = handles;
            this.ready = ready;
            ExpectedSession = expectedSession;
            record = handles.OfType<FileStream>().Single();
        }

        public string StoragePath { get; }

        public void MarkReady(RuntimeSession session)
        {
            if (ready)
                throw new InvalidOperationException("Retained session storage is already validated.");
            ArgumentNullException.ThrowIfNull(session);
            if (session.Id < 0 || !string.Equals(session.Name, request.Name, StringComparison.Ordinal))
                throw new IOException("The registered session does not match the retained storage request.");
            // The runtime creates storage.vhdx lazily (first command) and owns its ACL; it is never rewritten here.
            var hasDisk = RequireStorageEntries(StoragePath);
            var diskPath = Path.Combine(StoragePath, runtimeDiskName);
            SafeFileHandle? disk = null;
            try
            {
                FileInformation? information = null;
                if (hasDisk)
                {
                    disk = PinFile(diskPath, FileShare.Read | FileShare.Write);
                    var read = GetFileInformation(disk);
                    if (((ulong)read.SizeHigh << 32 | read.SizeLow) != 0)
                        information = read;
                    else
                    {
                        disk.Dispose();
                        disk = null;
                    }
                }
                record.Position = 0;
                var initial = ReadOwnershipRecord(record);
                WriteOwnershipRecord(record, initial with
                {
                    Ready = true,
                    DiskName = information is null ? null : runtimeDiskName,
                    DiskVolume = information?.Volume,
                    DiskIndexHigh = information?.IndexHigh,
                    DiskIndexLow = information?.IndexLow,
                    SessionId = session.Id
                });
                if (disk is not null)
                    handles.Add(disk);
                ExpectedSession = session;
                ready = true;
            }
            catch
            {
                disk?.Dispose();
                throw;
            }
        }

        public void Rebind(RuntimeSession session)
        {
            ArgumentNullException.ThrowIfNull(session);
            if (!ready)
                throw new InvalidOperationException("Retained session storage is not validated.");
            if (session.Id < 0 || !string.Equals(session.Name, request.Name, StringComparison.Ordinal))
                throw new IOException("The registered session does not match the retained storage request.");
            record.Position = 0;
            var current = ReadOwnershipRecord(record);
            // Only SessionId changes; the bound or pending disk identity and all other fields are preserved.
            WriteOwnershipRecord(record, current with { SessionId = session.Id });
            ExpectedSession = session;
        }

        public void Dispose() => DisposeReverse(handles);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, IntPtr information, int bufferSize);

    private sealed record OwnershipRecord(
        int SchemaVersion,
        Guid Installation,
        string User,
        string ChannelRoot,
        string Name,
        uint CpuCount,
        uint MemorySizeInMB,
        string StoragePath,
        bool Ready,
        string? DiskName,
        uint? DiskVolume,
        uint? DiskIndexHigh,
        uint? DiskIndexLow,
        long? SessionId);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, ref SecurityAttributes attributes);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetSecurityInfo(
        SafeFileHandle handle, int objectType, int securityInfo,
        out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl,
        out IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetSecurityDescriptorLength(IntPtr securityDescriptor);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr LocalFree(IntPtr memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public int Status;
        private int padding;
        public UIntPtr Information;
    }

    [DllImport("ntdll.dll", EntryPoint = "NtQueryDirectoryFile")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryDirectoryFile(
        SafeFileHandle handle, IntPtr eventHandle, IntPtr apcRoutine, IntPtr apcContext,
        out IoStatusBlock ioStatus, IntPtr information, int length, int informationClass,
        byte returnSingleEntry, IntPtr fileName, byte restartScan);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr attributes, FileMode disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
}
