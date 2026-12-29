using System.ComponentModel;
using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class PrivateSessionStorageTests
{
    [Fact]
    public void StorageReturnsRetainedSessionRepairPathWithProbeResult()
    {
        Assert.True(typeof(IRetainedSessionProbeProvider).IsAssignableFrom(
            typeof(PrivateSessionStorage)));
    }

    private static SessionCreationRequest Request => new("podwin-fixture", 1, 1024);

    [Fact]
    public async Task PrivateStorageRepairMakesApprovedTempDirectoryUserOnly()
    {
        var parent = NewStorageParent();
        var path = Path.Combine(parent, "repair");
        Directory.CreateDirectory(path);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var directorySecurity = new DirectorySecurity();
        directorySecurity.SetOwner(user);
        directorySecurity.SetAccessRuleProtection(true, false);
        directorySecurity.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(directorySecurity);
        var child = Path.Combine(path, "user-data.txt");
        await File.WriteAllTextAsync(child, "preserve");
        var childSecurity = new FileInfo(child).GetAccessControl();
        childSecurity.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(child).SetAccessControl(childSecurity);
        var childSecurityBeforeRepair = new FileInfo(child).GetAccessControl();
        var childRules = childSecurityBeforeRepair
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        Assert.False(childSecurityBeforeRepair.AreAccessRulesProtected);
        Assert.Contains(childRules, rule => !rule.IsInherited);
        Assert.Contains(childRules, rule => rule.IsInherited);
        var childSecurityBefore = childSecurityBeforeRepair
            .GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        try
        {
            var result = await new PrivateStorageRepairer([path]).RepairAsync(
                path, CancellationToken.None);

            Assert.True(result.Succeeded, $"Repair failed: {result.Failure}");
            AssertPrivate(new DirectoryInfo(path).GetAccessControl(), user);
            Assert.Equal("preserve", await File.ReadAllTextAsync(child));
            Assert.Equal(childSecurityBefore, new FileInfo(child)
                .GetAccessControl()
                .GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    [Theory]
    [InlineData("unapproved", PrivateStorageRepairFailure.UnapprovedPath)]
    [InlineData("owner", PrivateStorageRepairFailure.DifferentOwner)]
    [InlineData("reparse", PrivateStorageRepairFailure.ReparsePoint)]
    public void PrivateStorageRepairPolicyRejectsUnsafeTargets(
        string scenario, PrivateStorageRepairFailure expected)
    {
        var approved = Path.Combine(Path.GetTempPath(), "PodWin-approved");
        var requested = scenario == "unapproved"
            ? Path.Combine(Path.GetTempPath(), "PodWin-other")
            : approved;

        var refusal = PrivateStorageRepairPolicy.GetRefusal(
            requested, [approved], exists: true, isDirectory: true,
            isReparsePoint: scenario == "reparse",
            isOwnedByCurrentUser: scenario != "owner");

        Assert.Equal(expected, refusal);
    }

    [Fact]
    public void StoreSessionStorageUsesTheProfileRootAndPrivateAcl()
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        var localAppData = Path.Combine(profile, "AppData", "Local");
        var packageLocal = Path.Combine(localAppData, "Packages", "MightyB.PodWin", "LocalState");
        Directory.CreateDirectory(profile);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, localAppData, packageLocal, profile);
        try
        {
            Assert.True(Directory.Exists(profile));
            Assert.False(Directory.Exists(paths.PrivateStoreDirectory));
            using var lease = new PrivateSessionStorage(
                paths.SessionDirectory, [paths.PrivateStoreDirectory!]).CreateNew(Request);
            Assert.Equal(
                Path.Combine(profile, ".podwin", "PodWin.Sessions.Store"),
                Path.TrimEndingDirectorySeparator(paths.SessionDirectory));
            Assert.True(Directory.Exists(lease.StoragePath));
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A user identity is required.");
            AssertPrivate(new DirectoryInfo(paths.PrivateStoreDirectory!).GetAccessControl(), user);
            AssertPrivate(new DirectoryInfo(paths.SessionDirectory).GetAccessControl(), user);
            AssertPrivate(new DirectoryInfo(lease.StoragePath).GetAccessControl(), user);
            AssertPrivate(new FileInfo(Path.Combine(paths.SessionDirectory, "owner-v2.json")).GetAccessControl(), user);
        }
        finally
        {
            if (Directory.Exists(workspace))
                Directory.Delete(workspace, true);
        }
    }

    [Fact]
    public void StoreSandboxScopeCreatesOnlyItsStoreRootWithPrivateAcl()
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        Directory.CreateDirectory(profile);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true,
            Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "PackageLocal"), profile);
        var sandboxId = Guid.NewGuid().ToString("N");
        var request = new SessionCreationRequest(sandboxId, 1, 1024);
        var sandboxRoot = Path.Combine(paths.SandboxDirectory, sandboxId);
        AssertStorageDirectoryLengthFitsWin32(Path.Combine(sandboxRoot, "storage"));
        try
        {
            Assert.True(PodWinChannelCapabilities.Store.SupportsAgentSandboxes);
            Assert.Equal(Path.Combine(profile, ".podwin", "PodWin.Sandboxes.Store"), paths.SandboxDirectory);
            Assert.False(Directory.Exists(paths.PrivateStoreDirectory));
            Assert.False(Directory.Exists(paths.SandboxDirectory));

            using var lease = new PrivateSessionStorage(
                sandboxRoot, [paths.PrivateStoreDirectory!, paths.SandboxDirectory]).CreateNew(request);

            Assert.Equal(Path.Combine(sandboxRoot, "storage"), lease.StoragePath);
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A user identity is required.");
            AssertPrivate(new DirectoryInfo(paths.PrivateStoreDirectory!).GetAccessControl(), user);
            AssertPrivate(new DirectoryInfo(paths.SandboxDirectory).GetAccessControl(), user);
            AssertPrivate(new DirectoryInfo(sandboxRoot).GetAccessControl(), user);
            AssertPrivate(new DirectoryInfo(lease.StoragePath).GetAccessControl(), user);
            AssertPrivate(new FileInfo(Path.Combine(sandboxRoot, "owner-v2.json")).GetAccessControl(), user);
            Assert.False(Directory.Exists(paths.SessionDirectory));
        }
        finally
        {
            if (Directory.Exists(workspace))
                Directory.Delete(workspace, true);
        }
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, false)]
    [InlineData(RuntimeChannel.Direct, true)]
    [InlineData(RuntimeChannel.Store, false)]
    [InlineData(RuntimeChannel.Store, true)]
    public void SessionAndSandboxStorageCanBeCreatedAndReopenedInEitherOrder(
        RuntimeChannel channel, bool sandboxFirst)
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        Directory.CreateDirectory(profile);
        var localAppData = Path.Combine(profile, "AppData", "Local");
        Directory.CreateDirectory(localAppData);
        var packageLocal = Path.Combine(localAppData, "Packages", "MightyB.PodWin", "LocalState");
        var paths = ChannelStoragePaths.Create(
            channel, channel == RuntimeChannel.Store, localAppData, packageLocal, profile);
        var sessionRequest = new SessionCreationRequest(
            channel == RuntimeChannel.Direct ? "PodWin" : "PodWinStore", 2, 2048);
        var sandboxRequest = new SessionCreationRequest(Guid.NewGuid().ToString("N"), 1, 1024);
        var sandboxRoot = Path.Combine(paths.SandboxDirectory, sandboxRequest.Name);
        AssertStorageDirectoryLengthFitsWin32(Path.Combine(paths.SessionDirectory, "storage"));
        AssertStorageDirectoryLengthFitsWin32(Path.Combine(sandboxRoot, "storage"));
        var sessionStorage = new PrivateSessionStorage(
            paths.SessionDirectory,
            paths.PrivateStoreDirectory is { } privateStoreDirectory ? [privateStoreDirectory] : []);
        var sandboxStorage = new PrivateSessionStorage(
            sandboxRoot,
            paths.PrivateStoreDirectory is { } sandboxPrivateStoreDirectory
                ? [sandboxPrivateStoreDirectory, paths.SandboxDirectory]
                : [paths.SandboxDirectory]);
        try
        {
            if (sandboxFirst)
            {
                CreateReady(sandboxStorage, sandboxRequest, 21);
                CreateReady(sessionStorage, sessionRequest, 17);
            }
            else
            {
                CreateReady(sessionStorage, sessionRequest, 17);
                CreateReady(sandboxStorage, sandboxRequest, 21);
            }

            using (var session = sessionStorage.OpenExisting(sessionRequest))
                Assert.Equal(new RuntimeSession(17, sessionRequest.Name), session.ExpectedSession);
            using (var sandbox = sandboxStorage.OpenExisting(sandboxRequest))
                Assert.Equal(new RuntimeSession(21, sandboxRequest.Name), sandbox.ExpectedSession);

            Assert.DoesNotContain("AgentSandboxes", paths.SessionDirectory, StringComparison.Ordinal);
            Assert.False(IsAtOrBelow(paths.SessionDirectory, paths.SandboxDirectory));
            Assert.False(IsAtOrBelow(paths.SandboxDirectory, paths.SessionDirectory));
        }
        finally
        {
            if (Directory.Exists(workspace))
                Directory.Delete(workspace, true);
        }
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void CreateReportsAValidatedRetainedSessionWithoutChangingIt(RuntimeChannel channel)
    {
        var workspace = NewStorageParent();
        var profile = Path.Combine(workspace, "Profile");
        var localAppData = Path.Combine(profile, "AppData", "Local");
        Directory.CreateDirectory(localAppData);
        var paths = ChannelStoragePaths.Create(
            channel, channel == RuntimeChannel.Store,
            localAppData,
            Path.Combine(profile, "PackageLocal"), profile);
        var request = new SessionCreationRequest(
            channel == RuntimeChannel.Direct ? "PodWin" : "PodWinStore", 2, 2048);
        var message = LocalizationTests.PseudoLocalize(
            LocalizationTests.English.GetString("SessionStorageRetainedSessionExists"));
        var storage = new PrivateSessionStorage(
            paths.SessionDirectory,
            paths.PrivateStoreDirectory is { } privateStoreDirectory ? [privateStoreDirectory] : [],
            retainedSessionExistsMessage: message);
        try
        {
            Assert.Equal(RetainedSessionProbeResult.None,
                storage.ProbeRetainedSession(request));
            using (var lease = storage.CreateNew(request))
                lease.MarkReady(new RuntimeSession(17, request.Name));
            var recordPath = Path.Combine(paths.SessionDirectory, "owner-v2.json");
            var before = File.ReadAllBytes(recordPath);

            Assert.Equal(RetainedSessionProbeResult.Reusable,
                storage.ProbeRetainedSession(request));
            var exception = Assert.Throws<RetainedSessionStorageExistsException>(
                () => storage.CreateNew(request));

            Assert.Equal(message, exception.Message);
            Assert.Equal(before, File.ReadAllBytes(recordPath));
            Assert.Equal(RetainedSessionProbeResult.Reusable,
                storage.ProbeRetainedSession(request));
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Theory]
    [InlineData("validation", "The PodWin ownership record is invalid.")]
    [InlineData("acl", "Session storage does not have the required private access policy.")]
    public void CreateKeepsValidationAndAclFailuresDistinctFromRetainedCollision(
        string mutation, string expectedMessage)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var storage = new PrivateSessionStorage(root);
        try
        {
            CreateReadyStorage(root, _ => { });
            if (mutation == "validation")
                File.WriteAllText(Path.Combine(root, "owner-v2.json"), "{}");
            else
            {
                var security = new DirectoryInfo(root).GetAccessControl();
                security.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.Read, AccessControlType.Allow));
                new DirectoryInfo(root).SetAccessControl(security);
            }

            var exception = Assert.Throws<IOException>(() => storage.CreateNew(Request));

            Assert.IsNotType<RetainedSessionStorageExistsException>(exception);
            Assert.Equal(expectedMessage, exception.Message);
            Assert.Equal(mutation == "acl"
                    ? RetainedSessionProbeResult.Unknown
                    : RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void StoreStorageReportsActionableErrorForAnExistingPrivateRootWithInsecureAcl()
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        Directory.CreateDirectory(profile);
        var privateRoot = Path.Combine(profile, ".podwin");
        Directory.CreateDirectory(privateRoot);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "PackageLocal"), profile);
        Directory.CreateDirectory(Path.Combine(paths.SessionDirectory, "storage"));
        string? Resolve(string path) =>
            paths.GetPrivateStorageUnavailableMessage(LocalizationTests.English, path);
        var message = Resolve(paths.PrivateStoreDirectory!);
        try
        {
            var storage = new PrivateSessionStorage(
                paths.SessionDirectory, [paths.PrivateStoreDirectory!],
                privatePathUnavailableMessage: Resolve);

            var probe = storage.ProbeRetainedSessionWithRepairPath(Request);
            Assert.Equal(RetainedSessionProbeResult.Unknown, probe.State);
            Assert.Equal(Path.GetFullPath(privateRoot), probe.RepairPath);
            var exception = Assert.Throws<SessionStorageUnavailableException>(
                () => storage.CreateNew(Request));

            Assert.Equal(message, exception.Message);
            Assert.Equal(Path.GetFullPath(privateRoot), exception.RepairablePath);
            Assert.Contains(@"%USERPROFILE%\.podwin", exception.Message);
            Assert.Contains("Repair access", exception.Message);
            Assert.True(Directory.Exists(paths.SessionDirectory));
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, "root")]
    [InlineData(RuntimeChannel.Direct, "storage")]
    [InlineData(RuntimeChannel.Direct, "record")]
    [InlineData(RuntimeChannel.Store, "root")]
    [InlineData(RuntimeChannel.Store, "storage")]
    [InlineData(RuntimeChannel.Store, "record")]
    public void AccessPolicyFailuresStayUnknownAndOfferChannelSpecificRepair(
        RuntimeChannel channel, string failedPathKind)
    {
        var workspace = NewStorageParent();
        var profile = Path.Combine(workspace, "Profile");
        var localAppData = Path.Combine(profile, "AppData", "Local");
        Directory.CreateDirectory(localAppData);
        var paths = ChannelStoragePaths.Create(
            channel, channel == RuntimeChannel.Store, localAppData,
            Path.Combine(profile, "PackageLocal"), profile);
        string? Resolve(string path) =>
            paths.GetPrivateStorageUnavailableMessage(LocalizationTests.English, path);
        var storage = new PrivateSessionStorage(
            paths.SessionDirectory,
            paths.PrivateStoreDirectory is { } privateStoreDirectory ? [privateStoreDirectory] : [],
            privatePathUnavailableMessage: Resolve);
        try
        {
            CreateReady(storage, Request, 17);

            var failedPath = StoragePath(paths.SessionDirectory, failedPathKind);
            AddUnexpectedAccessRule(failedPath);
            var expected = Assert.IsType<string>(Resolve(failedPath));

            Assert.Equal(RetainedSessionProbeResult.Unknown,
                storage.ProbeRetainedSession(Request));
            var create = Assert.Throws<SessionStorageUnavailableException>(
                () => storage.CreateNew(Request));
            var reconnect = Assert.Throws<SessionStorageUnavailableException>(
                () => storage.OpenExisting(Request));

            Assert.Equal(expected, create.Message);
            Assert.Equal(expected, reconnect.Message);
            Assert.Equal(
                failedPathKind is "root" ? Path.GetFullPath(failedPath) : null,
                create.RepairablePath);
            Assert.Contains(
                channel == RuntimeChannel.Direct
                    ? @"%LOCALAPPDATA%\PodWin.Sessions.Direct"
                    : @"%USERPROFILE%\.podwin\PodWin.Sessions.Store",
                expected);
            Assert.Contains("Repair access", expected);
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Fact]
    public void ProbeDistinguishesMissingAndReusableRetainedStorage()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var storage = new PrivateSessionStorage(root);
        try
        {
            Assert.Equal(RetainedSessionProbeResult.None, storage.ProbeRetainedSession(Request));
            CreateReadyStorage(root);
            Assert.Equal(RetainedSessionProbeResult.Reusable, storage.ProbeRetainedSession(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void EmptyPrivateRootCanBeRemovedAndThenCreatedAtomically()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            var storage = new PrivateSessionStorage(
                root, setExtendedDisposition: _ => false);

            Assert.Equal(RetainedSessionProbeResult.EmptyPrivateRoot,
                storage.ProbeRetainedSession(Request));
            storage.RemoveEmptyPrivateSessionRoot();

            Assert.False(Directory.Exists(root));
            Assert.Equal(RetainedSessionProbeResult.None,
                storage.ProbeRetainedSession(Request));
            using var lease = storage.CreateNew(Request);
            Assert.Equal(Path.Combine(root, "storage"), lease.StoragePath);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void EmptyValidatedRootUsesExtendedDispositionWithoutFallback()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            var paths = new List<string>();
            var storage = new PrivateSessionStorage(
                root, observeRootDeletionDisposition: paths.Add);

            Assert.Equal(RetainedSessionProbeResult.EmptyPrivateRoot,
                storage.ProbeRetainedSession(Request));
            storage.RemoveEmptyPrivateSessionRoot();

            Assert.False(Directory.Exists(root));
            Assert.Equal(["extended"], paths);
        }
        finally
        {
            if (Directory.Exists(parent))
                Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void PopulatedAfterValidationRefusesExtendedDispositionWithoutFallback()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var addedFile = Path.Combine(root, "appeared.txt");
        try
        {
            CreateEmptyPrivateRoot(root);
            var paths = new List<string>();
            var storage = new PrivateSessionStorage(
                root,
                beforeRemoveEmptyRoot: () => File.WriteAllText(addedFile, "preserve"),
                observeRootDeletionDisposition: paths.Add);

            var refusal = Assert.Throws<Win32Exception>(
                () => storage.RemoveEmptyPrivateSessionRoot());

            Assert.Equal(145, refusal.NativeErrorCode);
            Assert.Equal(["extended"], paths);
            Assert.True(Directory.Exists(root));
            Assert.Equal("preserve", File.ReadAllText(addedFile));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData("file")]
    [InlineData("directory")]
    public void NonEmptyPrivateRootIsUnusableAndIsNeverRemoved(string entryKind)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            var entry = Path.Combine(root, "preserve");
            if (entryKind == "file")
                File.WriteAllText(entry, "preserve");
            else
                Directory.CreateDirectory(entry);
            var deleteReached = false;
            var storage = new PrivateSessionStorage(
                root, beforeRemoveEmptyRoot: () => deleteReached = true,
                setExtendedDisposition: _ => false);

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
            Assert.Throws<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.False(deleteReached);
            Assert.True(Directory.Exists(root));
            Assert.True(entryKind == "file" ? File.Exists(entry) : Directory.Exists(entry));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void ReparseRootIsNeverRemoved()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var target = Path.Combine(parent, "target");
        try
        {
            CreateEmptyPrivateRoot(target);
            CreatePrivateJunction(root, target);
            var deleteReached = false;
            var storage = new PrivateSessionStorage(
                root, beforeRemoveEmptyRoot: () => deleteReached = true);

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
            Assert.ThrowsAny<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.False(deleteReached);
            Assert.True(Directory.Exists(root));
            Assert.True((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0);
            Assert.True(Directory.Exists(target));
            Assert.Empty(Directory.GetFileSystemEntries(target));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void ForeignOwnedEmptyRootIsUnusableAndNeverRemoved()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            var storage = new PrivateSessionStorage(
                root, emptyRootOwnedByCurrentUser: (_, _) => false);

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
            Assert.Throws<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.True(Directory.Exists(root));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void NonPrivateEmptyRootIsNeverRemoved()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            AddUnexpectedAccessRule(root);
            var storage = new PrivateSessionStorage(
                root, setExtendedDisposition: _ => false);

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
            Assert.Throws<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.True(Directory.Exists(root));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void UnprotectedEmptyRootIsNeverRemoved()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A user identity is required.");
            var parentSecurity = new DirectorySecurity();
            parentSecurity.SetOwner(user);
            parentSecurity.SetAccessRuleProtection(true, false);
            parentSecurity.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl,
                InheritanceFlags.None,
                PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(parent).SetAccessControl(parentSecurity);
            CreateEmptyPrivateRoot(root);
            var directorySecurity = new DirectorySecurity();
            directorySecurity.SetOwner(user);
            directorySecurity.SetAccessRuleProtection(false, false);
            directorySecurity.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(root).SetAccessControl(directorySecurity);
            var security = new DirectoryInfo(root).GetAccessControl();
            Assert.False(security.AreAccessRulesProtected);
            Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            var rule = Assert.Single(rules);
            Assert.False(rule.IsInherited);
            Assert.Equal(user, rule.IdentityReference);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                rule.InheritanceFlags);
            Assert.Equal(PropagationFlags.None, rule.PropagationFlags);

            var deleteReached = false;
            var storage = new PrivateSessionStorage(
                root, beforeRemoveEmptyRoot: () => deleteReached = true);

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
            Assert.Throws<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.False(deleteReached);
            Assert.True(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(parent))
            {
                var cleanup = new DirectoryInfo(parent).GetAccessControl();
                cleanup.SetAccessRuleProtection(false, false);
                new DirectoryInfo(parent).SetAccessControl(cleanup);
            }
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public async Task CurrentUserOwnedNonPrivateEmptyRootOffersRepairBeforeRemoval()
    {
        var parent = NewStorageParent();
        var profile = Path.Combine(parent, "Profile");
        Directory.CreateDirectory(profile);
        var localAppData = Path.Combine(profile, "AppData", "Local");
        Directory.CreateDirectory(localAppData);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Direct, false,
            localAppData,
            Path.Combine(profile, "PackageLocal"), profile);
        var root = paths.SessionDirectory;
        string? Resolve(string path) =>
            paths.GetPrivateStorageUnavailableMessage(LocalizationTests.English, path);
        try
        {
            CreateEmptyPrivateRoot(root);
            AddUnexpectedAccessRule(root);
            using var identity = WindowsIdentity.GetCurrent();
            Assert.Equal(identity.User,
                new DirectoryInfo(root).GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
            var storage = new PrivateSessionStorage(
                root, privatePathUnavailableMessage: Resolve);

            var probe = storage.ProbeRetainedSessionWithRepairPath(Request);

            Assert.NotEqual(RetainedSessionProbeResult.Unusable, probe.State);
            Assert.NotEqual(RetainedSessionProbeResult.EmptyPrivateRoot, probe.State);
            Assert.Equal(RetainedSessionProbeResult.Unknown, probe.State);
            Assert.Equal(Path.GetFullPath(root), probe.RepairPath);
            Assert.ThrowsAny<IOException>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.True(Directory.Exists(root));

            var repaired = await new PrivateStorageRepairer([root]).RepairAsync(
                root, CancellationToken.None);

            Assert.True(repaired.Succeeded, $"Repair failed: {repaired.Failure}");
            Assert.Equal(RetainedSessionProbeResult.EmptyPrivateRoot,
                storage.ProbeRetainedSession(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void UnreadableApprovedSessionRootReturnsRepairableProbe()
    {
        var parent = NewStorageParent();
        var profile = Path.Combine(parent, "Profile");
        var root = Path.Combine(profile, "AppData", "Local", "PodWin.Sessions.Direct");
        Directory.CreateDirectory(root);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Direct, false,
            Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "PackageLocal"), profile);
        string? Resolve(string path) =>
            paths.GetPrivateStorageUnavailableMessage(LocalizationTests.English, path);
        try
        {
            var storage = new PrivateSessionStorage(
                root,
                privatePathUnavailableMessage: _ => Resolve(root),
                enumerateRoot: _ => throw new UnauthorizedAccessException("root is unreadable"));

            var probe = storage.ProbeRetainedSessionWithRepairPath(Request);

            Assert.Equal(RetainedSessionProbeResult.Unknown, probe.State);
            Assert.Equal(Path.GetFullPath(root), probe.RepairPath);
            Assert.Null(PrivateStorageRepairPolicy.GetRefusal(
                root, [root], exists: true, isDirectory: true,
                isReparsePoint: false, isOwnedByCurrentUser: true));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RootPopulatedAfterValidationIsNotRemoved(bool forceFallback)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateEmptyPrivateRoot(root);
            Func<SafeFileHandle, bool>? setExtendedDisposition =
                forceFallback ? _ => false : null;
            var storage = new PrivateSessionStorage(root,
                beforeRemoveEmptyRoot: () =>
                    File.WriteAllText(Path.Combine(root, "appeared.txt"), "preserve"),
                setExtendedDisposition: setExtendedDisposition);

            Assert.Equal(RetainedSessionProbeResult.EmptyPrivateRoot,
                storage.ProbeRetainedSession(Request));
            Assert.Throws<Win32Exception>(() => storage.RemoveEmptyPrivateSessionRoot());
            Assert.True(Directory.Exists(root));
            Assert.Equal("preserve", File.ReadAllText(Path.Combine(root, "appeared.txt")));
            Assert.Equal(RetainedSessionProbeResult.Unusable,
                storage.ProbeRetainedSession(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData("junction")]
    [InlineData("nonempty")]
    public void SwappedRootAfterValidationCannotRedirectHandleDelete(string replacement)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var validated = Path.Combine(parent, "validated");
        var target = Path.Combine(parent, "target");
        try
        {
            CreateEmptyPrivateRoot(root);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "sentinel.txt"), "preserve");
            var storage = new PrivateSessionStorage(root,
                beforeRemoveEmptyRoot: () =>
                {
                    Directory.Move(root, validated);
                    if (replacement == "junction")
                        CreateJunction(root, target);
                    else
                    {
                        Directory.CreateDirectory(root);
                        File.WriteAllText(Path.Combine(root, "preserve.txt"), "preserve");
                    }
                },
                setExtendedDisposition: _ => false);

            storage.RemoveEmptyPrivateSessionRoot();

            Assert.False(Directory.Exists(validated));
            Assert.True(Directory.Exists(root));
            if (replacement == "junction")
                Assert.True((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0);
            else
                Assert.Equal("preserve", File.ReadAllText(Path.Combine(root, "preserve.txt")));
            Assert.Equal("preserve",
                File.ReadAllText(Path.Combine(target, "sentinel.txt")));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RetainedRequestIsReadFromTheValidatedOwnerRecord()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var recorded = new SessionCreationRequest("custom-owner", 6, 12288);
        var storage = new PrivateSessionStorage(root);
        try
        {
            using (var lease = storage.CreateNew(recorded))
                lease.MarkReady(new RuntimeSession(23, recorded.Name));

            Assert.Equal(recorded, storage.ReadRetainedSessionRequest());
            using var reopened = storage.OpenExisting(recorded);
            Assert.Equal(new RuntimeSession(23, recorded.Name), reopened.ExpectedSession);
            Assert.NotEqual(recorded, Request);
            var mismatch = Assert.ThrowsAny<Exception>(() => storage.OpenExisting(Request));
            Assert.True(mismatch is IOException or Win32Exception);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData("interrupted")]
    [InlineData("mismatched-settings")]
    [InlineData("missing-record")]
    [InlineData("unexpected-entry")]
    public void ProbeClassifiesUnusableRetainedStorageWithoutChangingIt(string mutation)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var request = Request;
        try
        {
            if (mutation == "interrupted")
            {
                using (new PrivateSessionStorage(root).CreateNew(Request)) { }
            }
            else if (mutation == "missing-record")
            {
                Directory.CreateDirectory(root);
            }
            else
            {
                CreateReadyStorage(root);
                if (mutation == "mismatched-settings")
                    request = Request with { MemorySizeInMB = Request.MemorySizeInMB + 1 };
                else
                    File.WriteAllText(Path.Combine(root, "unexpected.txt"), "preserve");
            }

            var entriesBefore = Directory.GetFileSystemEntries(
                root, "*", SearchOption.AllDirectories).Order().ToArray();
            var recordPath = Path.Combine(root, "owner-v2.json");
            var recordBefore = File.Exists(recordPath) ? File.ReadAllBytes(recordPath) : null;

            Assert.Equal(RetainedSessionProbeResult.Unusable,
                new PrivateSessionStorage(root).ProbeRetainedSession(request));
            Assert.Equal(entriesBefore, Directory.GetFileSystemEntries(
                root, "*", SearchOption.AllDirectories).Order().ToArray());
            Assert.Equal(recordBefore, File.Exists(recordPath) ? File.ReadAllBytes(recordPath) : null);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void ProbeTreatsSharingViolationAsUnknown()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            using var held = new FileStream(
                Path.Combine(root, "owner-v2.json"), FileMode.Open,
                FileAccess.ReadWrite, FileShare.None);

            Assert.Equal(RetainedSessionProbeResult.Unknown,
                new PrivateSessionStorage(root).ProbeRetainedSession(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void StoreSandboxStorageNamesThePrivateAncestorWithTheBadAcl()
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        Directory.CreateDirectory(profile);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "PackageLocal"), profile);
        try
        {
            using (new PrivateSessionStorage(
                       paths.SessionDirectory, [paths.PrivateStoreDirectory!]).CreateNew(Request))
            {
            }
            Directory.CreateDirectory(paths.SandboxDirectory);
            string? Resolve(string path) =>
                paths.GetPrivateStorageUnavailableMessage(LocalizationTests.English, path);
            var sandboxRoot = Path.Combine(paths.SandboxDirectory, Guid.NewGuid().ToString("N"));
            AssertStorageDirectoryLengthFitsWin32(Path.Combine(sandboxRoot, "storage"));

            var exception = Assert.Throws<SessionStorageUnavailableException>(() =>
                new PrivateSessionStorage(
                    sandboxRoot,
                    [paths.PrivateStoreDirectory!, paths.SandboxDirectory],
                    privatePathUnavailableMessage: Resolve).CreateNew(Request));

            Assert.Equal(Resolve(paths.SandboxDirectory), exception.Message);
            Assert.Contains(
                @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store",
                exception.Message);
            Assert.DoesNotContain(
                "existing %USERPROFILE%\\.podwin folder",
                exception.Message,
                StringComparison.Ordinal);
            Assert.False(Directory.Exists(sandboxRoot));
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Fact]
    public void UnresolvedStoreProfileFailsOnlyWhenOwnedSessionStorageIsUsed()
    {
        var root = NewStoragePath();
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(root, "LocalAppData"),
            Path.Combine(root, "PackageLocal"), null);
        var message = paths.GetStorageUnavailableMessage(LocalizationTests.English);
        var storage = new PrivateSessionStorage(
            paths.SessionDirectory, [], message);

        var create = Assert.Throws<SessionStorageUnavailableException>(() => storage.CreateNew(Request));
        var reopen = Assert.Throws<SessionStorageUnavailableException>(() => storage.OpenExisting(Request));

        Assert.Equal(message, create.Message);
        Assert.Equal(message, reopen.Message);
        Assert.Contains("could not be resolved", create.Message);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Win32ImportScannerFlagsAttributeAndNamespaceForms()
    {
        Assert.Equal(["DeleteFileW"], FindWin32ImportMutations(
            "[DllImport(\"kernel32.dll\", EntryPoint = \"DeleteFileW\")]"));
        Assert.Equal(["DeleteFileW"], FindWin32ImportMutations(
            "[DllImportAttribute(\"kernel32.dll\", EntryPoint = \"DeleteFileW\")]"));
        Assert.Equal(["RemoveDirectoryW"], FindWin32ImportMutations(
            "[System.Runtime.InteropServices.DllImport(\"kernel32.dll\", EntryPoint = \"RemoveDirectoryW\")]"));
        Assert.Equal(["MoveFileExW"], FindWin32ImportMutations(
            "[global::System.Runtime.InteropServices.LibraryImport(\"kernel32.dll\", EntryPoint = \"MoveFileExW\")]"));
        Assert.Equal(["SHFileOperationW"], FindWin32ImportMutations(
            "[global::System.Runtime.InteropServices.LibraryImport(\"kernel32.dll\", EntryPoint = nameof(SHFileOperationW))]"));
        Assert.Equal(["SetFileInformationByHandle"], FindWin32ImportMutations(
            "[DllImport(\"kernel32.dll\", EntryPoint = \"SetFileInformationByHandle\")]"));
        Assert.Equal(["DeleteFile2W"], FindWin32ImportMutations(
            "[DllImport(\"kernel32.dll\", EntryPoint = nameof(DeleteFile2W))]"));
    }

    [Fact]
    public void SourceTreeUsesOnlyApprovedFileSystemDeleteMoveAndReplaceSites()
    {
        string[] approvedFileSystemCalls =
        [
            @"src/PodWin.App/DirectUpdates/VerifiedUpdateFeed.cs|File.Delete",
            @"src/PodWin.App/DirectUpdates/VerifiedUpdateManager.cs|File.Delete",
            @"src/PodWin.Core/Archives/ArchiveStager.cs|Directory.Delete",
            @"src/PodWin.Core/Archives/ArchiveStager.cs|Directory.Delete",
            @"src/PodWin.Core/Archives/ArchiveStager.cs|File.Delete",
            @"src/PodWin.Core/Archives/ArchiveStager.cs|File.Delete",
            // The private file of environment values: PodWin deletes it after the command, and at startup if one was left.
            @"src/PodWin.Core/RunEnvironmentFiles.cs|File.Delete",
            @"src/PodWin.Presentation/ImageShortListsStore.cs|File.Delete",
            @"src/PodWin.Presentation/LegacySettingsMigration.cs|File.Delete",
            @"src/PodWin.Presentation/LegacySettingsMigration.cs|File.Move",
            @"src/PodWin.Presentation/LocalDiagnostics.cs|File.Move",
            @"src/PodWin.Presentation/LocalDiagnostics.cs|File.Move",
            // The presets file: the staging file is removed after a save, and a file that PodWin can't read is moved aside, never deleted.
            @"src/PodWin.Presentation/RunPresetStore.cs|File.Delete",
            @"src/PodWin.Presentation/RunPresetStore.cs|File.Move",
            @"src/PodWin.Presentation/SettingsStore.cs|File.Delete",
            @"src/PodWin.Presentation/SettingsStore.cs|File.Move",
            @"src/PodWin.Presentation/SettingsStore.cs|File.Replace",
        ];
        static string CallKey(string path, string sourceLine, string operation) =>
            $"{path}|{sourceLine}|{operation}";

        var approvedNonFileSystemCalls =
            new Dictionary<string, (int Occurrences, string Reason)>(StringComparer.Ordinal)
            {
                [CallKey(
                    "src/PodWin.App/AgentSandboxes/SdkNativeSandbox.cs",
                    "=> container.Delete(force ? DeleteContainerOption.Force : DeleteContainerOption.None);",
                    "Delete")] =
                    (1, "The receiver is a Microsoft WSLc container, not the filesystem."),
                [CallKey(
                    "src/PodWin.Compose/ComposeFileAccess.cs",
                    @"relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));",
                    "Replace")] =
                    (2, "Both receivers are string path text; Replace normalizes separators."),
                [CallKey(
                    "src/PodWin.Compose/ComposeProjectParser.cs",
                    @"var lines = text.Replace(""\r\n"", ""\n"", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');",
                    "Replace")] =
                    (2, "Both receivers are string environment text; Replace normalizes line endings."),
                [CallKey(
                    "src/PodWin.Core/ContainerCopy/ContainerUploadPlan.cs",
                    @"return slash < 0 ? SourcePath : Path.Combine(SourcePath, entry.Name[(slash + 1)..].Replace('/', '\\'));",
                    "Replace")] =
                    (1, "The receiver is the string name of an entry; Replace turns its slashes into path separators."),
                [CallKey(
                    "src/PodWin.Core/ContainerRunPaths.cs",
                    "field.Contains(',') || field.Contains('\"') ? \"\\\"\" + field.Replace(\"\\\"\", \"\\\"\\\"\", StringComparison.Ordinal) + \"\\\"\" : field;",
                    "Replace")] =
                    (1, "The receiver is string CSV field text."),
                [CallKey(
                    "src/PodWin.Core/DockerRunCommandText.cs",
                    @"var reader = new DockerRunCommandText(text.Replace(""\r\n"", ""\n"", StringComparison.Ordinal).Replace('\r', '\n'));",
                    "Replace")] =
                    (2, "Both receivers are the text of a pasted command; Replace normalizes line endings."),
                [CallKey(
                    "src/PodWin.Core/NativeSandboxOwner.cs",
                    "try { c.Delete(force: true); } catch { }",
                    "Delete")] =
                    (1, "The receiver is the PodWin native container seam, not the filesystem."),
                [CallKey(
                    "src/PodWin.Core/NativeSandboxOwner.cs",
                    "c.Delete(force: true);",
                    "Delete")] =
                    (1, "The receiver is the PodWin native container seam, not the filesystem."),
                [CallKey(
                    "src/PodWin.Core/RegistryLookup/RegistryDescription.cs",
                    "words = mark.Replace(words, stays);",
                    "Replace")] =
                    (1, "The receiver is a regular expression over the text of a registry."),
                [CallKey(
                    "src/PodWin.Core/WslcErrorText.cs",
                    "clean = pattern.Replace(clean, with);",
                    "Replace")] =
                    (1, "The receiver is a regular expression over the error text of WSLc."),
                [CallKey(
                    "src/PodWin.Presentation/StarterCatalogText.cs",
                    "private static string KeyPart(string starterId) => starterId.Replace('-', '_');",
                    "Replace")] =
                    (1, "The receiver is the string ID of a starter; Replace makes it fit a resource name."),
                [CallKey(
                    "src/PodWin.Presentation/UserGuideDocument.cs",
                    @"var lines = source.Replace(""\r\n"", ""\n"", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');",
                    "Replace")] =
                    (2, "Both receivers are source text; Replace normalizes line endings."),
            };

        var root = SourceTree.Root();
        var sourceRoot = Path.Combine(root, "src");
        var actualFileSystemCalls = new List<string>();
        var observedApprovedCalls = new List<string>();
        var unexpectedInstanceCalls = new List<string>();
        var win32Mutations = new List<string>();
        var scanDeleteFlags = new List<string>();
        foreach (var path in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path =>
            {
                var relative = Path.GetRelativePath(sourceRoot, path);
                return !relative.Split(Path.DirectorySeparatorChar)
                    .Any(segment => segment is "bin" or "obj");
            }))
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            var scan = ScanMutationSource(relative, File.ReadAllText(path));
            actualFileSystemCalls.AddRange(scan.FileSystemCalls);
            foreach (var (sourceLine, operation) in scan.InstanceCalls)
            {
                var key = CallKey(relative, sourceLine, operation);
                if (approvedNonFileSystemCalls.ContainsKey(key))
                {
                    observedApprovedCalls.Add(key);
                    continue;
                }
                unexpectedInstanceCalls.Add(key);
            }

            win32Mutations.AddRange(scan.Win32Mutations);
            scanDeleteFlags.AddRange(scan.DeleteFlags.Select(flag => $"{relative}|{flag}"));
        }

        Assert.All(
            approvedNonFileSystemCalls,
            call => Assert.False(
                string.IsNullOrWhiteSpace(call.Value.Reason),
                $"The approved non-filesystem call needs a classification: {call.Key}"));
        foreach (var call in approvedNonFileSystemCalls)
            Assert.Equal(call.Value.Occurrences, observedApprovedCalls.Count(key => key == call.Key));
        Assert.Empty(unexpectedInstanceCalls);
        // The temporary file of a copy into a container is made with CreateNew in a private folder, and Windows deletes it when its
        // last handle closes, so that nothing of up to several gigabytes stays behind when PodWin ends. No other file is made this way.
        Assert.Equal([@"src/PodWin.Core/ContainerCopy/ContainerUploadArchive.cs|DeleteOnClose"], scanDeleteFlags);
        Assert.Equal([
            @"src/PodWin.App/AgentSandboxes/PrivateSessionStorage.RetainedSandboxes.cs|Win32.SetFileInformationByHandle",
            @"src/PodWin.App/AgentSandboxes/PrivateSessionStorage.RetainedSandboxes.cs|Win32.SetFileInformationByHandle",
            @"src/PodWin.App/AgentSandboxes/PrivateSessionStorage.RetainedSandboxes.cs|Win32.SetFileInformationByHandle",
            @"src/PodWin.App/AgentSandboxes/PrivateSessionStorage.RetainedSandboxes.cs|Win32.SetFileInformationByHandle",
            // A copy of files moves a finished item into place and deletes only what it holds open, through the handle:
            // one rename, and two ways to delete (the modern disposition, and the old one for a drive that lacks it).
            @"src/PodWin.Core/ContainerCopy/NativeFiles.cs|Win32.SetFileInformationByHandle",
            @"src/PodWin.Core/ContainerCopy/NativeFiles.cs|Win32.SetFileInformationByHandle",
            @"src/PodWin.Core/ContainerCopy/NativeFiles.cs|Win32.SetFileInformationByHandle"
        ], win32Mutations.Order(StringComparer.Ordinal));
        Assert.Equal(
            approvedFileSystemCalls.Order(StringComparer.Ordinal),
            actualFileSystemCalls
            .Order(StringComparer.Ordinal)
            .ToArray());
    }

    [Fact]
    public void MutationScannerSelfTestFlagsHandleDeleteRegressions()
    {
        var cases = new[]
        {
            ("other.cs", "SetFileInformationByHandle(handle, 4, ref value, 1);"),
            ("other.cs", "[DllImport(\"kernel32.dll\", EntryPoint = \"NtSetInformationFile\")]"),
            ("other.cs", "var stream = new FileStream(path, FileMode.Open, FileOptions.DeleteOnClose);"),
            ("other.cs", "const uint unsafe = 0x04000000;"),
            ("other.cs", "DeleteFile2W(path);"),
            ("other.cs", "new FileInfo(p).Delete();")
        };
        foreach (var (path, source) in cases)
        {
            var scan = ScanMutationSource(path, source);
            Assert.True(scan.Win32Mutations.Length != 0 ||
                scan.DeleteFlags.Length != 0 || scan.InstanceCalls.Length != 0,
                $"The mutation scanner missed: {source}");
        }
    }

    [Fact]
    public void EmptyRootRemovalRetainsHandleValidationAndDeletionGuards()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "PrivateSessionStorage.cs"));
        var start = source.IndexOf(
            "public void RemoveEmptyPrivateSessionRoot()", StringComparison.Ordinal);
        var end = source.IndexOf(
            "private RetainedSessionProbeResult ProbeEmptyPrivateRoot", start,
            StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var removal = source[start..end];

        Assert.Contains("(uint)FileAttributes.ReparsePoint", removal, StringComparison.Ordinal);
        Assert.Contains("RequireEmptyDirectory(handle)", removal, StringComparison.Ordinal);
        Assert.Contains("security.Owner?.Equals(user)", removal, StringComparison.Ordinal);
        Assert.Contains("DeleteDirectoryThroughHandle(handle)", removal, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveDirectoryW", removal, StringComparison.Ordinal);
    }

    [Fact]
    public void UnapprovedMissingParentsAreNeverCreatedGenerically()
    {
        var workspace = NewStoragePath();
        Directory.CreateDirectory(workspace);
        var missingParent = Path.Combine(workspace, "missing-parent");
        var root = Path.Combine(missingParent, "session");
        try
        {
            Assert.ThrowsAny<Exception>(() => new PrivateSessionStorage(root).CreateNew(Request));
            Assert.False(Directory.Exists(missingParent));
            Assert.False(Directory.Exists(root));
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Fact]
    public void FreshStorageIsPrivateLockedAndRetainedAndCannotBeReopened()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, "direct");
        try
        {
            var storage = new PrivateSessionStorage(root);
            using (var lease = storage.CreateNew(Request))
            {
                Assert.Equal(Path.Combine(root, "storage"), lease.StoragePath);
                Assert.True(Directory.Exists(lease.StoragePath));
                var diskPath = Path.Combine(lease.StoragePath, "storage.vhdx");
                WriteRuntimeDisk(diskPath, [1, 2, 3]);
                lease.MarkReady(new RuntimeSession(17, Request.Name));
                Assert.Throws<IOException>(() => File.Move(diskPath, diskPath + ".backup"));
                Assert.True(File.Exists(diskPath));
                Assert.False(File.Exists(diskPath + ".backup"));
                Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(diskPath));
                Assert.Throws<IOException>(() => Directory.Move(root, root + "-replaced"));
                Assert.Throws<IOException>(() => Directory.Move(lease.StoragePath, lease.StoragePath + "-replaced"));
                Assert.Throws<IOException>(() => File.ReadAllText(Path.Combine(root, "owner-v2.json")));
                Assert.ThrowsAny<Exception>(() => storage.CreateNew(Request));
                var acl = new DirectoryInfo(root).GetAccessControl();
                Assert.True(acl.AreAccessRulesProtected);
                using var identity = WindowsIdentity.GetCurrent();
                Assert.Equal(identity.User, acl.GetOwner(typeof(SecurityIdentifier)));
                var rule = Assert.Single(acl.GetAccessRules(true, true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>());
                Assert.Equal(identity.User, rule.IdentityReference);
                Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
                Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
                Assert.Equal(
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    rule.InheritanceFlags);
                Assert.Equal(PropagationFlags.None, rule.PropagationFlags);
            }
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "owner-v2.json")));
            Assert.Equal(2, document.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.True(document.RootElement.GetProperty("Ready").GetBoolean());
            Assert.Equal(17, document.RootElement.GetProperty("SessionId").GetInt64());
            Assert.Equal(Request.Name, document.RootElement.GetProperty("Name").GetString());
            Assert.Equal(Path.Combine(root, "storage"), document.RootElement.GetProperty("StoragePath").GetString());
            Assert.True(Directory.Exists(root));
            Assert.ThrowsAny<Exception>(() => storage.OpenExisting(Request with { CpuCount = 2 }));
            using (var recovered = storage.OpenExisting(Request))
            {
                Assert.Equal(Path.Combine(root, "storage"), recovered.StoragePath);
                Assert.Equal(new RuntimeSession(17, Request.Name), recovered.ExpectedSession);
                Assert.ThrowsAny<Exception>(() => storage.OpenExisting(Request));
            }
            Assert.ThrowsAny<Exception>(() => storage.CreateNew(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void NewFilesRemainPrivateWhenElevatedTokenHasDifferentDefaultOwner()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, "direct");
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new IOException("A user identity is required.");
            var storage = new PrivateSessionStorage(root);
            using var lease = storage.CreateNew(Request);

            var recordSecurity = new FileInfo(Path.Combine(root, "owner-v2.json")).GetAccessControl();
            Assert.Equal(user, recordSecurity.GetOwner(typeof(SecurityIdentifier)));
            Assert.True(recordSecurity.AreAccessRulesProtected);
            var recordRule = Assert.Single(recordSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>());
            Assert.Equal(user, recordRule.IdentityReference);
            Assert.Equal(AccessControlType.Allow, recordRule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, recordRule.FileSystemRights);

            // The runtime owns the disk ACL: MarkReady must leave it exactly as the runtime created it.
            var diskPath = Path.Combine(lease.StoragePath, "storage.vhdx");
            File.WriteAllBytes(diskPath, [1, 2, 3]);
            var before = new FileInfo(diskPath).GetAccessControl().GetSecurityDescriptorSddlForm(
                AccessControlSections.Access | AccessControlSections.Owner);

            lease.MarkReady(new RuntimeSession(17, Request.Name));

            var after = new FileInfo(diskPath).GetAccessControl().GetSecurityDescriptorSddlForm(
                AccessControlSections.Access | AccessControlSections.Owner);
            Assert.Equal(before, after);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void MarkReadyWithEmptyStorageSucceedsAndLeavesDiskIdentityPending()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreatePendingStorage(root);
            AssertDiskIdentityPending(root);
            using (var recovered = new PrivateSessionStorage(root).OpenExisting(Request))
                Assert.Equal(new RuntimeSession(17, Request.Name), recovered.ExpectedSession);
            AssertDiskIdentityPending(root);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void MarkReadyWithStorageAndSwapBindsTheStorageDiskIdentity()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root, storage =>
            {
                WriteRuntimeDisk(Path.Combine(storage, "storage.vhdx"), [1, 2, 3]);
                File.WriteAllBytes(Path.Combine(storage, "swap.vhdx"), [9, 9]);
            });
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "owner-v2.json")));
            Assert.True(document.RootElement.GetProperty("Ready").GetBoolean());
            Assert.Equal("storage.vhdx", document.RootElement.GetProperty("DiskName").GetString());
            Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("DiskVolume").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("DiskIndexLow").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("DiskIndexHigh").ValueKind);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData("storage.vhdx", false)]
    [InlineData("swap.vhdx", true)]
    [InlineData("volumes", true)]
    [InlineData(@"volumes\data.vhdx", true)]
    [InlineData(@"later\deeper\place", true)]
    public void MarkReadyRejectsADiskThatIsAFolderAndALinkAnywhereInTheStorage(string name, bool link)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var entry = Path.Combine(root, "storage", name);
        try
        {
            using var lease = new PrivateSessionStorage(root).CreateNew(Request);
            Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
            if (link)
            {
                var target = Path.Combine(parent, "target");
                Directory.CreateDirectory(target);
                CreateJunction(entry, target);
            }
            else
                Directory.CreateDirectory(entry);
            Assert.Throws<IOException>(() => lease.MarkReady(new RuntimeSession(17, Request.Name)));
        }
        finally
        {
            if (link && Directory.Exists(entry))
                Directory.Delete(entry);
            Directory.Delete(parent, true);
        }
    }

    // Found with WSLc 3.1.0 on a real PC: a VHD volume makes a folder in the storage that stays when the volume is deleted. PodWin
    // then refused the session at its next start and told the person to remove the folder, with every container in it.
    [Theory]
    [InlineData("volumes", null)]
    [InlineData("volumes", "data.vhdx")]
    [InlineData("something-of-a-later-wslc", "state.bin")]
    [InlineData(null, "state.bin")]
    public void WhatElseWslcKeepsInTheStorageNeverLocksThePersonOutOfTheSession(string? folder, string? file)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            var place = Path.Combine(root, "storage", folder ?? "");
            Directory.CreateDirectory(place);
            if (file is not null)
                File.WriteAllBytes(Path.Combine(place, file), [1, 2, 3]);

            Assert.Equal(RetainedSessionProbeResult.Reusable,
                new PrivateSessionStorage(root).ProbeRetainedSession(Request));
            using (var opened = new PrivateSessionStorage(root).OpenExisting(Request))
                Assert.Equal(new RuntimeSession(17, Request.Name), opened.ExpectedSession);
            Assert.True(Directory.Exists(place));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryBindsDiskIdentityWhenRuntimeCreatesDiskAfterPendingReady()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreatePendingStorage(root);
            using (new PrivateSessionStorage(root).OpenExisting(Request)) { }
            AssertDiskIdentityPending(root);

            WriteRuntimeDisk(Path.Combine(root, "storage", "storage.vhdx"), [1, 2, 3]);
            Assert.Equal(RetainedSessionProbeResult.Reusable,
                new PrivateSessionStorage(root).ProbeRetainedSession(Request));
            AssertDiskIdentityPending(root);
            using (var bound = new PrivateSessionStorage(root).OpenExisting(Request))
                Assert.Equal(new RuntimeSession(17, Request.Name), bound.ExpectedSession);

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "owner-v2.json")));
            Assert.Equal("storage.vhdx", document.RootElement.GetProperty("DiskName").GetString());
            Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("DiskVolume").ValueKind);
            using (new PrivateSessionStorage(root).OpenExisting(Request)) { }
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryAcceptsTransientSwapAndGrownDiskButRejectsMismatchedFileIndex()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            var disk = Path.Combine(root, "storage", "storage.vhdx");
            var swap = Path.Combine(root, "storage", "swap.vhdx");
            File.WriteAllBytes(swap, [1, 2]);
            using (new PrivateSessionStorage(root).OpenExisting(Request)) { }
            File.Delete(swap);
            using (var stream = new FileStream(disk, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                stream.Write([4, 5, 6, 7]);
            using (new PrivateSessionStorage(root).OpenExisting(Request)) { }

            File.Delete(disk);
            WriteRuntimeDisk(disk, [7, 8, 9]);
            var exception = Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
            Assert.Equal("The retained session disk does not match the recorded disk identity.", exception.Message);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryAllowsAdministratorsAceOnRuntimeDisk()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            AddDiskRule(root, WellKnownSidType.BuiltinAdministratorsSid, AccessControlType.Allow);
            using (new PrivateSessionStorage(root).OpenExisting(Request)) { }
        }
        finally { Directory.Delete(parent, true); }
    }

    [Theory]
    [InlineData(WellKnownSidType.BuiltinUsersSid, AccessControlType.Allow)]
    [InlineData(WellKnownSidType.BuiltinGuestsSid, AccessControlType.Deny)]
    public void RecoveryRejectsNonAdministratorOrDenyAceOnRuntimeDisk(
        WellKnownSidType sid, AccessControlType type)
    {
        AssertOwnershipRecordMutationRejected(
            root => AddDiskRule(root, sid, type),
            "Session storage file does not have the required private access policy.");
    }

    private static void AddDiskRule(string root, WellKnownSidType sid, AccessControlType type)
    {
        var path = Path.Combine(root, "storage", "storage.vhdx");
        var security = new FileInfo(path).GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(sid, null), FileSystemRights.Read, type));
        new FileInfo(path).SetAccessControl(security);
    }

    internal static void WriteRuntimeDisk(string path, byte[] bytes)
    {
        File.WriteAllBytes(path, bytes);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var security = new FileSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static void AssertDiskIdentityPending(string root)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "owner-v2.json")));
        Assert.True(document.RootElement.GetProperty("Ready").GetBoolean());
        Assert.Equal(17, document.RootElement.GetProperty("SessionId").GetInt64());
        foreach (var field in new[] { "DiskName", "DiskVolume", "DiskIndexHigh", "DiskIndexLow" })
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty(field).ValueKind);
    }

    private static void CreatePendingStorage(string root)
    {
        using var lease = new PrivateSessionStorage(root).CreateNew(Request);
        lease.MarkReady(new RuntimeSession(17, Request.Name));
    }

    private static void CreateReady(
        PrivateSessionStorage storage, SessionCreationRequest request, long sessionId)
    {
        using var lease = storage.CreateNew(request);
        lease.MarkReady(new RuntimeSession(sessionId, request.Name));
    }

    private static string StoragePath(string root, string kind) => kind switch
    {
        "root" => root,
        "storage" => Path.Combine(root, "storage"),
        "record" => Path.Combine(root, "owner-v2.json"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static void AddUnexpectedAccessRule(string path)
    {
        var identity = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        if (Directory.Exists(path))
        {
            var security = new DirectoryInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                identity, FileSystemRights.Read, InheritanceFlags.None,
                PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(security);
            return;
        }

        var fileSecurity = new FileInfo(path).GetAccessControl();
        fileSecurity.AddAccessRule(new FileSystemAccessRule(
            identity, FileSystemRights.Read, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(fileSecurity);
    }

    private static bool IsAtOrBelow(string path, string root)
    {
        var canonicalPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return canonicalPath.Equals(canonicalRoot, StringComparison.OrdinalIgnoreCase) ||
            canonicalPath.StartsWith(
                canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadRecord(string root) => File.ReadAllText(Path.Combine(root, "owner-v2.json"));

    private static JsonObject RecordWithoutSessionId(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node.Remove("SessionId");
        return node;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RebindWritesOnlySessionIdAndPersistsAcrossReopen(bool withDisk)
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root, withDisk ? null : _ => { });
            // Opening may bind a pending identity; capture the record after that so only Rebind is measured.
            new PrivateSessionStorage(root).OpenExisting(Request).Dispose();
            var before = ReadRecord(root);
            using (var lease = new PrivateSessionStorage(root).OpenExisting(Request))
            {
                lease.Rebind(new RuntimeSession(99, Request.Name));
                Assert.Equal(new RuntimeSession(99, Request.Name), lease.ExpectedSession);
            }
            var after = ReadRecord(root);
            Assert.Equal(RecordWithoutSessionId(before).ToJsonString(), RecordWithoutSessionId(after).ToJsonString());
            Assert.Equal(99, JsonNode.Parse(after)!["SessionId"]!.GetValue<long>());
            Assert.Equal(withDisk, JsonNode.Parse(after)!["DiskName"] is not null);

            using var reopened = new PrivateSessionStorage(root).OpenExisting(Request);
            Assert.Equal(new RuntimeSession(99, Request.Name), reopened.ExpectedSession);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RebindRejectsNonReadyLeaseAndMismatchedName()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            using (var fresh = new PrivateSessionStorage(Path.Combine(parent, "fresh")).CreateNew(Request))
                Assert.Throws<InvalidOperationException>(() => fresh.Rebind(new RuntimeSession(5, Request.Name)));
            CreateReadyStorage(root);
            using var lease = new PrivateSessionStorage(root).OpenExisting(Request);
            Assert.Throws<IOException>(() => lease.Rebind(new RuntimeSession(5, Request.Name.ToUpperInvariant())));
            Assert.Throws<IOException>(() => lease.Rebind(new RuntimeSession(5, "other")));
            Assert.Equal(new RuntimeSession(17, Request.Name), lease.ExpectedSession);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryRejectsAMissingOrReplacedDisk()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, "direct");
        try
        {
            var storage = new PrivateSessionStorage(root);
            using (var lease = storage.CreateNew(Request))
            {
                WriteRuntimeDisk(Path.Combine(lease.StoragePath, "storage.vhdx"), [1, 2, 3]);
                lease.MarkReady(new RuntimeSession(17, Request.Name));
            }

            var disk = Path.Combine(root, "storage", "storage.vhdx");
            File.Move(disk, disk + ".backup");
            Assert.ThrowsAny<Exception>(() => storage.OpenExisting(Request));
            File.Move(disk + ".backup", disk);
            File.Delete(disk);
            WriteRuntimeDisk(disk, [7, 8, 9]);
            Assert.Throws<IOException>(() => storage.OpenExisting(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryRejectsMalformedAndTruncatedOwnershipRecordsWithoutParserDetails()
    {
        AssertOwnershipRecordMutationRejected(root =>
            File.WriteAllText(Path.Combine(root, "owner-v2.json"), "not json"));
        AssertOwnershipRecordMutationRejected(root =>
            File.WriteAllText(Path.Combine(root, "owner-v2.json"), """{"SchemaVersion":2,"Name":"""));
    }

    [Fact]
    public void RecoveryRejectsOversizedOwnershipRecordBeforeDeserialization()
    {
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "owner-v2.json");
            using var record = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
            record.Write(Encoding.UTF8.GetBytes(new string(' ', 8 * 1024)));
        });
    }

    [Theory]
    [InlineData("SchemaVersion", "3")]
    [InlineData("User", "\"S-1-5-21-999999999-999999999-999999999-9999\"")]
    [InlineData("Name", "\"tampered-name\"")]
    [InlineData("StoragePath", "\"C:\\\\tampered\\\\storage\"")]
    [InlineData("ChannelRoot", "\"store\"")]
    [InlineData("Ready", "false")]
    public void RecoveryRejectsUnsupportedOrTamperedOwnershipRecords(string property, string jsonValue)
    {
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "owner-v2.json");
            var record = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            record[property] = JsonNode.Parse(jsonValue);
            File.WriteAllText(path, record.ToJsonString());
        });
    }

    [Fact]
    public void RecoveryRejectsAdditionalRootEntries()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            File.WriteAllText(Path.Combine(root, "unexpected.txt"), "synthetic");
            Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
            File.Delete(Path.Combine(root, "unexpected.txt"));
            Directory.CreateDirectory(Path.Combine(root, "unexpected"));
            Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RecoveryRejectsAdditionalDirectoryAndRecordFileAclRules()
    {
        AssertOwnershipRecordMutationRejected(root =>
        {
            var security = new DirectoryInfo(root).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(root).SetAccessControl(security);
        }, "Session storage does not have the required private access policy.");
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "storage");
            var security = new DirectoryInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(security);
        }, "Session storage does not have the required private access policy.");
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "owner-v2.json");
            var security = new FileInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }, "Session storage file does not have the required private access policy.");
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "storage", "storage.vhdx");
            var security = new FileInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }, "Session storage file does not have the required private access policy.");
        AssertOwnershipRecordMutationRejected(root =>
        {
            var path = Path.Combine(root, "owner-v2.json");
            var security = new FileInfo(path).GetAccessControl();
            security.SetAccessRuleProtection(false, true);
            new FileInfo(path).SetAccessControl(security);
        }, "Session storage file does not have the required private access policy.");
    }

    [Fact]
    public void RecoveryRejectsUnprotectedDirectoryDacl()
    {
        AssertOwnershipRecordMutationRejected(root =>
        {
            var security = new DirectoryInfo(root).GetAccessControl();
            security.SetAccessRuleProtection(false, true);
            new DirectoryInfo(root).SetAccessControl(security);
        }, "Session storage does not have the required private access policy.");
    }

    [Fact]
    public void RecoveryRejectsDirectoryAndReparseOwnershipRecords()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            var record = Path.Combine(root, "owner-v2.json");
            File.Delete(record);
            Directory.CreateDirectory(record);
            Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
            Directory.Delete(record);

            var target = Path.Combine(parent, "record-target");
            Directory.CreateDirectory(target);
            CreateJunction(record, target);
            Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
        }
        finally
        {
            var record = Path.Combine(root, "owner-v2.json");
            if (Directory.Exists(record))
                Directory.Delete(record);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void RecoveryRejectsUnexpectedOwnershipRecordAlternateDataStreams()
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        var stream = Path.Combine(root, "owner-v2.json") + ":unexpected";
        try
        {
            CreateReadyStorage(root);
            File.WriteAllText(stream, "synthetic alternate stream");
            Assert.Throws<IOException>(() => new PrivateSessionStorage(root).OpenExisting(Request));
        }
        finally
        {
            File.Delete(stream);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void IncompleteStorageRemainsUnreadyAndIsNeverInitializedOnRecovery()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, "direct");
        try
        {
            var storage = new PrivateSessionStorage(root);
            using (storage.CreateNew(Request)) { }

            Assert.Throws<IOException>(() => storage.OpenExisting(Request));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "storage")));
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "owner-v2.json")));
            Assert.False(document.RootElement.GetProperty("Ready").GetBoolean());
            Assert.True(Directory.Exists(root));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void ChannelsHaveSeparateRootsAndAnExistingUnmarkedRootIsNeverAdopted()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        try
        {
            var direct = Path.Combine(parent, "direct");
            var store = Path.Combine(parent, "store");
            using (var first = new PrivateSessionStorage(direct).CreateNew(Request))
            using (var second = new PrivateSessionStorage(store).CreateNew(Request))
                Assert.NotEqual(first.StoragePath, second.StoragePath);
            Assert.ThrowsAny<Exception>(() => new PrivateSessionStorage(direct).OpenExisting(Request));
            var remnant = Path.Combine(parent, "unmarked");
            Directory.CreateDirectory(remnant);
            Assert.ThrowsAny<Exception>(() => new PrivateSessionStorage(remnant).CreateNew(Request));
            Assert.Empty(Directory.GetFileSystemEntries(remnant));
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public void RelativePathsAreRejectedWithoutCreatingStorage()
    {
        Assert.Throws<IOException>(() => new PrivateSessionStorage("relative-session-fixture").CreateNew(Request));
        Assert.False(Directory.Exists("relative-session-fixture"));
    }

    [Fact]
    public void JunctionAncestryIsRejectedWithoutWritingToItsTarget()
    {
        var parent = NewStoragePath();
        var target = Path.Combine(parent, "target");
        var junction = Path.Combine(parent, "junction");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(junction);
        try
        {
            using (var handle = CreateFile(junction, 0x40000000, FileShare.Read | FileShare.Write,
                IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero))
            {
                SetJunction(handle, target);
            }
            Assert.True((File.GetAttributes(junction) & FileAttributes.ReparsePoint) != 0);
            Assert.Throws<IOException>(() => new PrivateSessionStorage(Path.Combine(junction, "direct")).CreateNew(Request));
            Assert.Empty(Directory.GetFileSystemEntries(target));
        }
        finally
        {
            Directory.Delete(junction);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void StorePrivateRootJunctionIsRejectedWithoutWritingToItsTarget()
    {
        var workspace = NewStoragePath();
        var profile = Path.Combine(workspace, "Profile");
        var privateRoot = Path.Combine(profile, ".podwin");
        var target = Path.Combine(workspace, "target");
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(target);
        CreateJunction(privateRoot, target);
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "PackageLocal"), profile);
        try
        {
            Assert.Throws<IOException>(() => new PrivateSessionStorage(
                paths.SessionDirectory, [paths.PrivateStoreDirectory!]).CreateNew(Request));
            Assert.Empty(Directory.GetFileSystemEntries(target));
            Assert.False(Directory.Exists(paths.SessionDirectory));
        }
        finally
        {
            Directory.Delete(privateRoot);
            Directory.Delete(workspace, true);
        }
    }

    private static string[] FindWin32ImportMutations(string source)
    {
        const string win32EntryPoints = win32MutationEntryPoints;
        var attribute = new Regex(
            @"\[\s*(?:(?:global\s*::\s*)?(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)*(?:DllImport|LibraryImport)(?:Attribute)?)\s*\((?<arguments>[^\]]*)\]",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);
        var stringEntryPoint = new Regex(
            @"\bEntryPoint\s*=\s*\x22(?<operation>" + win32EntryPoints + @")\x22",
            RegexOptions.CultureInvariant);
        var nameofEntryPoint = new Regex(
            @"\bEntryPoint\s*=\s*nameof\((?<operation>" + win32EntryPoints + @")\)",
            RegexOptions.CultureInvariant);
        var operations = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in attribute.Matches(source))
        {
            string arguments = match.Groups["arguments"].Value;
            foreach (Match entryPoint in stringEntryPoint.Matches(arguments).Cast<Match>())
            {
                operations.Add(entryPoint.Groups["operation"].Value);
            }
            foreach (Match entryPoint in nameofEntryPoint.Matches(arguments).Cast<Match>())
            {
                operations.Add(entryPoint.Groups["operation"].Value);
            }
        }
        return operations.Order(StringComparer.Ordinal).ToArray();
    }

    private const string win32MutationEntryPoints =
        @"(?:SetFileInformationByHandle|NtSetInformationFile|ZwSetInformationFile|" +
        @"DeleteFile2(?:A|W)?|RemoveDirectory2(?:A|W)?|DeleteFile(?:A|W)?|" +
        @"RemoveDirectory(?:A|W)?|MoveFileEx(?:A|W)?|MoveFileWithProgress(?:A|W)?|" +
        @"MoveFile(?:A|W)?|ReplaceFile(?:A|W)?|SHFileOperation(?:A|W)?)";

    private static MutationScan ScanMutationSource(string relative, string source)
    {
        var staticMutation = new Regex(
            @"\b(?<type>File|Directory)\s*\.\s*(?<operation>Delete|Move|Replace)\s*\(",
            RegexOptions.CultureInvariant);
        var fileSystemMutation = new Regex(
            @"\bFileSystem\s*\.\s*(?<operation>Delete[A-Za-z0-9_]*)\s*\(",
            RegexOptions.CultureInvariant);
        var instanceMutation = new Regex(
            @"\.\s*(?<operation>Delete|MoveTo|Replace)\s*\(",
            RegexOptions.CultureInvariant);
        var staticReceiver = new Regex(
            @"\b(?<type>File|Directory|FileSystem)\s*$",
            RegexOptions.CultureInvariant);
        var win32Call = new Regex(
            @"\b(?<operation>" + win32MutationEntryPoints + @")\s*\(",
            RegexOptions.CultureInvariant);
        var deleteFlags = new Regex(
            @"\bDeleteOnClose\b|\b0x04000000\b",
            RegexOptions.CultureInvariant);
        var fileSystemCalls = staticMutation.Matches(source).Cast<Match>()
            .Select(match => $"{relative}|{match.Groups["type"].Value}.{match.Groups["operation"].Value}")
            .Concat(fileSystemMutation.Matches(source).Cast<Match>()
                .Select(match => $"{relative}|FileSystem.{match.Groups["operation"].Value}")).ToArray();
        List<(string SourceLine, string Operation)> instanceCalls = [];
        foreach (Match match in instanceMutation.Matches(source))
        {
            var operation = match.Groups["operation"].Value;
            var receiver = staticReceiver.Match(source[..match.Index]);
            if ((operation == "Delete" && receiver.Groups["type"].Value is "File" or "Directory") ||
                (operation == "Replace" && receiver.Groups["type"].Value == "File"))
                continue;
            var lineStart = source.LastIndexOf('\n', Math.Max(0, match.Index - 1)) + 1;
            var lineEnd = source.IndexOf('\n', match.Index);
            if (lineEnd < 0) lineEnd = source.Length;
            instanceCalls.Add((source[lineStart..lineEnd].Trim(), operation));
        }
        var win32Calls = win32Call.Matches(source).Cast<Match>()
            .Where(match =>
            {
                var lineStart = source.LastIndexOf('\n', Math.Max(0, match.Index - 1)) + 1;
                return !source[lineStart..match.Index].Contains("extern ", StringComparison.Ordinal);
            })
            .Select(match => $"{relative}|Win32.{match.Groups["operation"].Value}")
            .Concat(FindWin32ImportMutations(source).Select(operation => $"{relative}|Win32.{operation}"))
            .ToArray();
        return new(fileSystemCalls, instanceCalls.ToArray(), win32Calls,
            deleteFlags.Matches(source).Cast<Match>().Select(match => match.Value).ToArray());
    }

    private sealed record MutationScan(
        string[] FileSystemCalls,
        (string SourceLine, string Operation)[] InstanceCalls,
        string[] Win32Mutations,
        string[] DeleteFlags);

    private static void AssertOwnershipRecordMutationRejected(Action<string> mutate, string expectedMessage =
        "The PodWin ownership record is invalid.")
    {
        var parent = NewStorageParent();
        var root = Path.Combine(parent, "direct");
        try
        {
            CreateReadyStorage(root);
            mutate(root);
            ISessionStorageLease? lease = null;
            var exception = Record.Exception(() => lease = new PrivateSessionStorage(root).OpenExisting(Request));
            lease?.Dispose();
            var ioException = Assert.IsType<IOException>(exception);
            Assert.Equal(expectedMessage, ioException.Message);
            Assert.Null(ioException.InnerException);
        }
        finally { Directory.Delete(parent, true); }
    }

    private static string NewStoragePath() =>
        Path.GetFullPath(Path.Combine(
            Path.GetTempPath(), "podwin-storage-" + Guid.NewGuid().ToString("N")[..16]));

    private static string NewStorageParent()
    {
        var parent = NewStoragePath();
        Directory.CreateDirectory(parent);
        return parent;
    }

    private static void AssertStorageDirectoryLengthFitsWin32(string path)
    {
        const int maximumLength = 240;
        Assert.True(path.Length <= maximumLength,
            $"Storage test directory path is {path.Length} characters; keep it at or below {maximumLength}: {path}");
    }

    private static void AssertPrivate(NativeObjectSecurity security, SecurityIdentifier user)
    {
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        var rule = Assert.Single(rules);
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
    }

    private static void CreateReadyStorage(string root, Action<string>? populate = null)
    {
        var storage = new PrivateSessionStorage(root);
        using var lease = storage.CreateNew(Request);
        if (populate is null)
            WriteRuntimeDisk(Path.Combine(lease.StoragePath, "storage.vhdx"), [1, 2, 3]);
        else
            populate(lease.StoragePath);
        lease.MarkReady(new RuntimeSession(17, Request.Name));
    }

    private static void CreateEmptyPrivateRoot(string root)
    {
        string storagePath;
        using (var lease = new PrivateSessionStorage(root).CreateNew(Request))
            storagePath = lease.StoragePath;
        Directory.Delete(storagePath);
        File.Delete(Path.Combine(root, "owner-v2.json"));
    }

    internal static void CreateJunction(string junction, string target)
    {
        Directory.CreateDirectory(junction);
        using var handle = CreateFile(junction, 0x40000000, FileShare.Read | FileShare.Write,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        SetJunction(handle, target);
    }

    internal static void SetJunction(SafeFileHandle handle, string target)
    {
        Assert.False(handle.IsInvalid);
        var name = Encoding.Unicode.GetBytes(@"\??\" + target + "\0" + target + "\0");
        var data = new byte[16 + name.Length];
        BitConverter.GetBytes(0xA0000003u).CopyTo(data, 0);
        BitConverter.GetBytes(checked((ushort)(data.Length - 8))).CopyTo(data, 4);
        BitConverter.GetBytes(checked((ushort)((4 + target.Length) * 2))).CopyTo(data, 10);
        BitConverter.GetBytes(checked((ushort)((5 + target.Length) * 2))).CopyTo(data, 12);
        BitConverter.GetBytes(checked((ushort)(target.Length * 2))).CopyTo(data, 14);
        name.CopyTo(data, 16);
        Assert.True(DeviceIoControl(handle, 0x900A4, data, data.Length,
            IntPtr.Zero, 0, out _, IntPtr.Zero), $"Fixture junction error: {Marshal.GetLastWin32Error()}");
    }

    private static void CreatePrivateJunction(string junction, string target)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(junction).Create(security);
        using var handle = CreateFile(
            junction, 0x40000000, FileShare.Read | FileShare.Write,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        SetJunction(handle, target);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr attributes, FileMode disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize,
        IntPtr output, int outputSize, out int returned, IntPtr overlapped);

}
