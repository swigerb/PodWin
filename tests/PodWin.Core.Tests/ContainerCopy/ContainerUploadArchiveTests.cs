using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// The private file that holds the TAR of a copy into a container: where it is, who can open it, when it is deleted, and what it
/// says about the bytes that WSLc has taken. Everything is made below a folder of the test.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerUploadArchiveTests
{
    private static async Task<ContainerUploadArchive> CreateAsync(
        UploadSource source, ContainerCopyDisk? disk = null, CancellationToken cancellationToken = default)
    {
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, null, cancellationToken);
        return await ContainerUploadArchive.CreateAsync(
            plan, source.PrivateFolder, disk ?? ContainerCopyDisk.Real, null, null, cancellationToken);
    }

    private static byte[] ReadAll(string path)
    {
        // The file is open for writing by PodWin, so another reader has to allow that.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var all = new MemoryStream();
        file.CopyTo(all);
        return all.ToArray();
    }

    private static void FillTree(UploadSource source)
    {
        source.Write("a.txt", "alpha");
        source.Write(Path.Combine("sub", "b.bin"), new byte[1300]);
        source.Write("exact.bin", new byte[512]);
        source.Write("empty.txt", "");
        source.Write("one.bin", new byte[] { 1 });
        source.Write(string.Concat(Enumerable.Repeat("x", 130)) + ".txt", "a name that does not fit the header");
        source.Write("é-日本語.txt", "unicode");
        Directory.CreateDirectory(Path.Combine(source.Folder, "folder"));
    }

    [Fact]
    public async Task TheLengthThatThePlanGivesIsTheLengthOfTheFileAndWhatItHoldsReadsBack()
    {
        using var source = new UploadSource();
        FillTree(source);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);

        using var archive = await CreateAsync(source);

        var tar = ReadAll(archive.FilePath);
        Assert.Equal(ContainerUploadArchive.LengthOf(plan), archive.Length);
        Assert.Equal(archive.Length, tar.Length);
        var entries = await ContainerUploadWriterTests.ReadBackAsync(tar);
        Assert.Equal(plan.Entries.Count, entries.Count);
        Assert.Equal("unicode", Encoding.UTF8.GetString(entries.Single(item => item.Entry.Name == "src/é-日本語.txt").Data));
    }

    [Fact]
    public async Task TheFileIsNamedByItsPurposeAndBelongsToTheCurrentUserAloneAsDoesItsFolder()
    {
        using var source = new UploadSource();
        FillTree(source);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;

        using var archive = await CreateAsync(source);

        Assert.Matches(@"\Acopy-[0-9a-f]{32}\.tar\z", Path.GetFileName(archive.FilePath));
        Assert.Equal(source.PrivateFolder, Path.GetDirectoryName(archive.FilePath));
        foreach (var security in new FileSystemSecurity[]
                 {
                     new FileInfo(archive.FilePath).GetAccessControl(), new DirectoryInfo(source.PrivateFolder).GetAccessControl()
                 })
        {
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
            Assert.True(security.AreAccessRulesProtected);
            Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
            var rule = Assert.Single(rules);
            Assert.Equal(user, rule.IdentityReference);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
        }
    }

    [Fact]
    public async Task EveryCopyGetsItsOwnFile()
    {
        using var source = new UploadSource();
        FillTree(source);

        using var first = await CreateAsync(source);
        using var second = await CreateAsync(source);

        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.Equal(ReadAll(first.FilePath).Length, ReadAll(second.FilePath).Length);
    }

    // WSLc gets this handle as its standard input, and it measures it with GetFileSizeEx. It has to be a synchronous one that
    // stands at the start and can only read, and nobody else can write to the file while PodWin holds it.
    [Fact]
    public async Task TheHandleForWslcIsSynchronousReadOnlyAndAtTheStartAndNobodyElseCanWriteToTheFile()
    {
        using var source = new UploadSource();
        FillTree(source);

        using var archive = await CreateAsync(source);

        Assert.False(archive.Handle.IsAsync);
        Assert.Equal(0, NativeFiles.Position(archive.Handle));
        Assert.Throws<UnauthorizedAccessException>(() => RandomAccess.Write(archive.Handle, new byte[1], 0));
        var first = new byte[512];
        Assert.Equal(512, RandomAccess.Read(archive.Handle, first, 0));
        Assert.Equal(archive.Length, RandomAccess.GetLength(archive.Handle));
        Assert.Throws<IOException>(() => new FileStream(archive.FilePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
    }

    [Fact]
    public async Task TheFileIsGoneWhenTheArchiveIsDisposedAndNotBeforeAndDisposingTwiceIsHarmless()
    {
        using var source = new UploadSource();
        FillTree(source);
        var archive = await CreateAsync(source);
        var path = archive.FilePath;
        Assert.True(File.Exists(path));

        archive.Dispose();
        archive.Dispose();

        Assert.False(File.Exists(path));
        Assert.Empty(source.TemporaryFiles);
    }

    // WSLc's own process can still hold the file when PodWin lets go of it, for example when it was stopped. It can read on, and
    // Windows deletes the file when the last handle to it closes, whoever holds it.
    [Fact]
    public async Task TheFileStaysReadableForWhoeverHoldsItAndGoesWhenTheLastHandleCloses()
    {
        using var source = new UploadSource();
        FillTree(source);
        var archive = await CreateAsync(source);
        var path = archive.FilePath;
        var other = Duplicate(archive.Handle);

        archive.Dispose();

        Assert.Equal(512, RandomAccess.Read(other, new byte[512], 0));
        other.Dispose();
        Assert.False(File.Exists(path));
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ASourceThatChangedLeavesNoFileAndANewCopyStartsClean()
    {
        using var source = new UploadSource();
        FillTree(source);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        File.AppendAllText(Path.Combine(source.Folder, "sub", "b.bin"), "!");

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => ContainerUploadArchive.CreateAsync(
            plan, source.PrivateFolder, ContainerCopyDisk.Real, null, null, CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ACancelDuringTheWriteLeavesNoFile()
    {
        using var source = new UploadSource();
        source.Write("big.bin", new byte[3_000_000]);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        using var cancellation = new CancellationTokenSource();
        var reports = new SynchronousProgress(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ContainerUploadArchive.CreateAsync(
            plan, source.PrivateFolder, ContainerCopyDisk.Real, reports, null, cancellation.Token));

        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ADiskThatFillsUpInTheMiddleIsNotEnoughSpaceAndLeavesNoFile()
    {
        using var source = new UploadSource();
        source.Write("big.bin", new byte[3_000_000]);
        var disk = new ContainerCopyDisk { OpenArchiveWriter = stream => new FullDiskStream(stream, capacity: 1_000_000) };

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => CreateAsync(source, disk));

        Assert.Equal(ContainerUploadRefusal.NotEnoughSpace, exception.Reason);
        Assert.Empty(source.TemporaryFiles);
    }

    // What the archive says about the bytes that WSLc has taken. Each file of a TAR is found by reading the TAR block by block,
    // which is another way than the archive went, and the answers are checked at every byte that matters.
    [Fact]
    public async Task ProgressAndTheUnfinishedFileAreWhatTheBytesOfTheTarSay()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        source.Write("b.bin", new byte[1300]);
        source.Write("c.bin", new byte[1024]);
        source.Write("d.empty", "");
        source.Write("e.bin", new byte[7]);
        using var archive = await CreateAsync(source);
        var files = ScanFiles(ReadAll(archive.FilePath));
        var total = files.Sum(file => file.Size);
        Assert.Equal(5, files.Count);

        long before = 0;
        for (var index = 0; index < files.Count; index++)
        {
            var (name, headerStart, dataStart, size) = files[index];
            var dataEnd = dataStart + (size + 511) / 512 * 512;
            // Nothing of the file has been taken yet, or only its header: no file is cut off but this one, from its first byte on.
            Assert.Null(archive.UnfinishedAt(headerStart));
            Assert.Equal(size > 0 ? name : null, archive.UnfinishedAt(headerStart + 1));
            Assert.Equal(size > 0 ? name : null, archive.UnfinishedAt(dataEnd - 1));
            Assert.Null(archive.UnfinishedAt(dataEnd));
            Assert.Equal(new ContainerCopyProgress(before, index, total), archive.ProgressAt(headerStart));
            // A file without data is complete as soon as its header is taken.
            Assert.Equal(new ContainerCopyProgress(before, size == 0 ? index + 1 : index, total), archive.ProgressAt(dataStart));
            if (size > 1)
                Assert.Equal(new ContainerCopyProgress(before + size / 2, index, total), archive.ProgressAt(dataStart + size / 2));
            // The file counts as complete when its last byte of data is taken, before its padding.
            Assert.Equal(new ContainerCopyProgress(before + size, index + 1, total), archive.ProgressAt(dataStart + size));
            Assert.Equal(new ContainerCopyProgress(before + size, index + 1, total), archive.ProgressAt(dataEnd));
            before += size;
        }

        Assert.Equal(new ContainerCopyProgress(0, 0, total), archive.ProgressAt(0));
        Assert.Equal(new ContainerCopyProgress(total, 5, total), archive.ProgressAt(archive.Length));
        Assert.Null(archive.UnfinishedAt(0));
        Assert.Null(archive.UnfinishedAt(archive.Length));
    }

    [Fact]
    public async Task ProgressNeverGoesBackAsMoreOfTheFileIsTaken()
    {
        using var source = new UploadSource();
        FillTree(source);
        using var archive = await CreateAsync(source);
        var last = new ContainerCopyProgress(0, 0, 0);

        for (long taken = 0; taken <= archive.Length; taken += 97)
        {
            var progress = archive.ProgressAt(taken);
            Assert.True(progress.Bytes >= last.Bytes && progress.Files >= last.Files, $"Progress went back at {taken}.");
            Assert.True(progress.Bytes <= progress.TotalBytes);
            last = progress;
        }
    }

    // A name that does not fit the header is written after a block of its own, the PAX record. The file starts with that block:
    // WSLc that took a byte of it has begun the file.
    [Fact]
    public async Task AFileWithALongNameStartsWithItsExtraHeaderBlock()
    {
        using var source = new UploadSource();
        var name = new string('x', 130) + ".bin";
        source.Write(name, new byte[600]);
        using var archive = await CreateAsync(source);
        var tar = ReadAll(archive.FilePath);
        var extended = tar.AsSpan(512, 512);
        Assert.Equal((byte)'x', extended[156]);

        // The folder's header takes 0 to 512, the PAX block of the file starts at 512, its record follows, then the header.
        Assert.Null(archive.UnfinishedAt(512));
        Assert.Equal("src/" + name, archive.UnfinishedAt(513));
    }

    // The files of a TAR with short names, by reading the headers: the name, where the header starts, where the data starts and its size.
    private static List<(string Name, long HeaderStart, long DataStart, long Size)> ScanFiles(byte[] tar)
    {
        var files = new List<(string, long, long, long)>();
        for (var offset = 0; offset + 512 <= tar.Length;)
        {
            var header = tar.AsSpan(offset, 512);
            if (!header.ContainsAnyExcept((byte)0))
                break;
            var size = Convert.ToInt64(Encoding.ASCII.GetString(header[124..135]).Trim('\0', ' '), 8);
            if (header[156] == (byte)'0')
                files.Add((Encoding.ASCII.GetString(header[..100]).TrimEnd('\0'), offset, offset + 512, size));
            offset += 512 + (int)((size + 511) / 512 * 512);
        }
        return files;
    }

    private static SafeFileHandle Duplicate(SafeFileHandle handle)
    {
        var process = GetCurrentProcess();
        if (!DuplicateHandle(process, handle.DangerousGetHandle(), process, out var duplicate, 0, false, 2))
            throw new IOException("The handle could not be duplicated.", Marshal.GetHRForLastWin32Error());
        return new SafeFileHandle(duplicate, ownsHandle: true);
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);
}
