using System.Runtime.Versioning;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// The mark of the web on a copy from a container, with real files on a real drive. A file is saved with it or the copy
/// is refused, unless the drive can't keep it at all, and then the review has said so before the person confirmed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerCopyMarkTests
{
    private static Task<ContainerCopyClashChoice> NeverAsked(ContainerCopyClash clash, CancellationToken token) =>
        throw new Xunit.Sdk.XunitException("The copy asked about a name that does not exist.");

    private static byte[] TwoFiles() => TarFixtures.Build(
        TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "alpha"), TarFixtureEntry.File("data/b.txt", "bravo"));

    private static Task<ContainerDownloadResult> DownloadAsync(CopyTestFolder folder, byte[] tar, ContainerCopyDisk disk) =>
        new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

    private static bool HasMark(string path) => File.Exists(path + ":Zone.Identifier");

    [Fact]
    public async Task ADriveThatCannotKeepTheMarkSavesTheFilesWithoutItAndCountsThem()
    {
        using var folder = new CopyTestFolder();
        var marks = 0;
        var disk = new ContainerCopyDisk
        {
            CanMarkFilesIn = _ => false,
            WriteMark = (_, _) =>
            {
                marks++;
                return true;
            }
        };

        var result = await DownloadAsync(folder, TwoFiles(), disk);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(2, result.MarksMissing);
        Assert.Equal(0, marks);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(folder.Target, "data", "a.txt")));
        Assert.False(HasMark(Path.Combine(folder.Target, "data", "a.txt")));
    }

    [Fact]
    public async Task ADriveThatKeepsTheMarkNeverSavesAFileWithoutIt()
    {
        using var folder = new CopyTestFolder();
        var tries = 0;
        var disk = new ContainerCopyDisk
        {
            WriteMark = (_, _) =>
            {
                tries++;
                return false;
            }
        };

        var result = await DownloadAsync(folder, TwoFiles(), disk);

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Equal(ContainerCopyRefusal.MarkNotSaved, result.Refusal);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
        // The first try and three more, and the second file never started.
        Assert.Equal(4, tries);
    }

    [Fact]
    public async Task AMarkThatFailsOnceIsTriedAgainAndTheCopyCompletes()
    {
        using var folder = new CopyTestFolder();
        var tries = 0;
        var disk = new ContainerCopyDisk
        {
            WriteMark = (file, path) => ++tries > 1 && MarkOfTheWeb.TryApply(file, path)
        };

        var result = await DownloadAsync(folder, TwoFiles(), disk);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(0, result.MarksMissing);
        Assert.Equal(3, tries);
        Assert.True(HasMark(Path.Combine(folder.Target, "data", "a.txt")));
        Assert.True(HasMark(Path.Combine(folder.Target, "data", "b.txt")));
    }

    [Fact]
    public async Task TheMarkIsWrittenBeforeTheDataSoNoFileWithDataIsEverWithoutIt()
    {
        using var folder = new CopyTestFolder();
        var markedBeforeData = new List<bool>();
        var disk = new ContainerCopyDisk
        {
            OpenWriter = handle => new ObservingStream(
                new FileStream(handle, FileAccess.Write, 4096, isAsync: true),
                () => markedBeforeData.Add(HasMark(NativeFiles.ToDisplayPath(NativeFiles.FinalPath(handle)))))
        };

        var result = await DownloadAsync(folder, TwoFiles(), disk);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal([true, true], markedBeforeData);
    }

    [Fact]
    public async Task TheDriveOfTheChosenFolderIsAskedAndAnNtfsDriveKeepsTheMark()
    {
        using var folder = new CopyTestFolder();
        var copier = new WindowsContainerFileCopier(new FakeCopyProcess());

        var target = await copier.InspectTargetAsync(folder.Target, CancellationToken.None);
        var missing = await copier.InspectTargetAsync(folder.Combine("no such folder"), CancellationToken.None);

        Assert.True(target.CanMarkFiles);
        // A folder that can't be read says nothing about the mark. The copy reports the folder.
        Assert.True(missing.CanMarkFiles);
    }

    /// <summary>A stream that says what the world looks like when the first bytes arrive.</summary>
    private sealed class ObservingStream(Stream inner, Action beforeFirstWrite) : Stream
    {
        private bool first = true;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Observe();
            return inner.WriteAsync(buffer, cancellationToken);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Observe();
            inner.Write(buffer, offset, count);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() => inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        private void Observe()
        {
            if (!first)
                return;
            first = false;
            beforeFirstWrite();
        }
    }
}
