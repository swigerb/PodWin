using System.Runtime.Versioning;
using System.Text;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>Builds the source of a copy into a container on a real disk.</summary>
[SupportedOSPlatform("windows")]
internal sealed class UploadSource : IDisposable
{
    private readonly CopyTestFolder folder = new();

    public string Root => folder.Root;

    /// <summary>The folder that a test copies.</summary>
    public string Folder => Path.Combine(Root, "src");

    /// <summary>
    /// Where a copy into a container packs its temporary file in a test. It is not made here: PodWin makes it private to the
    /// current user, and on a hosted PC the folders that a test makes are owned by the administrators group.
    /// </summary>
    public string PrivateFolder => Path.Combine(Root, "private");

    /// <summary>The temporary files of copies that are still there, which is none once a copy has ended in any way.</summary>
    public string[] TemporaryFiles => Directory.Exists(PrivateFolder) ? Directory.GetFiles(PrivateFolder) : [];

    public UploadSource()
    {
        Directory.CreateDirectory(Folder);
    }

    public string Write(string relative, string text)
    {
        var path = Path.Combine(Folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public string Write(string relative, byte[] data)
    {
        var path = Path.Combine(Folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        return path;
    }

    public void Dispose() => folder.Dispose();
}

[SupportedOSPlatform("windows")]
public sealed class ContainerUploadPlannerTests
{
    private static ContainerUploadPlan Plan(string path, PodWinStorageGuard? storage = null, ContainerUploadLimits? limits = null) =>
        ContainerUploadPlanner.Plan(path, storage ?? PodWinStorageGuard.None, limits);

    private static ContainerUploadRefusal RefusalOf(Action plan) =>
        Assert.Throws<ContainerUploadRefusedException>(plan).Reason;

    [Fact]
    public void AFolderIsWalkedOnceIntoFilesFoldersAndSizesWithParentsBeforeTheirChildren()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        source.Write(Path.Combine("sub", "b.bin"), new byte[1300]);
        Directory.CreateDirectory(Path.Combine(source.Folder, "empty"));

        var plan = Plan(source.Folder);

        Assert.Equal("src", plan.TopLevelName);
        Assert.True(plan.IsFolder);
        Assert.Equal(source.Folder, plan.SourcePath);
        Assert.Equal((2, 3, 1305L), (plan.FileCount, plan.FolderCount, plan.TotalBytes));
        Assert.Equal(
            ["src", "src/a.txt", "src/empty", "src/sub", "src/sub/b.bin"], plan.Entries.Select(entry => entry.Name).Order(StringComparer.Ordinal));
        foreach (var entry in plan.Entries.Where(entry => entry.Name.Contains('/')))
        {
            var parent = entry.Name[..entry.Name.LastIndexOf('/')];
            Assert.True(
                plan.Entries.ToList().FindIndex(other => other.Name == parent) < plan.Entries.ToList().IndexOf(entry),
                $"{entry.Name} comes before its folder.");
        }
    }

    [Fact]
    public void ASingleFileIsAPlanOfOneFileWithItsOwnName()
    {
        using var source = new UploadSource();
        var path = source.Write("report.txt", "report");

        var plan = Plan(path);

        Assert.False(plan.IsFolder);
        Assert.Equal("report.txt", plan.TopLevelName);
        Assert.Equal((1, 0, 6L), (plan.FileCount, plan.FolderCount, plan.TotalBytes));
        Assert.Equal(["report.txt"], plan.Entries.Select(entry => entry.Name));
    }

    [Fact]
    public void ATrailingSeparatorDoesNotChangeTheName()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "a");

        Assert.Equal("src", Plan(source.Folder + Path.DirectorySeparatorChar).TopLevelName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative\\path")]
    [InlineData("C:relative")]
    public void APathThatIsNotAbsoluteIsMissing(string path)
    {
        Assert.Equal(ContainerUploadRefusal.SourceMissing, RefusalOf(() => Plan(path)));
    }

    [Fact]
    public void AnAbsolutePathThatDoesNotExistIsMissing()
    {
        using var source = new UploadSource();

        Assert.Equal(ContainerUploadRefusal.SourceMissing, RefusalOf(() => Plan(Path.Combine(source.Root, "nothing"))));
    }

    [Fact]
    public void AWholeDriveIsRefused()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.Equal(ContainerUploadRefusal.DriveRoot, RefusalOf(() => Plan(root)));
    }

    [Fact]
    public void ASymbolicLinkIsRefusedAsTheSourceWhateverItPointsAt()
    {
        using var source = new UploadSource();
        var file = source.Write("real.txt", "real");
        var fileLink = Path.Combine(source.Root, "file-link");
        var folderLink = Path.Combine(source.Root, "folder-link");
        File.CreateSymbolicLink(fileLink, file);
        Directory.CreateSymbolicLink(folderLink, source.Folder);

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(fileLink)));
        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(folderLink)));
    }

    [Fact]
    public void AJunctionIsRefusedAsTheSource()
    {
        using var source = new UploadSource();
        source.Write("real.txt", "real");
        var junction = Path.Combine(source.Root, "junction");
        PrivateSessionStorageTests.CreateJunction(junction, source.Folder);

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(junction)));
    }

    [Theory]
    [InlineData("file symlink")]
    [InlineData("folder symlink")]
    [InlineData("junction")]
    public void ALinkInsideAFolderRefusesTheWholeCopyAtAnyDepth(string kind)
    {
        using var source = new UploadSource();
        source.Write(Path.Combine("deep", "deeper", "a.txt"), "a");
        var outside = Path.Combine(source.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "secret");
        var link = Path.Combine(source.Folder, "deep", "deeper", "link");
        switch (kind)
        {
            case "file symlink":
                File.CreateSymbolicLink(link, Path.Combine(outside, "secret.txt"));
                break;
            case "folder symlink":
                Directory.CreateSymbolicLink(link, outside);
                break;
            default:
                PrivateSessionStorageTests.CreateJunction(link, outside);
                break;
        }

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(source.Folder)));
    }

    [Fact]
    public void PodWinStorageIsRefusedWhetherTheSourceIsItInsideItOrHoldsIt()
    {
        using var source = new UploadSource();
        var storage = Path.Combine(source.Folder, "PodWin.Sessions");
        var session = Path.Combine(storage, "session-1");
        Directory.CreateDirectory(session);
        File.WriteAllText(Path.Combine(session, "storage.vhdx"), "disk");
        var guard = new PodWinStorageGuard([storage]);

        Assert.Equal(ContainerUploadRefusal.PodWinStorage, RefusalOf(() => Plan(storage, guard)));
        Assert.Equal(ContainerUploadRefusal.PodWinStorage, RefusalOf(() => Plan(session, guard)));
        Assert.Equal(ContainerUploadRefusal.PodWinStorage, RefusalOf(() => Plan(Path.Combine(session, "storage.vhdx"), guard)));
        Assert.Equal(ContainerUploadRefusal.PodWinStorage, RefusalOf(() => Plan(source.Folder, guard)));
    }

    [Fact]
    public void ALinkIntoPodWinStorageIsFoundByTheRealPlaceOfTheSource()
    {
        using var source = new UploadSource();
        var storage = Path.Combine(source.Root, "PodWin.Sandboxes");
        Directory.CreateDirectory(storage);
        File.WriteAllText(Path.Combine(storage, "x"), "x");
        var junction = Path.Combine(source.Root, "innocent-name");
        PrivateSessionStorageTests.CreateJunction(junction, storage);

        Assert.Equal(ContainerUploadRefusal.PodWinStorage,
            RefusalOf(() => Plan(junction, new PodWinStorageGuard([storage]))));
    }

    [Fact]
    public void AFolderNextToPodWinStorageIsFine()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "a");
        var storage = Path.Combine(source.Root, "PodWin.Sessions");
        Directory.CreateDirectory(storage);

        Assert.Equal(1, Plan(source.Folder, new PodWinStorageGuard([storage])).FileCount);
    }

    [Fact]
    public void MoreEntriesThanTheLimitAreRefused()
    {
        using var source = new UploadSource();
        source.Write("1", "x");
        source.Write("2", "x");
        source.Write("3", "x");

        Assert.Equal(4, Plan(source.Folder, limits: new ContainerUploadLimits { MaxEntries = 4 }).Entries.Count);
        Assert.Equal(ContainerUploadRefusal.TooManyEntries,
            RefusalOf(() => Plan(source.Folder, limits: new ContainerUploadLimits { MaxEntries = 3 })));
    }

    [Fact]
    public void AFileOverTheLimitOfATarHeaderIsRefusedAndOneAtTheLimitIsNot()
    {
        using var source = new UploadSource();
        var path = source.Write("ten.bin", new byte[10]);
        source.Write("eleven.bin", new byte[11]);

        Assert.Equal(1, Plan(path, limits: new ContainerUploadLimits { MaxFileBytes = 10 }).FileCount);
        Assert.Equal(ContainerUploadRefusal.FileTooLarge,
            RefusalOf(() => Plan(source.Folder, limits: new ContainerUploadLimits { MaxFileBytes = 10 })));
        Assert.Equal(8_589_934_591, ContainerUploadLimits.DefaultMaxFileBytes);
    }

    [Fact]
    public void ANameThatHasNoUtf8FormCannotBeWrittenToATar()
    {
        using var source = new UploadSource();
        source.Write("a\uD800b.txt", "lone surrogate");

        Assert.Equal(ContainerUploadRefusal.NameNotRepresentable, RefusalOf(() => Plan(source.Folder)));
    }

    [Fact]
    public void AnotherPcIsNotASource()
    {
        Assert.True(LocalSources.IsOnAnotherPc(@"\\podwin-no-such-server\share\file.txt"));
        Assert.False(LocalSources.IsOnAnotherPc(Path.GetTempPath()));
    }

    [Fact]
    public async Task APlanForACanceledTokenStopsTheWalk()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "a");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ContainerFileUploader(new FakeCopyProcess()).PlanAsync(source.Folder, cancellation.Token));
    }
}

