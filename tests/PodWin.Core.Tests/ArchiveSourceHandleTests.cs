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

    private static string NewRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"PodWin-archive-source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
