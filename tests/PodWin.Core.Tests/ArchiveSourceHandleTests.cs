using System.Reflection;
using System.Runtime.Versioning;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ArchiveSourceHandleTests
{
    [Fact]
    public void StagerAcceptsOnlyPinnedSourceWithoutPathTypes()
    {
        var stage = typeof(IArchiveStager).GetMethod(
            nameof(IArchiveStager.StageAsync),
            BindingFlags.Instance | BindingFlags.Public);

        Assert.NotNull(stage);
        Assert.Equal(typeof(PinnedArchiveSource), stage.GetParameters()[0].ParameterType);
        Assert.DoesNotContain(
            typeof(IArchiveStager).GetMethods(),
            method => method.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(string) ||
                typeof(FileSystemInfo).IsAssignableFrom(parameter.ParameterType)));
        Assert.DoesNotContain(
            typeof(PinnedArchiveSource).GetInterfaces(),
            type => type == typeof(IDisposable) || type == typeof(IAsyncDisposable));
    }

    [Fact]
    public void OwnerControlsPinnedSourceLifetime()
    {
        string root = NewRoot();
        string path = Path.Combine(root, "source.tar");
        try
        {
            File.WriteAllText(path, "archive");
            var opened = ArchiveSourceHandle.Open(path);
            var source = Assert.IsType<PinnedArchiveSource>(opened.PinnedSource);

            using (var borrowed = source.OpenReadStream())
            {
                Assert.Equal('a', borrowed.ReadByte());
            }

            Assert.False(opened.Handle!.IsClosed);
            Assert.False(opened.Handle.IsInvalid);

            opened.Dispose();

            Assert.True(opened.Handle.IsClosed);
            Assert.Throws<ObjectDisposedException>(() =>
            {
                _ = source.OpenReadStream();
            });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void OpensRegularDiskFile()
    {
        string root = NewRoot();
        string path = Path.Combine(root, "source.tar");
        try
        {
            File.WriteAllText(path, "archive");
            using var opened = ArchiveSourceHandle.Open(path);

            Assert.Equal(ArchiveStageFailure.None, opened.Failure);
            Assert.NotNull(opened.Handle);
            Assert.False(opened.Handle.IsInvalid);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RejectsJunctionWithoutFollowingItsTarget()
    {
        string root = NewRoot();
        string target = Path.Combine(root, "target");
        string junction = Path.Combine(root, "source");
        Directory.CreateDirectory(target);
        try
        {
            PrivateSessionStorageTests.CreateJunction(junction, target);
            using var opened = ArchiveSourceHandle.Open(junction);

            Assert.Equal(ArchiveStageFailure.ReparsePoint, opened.Failure);
            Assert.Null(opened.Handle);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("device")]
    public void RejectsNonFileAndNonDiskHandles(string kind)
    {
        string root = NewRoot();
        string directory = Path.Combine(root, "directory");
        Directory.CreateDirectory(directory);
        try
        {
            using var opened = ArchiveSourceHandle.Open(
                kind == "directory" ? directory : @"\\.\NUL");

            Assert.Equal(
                kind == "directory" ? ArchiveStageFailure.NotFile : ArchiveStageFailure.NotDisk,
                opened.Failure);
            Assert.Null(opened.Handle);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ShareDenyRejectsSourceAlreadyOpenForWriting()
    {
        string root = NewRoot();
        string path = Path.Combine(root, "source.tar");
        try
        {
            File.WriteAllText(path, "archive");
            using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
            using var opened = ArchiveSourceHandle.Open(path);

            Assert.Equal(ArchiveStageFailure.SharingViolation, opened.Failure);
            Assert.Null(opened.Handle);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(@"\\server\share\folder\archive.tar", @"\\server\share\")]
    [InlineData(@"\\?\UNC\server\share\folder\archive.tar", @"\\?\UNC\server\share\")]
    [InlineData(@"C:\folder\archive.tar", @"C:\")]
    public void NormalizesDriveRootForDriveTypeLookup(string path, string expected)
    {
        Assert.Equal(expected, ArchiveSourceHandle.NormalizeDriveRoot(path));
    }

    [Theory]
    [InlineData(@"\\server\share\folder\archive.tar", @"\\server\share\")]
    [InlineData(@"\\?\UNC\server\share\folder\archive.tar", @"\\?\UNC\server\share\")]
    public void RejectsRemoteDriveTypeUsingNormalizedRoot(string path, string expectedRoot)
    {
        using var opened = ArchiveSourceHandle.Open(
            path,
            driveRoot =>
            {
                Assert.Equal(expectedRoot, driveRoot);
                return Path.EndsInDirectorySeparator(driveRoot) ? 4u : 3u;
            },
            _ => ArchiveSourceHandle.RemoteFileProbe.Local);

        Assert.Equal(ArchiveStageFailure.NotDisk, opened.Failure);
        Assert.Null(opened.Handle);
    }

    [Fact]
    public void RejectsRemoteFileFromOpenedHandle()
    {
        string root = NewRoot();
        string path = Path.Combine(root, "source.tar");
        try
        {
            File.WriteAllText(path, "archive");
            using var opened = ArchiveSourceHandle.Open(
                path,
                _ => 3,
                _ => ArchiveSourceHandle.RemoteFileProbe.Remote);

            Assert.Equal(ArchiveStageFailure.NotDisk, opened.Failure);
            Assert.Null(opened.Handle);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsAccessibleAdminShareArchive(bool extended)
    {
        string root = NewRoot();
        string path = Path.Combine(root, "source.tar");
        try
        {
            File.WriteAllText(path, "archive");
            string driveRoot = Path.GetPathRoot(path)!;
            string relative = Path.GetRelativePath(driveRoot, path);
            string uncPath = $@"\\localhost\{driveRoot[0]}$\{relative}";
            if (extended)
                uncPath = @"\\?\UNC\" + uncPath[2..];

            try
            {
                using var probe = File.Open(
                    uncPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Console.WriteLine(
                    $"SKIPPED admin share path unavailable: {exception.GetType().Name}");
                return;
            }

            using var opened = ArchiveSourceHandle.Open(uncPath);

            Assert.Equal(ArchiveStageFailure.NotDisk, opened.Failure);
            Assert.Null(opened.Handle);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"PodWin-archive-source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