[SupportedOSPlatform("windows")]
public sealed class ContainerUploadWriterTests
{
    private static async Task<byte[]> WriteAsync(ContainerUploadPlan plan)
    {
        using var output = new MemoryStream();
        await ContainerUploadWriter.WriteAsync(plan, output, null, CancellationToken.None);
        return output.ToArray();
    }

    internal static async Task<List<(TarEntry Entry, byte[] Data)>> ReadBackAsync(byte[] tar)
    {
        var reader = new TarReader(new MemoryStream(tar), new ContainerCopyLimits());
        var entries = new List<(TarEntry, byte[])>();
        while (await reader.ReadNextAsync(CancellationToken.None) is { } entry)
        {
            using var data = new MemoryStream();
            var buffer = new byte[4096];
            int count;
            while ((count = await reader.ReadDataAsync(buffer, CancellationToken.None)) > 0)
                data.Write(buffer, 0, count);
            entries.Add((entry, data.ToArray()));
        }
        return entries;
    }

    [Fact]
    public async Task WhatIsWrittenReadsBackAsTheSameFilesWithTheirContentAndTimes()
    {
        using var source = new UploadSource();
        var big = Enumerable.Range(0, 200_000).Select(index => (byte)(index % 251)).ToArray();
        source.Write("a.txt", "alpha");
        source.Write(Path.Combine("sub", "big.bin"), big);
        source.Write("empty.txt", "");
        Directory.CreateDirectory(Path.Combine(source.Folder, "folder"));
        File.SetLastWriteTimeUtc(Path.Combine(source.Folder, "a.txt"), DateTimeOffset.FromUnixTimeSeconds(1_600_000_000).UtcDateTime);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);

