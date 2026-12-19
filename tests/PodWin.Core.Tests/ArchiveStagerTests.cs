using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ArchiveStagerTests
{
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
            using var opened = OpenSource(workspace, [1, 2, 3]);
            var stager = new ArchiveStager(root, maximumArchiveBytes: 1024);

            var result = await stager.StageAsync(
                opened.PinnedSource!, CancellationToken.None);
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
            Path.GetTempPath(),
            "PodWin-archive-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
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

    private static void DeleteWorkspace(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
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
