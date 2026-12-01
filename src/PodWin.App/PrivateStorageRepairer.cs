using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using PodWin.Presentation;

namespace PodWin.App;

[SupportedOSPlatform("windows")]
internal sealed class PrivateStorageRepairer : IPrivateStorageRepairer
{
    private const int seFileObject = 1;
    private const uint ownerSecurityInformation = 0x00000001;
    private const uint daclSecurityInformation = 0x00000004;
    private const uint protectedDaclSecurityInformation = 0x80000000;
    private const uint readControl = 0x00020000;
    private const uint writeDac = 0x00040000;
    private const uint writeOwner = 0x00080000;
    private const uint fileFlagBackupSemantics = 0x02000000;
    private const uint fileFlagOpenReparsePoint = 0x00200000;
    private const int errorFileNotFound = 2;
    private const int errorPathNotFound = 3;
    private readonly string[] approvedPaths;

    public PrivateStorageRepairer(IEnumerable<string> approvedPaths)
    {
        ArgumentNullException.ThrowIfNull(approvedPaths);
        this.approvedPaths = approvedPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .ToArray();
    }

    public async Task<PrivateStorageRepairResult> RepairAsync(
        string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var unapproved = PrivateStorageRepairPolicy.GetRefusal(
            path, approvedPaths, exists: true, isDirectory: true,
            isReparsePoint: false, isOwnedByCurrentUser: true);
        if (unapproved is not null)
            return new(false, unapproved.Value);
        return await Task.Run(() => Repair(path, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    private PrivateStorageRepairResult Repair(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? new SecurityIdentifier(WellKnownSidType.NullSid, null);
        using var handle = CreateFile(
            path, readControl | writeDac | writeOwner,
            FileShare.Read | FileShare.Write | FileShare.Delete,
            FileMode.Open, fileFlagBackupSemantics | fileFlagOpenReparsePoint);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            return new(false, error is errorFileNotFound or errorPathNotFound
                ? PrivateStorageRepairFailure.Missing
                : PrivateStorageRepairFailure.Failed);
        }
        if (!GetFileInformationByHandle(handle, out var information))
            return new(false, PrivateStorageRepairFailure.Failed);
        var isDirectory = (information.Attributes & (uint)FileAttributes.Directory) != 0;
        var isReparse = (information.Attributes & (uint)FileAttributes.ReparsePoint) != 0;
        if (!isDirectory)
            return new(false, PrivateStorageRepairFailure.NotDirectory);
        if (isReparse)
            return new(false, PrivateStorageRepairFailure.ReparsePoint);

        SecurityIdentifier? owner = null;
        var ownerDescriptor = IntPtr.Zero;
        try
        {
            var ownerError = GetSecurityInfo(
                handle, seFileObject, ownerSecurityInformation,
                out var ownerSid, out _, out _, out _, out ownerDescriptor);
            if (ownerError != 0)
                return new(false, PrivateStorageRepairFailure.Failed);
            owner = new SecurityIdentifier(ownerSid);
            var refusal = PrivateStorageRepairPolicy.GetRefusal(
                path, approvedPaths, exists: true, isDirectory, isReparse,
                user.Equals(owner));
            if (refusal is not null)
                return new(false, refusal.Value, GetAccountName(owner));
        }
        finally
        {
            if (ownerDescriptor != IntPtr.Zero)
                LocalFree(ownerDescriptor);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var security = CreatePrivateDirectorySecurity(user);
        var descriptor = security.GetSecurityDescriptorBinaryForm();
        var pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var baseAddress = pinned.AddrOfPinnedObject();
            var ownerOffset = Marshal.ReadInt32(baseAddress, 4);
            var daclOffset = Marshal.ReadInt32(baseAddress, 16);
            if ((Marshal.ReadInt16(baseAddress, 2) & 0x8000) == 0 ||
                ownerOffset <= 0 || daclOffset <= 0)
                return new(false, PrivateStorageRepairFailure.Failed);
            var error = SetSecurityInfo(
                handle, seFileObject,
                ownerSecurityInformation | daclSecurityInformation | protectedDaclSecurityInformation,
                IntPtr.Add(baseAddress, ownerOffset), IntPtr.Zero,
                IntPtr.Add(baseAddress, daclOffset), IntPtr.Zero);
            if (error != 0)
                return new(false, PrivateStorageRepairFailure.Failed);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return new(false, PrivateStorageRepairFailure.Failed);
        }
        finally
        {
            pinned.Free();
        }

        try
        {
            PrivateSessionStorage.ValidatePrivateDirectory(path, user);
            return new(true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return new(false, PrivateStorageRepairFailure.Failed);
        }
    }

    private static string GetAccountName(SecurityIdentifier owner)
    {
        try { return owner.Translate(typeof(NTAccount)).Value; }
        catch (IdentityNotMappedException) { return owner.Value; }
        catch (SystemException) { return owner.Value; }
    }

    private static DirectorySecurity CreatePrivateDirectorySecurity(SecurityIdentifier user)
    {
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static SafeFileHandle CreateFile(
        string path, uint access, FileShare share, FileMode mode, uint flags)
    {
        var fullPath = Path.GetFullPath(path);
        var win32Path = fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath[2..]
            : @"\\?\" + fullPath;
        return CreateFileW(win32Path, access, share, IntPtr.Zero, mode, flags, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, FileShare share, IntPtr security, FileMode disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle handle, out FileInformation information);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetSecurityInfo(
        SafeFileHandle handle, int objectType, uint securityInformation,
        out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl,
        out IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SetSecurityInfo(
        SafeFileHandle handle, int objectType, uint securityInformation,
        IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