        var tar = await WriteAsync(plan);
        var entries = await ReadBackAsync(tar);

        Assert.Equal(0, tar.Length % 512);
        Assert.Equal(plan.Entries.Count, entries.Count);
        var byName = entries.ToDictionary(item => item.Entry.Name.TrimEnd('/'));
        Assert.Equal(["src", "src/a.txt", "src/empty.txt", "src/folder", "src/sub", "src/sub/big.bin"], byName.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TarEntryKind.Directory, byName["src/sub"].Entry.Kind);
        Assert.Equal("alpha", Encoding.UTF8.GetString(byName["src/a.txt"].Data));
        Assert.Equal(big, byName["src/sub/big.bin"].Data);
        Assert.Empty(byName["src/empty.txt"].Data);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_600_000_000), byName["src/a.txt"].Entry.Modified);
        Assert.All(tar.AsSpan(tar.Length - 1024).ToArray(), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task EveryHeaderHasOwnerRootFilesWithoutExecuteBitsAndFoldersThatCanBeEntered()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "x");
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);

        var tar = await WriteAsync(plan);

        static string Field(byte[] block, int offset, int length) =>
            Encoding.ASCII.GetString(block, offset, length).TrimEnd('\0', ' ');
        var folder = tar[..512];
        var file = tar[512..1024];
        Assert.Equal("src/", Field(folder, 0, 100));
        Assert.Equal(("0000755", "0000000", "0000000", "5"), (Field(folder, 100, 8), Field(folder, 108, 8), Field(folder, 116, 8), Field(folder, 156, 1)));
        Assert.Equal("src/a.txt", Field(file, 0, 100));
        Assert.Equal(("0000644", "0000000", "0000000", "0"), (Field(file, 100, 8), Field(file, 108, 8), Field(file, 116, 8), Field(file, 156, 1)));
        Assert.Equal("00000000001", Field(file, 124, 12));
        Assert.Equal(("ustar", "00", "", ""), (Field(file, 257, 5), Field(file, 263, 2), Field(file, 265, 32), Field(file, 297, 32)));
        Assert.True(TarReader.HasValidChecksum(folder));
        Assert.True(TarReader.HasValidChecksum(file));
    }

    [Fact]
    public async Task AHeaderMatchesWhatAnIndependentWriterMakesForTheSameFile()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "hi");
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).UtcDateTime);
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);

        var tar = await WriteAsync(plan);

        // The fixture names the owner root; PodWin leaves the names empty and the numbers at zero.
        var expected = TarFixtures.Edit(TarFixtures.Build(TarFixtureEntry.File("a.txt", "hi")), 0, header =>
        {
            header.AsSpan(265, 64).Clear();
        });
        Assert.Equal(expected[..512], tar[..512]);
        Assert.Equal(expected[512..1024], tar[512..1024]);
        Assert.Equal(expected.Length, tar.Length);
    }

    [Fact]
    public async Task LongAndNonAsciiNamesTravelInPaxRecordsAndReadBackWhole()
    {
        using var source = new UploadSource();
        var deep = string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat(new string('d', 40), 4));
        source.Write(Path.Combine(deep, "file.txt"), "deep");
        source.Write("é-日本語 file.txt", "unicode");
        source.Write(string.Concat(Enumerable.Repeat("x", 90)) + ".txt", "ascii but long with the folder");
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);

        var tar = await WriteAsync(plan);
        var entries = await ReadBackAsync(tar);

        var expected = plan.Entries.Select(entry => entry.IsFolder ? entry.Name + "/" : entry.Name).Order(StringComparer.Ordinal);
        Assert.Equal(expected, entries.Select(item => item.Entry.Name).Order(StringComparer.Ordinal));
        Assert.Contains("PaxHeaders.0/", Encoding.ASCII.GetString(tar), StringComparison.Ordinal);
        Assert.Equal("unicode", Encoding.UTF8.GetString(entries.Single(item => item.Entry.Name == "src/é-日本語 file.txt").Data));
    }

    [Fact]
    public async Task AFileThatGrewAfterThePlanEndsTheCopy()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        File.AppendAllText(path, "6");

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
    }

    [Fact]
    public async Task AFileThatShrankAfterThePlanEndsTheCopy()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        File.WriteAllText(path, "12");

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
    }

    [Fact]
    public async Task AFileThatWasReplacedByAnotherOfTheSameSizeIsNotTheFileThatWasReviewed()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        File.Delete(path);
        File.WriteAllText(path, "ABCDE");

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
    }

    [Fact]
    public async Task AFileThatBecameALinkIsRefusedAndItsTargetIsNeverRead()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var secret = Path.Combine(source.Root, "secret.txt");
        File.WriteAllText(secret, "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        File.Delete(path);
        File.CreateSymbolicLink(path, secret);
        using var output = new MemoryStream();

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(
            () => ContainerUploadWriter.WriteAsync(plan, output, null, CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, exception.Reason);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task AFolderReplacedByAJunctionToAnotherFolderWithTheSameFilesIsCaughtByTheFileIdentity()
    {
        using var source = new UploadSource();
        source.Write(Path.Combine("sub", "a.txt"), "12345");
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        var other = Path.Combine(source.Root, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "a.txt"), "ABCDE");
        Directory.Delete(Path.Combine(source.Folder, "sub"), recursive: true);
        PrivateSessionStorageTests.CreateJunction(Path.Combine(source.Folder, "sub"), other);
        using var output = new MemoryStream();

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(
            () => ContainerUploadWriter.WriteAsync(plan, output, null, CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
        Assert.DoesNotContain("ABCDE", Encoding.ASCII.GetString(output.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileThatIsGoneAfterThePlanHasChanged()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        File.Delete(path);

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
    }

    [Fact]
    public async Task AFileThatAnotherProgramIsWritingCannotBeReadConsistently()
    {
        using var source = new UploadSource();
        var path = source.Write("a.txt", "12345");
        var plan = ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);
        await using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan));

        Assert.Equal(ContainerUploadRefusal.SourceUnreadable, exception.Reason);
    }

    [Fact]
    public async Task ACanceledWriteStopsAtOnce()
    {
        using var source = new UploadSource();
        source.Write("a.txt", new byte[100_000]);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        using var cancellation = new CancellationTokenSource();
        await using var sink = new CancelingSink(cancellation, 600);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ContainerUploadWriter.WriteAsync(plan, sink, null, cancellation.Token));
    }

    [Fact]
    public async Task ProgressNamesBytesAndTheTotalThatThePlanKnew()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[300_000]);
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        var seen = new List<ContainerCopyProgress>();
        using var output = new MemoryStream();

        await ContainerUploadWriter.WriteAsync(plan, output, new SynchronousProgress(seen.Add), CancellationToken.None);

        var last = seen[^1];
        Assert.Equal((300_000L, 1, (long?)300_000L), (last.Bytes, last.Files, last.TotalBytes));
        Assert.All(seen, report => Assert.True(report.Preparing));
    }
}

