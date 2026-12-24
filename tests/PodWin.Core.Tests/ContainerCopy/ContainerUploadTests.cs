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

    private static async Task<List<(TarEntry Entry, byte[] Data)>> ReadBackAsync(byte[] tar)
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
    }

    private sealed class SynchronousProgress(Action<ContainerCopyProgress> report) : IProgress<ContainerCopyProgress>
    {
        public void Report(ContainerCopyProgress value) => report(value);
    }
}

[SupportedOSPlatform("windows")]
public sealed class ContainerFileUploaderTests
{
    private static ContainerUploadRequest Request(ContainerUploadPlan plan, string folder = "/home/user") =>
        new(CopyTestSession.Session, CopyTestSession.ContainerId, folder, plan, CopyTestSession.Capabilities);

    [Fact]
    public async Task ACopyInSendsOneTarOnStandardInputWithTheExactArguments()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan, "/home/user with space/日本語/"), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Completed, null, 1, 1, 5), result);
        Assert.Equal(["--session", "podwin-test", "container", "cp", "-", CopyTestSession.ContainerId + ":/home/user with space/日本語"],
            Assert.Single(process.Calls));
        // The folder's header, the file's header and its one block of data, then the two blocks that end a TAR.
        Assert.Equal(512 + 512 + 512 + 1024, process.Input.Length);
    }

    [Fact]
    public async Task ASingleFileThatChangedAfterTheReviewSendsNothingAndSaysSo()
    {
        using var source = new UploadSource();
        var file = source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(file, CancellationToken.None);
        File.AppendAllText(file, "!");

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        // The file is checked before its header is written, so no byte reached WSLc and nothing can be in the container.
        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged), result);
        Assert.Empty(process.Input);
    }

    [Fact]
    public async Task ACopyThatWasCanceledBeforeTheFirstByteSaysThatNothingWasSent()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled), result);
    }

    [Fact]
    public async Task AFolderThatIsNotThereIsReportedAsNotFoundWithNothingInTheContainer()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess { ExitCode = 1, Failure = ContainerCopyProcessFailure.PathNotFound, InputEndsEarly = true };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan, "/missing"), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.PathNotFound), result);
    }

    [Fact]
    public async Task AContainerThatIsGoneIsReportedAsGone()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess { ExitCode = 1, Failure = ContainerCopyProcessFailure.ContainerNotFound };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.ContainerNotFound, result.Status);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task AFailedWslcOrOneThatStoppedReadingIsAFailureAndSomeFilesMayBeThere(int exitCode, bool endedEarly)
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess { ExitCode = exitCode, InputEndsEarly = endedEarly };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true), result);
    }

    [Fact]
    public async Task CancelEndsTheCopyAndSaysThatSomeFilesMayAlreadyBeThere()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        using var cancellation = new CancellationTokenSource();
        var process = new FakeCopyProcess { InputFactory = () => new CancelingSink(cancellation, 5_000) };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        // The container replaces a file when it reads its header and keeps what arrived, so the file that was being sent
        // may be cut off under the name of a complete one.
        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true, IncompleteEntry: "src/a.bin"), result);
    }

    [Fact]
    public async Task ACopyThatStopsBetweenTwoFilesNamesNoFileAsCutOff()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[1000]);
        source.Write("b.bin", new byte[1000]);
        using var cancellation = new CancellationTokenSource();
        // The header of the folder, then a.bin: its header, 1,000 bytes and 24 bytes of padding. The cancel comes with the
        // last byte of that file, so the next header is never sent.
        var process = new FakeCopyProcess { InputFactory = () => new CancelingSink(cancellation, 512 + 512 + 1000 + 24) };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true), result);
    }

    [Fact]
    public async Task AnEmptyFileHasNoDataToCutOffSoItIsNeverNamed()
    {
        using var source = new UploadSource();
        source.Write("empty.txt", "");
        using var cancellation = new CancellationTokenSource();
        // The header of the folder and the header of the empty file are all that is sent for them.
        var process = new FakeCopyProcess { InputFactory = () => new CancelingSink(cancellation, 512 + 512) };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, cancellation.Token);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true), result);
    }

    [Fact]
    public async Task AWriteThatFailsInTheMiddleOfAFileNamesThatFile()
    {
        using var source = new UploadSource();
        source.Write("a.bin", new byte[200_000]);
        var process = new FakeCopyProcess { InputFactory = () => new BrokenPipeSink(5_000) };
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(
            new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true, IncompleteEntry: "src/a.bin"), result);
    }

    [Fact]
    public async Task AFileThatCanNotBeReadInTheMiddleIsRefusedAndNamed()
    {
        using var source = new UploadSource();
        var file = source.Write("a.bin", new byte[200_000]);
        // Another program has locked a range of the file, so the read stops there, after some of its data was sent.
        await using var holder = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        holder.Lock(100_000, 50_000);
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(
            new ContainerUploadResult(
                ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceUnreadable, PartialCopyMayRemain: true,
                IncompleteEntry: "src/a.bin"),
            result);
    }

    /// <summary>A pipe whose other end went away: it takes bytes up to a limit, and then every write fails.</summary>
    private sealed class BrokenPipeSink(long capacity) : Stream
    {
        private long written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => written;
        public override long Position
        {
            get => written;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (written + buffer.Length > capacity)
                throw new IOException("The pipe has been ended.");
            written += buffer.Length;
            return ValueTask.CompletedTask;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ASourceThatChangedAfterTheReviewEndsTheCopyWithItsReasonAndSomeFilesMayBeThere()
    {
        using var source = new UploadSource();
        var first = source.Write("a.txt", "alpha");
        source.Write("b.txt", "bravo");
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);
        File.AppendAllText(Path.Combine(source.Folder, "b.txt"), "!");
        Assert.True(File.Exists(first));

        var result = await uploader.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged, PartialCopyMayRemain: true), result);
    }

    [Fact]
    public async Task AFolderThatNowHoldsPodWinStorageIsRefusedBeforeWSLcStarts()
    {
        using var source = new UploadSource();
        source.Write("a.txt", "alpha");
        var process = new FakeCopyProcess();
        var plan = await new ContainerFileUploader(process).PlanAsync(source.Folder, CancellationToken.None);
        var guarded = new ContainerFileUploader(process, new PodWinStorageGuard([Path.Combine(source.Folder, "storage")]));

        var result = await guarded.UploadAsync(Request(plan), null, CancellationToken.None);

        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.PodWinStorage), result);
        Assert.Empty(process.Calls);
    }

    [Fact]
    public async Task ANameThatLeavesNoRoomInTheFolderOfTheContainerIsRefusedBeforeWslcStarts()
    {
        using var source = new UploadSource();
        // Six bytes in five characters, because Linux counts bytes.
        var file = source.Write("é.txt", "alpha");
        var process = new FakeCopyProcess();
        var uploader = new ContainerFileUploader(process);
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
        var uploader = new ContainerFileUploader(process);
        var plan = await uploader.PlanAsync(source.Folder, CancellationToken.None);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => uploader.UploadAsync(Request(plan, folder), null, CancellationToken.None));
        Assert.Empty(process.Calls);
    }
}
