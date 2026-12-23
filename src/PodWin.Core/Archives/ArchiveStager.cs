using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PodWin.Core.Archives;

[SupportedOSPlatform("windows")]
public sealed class ArchiveStager : IArchiveStager
{
    internal const string ActiveLockName = ".podwin-stage-active";
    internal const string StagedFileName = "archive";
    internal const string StorePackageFamilyName = "MightyB.PodWin_d0y5j9g26c5nc";
    private const FileSystemRights genericWrite = (FileSystemRights)0x40000000;
    private const FileSystemRights genericAll = (FileSystemRights)0x10000000;
    private readonly string root;
    private readonly long maximumArchiveBytes;
    private readonly IProgress<ArchiveCopyProgress>? progress;
    private readonly Func<PinnedArchiveSource, Stream> openSource;
    private readonly Action<string, DirectorySecurity> createPrivateDirectory;
    private readonly Action<string, SecurityIdentifier, SecurityIdentifier> validatePrivateRoot;
    private static readonly SemaphoreSlim gate = new(1, 1);
    internal bool ProvisionPrivateCache { get; init; }

    // Test seam: runs immediately before the stale sweep deletes a staged file, while its active lock is held.
    internal Action<string>? BeforeStaleStagedFileDelete { get; init; }

    public ArchiveStager(
        string stagingRoot,
        long maximumArchiveBytes,
        IProgress<ArchiveCopyProgress>? progress = null)
        : this(
            stagingRoot,
            maximumArchiveBytes,
            progress,
            source => source.OpenReadStream(),
            null,
            null)
    {
    }

