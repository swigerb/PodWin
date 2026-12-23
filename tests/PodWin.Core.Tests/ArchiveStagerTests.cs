using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PodWin.Core;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ArchiveStagerTests
{
    [Fact]
    public void DeleteWorkspaceRefusesPathsNewWorkspaceDidNotCreate()
    {
        var workspace = NewWorkspace();
        try
        {
            // Only synthetic paths inside the owned workspace are used as negative inputs.
            var child = Path.Combine(workspace, "unrelated-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(child);
            var missing = Path.Combine(workspace, "missing-" + Guid.NewGuid().ToString("N"));
            var traversal = Path.Combine(child, "..", Path.GetFileName(child));

            // The pure guard is exercised directly so no negative input can reach a delete call.
            foreach (var rejected in new[] { child, missing, traversal, child + Path.DirectorySeparatorChar, "relative" })
                Assert.Throws<InvalidOperationException>(() => EnsureDeletableWorkspace(rejected));
            Assert.Throws<ArgumentException>(() => EnsureDeletableWorkspace(""));
            EnsureDeletableWorkspace(workspace);

            Assert.True(Directory.Exists(child));
            Assert.True(Directory.Exists(workspace));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task StoreStagingProvisionsPrivateCacheOnlyAfterValidSourceAndReusesIt()
    {
        var workspace = NewWorkspace();
        try
        {
            var cache = Path.Combine(workspace, "cache");
            var staging = PinnedImageLoadStaging.ForStore(workspace);
            var source = Path.Combine(workspace, "fixture.tar");
            var image = new TinyImage();
            var fixture = ImageFixture(image);
            var request = new ImageLoadRequest(source, "fixture.tar", fixture.Length);
            var missing = await CheckAndStageAsync(staging, request);
            Assert.Equal(ArchiveStageFailure.Missing, missing.Failure);
            await File.WriteAllBytesAsync(source, fixture);
            var changed = await CheckAndStageAsync(staging, request with { Length = fixture.Length + 1 });
            Assert.True(changed.StalePlan);
            Assert.False(Directory.Exists(cache));
            // The check reads only the person's file. Only the copy provisions the cache.
            var checkResult = await staging.CheckAsync(request, null, CancellationToken.None);
            using (var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check))
                Assert.False(Directory.Exists(cache));

            var root = Path.Combine(cache, "ImageLoadStaging");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var result = await CheckAndStageAsync(staging, request);
                using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
                AssertPrivateRoot(cache);
                AssertPrivateRoot(root);
                Assert.StartsWith(root + Path.DirectorySeparatorChar, archive.Path, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(ArchiveRun.Expected(image), await File.ReadAllBytesAsync(archive.Path));
                Assert.Equal(ArchiveCleanupState.Succeeded, archive.Cleanup().State);
                Assert.Empty(Directory.EnumerateFileSystemEntries(root));
            }
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task StoreStagingRefusesAnExistingRootWhoseRulesDoNotInherit()
    {
        var workspace = NewWorkspace();
        try
        {
            var staging = PinnedImageLoadStaging.ForStore(workspace);
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            await File.WriteAllBytesAsync(source, fixture);
            var request = new ImageLoadRequest(source, "fixture.tar", fixture.Length);
            var first = await CheckAndStageAsync(staging, request);
            using (var archive = Assert.IsAssignableFrom<IStagedArchive>(first.Staged))
                Assert.Equal(ArchiveCleanupState.Succeeded, archive.Cleanup().State);

            var root = new DirectoryInfo(Path.Combine(workspace, "cache", "ImageLoadStaging"));
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User!;
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var weak = new DirectorySecurity();
            weak.SetOwner(user);
            weak.SetAccessRuleProtection(true, false);
            foreach (var sid in new[] { user, system })
                weak.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            root.SetAccessControl(weak);

            var second = await CheckAndStageAsync(staging, request);

            Assert.Equal(ArchiveStageFailure.Failed, second.Failure);
            Assert.Empty(root.EnumerateFileSystemInfos());
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public void ParentMustBelongToTheExpectedUser()
    {
        var workspace = NewWorkspace();
        try
        {
            var security = new DirectoryInfo(workspace).GetAccessControl();
            var other = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
            Assert.Throws<IOException>(() => ArchiveStager.ValidateParentPermissions(security, other));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task ParentWithInheritedMutationRightsCannotBeUsedForStoreStaging()
    {
        var workspace = NewWorkspace();
        try
        {
            var directory = new DirectoryInfo(workspace);
            var acl = directory.GetAccessControl();
            var other = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
            acl.AddAccessRule(new FileSystemAccessRule(other, FileSystemRights.Write,
                InheritanceFlags.ContainerInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
            directory.SetAccessControl(acl);
            var localCache = directory.CreateSubdirectory("LocalCache");
            SetCurrentUserOwner(localCache.FullName);
            var inherited = localCache.GetAccessControl().GetAccessRules(false, true, typeof(SecurityIdentifier));
            Assert.Contains(inherited.Cast<FileSystemAccessRule>(), rule => other.Equals(rule.IdentityReference));
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            await File.WriteAllBytesAsync(source, fixture);

            var result = await CheckAndStageAsync(
                PinnedImageLoadStaging.ForStore(localCache.FullName),
                new(source, "fixture.tar", fixture.Length));

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Empty(localCache.EnumerateFileSystemInfos());
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public void FamilyCapabilitySidMatchesTheIndependentFixtureAndTheStoreIdentity()
    {
        Assert.Equal(PodWin.McpServer.StoreMcpIdentity.PackageFamilyName, ArchiveStager.StorePackageFamilyName);
        Assert.Equal(
            familySid,
            ArchiveStager.PackageFamilyCapability(ArchiveStager.StorePackageFamilyName).Value);
    }

    [Fact]
    public async Task StoreStagingAcceptsTheObservedFamilyCapabilityAcesOnLocalCache()
    {
        var workspace = NewWorkspace();
        try
        {
            AddFamilyAces(workspace, new SecurityIdentifier(familySid), observedShape: true);
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            await File.WriteAllBytesAsync(source, fixture);

            var result = await CheckAndStageAsync(
                PinnedImageLoadStaging.ForStore(workspace), new(source, "fixture.tar", fixture.Length));
            using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task StoreStagingRefusesAnyOtherCapabilityOrShapeOnLocalCache(
        bool trustedFamily,
        bool wrongShape,
        bool inheritedUsersWrite)
    {
        var workspace = NewWorkspace();
        try
        {
            var localCache = workspace;
            var sid = trustedFamily
                ? new SecurityIdentifier(familySid)
                : ArchiveStager.PackageFamilyCapability("Other.Package_d0y5j9g26c5nc");
            if (inheritedUsersWrite)
            {
                var directory = new DirectoryInfo(workspace);
                var acl = directory.GetAccessControl();
                acl.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Write,
                    InheritanceFlags.ContainerInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
                directory.SetAccessControl(acl);
                var nested = directory.CreateSubdirectory("LocalCache");
                SetCurrentUserOwner(nested.FullName);
                localCache = nested.FullName;
            }
            AddFamilyAces(localCache, sid, observedShape: !wrongShape);
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            await File.WriteAllBytesAsync(source, fixture);

            var result = await CheckAndStageAsync(
                PinnedImageLoadStaging.ForStore(localCache), new(source, "fixture.tar", fixture.Length));

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.False(Directory.Exists(Path.Combine(localCache, "cache")));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public void FamilyCapabilityIsNotTrustedUnlessTheCallerNamesIt()
    {
        var workspace = NewWorkspace();
        try
        {
            AddFamilyAces(workspace, new SecurityIdentifier(familySid), observedShape: true);
            using var identity = WindowsIdentity.GetCurrent();
            var security = new DirectoryInfo(workspace).GetAccessControl();

            Assert.Throws<IOException>(() => ArchiveStager.ValidateParentPermissions(security, identity.User!));
            ArchiveStager.ValidateParentPermissions(
                security, identity.User!, new SecurityIdentifier(familySid));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData(PropagationFlags.NoPropagateInherit)]
    [InlineData(PropagationFlags.InheritOnly)]
    public async Task StoreStagingRefusesARootWhoseRulesDoNotPropagateToChildren(PropagationFlags propagation)
    {
        var workspace = NewWorkspace();
        try
        {
            var staging = PinnedImageLoadStaging.ForStore(workspace);
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            var request = new ImageLoadRequest(source, "fixture.tar", fixture.Length);
            await File.WriteAllBytesAsync(source, fixture);
            var first = await CheckAndStageAsync(staging, request);
            using (var archive = Assert.IsAssignableFrom<IStagedArchive>(first.Staged))
                Assert.Equal(ArchiveCleanupState.Succeeded, archive.Cleanup().State);

            var root = new DirectoryInfo(Path.Combine(workspace, "cache", "ImageLoadStaging"));
            using var identity = WindowsIdentity.GetCurrent();
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var weak = new DirectorySecurity();
            weak.SetOwner(identity.User!);
            weak.SetAccessRuleProtection(true, false);
            foreach (var sid in new[] { identity.User!, system })
                weak.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    propagation, AccessControlType.Allow));
            root.SetAccessControl(weak);

            var second = await CheckAndStageAsync(staging, request);

            Assert.Equal(ArchiveStageFailure.Failed, second.Failure);
        }
        finally
        {
            // InheritOnly rules leave no access to the root itself; the owner restores it for cleanup.
            var restore = new DirectorySecurity();
            restore.SetAccessRuleProtection(false, false);
            var cache = Path.Combine(workspace, "cache", "ImageLoadStaging");
            if (Directory.Exists(cache))
                new DirectoryInfo(cache).SetAccessControl(restore);
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task StaleSweepHoldsTheActiveLockWhenItDeletesTheStagedFile()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, [4, 5, 6]);
            string stalePath = Path.Combine(root, "stale");
            Directory.CreateDirectory(stalePath);
            string lockPath = Path.Combine(stalePath, ArchiveStager.ActiveLockName);
            await File.WriteAllTextAsync(lockPath, "released");
            await File.WriteAllTextAsync(Path.Combine(stalePath, ArchiveStager.StagedFileName), "partial");
            var observed = new List<bool>();
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024)
            {
                BeforeStaleStagedFileDelete = operation =>
                {
                    Assert.Equal(stalePath, operation);
                    try
                    {
                        using var competing = new FileStream(
                            lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                        observed.Add(false);
                    }
                    catch (IOException exception) when ((exception.HResult & 0xffff) is 32 or 33)
                    {
                        observed.Add(true);
                    }
                }
            };

            var result = await stager.StageAsync(opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.Equal([true], observed);
            Assert.False(Directory.Exists(stalePath));
        }
        finally { DeleteWorkspace(workspace); }
    }

    private const string familySid =
        "S-1-15-3-4081533370-4280459025-3873091705-2967492570-4273976460-2122881566-668642536";

    // Staging reads and checks the archive, so these tests need a real, small one.
    private static byte[] ImageFixture(TinyImage? image = null) => ImageArchiveBuilder.Flat(image ?? new TinyImage()).ToTar();

    // The two calls that the owner makes: check the person's file, then write the private archive from the same open file.
    private static async Task<ImageLoadStageResult> CheckAndStageAsync(
        PinnedImageLoadStaging staging, ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress = null,
        CancellationToken token = default)
    {
        var checkResult = await staging.CheckAsync(request, progress, token);
        if (checkResult.Check is not { } check)
            return new(checkResult.Failure, StalePlan: checkResult.StalePlan, Refusal: checkResult.Refusal);
        using (check)
            return await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), progress, token);
    }

    private static void AddFamilyAces(string path, SecurityIdentifier sid, bool observedShape)
    {
        var directory = new DirectoryInfo(path);
        var acl = directory.GetAccessControl();
        // GENERIC_ALL cannot be built through FileSystemAccessRule, so the ACEs are appended as SDDL.
        string first = observedShape ? $"(A;;FA;;;{sid.Value})" : $"(A;OICI;FA;;;{sid.Value})";
        acl.SetSecurityDescriptorSddlForm(
            acl.GetSecurityDescriptorSddlForm(AccessControlSections.Access) + first + $"(A;OICIIO;GA;;;{sid.Value})",
            AccessControlSections.Access);
        directory.SetAccessControl(acl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreCacheRefusesJunctionWithoutChangingTargetPermissions(bool linkPackageRoot)
    {
        var workspace = NewWorkspace();
        try
        {
            var localCache = Path.Combine(workspace, "LocalCache");
            if (!linkPackageRoot)
            {
                Directory.CreateDirectory(localCache);
                SetCurrentUserOwner(localCache);
            }
            var link = linkPackageRoot ? localCache : Path.Combine(localCache, "cache");
            var target = Directory.CreateDirectory(Path.Combine(workspace, "target"));
            var before = target.GetAccessControl().GetSecurityDescriptorBinaryForm();
            PrivateSessionStorageTests.CreateJunction(link, target.FullName);
            var source = Path.Combine(workspace, "fixture.tar");
            var fixture = ImageFixture();
            await File.WriteAllBytesAsync(source, fixture);

            var result = await CheckAndStageAsync(
                PinnedImageLoadStaging.ForStore(localCache), new(source, "fixture.tar", fixture.Length));

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Empty(target.EnumerateFileSystemInfos());
            Assert.Equal(before, target.GetAccessControl().GetSecurityDescriptorBinaryForm());
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task StagingRootHasOnlyCurrentUserAndSystemAllowAcesWithoutInheritance()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.NotNull(staged);
            AssertPrivateRoot(root);
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task ExistingOperationFoldersAreUniqueAndIndependentlyDisposable()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            byte[] expected = Enumerable.Range(0, 128).Select(value => (byte)value).ToArray();
            using var opened = OpenSource(workspace, expected);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var first = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            var second = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var firstArchive = Assert.IsAssignableFrom<IStagedArchive>(first.StagedArchive);
            using var secondArchive = Assert.IsAssignableFrom<IStagedArchive>(second.StagedArchive);

            Assert.Equal(ArchiveStageFailure.None, first.Failure);
            Assert.Equal(ArchiveStageFailure.None, second.Failure);
            Assert.NotEqual(
                Path.GetDirectoryName(first.StagedPath),
                Path.GetDirectoryName(second.StagedPath));
            Assert.Equal(expected, await File.ReadAllBytesAsync(firstArchive.Path));
            Assert.Equal(expected, await File.ReadAllBytesAsync(secondArchive.Path));

            Assert.Equal(ArchiveCleanupState.Succeeded, firstArchive.Cleanup().State);
            Assert.False(Directory.Exists(Path.GetDirectoryName(first.StagedPath)));
            Assert.True(Directory.Exists(Path.GetDirectoryName(second.StagedPath)));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task StagesBytesOnlyThroughThePinnedSource()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            byte[] expected = [7, 6, 5, 4, 3, 2, 1];
            using var opened = OpenSource(workspace, expected);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.Equal(expected, await File.ReadAllBytesAsync(staged.Path));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task CreateNewNeverOverwritesAStagedName()
    {
        var workspace = NewWorkspace();
        try
        {
            string operationPath = Path.Combine(workspace, "operation");
            Directory.CreateDirectory(operationPath);
            string existing = Path.Combine(operationPath, ArchiveStager.StagedFileName);
            await File.WriteAllTextAsync(existing, "preserve");
            using var opened = OpenSource(workspace, [9, 9, 9]);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024);

            var result = await stager.StageIntoAsync(
                opened.PinnedSource!, operationPath, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Equal("preserve", await File.ReadAllTextAsync(existing));
            Assert.Null(result.StagedPath);
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task CancellationDeletesPartialFileAndReportsCleanup()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, new byte[256 * 1024]);
            using var cancellation = new CancellationTokenSource();
            var progress = new CancelAfterFirstWrite(cancellation);
            var stager = new ArchiveStager(
                root,
                maximumArchiveBytes: 1024 * 1024,
                progress);

            var result = await stager.StageAsync(
                opened.PinnedSource!, cancellation.Token);

            Assert.Equal(ArchiveStageFailure.Canceled, result.Failure);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.CleanupResult?.State);
            Assert.Empty(Directory.EnumerateDirectories(root));
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task CopiedLengthMismatchFailsAndCleansThePartialArchive()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, new byte[256 * 1024]);
            var stager = new ArchiveStager(
                root,
                maximumArchiveBytes: 1024 * 1024,
                progress: null,
                _ => new LengthMismatchStream(new byte[128]));

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.CleanupResult?.State);
            Assert.Empty(Directory.EnumerateDirectories(root));
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task ProgressExceptionCleansThePartialArchiveAndReleasesTheLock()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, new byte[256 * 1024]);
            var stager = new ArchiveStager(
                root,
                maximumArchiveBytes: 1024 * 1024,
                new ThrowAfterFirstWrite());

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.CleanupResult?.State);
            Assert.Empty(Directory.EnumerateDirectories(root));
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task ProgressIsMonotonicAndNeverExceedsTheBoundedTotal()
    {
        var workspace = NewWorkspace();
        try
        {
            byte[] content = new byte[256 * 1024];
            using var opened = OpenSource(workspace, content);
            var samples = new List<ArchiveCopyProgress>();
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: content.Length,
                new ProgressCollector(samples));

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.NotEmpty(samples);
            Assert.Equal(0, samples[0].BytesCopied);
            Assert.Equal(content.Length, samples[^1].BytesCopied);
            Assert.All(samples, sample =>
            {
                Assert.InRange(sample.BytesCopied, 0, content.Length);
                Assert.InRange(sample.TotalBytes, 0, content.Length);
                Assert.InRange(sample.BytesCopied, 0, sample.TotalBytes);
            });
            Assert.All(
                samples.Zip(samples.Skip(1)),
                pair => Assert.True(pair.Second.BytesCopied >= pair.First.BytesCopied));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task ArchiveSizeCapRejectsAndCleansAnOversizedSource()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, new byte[17]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 16);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.TooLarge, result.Failure);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.CleanupResult?.State);
            Assert.Null(result.StagedArchive);
            Assert.Empty(Directory.EnumerateDirectories(root));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task CleanupFailureIsReportedInsteadOfIgnored()
    {
        var workspace = NewWorkspace();
        try
        {
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024);
            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);
            using var holder = new FileStream(
                staged.Path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.ReadWrite);

            var cleanup = staged.Cleanup();

            Assert.Equal(ArchiveCleanupState.Failed, cleanup.State);
            Assert.Equal(cleanup, staged.CleanupResult);
            Assert.True(File.Exists(staged.Path));
            Assert.Throws<IOException>(() => new FileStream(
                Path.Combine(Path.GetDirectoryName(staged.Path)!, ArchiveStager.ActiveLockName),
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None,
                1,
                FileOptions.None));
            holder.Dispose();
            Assert.Equal(ArchiveCleanupState.Succeeded, staged.Cleanup().State);
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task StaleSweepLeavesAnActivelyLockedOperationAlone()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            string busy = Path.Combine(root, "busy");
            Directory.CreateDirectory(busy);
            using var active = new FileStream(
                Path.Combine(busy, ArchiveStager.ActiveLockName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            await File.WriteAllBytesAsync(Path.Combine(busy, ArchiveStager.StagedFileName), [9]);
            using var opened = OpenSource(workspace, [1]);

            var result = await new ArchiveStager(root, maximumArchiveBytes: 1024)
                .StageAsync(opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);

            Assert.True(File.Exists(Path.Combine(busy, ArchiveStager.StagedFileName)));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task StaleSweepReportsAnUndeletableStagedFileAndKeepsTheFolder()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            string stale = Path.Combine(root, "stale");
            Directory.CreateDirectory(stale);
            string archive = Path.Combine(stale, ArchiveStager.StagedFileName);
            await File.WriteAllBytesAsync(archive, [9]);
            using var holder = new FileStream(archive, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var opened = OpenSource(workspace, [1]);

            var result = await new ArchiveStager(root, maximumArchiveBytes: 1024)
                .StageAsync(opened.PinnedSource!, CancellationToken.None);

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Equal(ArchiveCleanupState.Failed, result.CleanupResult?.State);
            Assert.True(File.Exists(archive));
        }
        finally { DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task NextStageRemovesAnInactiveOperationFolder()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            using var opened = OpenSource(workspace, [4, 5, 6]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);
            string stalePath = Path.Combine(root, "stale");
            Directory.CreateDirectory(stalePath);
            await File.WriteAllTextAsync(
                Path.Combine(stalePath, ArchiveStager.ActiveLockName),
                "released");
            await File.WriteAllTextAsync(
                Path.Combine(stalePath, "partial"),
                "partial");

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = Assert.IsAssignableFrom<IStagedArchive>(result.StagedArchive);

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.False(Directory.Exists(stalePath));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task NextStageUnlinksStaleJunctionWithoutDeletingItsTarget()
    {
        var workspace = NewWorkspace();
        try
        {
            string root = Path.Combine(workspace, "staging");
            string target = Path.Combine(workspace, "target");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(target);
            string targetArchive = Path.Combine(target, ArchiveStager.StagedFileName);
            await File.WriteAllTextAsync(targetArchive, "preserve");
            string stalePath = Path.Combine(root, "stale-junction");
            PrivateSessionStorageTests.CreateJunction(stalePath, target);
            using var opened = OpenSource(workspace, [4, 5, 6]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            Assert.False(Directory.Exists(stalePath));
            Assert.Equal("preserve", await File.ReadAllTextAsync(targetArchive));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task ExistingStagingRootJunctionIsRejectedWithoutUsingItsTarget()
    {
        var workspace = NewWorkspace();
        try
        {
            string target = Path.Combine(workspace, "target");
            string root = Path.Combine(workspace, "staging");
            Directory.CreateDirectory(target);
            PrivateSessionStorageTests.CreateJunction(root, target);
            var before = new DirectoryInfo(target).GetAccessControl().GetSecurityDescriptorBinaryForm();
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
            Assert.Equal(before, new DirectoryInfo(target).GetAccessControl().GetSecurityDescriptorBinaryForm());
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task OperationFolderJunctionIsRejectedWithoutUsingItsTarget()
    {
        var workspace = NewWorkspace();
        try
        {
            string target = Path.Combine(workspace, "target");
            string operationPath = Path.Combine(workspace, "operation");
            Directory.CreateDirectory(target);
            PrivateSessionStorageTests.CreateJunction(operationPath, target);
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024);

            var result = await stager.StageIntoAsync(
                opened.PinnedSource!, operationPath, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task PrivateRootValidationFailureReturnsFailed()
    {
        var workspace = NewWorkspace();
        try
        {
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024,
                progress: null,
                source => source.OpenReadStream(),
                validatePrivateRoot: (_, _, _) =>
                    throw new IOException("Injected root validation failure."));

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Null(result.StagedArchive);
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task StagingRootRequiresAParentThatOtherIdentitiesCannotMutate()
    {
        var workspace = NewWorkspace();
        try
        {
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var directory = new DirectoryInfo(workspace);
            var security = directory.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            directory.SetAccessControl(security);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
            using var staged = result.StagedArchive;

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.False(Directory.Exists(Path.Combine(workspace, "staging")));
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public async Task NativeDirectoryCreationFailureReturnsTypedFailure()
    {
        var workspace = NewWorkspace();
        try
        {
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(
                Path.Combine(workspace, "staging"),
                maximumArchiveBytes: 1024,
                progress: null,
                source => source.OpenReadStream(),
                createPrivateDirectory: (_, _) =>
                    throw new Win32Exception(5, "private native message"));

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Null(result.StagedArchive);
        }
        finally
        {
            DeleteWorkspace(workspace);
        }
    }

    private static void AssertPrivateRoot(string root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A current-user identity is required.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectoryInfo(root).GetAccessControl();
        var rules = security
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();

        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.Equal(2, rules.Length);
        Assert.All(rules, rule =>
        {
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
            Assert.False(rule.IsInherited);
        });
        Assert.Contains(rules, rule => user.Equals(rule.IdentityReference));
        Assert.Contains(rules, rule => system.Equals(rule.IdentityReference));
    }

    private static ArchiveSourceHandle OpenSource(string workspace, byte[] content)
    {
        string sourcePath = Path.Combine(workspace, "source-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(sourcePath, content);
        var opened = ArchiveSourceHandle.Open(sourcePath);
        Assert.Equal(ArchiveStageFailure.None, opened.Failure);
        Assert.NotNull(opened.PinnedSource);
        return opened;
    }

    internal static string NewWorkspace()
    {
        var path = Path.Combine(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
            workspacePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        createdWorkspaces[path] = 0;
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A current-user identity is required.");
        var directory = new DirectoryInfo(path);
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        directory.SetAccessControl(security);
        return path;
    }

    // Elevated hosted runners create nested folders owned by Administrators, which would mask the intended refusal.
    private static void SetCurrentUserOwner(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A current-user identity is required.");
        var directory = new DirectoryInfo(path);
        var security = directory.GetAccessControl(AccessControlSections.Owner);
        security.SetOwner(user);
        directory.SetAccessControl(security);
    }

    private const string workspacePrefix = "PodWin-archive-stage-";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> createdWorkspaces =
        new(StringComparer.OrdinalIgnoreCase);

    // Fail-closed: only the exact directory NewWorkspace returned in this process may be recursively deleted.
    internal static void DeleteWorkspace(string path)
    {
        EnsureDeletableWorkspace(path);
        var directory = new DirectoryInfo(path);
        if (!directory.Exists)
        {
            createdWorkspaces.TryRemove(path, out _);
            return;
        }
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint) || directory.LinkTarget is not null)
        {
            throw new InvalidOperationException("Refusing to delete a workspace that is a reparse point.");
        }

        Directory.Delete(path, recursive: true);
        createdWorkspaces.TryRemove(path, out _);
    }

    // Pure string/registry check; touches no file system state.
    internal static void EnsureDeletableWorkspace(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)
            || !string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            || !createdWorkspaces.ContainsKey(path))
        {
            throw new InvalidOperationException(
                "Refusing to delete a path that NewWorkspace did not create in this process.");
        }

        var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        var parent = Path.GetDirectoryName(path);
        var name = Path.GetFileName(path);
        if (parent is null
            || !string.Equals(parent, temp, StringComparison.OrdinalIgnoreCase)
            || !name.StartsWith(workspacePrefix, StringComparison.Ordinal)
            || name.Length != workspacePrefix.Length + 32
            || !Guid.TryParseExact(name[workspacePrefix.Length..], "N", out _))
        {
            throw new InvalidOperationException(
                "Refusing to delete a path that is not a generated direct child of the temp directory.");
        }
    }

    private sealed class ProgressCollector(List<ArchiveCopyProgress> samples)
        : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value) => samples.Add(value);
    }

    private sealed class CancelAfterFirstWrite(CancellationTokenSource cancellation)
        : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value)
        {
            if (value.BytesCopied > 0)
                cancellation.Cancel();
        }
    }

    private sealed class LengthMismatchStream(byte[] content) : Stream
    {
        private readonly MemoryStream inner = new(content, writable: false);

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length + 1;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() => inner.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class ThrowAfterFirstWrite : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value)
        {
            if (value.BytesCopied > 0)
                throw new InvalidOperationException("Progress failed.");
        }
    }
}