[SupportedOSPlatform("windows")]
public sealed class ContainerFileUploaderTests
{
    private static ContainerUploadRequest Request(ContainerUploadPlan plan, string folder = "/home/user") =>
        new(CopyTestSession.Session, CopyTestSession.ContainerId, folder, plan, CopyTestSession.Capabilities);

    // The temporary file of a copy is packed below the folder of the test, never in the folders of PodWin.
    private static ContainerFileUploader Uploader(
        UploadSource source, IContainerCopyProcess process, ContainerCopyDisk? disk = null, PodWinStorageGuard? storage = null) =>
        new(process, storage, privateFolder: source.PrivateFolder, disk: disk);

    [Fact]
    public async Task ACopyInSendsOneTarAsAFileWithTheExactArgumentsAndDeletesTheFileAfterwards()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan, "/home/user with space/日本語/"), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Completed, null, 1, 1, 5), result);
        Assert.Equal(["--session", "podwin-test", "container", "cp", "-", CopyTestSession.ContainerId + ":/home/user with space/日本語"],
            Assert.Single(process.Calls));
        // The folder's header, the file's header and its one block of data, then the two blocks that end a TAR.
        Assert.Equal(512 + 512 + 512 + 1024, process.Input.Length);
        var entries = await ContainerUploadWriterTests.ReadBackAsync(process.Input);
        Assert.Equal("alpha", System.Text.Encoding.UTF8.GetString(Assert.Single(entries, item => item.Entry.Name == "src/a.txt").Data));
        // WSLc was told that it took nothing when it started, and everything at its end.
        Assert.Equal(0, process.Taken[0]);
        Assert.Equal(process.Input.Length, process.Taken[^1]);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ASingleFileThatChangedAfterTheReviewSendsNothingAndWslcNeverStarts()
    {
        using var source = new UploadSource();
        var file = source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(file, CancellationToken.None);
        File.AppendAllText(file, "!");

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ACopyThatWasCanceledBeforeItStartedSaysThatNothingWasSentAndMakesNoFile()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled), result);
        Assert.Empty(process.Calls);
        Assert.False(Directory.Exists(source.PrivateFolder));
    }

    // The cancel comes when the last report of the packing is made, which is before WSLc starts.
    [Fact]
    public async Task ACancelWhilePackingSaysThatNothingWasSentAndLeavesNoFile()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[3_000_000]);
        using var cancellation = new CancellationTokenSource();
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);
        var preparing = new List<ContainerCopyProgress>();

        var result = await uploader.UploadAsync(
            Request(plan), new SynchronousProgress(report =>
            {
                preparing.Add(report);
                cancellation.Cancel();
            }),
            cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled), result);
        Assert.All(preparing, report => Assert.True(report.Preparing));
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFolderThatIsNotThereIsReportedAsNotFoundWithNothingInTheContainer()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        // The engine answers before it takes any file, and WSLc stops reading after a part of what it had read.
        var process = new FakeCopyProcess
        {
            ExitCode = 1, Failure = ContainerCopyProcessFailure.PathNotFound, InputEndsEarly = true, TakeBytes = 4096
        };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan, "/missing"), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.PathNotFound), result);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AContainerThatIsGoneIsReportedAsGone()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess { ExitCode = 1, Failure = ContainerCopyProcessFailure.ContainerNotFound };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.ContainerNotFound, result.Status);
        Assert.Empty(source.TemporaryFiles);
    }

    // WSLc that failed after it took the whole file, and WSLc that took only a part of it and exited with 0: neither made a copy.
    [Theory]
    [InlineData(1, false, null)]
    [InlineData(0, true, 100L)]
    public async Task AFailedWslcOrOneThatTookOnlyAPartIsAFailureAndSomeFilesMayBeThere(int exitCode, bool endedEarly, long? takes)
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess { ExitCode = exitCode, InputEndsEarly = endedEarly, TakeBytes = takes };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true), result);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task CancelWhileWslcReadsEndsTheCopyAndNamesTheFileThatMayBeCutOff()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        using var cancellation = new CancellationTokenSource();
        var process = new FakeCopyProcess { TakeBytes = 5_000, WaitsForCancel = true, AfterTaking = () => cancellation.CancelAsync() };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        // The container replaces a file when it reads its header and keeps what arrived, so the file that was being taken
        // may be cut off under the name of a complete one.
        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true, IncompleteEntry: "src/a.bin"), result);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ACancelBeforeWslcTookAnythingStillSaysThatFilesMayBeThereButNamesNoFile()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        using var cancellation = new CancellationTokenSource();
        // The position of 0 says nothing: another WSLc might read the file in another way.
        var process = new FakeCopyProcess { TakeBytes = 0, WaitsForCancel = true, AfterTaking = () => cancellation.CancelAsync() };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true), result);
        Assert.Empty(source.TemporaryFiles);
    }

    // a.bin and b.bin have 1,000 bytes each: the folder's header takes 0 to 512, the header of a.bin 512 to 1,024, its data and its
    // 24 bytes of padding 1,024 to 2,048, and the header of b.bin starts at 2,048. A file is named from the first byte of its
    // header taken until its padding is taken, and a file whose header was not started is never named.
    [Theory]
    [InlineData(512, null)]
    [InlineData(513, "src/a.bin")]
    [InlineData(1_023, "src/a.bin")]
    [InlineData(1_500, "src/a.bin")]
    [InlineData(2_047, "src/a.bin")]
    [InlineData(2_048, null)]
    [InlineData(2_049, "src/b.bin")]
    [InlineData(3_000, "src/b.bin")]
    [InlineData(4_096, null)]
    public async Task AFileIsNamedAsCutOffExactlyFromItsFirstHeaderByteToItsLastPaddingByte(long takes, string? named)
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[1000]);
        source.Write("b.bin", new byte[1000]);
        using var cancellation = new CancellationTokenSource();
        var process = new FakeCopyProcess { TakeBytes = takes, WaitsForCancel = true, AfterTaking = () => cancellation.CancelAsync() };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true, IncompleteEntry: named), result);
    }

    // The folder's header takes 0 to 512, the header of the empty file 512 to 1,024, and the end of the TAR follows.
    [Theory]
    [InlineData(600)]
    [InlineData(1_024)]
    [InlineData(1_500)]
    public async Task AnEmptyFileHasNoDataToCutOffSoItIsNeverNamed(long takes)
    {
        using var source = new UploadSource();
        source.Write("empty.txt", "");
        using var cancellation = new CancellationTokenSource();
        var process = new FakeCopyProcess { TakeBytes = takes, WaitsForCancel = true, AfterTaking = () => cancellation.CancelAsync() };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true), result);
    }

    [Fact]
    public async Task AWslcThatFailsInTheMiddleOfAFileNamesThatFile()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        var process = new FakeCopyProcess { ExitCode = 1, TakeBytes = 5_000 };
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true, IncompleteEntry: "src/a.bin"), result);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFileThatCanNotBeReadInTheMiddleIsRefusedWhilePackingAndNothingIsSent()
    {
        using var source = new UploadSource();
        var file = source.Write("a.bin", new byte[200_000]);
        // Another program has locked a range of the file, so the read stops there.
        await using var holder = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        holder.Lock(100_000, 50_000);
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceUnreadable), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ASourceThatChangedAfterTheReviewEndsTheCopyWithItsReasonBeforeWslcStartsAndNothingWasSent()
    {
        using var source = new UploadSource();
        var first = source.Write("a.txt", "alpha");
        source.Write("b.txt", "bravo");
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);
        File.AppendAllText(Path.Combine(source.Folder, "b.txt"), "!");
        Assert.True(File.Exists(first));

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        // The first file was fine, and the second one ended the packing, so no byte reached WSLc.
        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFolderThatNowHoldsPodWinStorageIsRefusedBeforeWSLcStarts()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var plan = await Uploader(source, process).PlanAsync(source.Folder, CancellationToken.None);
        var guarded = Uploader(source, process, storage: new PodWinStorageGuard([Path.Combine(source.Folder, "storage")]));

        var result = await guarded.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.PodWinStorage), result);
        Assert.Empty(process.Calls);
        Assert.False(Directory.Exists(source.PrivateFolder));
    }

    [Fact]
    public async Task ANameThatLeavesNoRoomInTheFolderOfTheContainerIsRefusedBeforeWslcStarts()
    {
        using var source = new UploadSource();
        // Six bytes in five characters, because Linux counts bytes.
        var file = source.Write("é.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(file, CancellationToken.None);
        // The path in the container is the folder, a slash and the name, and Linux stops at 4,096 bytes.
        var fits = "/" + new string('a', 4096 - 6 - 2);
        var tooLong = fits + "a";

        var tooLongResult = await uploader.UploadAsync(Request(plan, tooLong), null, CancellationToken.None);
        Assert.Empty(process.Calls);
        var fitsResult = await uploader.UploadAsync(Request(plan, fits), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.NameNotRepresentable), tooLongResult);
        Assert.Equal(ContainerCopyStatus.Completed, fitsResult.Status);
        Assert.Single(process.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative")]
    [InlineData("/a/../b")]
    public async Task AFolderInTheContainerThatIsNotAnAbsolutePlainPathNeverStartsWSLc(string folder)
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => uploader.UploadAsync(Request(plan, folder), null, CancellationToken.None));
        Assert.Empty(process.Calls);
    }

    // The drive has to keep PodWin's limit free after the TAR is written, and it is checked before anything is made, so that a
    // source that can't be read is not what the person hears about when the real problem is the space.
    [Fact]
    public async Task ADriveThatWouldKeepLessThanTheLimitFreeRefusesBeforeAnythingIsWrittenAndBeforeWslcStarts()
    {
        using var source = new UploadSource();
        var file = source.Write("a.bin", new byte[200_000]);
        // The source can't be read, so a copy that began to pack it would end with another reason.
        await using var holder = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        holder.Lock(100_000, 50_000);
        var process = new FakeCopyProcess();
        var packed = false;
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);
        var length = ContainerUploadArchive.LengthOf(plan);
        var tight = new ContainerCopyDisk
        {
            // Enough for the temporary file alone, but not for the files that the container then stores on the same drive.
            FreeBytes = _ => ContainerCopyLimits.DefaultMinFreeBytes + 2 * length - 1,
            OpenArchiveWriter = stream =>
            {
                packed = true;
                return stream;
            }
        };

        var result = await Uploader(source, process, tight).UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.NotEnoughSpace), result);
        Assert.False(packed);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task ADriveThatKeepsExactlyTheLimitFreeAfterTheTarAndTheFilesInTheContainerIsEnough()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var plan = await Uploader(source, process).PlanAsync(source.Folder, CancellationToken.None);
        var enough = new ContainerCopyDisk { FreeBytes = _ => ContainerCopyLimits.DefaultMinFreeBytes + 2 * ContainerUploadArchive.LengthOf(plan) };

        var result = await Uploader(source, process, enough).UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
    }

    // A full disk is a drive without space. Any other failure to make or write the file is the temporary file that failed, and
    // the source is not blamed for it. Nothing was sent in either case, and the file is gone.
    [Theory]
    [InlineData(0x80070070, ContainerUploadRefusal.NotEnoughSpace)]
    [InlineData(0x80070027, ContainerUploadRefusal.NotEnoughSpace)]
    [InlineData(0x80070005, ContainerUploadRefusal.TemporaryFileFailed)]
    [InlineData(0x80004005, ContainerUploadRefusal.TemporaryFileFailed)]
    public async Task AFileThatCanNotBeWrittenRefusesAsFullOrAsFailedAndNothingIsSent(uint hresult, ContainerUploadRefusal reason)
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        var process = new FakeCopyProcess();
        var failing = new ContainerCopyDisk
        {
            OpenArchiveWriter = stream => new FailingWriter(stream, new IOException("The disk refused.", unchecked((int)hresult)))
        };
        var uploader = Uploader(source, process, failing);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, reason), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFileThatIsDeniedIsTheTemporaryFileAndNotTheSource()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        var process = new FakeCopyProcess();
        var denied = new ContainerCopyDisk { OpenArchiveWriter = stream => new FailingWriter(stream, new UnauthorizedAccessException()) };
        var uploader = Uploader(source, process, denied);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.TemporaryFileFailed), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFolderForTheTemporaryFileThatIsNotPrivateIsRefusedAndNothingIsWrittenInIt()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        // A folder that the test makes itself has the access list of its parent, so other users can use it.
        Directory.CreateDirectory(source.PrivateFolder);
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.TemporaryFileFailed), result);
        Assert.Empty(process.Calls);
        Assert.Empty(source.TemporaryFiles);
    }

    [Fact]
    public async Task AFolderForTheTemporaryFileThatIsNotAFullPathIsRefusedAndNothingIsSent()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var plan = await Uploader(source, process).PlanAsync(source.Folder, CancellationToken.None);

        var result = await new ContainerFileUploader(process, privateFolder: "relative").UploadAsync(Request(plan), null, CancellationToken.None);

        // A relative folder depends on where the process happens to run, so PodWin trusts no file in it.
        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.TemporaryFileFailed), result);
        Assert.Empty(process.Calls);
    }

    // A copy has two parts: PodWin packs the files, and WSLc takes the file. The first is told with Preparing, the second is not.
    [Fact]
    public async Task TheProgressTellsThePackingFirstAndThenWhatWslcTookAndEndsWithTheWholeCopy()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[300_000]);
        source.Write("b.bin", new byte[5]);
        var process = new FakeCopyProcess();
        var uploader = Uploader(source, process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);
        var seen = new List<ContainerCopyProgress>();

        var result = await uploader.UploadAsync(Request(plan), new SynchronousProgress(seen.Add), CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        var firstTaken = seen.FindIndex(report => !report.Preparing);
        Assert.True(firstTaken > 0, "The packing was not reported before what WSLc took.");
        Assert.All(seen[..firstTaken], report => Assert.True(report.Preparing));
        Assert.All(seen[firstTaken..], report => Assert.False(report.Preparing));
        Assert.Equal(new ContainerCopyProgress(300_005, 2, 300_005, Preparing: true), seen[firstTaken - 1]);
        Assert.Equal(new ContainerCopyProgress(0, 0, 300_005), seen[firstTaken]);
        Assert.Equal(new ContainerCopyProgress(300_005, 2, 300_005), seen[^1]);
        // Neither part goes back.
        Assert.Equal(seen.Where(report => !report.Preparing).Select(report => report.Bytes).Order(), seen.Where(report => !report.Preparing).Select(report => report.Bytes));
    }
}

/// <summary>A stream that writes through to the file until a test makes it fail the way a disk can.</summary>
internal sealed class FailingWriter(Stream inner, Exception failure) : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => inner.Length;
    public override long Position
    {
        get => inner.Position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw failure;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw failure;

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