    internal ArchiveStager(
        string stagingRoot,
        long maximumArchiveBytes,
        IProgress<ArchiveCopyProgress>? progress,
        Func<PinnedArchiveSource, Stream> openSource,
        Action<string, DirectorySecurity>? createPrivateDirectory = null,
        Action<string, SecurityIdentifier, SecurityIdentifier>? validatePrivateRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingRoot);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumArchiveBytes);
        ArgumentNullException.ThrowIfNull(openSource);
        root = Path.GetFullPath(stagingRoot);
        this.maximumArchiveBytes = maximumArchiveBytes;
        this.progress = progress;
        this.openSource = openSource;
        this.createPrivateDirectory = createPrivateDirectory ?? CreatePrivateDirectory;
        this.validatePrivateRoot = validatePrivateRoot ?? ValidatePrivateRoot;
    }

    public async Task<ArchiveStageResult> StageAsync(
        PinnedArchiveSource source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return await RunOperationAsync(
                (operationPath, ownsOperation) => StageIntoAsync(source, operationPath, ownsOperation, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Stages a file that PodWin writes itself. <paramref name="write"/> gets the new private file and returns None, or the
    /// reason why it could not write the file. Anything but None deletes the file again.
    /// </summary>
    internal async Task<ArchiveStageResult> StageAsync(
        Func<FileStream, CancellationToken, Task<ArchiveStageFailure>> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        return await RunOperationAsync(
                (operationPath, ownsOperation) =>
                    StageWriteIntoAsync(write, operationPath, ownsOperation, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ArchiveStageResult> RunOperationAsync(
        Func<string, bool, Task<ArchiveStageResult>> stageInto,
        CancellationToken cancellationToken)
    {
        string operationPath = string.Empty;
        bool ownsOperation = false;
        bool acquiredGate = false;
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquiredGate = true;
            EnsurePrivateRoot();
            var staleCleanup = CleanupStaleOperations();
            if (staleCleanup.State == ArchiveCleanupState.Failed)
                return new(ArchiveStageFailure.Failed, CleanupResult: staleCleanup);

            do
            {
                operationPath = Path.Combine(root, Guid.NewGuid().ToString("N"));
            }
            while (Directory.Exists(operationPath));

            Directory.CreateDirectory(operationPath);
            ownsOperation = true;
            return await stageInto(operationPath, ownsOperation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var cleanup = ownsOperation
                ? CleanupOperation(operationPath)
                : new(ArchiveCleanupState.NotNeeded);
            return new(ArchiveStageFailure.Canceled, CleanupResult: cleanup);
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or Win32Exception)
        {
            var cleanup = ownsOperation
                ? CleanupOperation(operationPath)
                : new(ArchiveCleanupState.NotNeeded);
            return new(ArchiveStageFailure.Failed, CleanupResult: cleanup);
        }
        finally
        {
            if (acquiredGate)
                gate.Release();
        }
    }

    internal async Task<ArchiveStageResult> StageIntoAsync(
        PinnedArchiveSource source,
        string operationPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationPath);
        return await StageIntoAsync(
                source, Path.GetFullPath(operationPath), ownsOperation: false, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ArchiveStageResult> StageIntoAsync(
        PinnedArchiveSource source,
        string operationPath,
        bool ownsOperation,
        CancellationToken cancellationToken)
    {
        FileStream? activeLock = null;
        bool ownsStagedFile = false;
        string stagedPath = Path.Combine(operationPath, StagedFileName);
        ArchiveStageResult? success = null;
        ArchiveStageFailure failure = ArchiveStageFailure.Failed;
        ArchiveCleanupResult cleanup = new(ArchiveCleanupState.NotNeeded);
        bool transferredOwnership = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOperationDirectory(operationPath);
            activeLock = new FileStream(
                Path.Combine(operationPath, ActiveLockName),
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                1,
                FileOptions.Asynchronous);

            await using var input = openSource(source);
            if (!input.CanSeek)
                throw new IOException("The pinned archive source is not seekable.");
            input.Position = 0;
            long totalBytes = input.CanSeek
                ? input.Length
                : maximumArchiveBytes;
            long boundedTotal = Math.Min(totalBytes, maximumArchiveBytes);
            if (input.CanSeek && totalBytes > maximumArchiveBytes)
            {
                failure = ArchiveStageFailure.TooLarge;
                goto Complete;
            }

            ReportProgress(new(0, boundedTotal));
            await using (var output = new FileStream(
                       stagedPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       81_920,
                       FileOptions.Asynchronous))
            {
                ownsStagedFile = true;
                var buffer = new byte[81_920];
                long copied = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (count == 0)
                        break;
                    if (copied > maximumArchiveBytes - count)
                    {
                        failure = ArchiveStageFailure.TooLarge;
                        break;
                    }
                    await output.WriteAsync(
                            buffer.AsMemory(0, count),
                            cancellationToken)
                        .ConfigureAwait(false);
                    copied += count;
                    ReportProgress(new(copied, Math.Max(copied, boundedTotal)));
                }

                if (failure == ArchiveStageFailure.TooLarge)
                    goto Complete;
                if (copied != totalBytes)
                    throw new IOException(
                        $"Pinned archive copy ended after {copied} bytes; expected {totalBytes}.");
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var staged = new StagedArchive(operationPath, stagedPath, activeLock);
            activeLock = null;
            success = new(
                ArchiveStageFailure.None,
                stagedPath,
                staged,
                new(ArchiveCleanupState.NotNeeded));
            transferredOwnership = true;
        }
        catch (OperationCanceledException)
        {
            failure = ArchiveStageFailure.Canceled;
        }
        catch (ArchiveProgressException)
        {
            failure = ArchiveStageFailure.Failed;
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or Win32Exception
            or ObjectDisposedException)
        {
            failure = ArchiveStageFailure.Failed;
        }
        finally
        {
            if (!transferredOwnership)
            {
                bool ownsActiveLock = activeLock is not null;
                if (ownsOperation)
                {
                    cleanup = CleanupOperation(operationPath, activeLock, ownsStagedFile);
                    activeLock = null;
                }
                else if (ownsActiveLock || ownsStagedFile)
                {
                    cleanup = CleanupOwnedArtifacts(
                        operationPath, activeLock, ownsActiveLock, ownsStagedFile);
                    activeLock = null;
                }
            }
        }

    Complete:
        return success ?? new(failure, CleanupResult: cleanup);
    }

    private static async Task<ArchiveStageResult> StageWriteIntoAsync(
        Func<FileStream, CancellationToken, Task<ArchiveStageFailure>> write,
        string operationPath,
        bool ownsOperation,
        CancellationToken cancellationToken)
    {
        FileStream? activeLock = null;
        bool ownsStagedFile = false;
        string stagedPath = Path.Combine(operationPath, StagedFileName);
        ArchiveStageResult? success = null;
        ArchiveStageFailure failure = ArchiveStageFailure.Failed;
        ArchiveCleanupResult cleanup = new(ArchiveCleanupState.NotNeeded);
        bool transferredOwnership = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureOperationDirectory(operationPath);
            activeLock = new FileStream(
                Path.Combine(operationPath, ActiveLockName),
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                1,
                FileOptions.Asynchronous);

            await using (var output = new FileStream(
                       stagedPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       81_920,
                       FileOptions.None))
            {
                ownsStagedFile = true;
                failure = await write(output, cancellationToken).ConfigureAwait(false);
                if (failure == ArchiveStageFailure.None)
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (failure == ArchiveStageFailure.None)
            {
                var staged = new StagedArchive(operationPath, stagedPath, activeLock);
                activeLock = null;
                success = new(
                    ArchiveStageFailure.None,
                    stagedPath,
                    staged,
                    new(ArchiveCleanupState.NotNeeded));
                transferredOwnership = true;
            }
        }
        catch (OperationCanceledException)
        {
            failure = ArchiveStageFailure.Canceled;
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or Win32Exception
            or ObjectDisposedException)
        {
            failure = ArchiveStageFailure.Failed;
        }
        finally
        {
            if (!transferredOwnership)
            {
                bool ownsActiveLock = activeLock is not null;
                if (ownsOperation)
                {
                    cleanup = CleanupOperation(operationPath, activeLock, ownsStagedFile);
                    activeLock = null;
                }
                else if (ownsActiveLock || ownsStagedFile)
                {
                    cleanup = CleanupOwnedArtifacts(
                        operationPath, activeLock, ownsActiveLock, ownsStagedFile);
                    activeLock = null;
                }
            }
        }

        return success ?? new(failure, CleanupResult: cleanup);
    }

    private void ReportProgress(ArchiveCopyProgress value)
    {
        try
        {
            progress?.Report(value);
        }
        catch (Exception exception)
        {
            throw new ArchiveProgressException(exception);
        }
    }

    private void EnsurePrivateRoot()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User
            ?? throw new IOException("A current-user identity is required for archive staging.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var parent = Directory.GetParent(root)?.FullName
            ?? throw new IOException("Archive staging requires a parent.");
        if (ProvisionPrivateCache)
        {
            // Store: verify the OS-provided LocalCache before creating its dedicated child.
            var packageCache = Directory.GetParent(parent)?.FullName
                ?? throw new IOException("Missing package cache.");
            ValidatePrivateParent(packageCache, user, PackageFamilyCapability(StorePackageFamilyName));
            if (!Directory.Exists(parent))
                createPrivateDirectory(parent, PrivateSecurity(user, system));
            EnsureOperationDirectory(parent);
            ValidatePrivateRoot(parent, user, system);
        }
        ValidatePrivateParent(parent, user);
        if (!Directory.Exists(root))
            createPrivateDirectory(root, PrivateSecurity(user, system));
        else if (!ProvisionPrivateCache)
        {
            EnsureOperationDirectory(root);
            new DirectoryInfo(root).SetAccessControl(PrivateSecurity(user, system));
        }
        EnsureOperationDirectory(root);
        validatePrivateRoot(root, user, system);
    }

    private static DirectorySecurity PrivateSecurity(SecurityIdentifier user, SecurityIdentifier system)
    {
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            system,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        return security;
    }

    // The package-family capability SID is S-1-15-3 plus the first seven little-endian UInt32 values
    // of the SHA-256 of the lowercase UTF-16LE family name.
    internal static SecurityIdentifier PackageFamilyCapability(string packageFamilyName)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.Unicode.GetBytes(packageFamilyName.ToLowerInvariant()));
        var text = new System.Text.StringBuilder("S-1-15-3");
        for (int index = 0; index < 7; index++)
            text.Append('-').Append(BitConverter.ToUInt32(hash, index * 4));
        return new SecurityIdentifier(text.ToString());
    }

    private static void ValidatePrivateParent(
        string parentPath,
        SecurityIdentifier user,
        SecurityIdentifier? trustedCapability = null)
    {
        if (!Directory.Exists(parentPath) ||
            (File.GetAttributes(parentPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Archive staging root requires an ordinary private parent.");
        }

        ValidateParentPermissions(new DirectoryInfo(parentPath).GetAccessControl(), user, trustedCapability);
    }

    internal static void ValidateParentPermissions(
        DirectorySecurity security,
        SecurityIdentifier user,
        SecurityIdentifier? trustedCapability = null)
    {
        if (!user.Equals(security.GetOwner(typeof(SecurityIdentifier))))
            throw new IOException("Archive staging parent is not owned by the current user.");

        var administrators = new SecurityIdentifier(
            WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        const FileSystemRights mutationRights =
            FileSystemRights.Write |
            FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions |
            FileSystemRights.TakeOwnership |
            genericWrite |
            genericAll;
        bool hasPrivateWriteAccess = security
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule =>
                rule.IdentityReference is SecurityIdentifier identity &&
                rule.AccessControlType == AccessControlType.Allow &&
                (rule.FileSystemRights & mutationRights) != 0 &&
                !identity.Equals(user) &&
                !identity.Equals(system) &&
                !identity.Equals(administrators) &&
                !IsObservedFamilyCapabilityRule(rule, identity, trustedCapability));
        if (hasPrivateWriteAccess)
            throw new IOException("Archive staging parent permits mutation by another identity.");
    }

    // Exactly the two explicit ACEs the OS places on the package LocalCache for its own family capability.
    private static bool IsObservedFamilyCapabilityRule(
        FileSystemAccessRule rule,
        SecurityIdentifier identity,
        SecurityIdentifier? trustedCapability)
    {
        if (trustedCapability is null || !trustedCapability.Equals(identity) || rule.IsInherited)
            return false;
        const InheritanceFlags both = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        return (rule.FileSystemRights == FileSystemRights.FullControl &&
                rule.InheritanceFlags == InheritanceFlags.None &&
                rule.PropagationFlags == PropagationFlags.None) ||
            (rule.FileSystemRights == genericAll &&
                rule.InheritanceFlags == both &&
                rule.PropagationFlags == PropagationFlags.InheritOnly);
    }

    private static void ValidatePrivateRoot(
        string root,
        SecurityIdentifier user,
        SecurityIdentifier system)
    {
        var security = new DirectoryInfo(root).GetAccessControl();
        var rules = security
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        if (!security.AreAccessRulesProtected ||
            !user.Equals(security.GetOwner(typeof(SecurityIdentifier))) ||
            rules.Length != 2 ||
            rules.Any(rule =>
                rule.IsInherited ||
                rule.AccessControlType != AccessControlType.Allow ||
                rule.InheritanceFlags != (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) ||
                rule.PropagationFlags != PropagationFlags.None ||
                rule.FileSystemRights != FileSystemRights.FullControl) ||
            !rules.Any(rule => user.Equals(rule.IdentityReference)) ||
            !rules.Any(rule => system.Equals(rule.IdentityReference)))
        {
            throw new IOException("Archive staging root does not have the required private DACL.");
        }
    }

    private static void CreatePrivateDirectory(string path, DirectorySecurity security)
    {
        var descriptor = GCHandle.Alloc(
            security.GetSecurityDescriptorBinaryForm(),
            GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = descriptor.AddrOfPinnedObject()
            };
            if (!CreateDirectoryW(ToExtendedPath(path), ref attributes))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 183)
                    throw new Win32Exception(error, "Archive staging root creation failed.");
            }
        }
        finally
        {
            descriptor.Free();
        }
    }

    private ArchiveCleanupResult CleanupStaleOperations()
    {
        try
        {
            foreach (var operationPath in Directory.EnumerateDirectories(root))
            {
                FileStream? active = null;
                try
                {
                    if ((File.GetAttributes(operationPath) &
                         FileAttributes.ReparsePoint) != 0)
                    {
                        var reparseCleanup = RemoveStaleReparseOperation(operationPath);
                        if (reparseCleanup.State == ArchiveCleanupState.Failed)
                            return reparseCleanup;
                        continue;
                    }

                    var lockPath = Path.Combine(operationPath, ActiveLockName);
                    if (File.Exists(lockPath))
                    {
                        try
                        {
                            active = new FileStream(
                                lockPath,
                                FileMode.Open,
                                FileAccess.ReadWrite,
                                FileShare.None,
                                1,
                                FileOptions.None);
                        }
                        catch (IOException exception) when (
                            (exception.HResult & 0xffff) is 32 or 33)
                        {
                            continue;
                        }
                    }

                    var stagedFileCleanup = DeleteStagedFile(operationPath, BeforeStaleStagedFileDelete);
                    active?.Dispose();
                    active = null;
                    if (stagedFileCleanup is not null)
                        return stagedFileCleanup;
                    var cleanup = CleanupOperation(
                        operationPath,
                        ownsStagedFile: false);
                    if (cleanup.State == ArchiveCleanupState.Failed)
                        return cleanup;
                }
                finally
                {
                    active?.Dispose();
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(ArchiveCleanupState.Failed, exception.HResult);
        }

        return new(ArchiveCleanupState.NotNeeded);
    }

    private static ArchiveCleanupResult RemoveStaleReparseOperation(string operationPath)
    {
        try
        {
            Directory.Delete(operationPath, recursive: false);
            return new(ArchiveCleanupState.Succeeded);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(ArchiveCleanupState.Failed, exception.HResult);
        }
    }

    private static void EnsureOperationDirectory(string operationPath)
    {
        if (!Directory.Exists(operationPath))
            throw new DirectoryNotFoundException(operationPath);
        if ((File.GetAttributes(operationPath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Archive staging operation folder cannot be a reparse point.");
    }

    private static ArchiveCleanupResult CleanupOperation(
        string operationPath,
        FileStream? activeLock = null,
        bool ownsStagedFile = true)
    {
        if (string.IsNullOrEmpty(operationPath) || !Directory.Exists(operationPath))
        {
            activeLock?.Dispose();
            return new(ArchiveCleanupState.Succeeded);
        }

        ArchiveCleanupResult? failure = null;
        if (ownsStagedFile)
            failure = DeleteStagedFile(operationPath);
        activeLock?.Dispose();
        if (failure is not null)
            return failure;
        try
        {
            Directory.Delete(operationPath, recursive: true);
            return new(ArchiveCleanupState.Succeeded);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(ArchiveCleanupState.Failed, exception.HResult);
        }
    }

    private static ArchiveCleanupResult CleanupOwnedArtifacts(
        string operationPath,
        FileStream? activeLock,
        bool ownsActiveLock,
        bool ownsStagedFile)
    {
        if (ownsStagedFile)
        {
            var failure = DeleteStagedFile(operationPath);
            if (failure is not null)
            {
                activeLock?.Dispose();
                return failure;
            }
        }
        activeLock?.Dispose();
        try
        {
            if (ownsActiveLock)
            {
                string activeLockPath = Path.Combine(operationPath, ActiveLockName);
                if (File.Exists(activeLockPath))
                    File.Delete(activeLockPath);
            }
            return new(ArchiveCleanupState.Succeeded);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(ArchiveCleanupState.Failed, exception.HResult);
        }
    }

    private static ArchiveCleanupResult? DeleteStagedFile(
        string operationPath,
        Action<string>? beforeDelete = null)
    {
        try
        {
            string stagedPath = Path.Combine(operationPath, StagedFileName);
            if (File.Exists(stagedPath))
                {
                    beforeDelete?.Invoke(operationPath);
                File.Delete(stagedPath);
                }
            return null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(ArchiveCleanupState.Failed, exception.HResult);
        }
    }

    private static string ToExtendedPath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
        path.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? path
            : path.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + path[2..]
                : @"\\?\" + path;

    private sealed class StagedArchive(
        string operationPath,
        string stagedPath,
        FileStream activeLock) : IStagedArchive
    {
        private readonly object cleanupGate = new();
        private FileStream? activeLock = activeLock;

        public string Path => stagedPath;
        public ArchiveCleanupResult CleanupResult { get; private set; } =
            new(ArchiveCleanupState.NotNeeded);

        public ArchiveCleanupResult Cleanup()
        {
            lock (cleanupGate)
            {
                if (CleanupResult.State == ArchiveCleanupState.Succeeded)
                    return CleanupResult;
                if (activeLock is not null)
                {
                    var failure = DeleteStagedFile(operationPath);
                    if (failure is not null)
                    {
                        CleanupResult = failure;
                        return CleanupResult;
                    }

                    activeLock.Dispose();
                    activeLock = null;
                }
                // The archive was already deleted while the operation lock was held.
                CleanupResult = CleanupOperation(operationPath, ownsStagedFile: false);
                return CleanupResult;
            }
        }

        public void Dispose() => Cleanup();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool InheritHandle;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(
        string path,
        ref SecurityAttributes securityAttributes);

    private sealed class ArchiveProgressException(Exception innerException)
        : Exception("Archive staging progress reporting failed.", innerException);
}
