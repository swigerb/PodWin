using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Text;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ContainerFileDownloaderTests
{
    private static Task<ContainerCopyClashChoice> NeverAsked(ContainerCopyClash clash, CancellationToken token) =>
        throw new Xunit.Sdk.XunitException("The copy asked about a name that does not exist.");

    private static readonly Dictionary<string, (Func<byte[]> Make, ContainerCopyRefusal Reason)> hostile = new()
    {
        ["symlink"] = (HostileTars.Symlink, ContainerCopyRefusal.Symlink),
        ["symlink to a folder"] = (HostileTars.SymlinkToAFolder, ContainerCopyRefusal.Symlink),
        ["hard link"] = (HostileTars.Hardlink, ContainerCopyRefusal.Hardlink),
        ["character device"] = (HostileTars.CharacterDevice, ContainerCopyRefusal.Device),
        ["block device"] = (HostileTars.BlockDevice, ContainerCopyRefusal.Device),
        ["fifo"] = (HostileTars.Fifo, ContainerCopyRefusal.SpecialFile),
        ["../x"] = (HostileTars.ParentFolder, ContainerCopyRefusal.ParentFolder),
        ["data/a/../../x"] = (HostileTars.ParentFolderInTheMiddle, ContainerCopyRefusal.ParentFolder),
        ["/x"] = (HostileTars.AbsoluteName, ContainerCopyRefusal.AbsoluteName),
        ["C:x"] = (HostileTars.DriveLetterName, ContainerCopyRefusal.UnstorableName),
        ["a:b (a stream name)"] = (HostileTars.StreamName, ContainerCopyRefusal.UnstorableName),
        ["a dot part"] = (HostileTars.DotComponent, ContainerCopyRefusal.InvalidName),
        ["an empty part"] = (HostileTars.EmptyComponent, ContainerCopyRefusal.InvalidName),
        ["CON"] = (() => HostileTars.ReservedName("CON"), ContainerCopyRefusal.ReservedName),
        ["con in lower case"] = (() => HostileTars.ReservedName("con"), ContainerCopyRefusal.ReservedName),
        ["Con.txt"] = (() => HostileTars.ReservedName("Con.txt"), ContainerCopyRefusal.ReservedName),
        ["NUL.tar.gz"] = (() => HostileTars.ReservedName("NUL.tar.gz"), ContainerCopyRefusal.ReservedName),
        ["COM1"] = (() => HostileTars.ReservedName("COM1"), ContainerCopyRefusal.ReservedName),
        ["lpt9"] = (() => HostileTars.ReservedName("lpt9"), ContainerCopyRefusal.ReservedName),
        ["COM superscript one"] = (() => HostileTars.ReservedName("COM\u00B9"), ContainerCopyRefusal.ReservedName),
        ["CONIN$"] = (() => HostileTars.ReservedName("CONIN$"), ContainerCopyRefusal.ReservedName),
        ["x."] = (HostileTars.TrailingDot, ContainerCopyRefusal.UnstorableName),
        ["x (a trailing space)"] = (HostileTars.TrailingSpace, ContainerCopyRefusal.UnstorableName),
        ["a<b"] = (() => HostileTars.UnstorableName("a<b"), ContainerCopyRefusal.UnstorableName),
        ["a>b"] = (() => HostileTars.UnstorableName("a>b"), ContainerCopyRefusal.UnstorableName),
        ["a\"b"] = (() => HostileTars.UnstorableName("a\"b"), ContainerCopyRefusal.UnstorableName),
        ["a|b"] = (() => HostileTars.UnstorableName("a|b"), ContainerCopyRefusal.UnstorableName),
        ["a?b"] = (() => HostileTars.UnstorableName("a?b"), ContainerCopyRefusal.UnstorableName),
        ["a*b"] = (() => HostileTars.UnstorableName("a*b"), ContainerCopyRefusal.UnstorableName),
        ["a backslash"] = (() => HostileTars.UnstorableName("a\\b"), ContainerCopyRefusal.UnstorableName),
        ["a control character"] = (() => HostileTars.UnstorableName("a\u0001b"), ContainerCopyRefusal.UnstorableName),
        ["a right-to-left override"] = (() => HostileTars.UnstorableName("a\u202Eb"), ContainerCopyRefusal.UnstorableName),
        ["a name of 256 characters"] = (() => HostileTars.UnstorableName(new string('n', 256)), ContainerCopyRefusal.NameTooLong),
        ["two names that differ in case"] = (HostileTars.CaseOnlyDuplicate, ContainerCopyRefusal.CaseCollision),
        ["two folders that differ in case"] = (HostileTars.CaseOnlyDuplicateFolder, ContainerCopyRefusal.CaseCollision),
        ["the same name twice"] = (HostileTars.ExactDuplicate, ContainerCopyRefusal.DuplicateName),
        ["a file, then a folder of the same name"] = (HostileTars.FileThenFolderOfTheSameName, ContainerCopyRefusal.NameConflict),
        ["a folder, then a file of the same name"] = (HostileTars.FolderThenFileOfTheSameName, ContainerCopyRefusal.NameConflict),
        ["a second top-level name"] = (HostileTars.SecondTopLevelName, ContainerCopyRefusal.UnexpectedTopLevel),
        ["a name that is not UTF-8"] = (HostileTars.InvalidUtf8Name, ContainerCopyRefusal.NameNotUtf8),
        ["a size of 5 GB"] = (() => HostileTars.SizeThatLies(5L << 30), ContainerCopyRefusal.TooManyBytes),
        ["a size that the stream does not have"] = (() => HostileTars.SizeThatLies(600), ContainerCopyRefusal.NoEndMarker),
        ["a stream cut off in the data"] = (HostileTars.CutOffInTheData, ContainerCopyRefusal.TarTruncated),
        ["a stream cut off in a header"] = (HostileTars.CutOffInTheHeader, ContainerCopyRefusal.TarTruncated),
        ["no end marker"] = (HostileTars.NoEndMarker, ContainerCopyRefusal.NoEndMarker),
        ["one zero block, then the end"] = (HostileTars.OneZeroBlockThenTheEnd, ContainerCopyRefusal.NoEndMarker),
        ["data after the end marker"] = (HostileTars.DataAfterTheEndMarker, ContainerCopyRefusal.TrailingData),
        ["nothing but the end marker"] = (HostileTars.NothingButTheEndMarker, ContainerCopyRefusal.NoEntries),
        ["a wrong checksum"] = (HostileTars.CorruptChecksum, ContainerCopyRefusal.TarDamaged),
        ["bytes that are not a TAR"] = (HostileTars.NotATar, ContainerCopyRefusal.TarDamaged),
        ["a sparse file"] = (HostileTars.SparseFile, ContainerCopyRefusal.UnsupportedEntry),
        ["a global extended header"] = (HostileTars.GlobalExtendedHeader, ContainerCopyRefusal.UnsupportedEntry),
        ["a GNU long name"] = (HostileTars.GnuLongName, ContainerCopyRefusal.UnsupportedEntry)
    };

    public static IEnumerable<object[]> HostileNames() => hostile.Keys.Select(key => new object[] { key });

    [Theory]
    [MemberData(nameof(HostileNames))]
    public async Task AHostileArchiveIsRefusedByNameAndLeavesTheChosenFolderAsItWas(string name)
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "existing.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(folder.Target, "existing-folder"));
        var before = CopyTestFolder.Snapshot(folder.Target);
        var (make, reason) = hostile[name];
        var process = new FakeCopyProcess { Output = () => new MemoryStream(make()) };

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Equal(reason, result.Refusal);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(folder.Target));
        Assert.Equal(["--session", "podwin-test", "container", "cp", CopyTestSession.ContainerId + ":/srv/data", "-"],
            Assert.Single(process.Calls));
    }

    [Fact]
    public async Task AFolderIsCopiedWholeAndTheStagingFolderIsGone()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"),
            TarFixtureEntry.File("data/a.txt", "alpha"),
            TarFixtureEntry.Directory("data/sub"),
            TarFixtureEntry.File("data/sub/b.txt", "bravo!"));
        var progress = new List<ContainerCopyProgress>();

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data/"), NeverAsked,
                new Progress<ContainerCopyProgress>(progress.Add), CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(Path.Combine(folder.Target, "data"), result.FinalPath);
        Assert.Equal((2, 2, 11L, 0), (result.Files, result.Folders, result.Bytes, result.MarksMissing));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(folder.Target, "data", "a.txt")));
        Assert.Equal("bravo!", File.ReadAllText(Path.Combine(folder.Target, "data", "sub", "b.txt")));
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(["data"], Directory.EnumerateFileSystemEntries(folder.Target).Select(Path.GetFileName));
        Assert.False(result.KeptBoth || result.Replaced);
    }

    [Fact]
    public async Task ACopiedFileHasTheMarkOfTheWebAndTheTimeOfTheContainer()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt") with { ModifiedSeconds = 1_700_000_000 });

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"), NeverAsked, null, CancellationToken.None);

        var path = Path.Combine(folder.Target, "report.txt");
        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(0, result.MarksMissing);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).UtcDateTime, File.GetLastWriteTimeUtc(path));
        using var mark = new FileStream(@"\\?\" + path + ":Zone.Identifier", FileMode.Open, FileAccess.Read);
        using var reader = new StreamReader(mark, Encoding.ASCII);
        Assert.Equal("[ZoneTransfer]\r\nZoneId=3\r\n", reader.ReadToEnd());
    }

    [Fact]
    public async Task AMovedFileInheritsFromTheFolderItLandedInAndKeepsNoPrivateAccessList()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        var control = Path.Combine(folder.Target, "control.txt");
        File.WriteAllText(control, "control");

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.False(result.AccessNotRestored);
        static string[] Rules(string path) => new FileInfo(path).GetAccessControl()
            .GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference}|{rule.FileSystemRights}|{rule.AccessControlType}|{rule.IsInherited}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var moved = Path.Combine(folder.Target, "data", "a.txt");
        Assert.False(new FileInfo(moved).GetAccessControl().AreAccessRulesProtected);
        Assert.Equal(Rules(control), Rules(moved));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task AFailedResetOfTheAccessListIsSaidOnlyOnADriveThatKeepsAccessLists(bool resets, bool keepsLists, bool said)
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt"));
        var disk = new ContainerCopyDisk { RestoreAccess = (_, _) => resets, KeepsAccessLists = _ => keepsLists };

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(said, result.AccessNotRestored);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(folder.Target, "report.txt")));
    }

    [Fact]
    public async Task TheAccessListOfAFolderThatWasMovedIntoPlaceIsResetByItsFullPathAndKind()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        var seen = new List<(string Path, bool IsFolder)>();
        var disk = new ContainerCopyDisk
        {
            RestoreAccess = (path, isFolder) =>
            {
                seen.Add((path, isFolder));
                return true;
            }
        };

        await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        var (path, isFolder) = Assert.Single(seen);
        Assert.True(isFolder);
        Assert.Equal(Path.GetFullPath(Path.Combine(folder.Target, "data")), Path.GetFullPath(path), ignoreCase: true);
    }

    [Fact]
    public async Task OnlyACopyThatRanWslcIsMarkedAsStartedAndARefusalBeforeIsNot()
    {
        using var folder = new CopyTestFolder();
        var noWslc = new FakeCopyProcess();
        var hostile = new FakeCopyProcess { Output = () => new MemoryStream(HostileTars.Symlink()) };
        var failing = new FakeCopyProcess { ExitCode = 1 };

        var missing = await new ContainerFileDownloader(noWslc).DownloadAsync(
            CopyTestSession.Download(folder.Combine("no such folder"), "/srv/data"), NeverAsked, null, CancellationToken.None);
        var reservedName = await new ContainerFileDownloader(noWslc).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/CON"), NeverAsked, null, CancellationToken.None);
        var refused = await new ContainerFileDownloader(hostile).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);
        var failed = await new ContainerFileDownloader(failing).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.TargetMissing, false), (missing.Status, missing.Refusal, missing.Started));
        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.ReservedName, false), (reservedName.Status, reservedName.Refusal, reservedName.Started));
        Assert.Empty(noWslc.Calls);
        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.Symlink, true), (refused.Status, refused.Refusal, refused.Started));
        Assert.Equal((ContainerCopyStatus.Failed, true), (failed.Status, failed.Started));
    }

    [Fact]
    public async Task AResultBeforeTheTemporaryFolderExistedHasNoCleanupToReport()
    {
        using var folder = new CopyTestFolder();
        var canceling = new ContainerCopyDisk { FreeBytes = _ => throw new OperationCanceledException() };
        var denied = new ContainerCopyDisk { FreeBytes = _ => throw new UnauthorizedAccessException() };

        var canceled = await new ContainerFileDownloader(new FakeCopyProcess(), canceling).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);
        var failed = await new ContainerFileDownloader(new FakeCopyProcess(), denied).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal((ContainerCopyStatus.Canceled, false), (canceled.Status, canceled.Started));
        Assert.Null(canceled.Cleanup);
        Assert.Equal((ContainerCopyStatus.Failed, false), (failed.Status, failed.Started));
        Assert.Null(failed.Cleanup);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task APathThatTheContainerDoesNotHaveIsNotFoundAndNotAFailedStream()
    {
        using var folder = new CopyTestFolder();
        var process = new FakeCopyProcess { ExitCode = 1, Failure = ContainerCopyProcessFailure.PathNotFound };

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/missing"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.PathNotFound, result.Status);
        Assert.Null(result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task AContainerThatIsGoneIsReportedAsGone()
    {
        using var folder = new CopyTestFolder();
        var process = new FakeCopyProcess { ExitCode = 1, Failure = ContainerCopyProcessFailure.ContainerNotFound };

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.ContainerNotFound, result.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task AWholeArchiveWithAFailedExitCodeIsNotACopy()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        var process = new FakeCopyProcess { Output = () => new MemoryStream(tar), ExitCode = 1 };

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Failed, result.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
        Assert.True(result.Cleanup!.Succeeded);
    }

    [Fact]
    public async Task AnUnexpectedFailureOfTheProcessIsReportedAndStillLeavesTheFolderAsItWas()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        var process = new FakeCopyProcess
        {
            Output = () => new MemoryStream(tar),
            AfterStreams = () => throw new InvalidOperationException("The process failed in a way that nobody planned for.")
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None));

        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task NothingOnStandardOutputWithExitCodeZeroIsRefusedLikeAPromptThatWasDeclined()
    {
        using var folder = new CopyTestFolder();

        var result = await new ContainerFileDownloader(new FakeCopyProcess()).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Equal(ContainerCopyRefusal.NoEndMarker, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task TooManyEntriesAreRefusedAtTheFirstOneOverTheLimit()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/1"), TarFixtureEntry.File("data/2"),
            TarFixtureEntry.File("data/3"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data", CopyTestSession.Small with { MaxEntries = 3 }),
                NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TooManyEntries, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task FoldersThatOnlyTheNamesImplyCountAsEntriesToo()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("data/a/b/c/d/e/f.txt"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data", CopyTestSession.Small with { MaxEntries = 3 }),
                NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TooManyEntries, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task TheBytesOfAllFilesTogetherStayUnderTheChosenLimit()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/1", new byte[400]),
            TarFixtureEntry.File("data/2", new byte[400]), TarFixtureEntry.File("data/3", new byte[400]));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data", CopyTestSession.Small with { MaxBytes = 1000 }),
                NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TooManyBytes, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task APathThatWindowsToolsCouldNotOpenIsRefused()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("data/" + new string('x', 40)));
        var stagingLength = folder.Target.Length + 1 + StagingNameLength;

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data",
                    CopyTestSession.Small with { MaxPathLength = stagingLength + 20 }),
                NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.PathTooLong, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    private static int StagingNameLength => ".podwin-copy-".Length + 16;

    [Theory]
    [InlineData("/srv/CON")]
    [InlineData("/srv/a:b")]
    [InlineData("/srv/trailing.")]
    public async Task ANameThatWindowsCannotStoreIsRefusedBeforeWSLcStarts(string path)
    {
        using var folder = new CopyTestFolder();
        var process = new FakeCopyProcess();

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, path), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Empty(process.Calls);
    }

    [Fact]
    public async Task APodWinStorageFolderIsNeverAWriteTarget()
    {
        using var folder = new CopyTestFolder();
        var storage = Path.Combine(folder.Root, "PodWin.Sessions");
        var inside = Directory.CreateDirectory(Path.Combine(storage, "session-1")).FullName;
        var process = new FakeCopyProcess();
        var downloader = new ContainerFileDownloader(process, null, new PodWinStorageGuard([storage]));

        var inStorage = await downloader.DownloadAsync(
            CopyTestSession.Download(inside, "/srv/data"), NeverAsked, null, CancellationToken.None);
        var elsewhere = await downloader.DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TargetInPodWinStorage, inStorage.Refusal);
        Assert.Equal(ContainerCopyStatus.Refused, elsewhere.Status);
        // Only the second one started WSLc, and its stream was empty.
        Assert.Single(process.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(inside));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative")]
    public async Task AFolderThatIsNotAnAbsoluteExistingFolderIsRefused(string target)
    {
        var process = new FakeCopyProcess();

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TargetMissing, result.Refusal);
        Assert.Empty(process.Calls);
    }

    [Fact]
    public async Task ADriveThatIsTooFullIsRefusedBeforeWSLcStarts()
    {
        using var folder = new CopyTestFolder();
        var process = new FakeCopyProcess();
        var disk = new ContainerCopyDisk { FreeBytes = _ => ContainerCopyLimits.DefaultMinFreeBytes - 1 };

        var result = await new ContainerFileDownloader(process, disk).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data", new ContainerCopyLimits()), NeverAsked, null,
            CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.NotEnoughSpace, result.Refusal);
        Assert.Empty(process.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task TheFreeSpaceIsCheckedAgainstEveryFileNotOnlyAtTheStart()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/1", new byte[600]),
            TarFixtureEntry.File("data/2", new byte[600]));
        // 1,000 bytes are free before the copy and 100 must stay free: the second file does not fit.
        var disk = new ContainerCopyDisk
        {
            FreeBytes = path => 1_000 - Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length)
        };

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data", CopyTestSession.Small with { MinFreeBytes = 100 }),
                NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.NotEnoughSpace, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task ADiskThatFillsUpWhileWritingIsNoSpaceAndLeavesNothing()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/big", new byte[300_000]));
        var disk = new ContainerCopyDisk
        {
            OpenWriter = handle => new FullDiskStream(new FileStream(handle, FileAccess.Write, 4096, isAsync: true), 100_000)
        };

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.NotEnoughSpace, result.Refusal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task CancelInTheMiddleOfTheStreamStopsTheCopyAndLeavesTheFolderAsItWas()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "existing.txt"), "mine");
        var before = CopyTestFolder.Snapshot(folder.Target);
        using var cancellation = new CancellationTokenSource();
        var first = TarFixtures.Build([TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", new byte[5000])],
            endMarker: false);
        var process = new FakeCopyProcess { Output = () => new StallingStream(first, cancellation.Cancel) };

        var result = await new ContainerFileDownloader(process).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, cancellation.Token);

        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(folder.Target));
    }

    [Fact]
    public async Task AStagingFolderThatCannotBeRemovedIsReportedWithItsPlace()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt"));
        var disk = new ContainerCopyDisk { BeforeRemoveFolder = _ => throw new IOException("in use") };

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"), NeverAsked, null, CancellationToken.None);

        // The copy is complete and in its place. Only the empty staging folder stays.
        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.False(result.Cleanup!.Succeeded);
        Assert.Equal(folder.Target, Path.GetDirectoryName(result.Cleanup.Path));
        Assert.StartsWith(".podwin-copy-", Path.GetFileName(result.Cleanup.Path), StringComparison.Ordinal);
        Assert.True(Directory.Exists(result.Cleanup.Path));
        Assert.True(File.Exists(Path.Combine(folder.Target, "report.txt")));
    }

    [Fact]
    public async Task ARefusalWithAStagingFolderThatStaysNamesWhereItIs()
    {
        using var folder = new CopyTestFolder();
        var disk = new ContainerCopyDisk { BeforeRemoveFolder = _ => throw new IOException("in use") };

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(HostileTars.Symlink()) }, disk)
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.Symlink, result.Refusal);
        Assert.False(result.Cleanup!.Succeeded);
        Assert.True(Directory.Exists(result.Cleanup.Path));
    }

    [Fact]
    public async Task AFileThatSomethingElseHoldsKeepsTheRealStagingFolderAndTheResultNamesIt()
    {
        // The real disk, the real removal of the folder and a real lock: nothing here is a fake that throws on cue.
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt"));
        FileStream? held = null;
        var process = new FakeCopyProcess
        {
            Output = () => new MemoryStream(tar),
            AfterStreams = () =>
            {
                var staging = Assert.Single(Directory.EnumerateDirectories(folder.Target, ".podwin-copy-*"));
                held = new FileStream(Path.Combine(staging, "held.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                return Task.CompletedTask;
            }
        };

        try
        {
            var result = await new ContainerFileDownloader(process)
                .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"), NeverAsked, null, CancellationToken.None);

            Assert.Equal(ContainerCopyStatus.Completed, result.Status);
            Assert.False(result.Cleanup!.Succeeded);
            var leftover = Assert.Single(Directory.EnumerateDirectories(folder.Target, ".podwin-copy-*"));
            Assert.Equal(leftover, result.Cleanup.Path);
            Assert.True(File.Exists(Path.Combine(folder.Target, "report.txt")));
        }
        finally
        {
            held?.Dispose();
        }

        // Once the other program lets go, the folder that the result named can be removed.
        Directory.Delete(Assert.Single(Directory.EnumerateDirectories(folder.Target, ".podwin-copy-*")), recursive: true);
    }

    [Fact]
    public async Task ASameNameIsKeptAsItIsAndTheNewOneGetsANumberByDefault()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "report.txt"), "old");
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "new"));
        ContainerCopyClash? asked = null;

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"),
                (clash, _) =>
                {
                    asked = clash;
                    return Task.FromResult(ContainerCopyClashChoice.KeepBoth);
                }, null, CancellationToken.None);

        Assert.Equal(new ContainerCopyClash("report.txt", false, false, true), asked);
        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.True(result.KeptBoth);
        Assert.Equal(Path.Combine(folder.Target, "report (2).txt"), result.FinalPath);
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder.Target, "report.txt")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(folder.Target, "report (2).txt")));
    }

    [Fact]
    public async Task KeepBothTakesTheNextFreeNumberAndKeepsADotFileWhole()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, ".env"), "old");
        File.WriteAllText(Path.Combine(folder.Target, ".env (2)"), "older");
        var tar = TarFixtures.Build(TarFixtureEntry.File(".env", "new"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/.env"),
                (_, _) => Task.FromResult(ContainerCopyClashChoice.KeepBoth), null, CancellationToken.None);

        Assert.Equal(Path.Combine(folder.Target, ".env (3)"), result.FinalPath);
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder.Target, ".env")));
    }

    [Fact]
    public async Task ReplaceReplacesOnlyASingleFileAndOnlyWhenAsked()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "report.txt"), "old");
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "new"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"),
                (_, _) => Task.FromResult(ContainerCopyClashChoice.Replace), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.True(result.Replaced);
        Assert.Equal("new", File.ReadAllText(Path.Combine(folder.Target, "report.txt")));
        Assert.Equal(["report.txt"], Directory.EnumerateFileSystemEntries(folder.Target).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AFolderIsNeverReplacedAndAnAnswerOfReplaceCountsAsCancel()
    {
        using var folder = new CopyTestFolder();
        Directory.CreateDirectory(Path.Combine(folder.Target, "data"));
        File.WriteAllText(Path.Combine(folder.Target, "data", "mine.txt"), "mine");
        var before = CopyTestFolder.Snapshot(folder.Target);
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        ContainerCopyClash? asked = null;

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"),
                (clash, _) =>
                {
                    asked = clash;
                    return Task.FromResult(ContainerCopyClashChoice.Replace);
                }, null, CancellationToken.None);

        Assert.Equal(new ContainerCopyClash("data", true, true, false), asked);
        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.Equal(before, CopyTestFolder.Snapshot(folder.Target));
    }

    [Fact]
    public async Task ADeclinedClashLeavesTheFolderAsItWas()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "report.txt"), "old");
        var before = CopyTestFolder.Snapshot(folder.Target);
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "new"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"),
                (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(folder.Target));
    }

    [Fact]
    public async Task AFileThatIsALinkIsNotOfferedForReplaceEvenWhenItsTargetIsAFile()
    {
        using var folder = new CopyTestFolder();
        var real = Path.Combine(folder.Root, "real.txt");
        File.WriteAllText(real, "real");
        var link = Path.Combine(folder.Target, "report.txt");
        // A symbolic link needs developer mode or elevation. The test fails loudly where that is missing.
        File.CreateSymbolicLink(link, real);

        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "new"));
        ContainerCopyClash? asked = null;

        await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"),
                (clash, _) =>
                {
                    asked = clash;
                    return Task.FromResult(ContainerCopyClashChoice.Cancel);
                }, null, CancellationToken.None);

        Assert.False(asked!.CanReplace);
        Assert.Equal("real", File.ReadAllText(real));
    }

    [Fact]
    public async Task AFileThatACloudServiceTurnsIntoAPlaceholderIsStillTheFileThatWasCopied()
    {
        using var folder = new CopyTestFolder();

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.File("report.txt", "alpha");
            // The sync client uploaded the new file and made it a placeholder while PodWin goes on. The stream is read as it
            // is asked for, so this runs after the file was written and before the copy is checked and moved.
            FolderSwap.SetReparseTag(Path.Combine(FolderSwap.StagingOf(folder), "report.txt"), 0x9000001A);
        }

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(Entries()) })
            .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/report.txt"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(5, new FileInfo(Path.Combine(folder.Target, "report.txt")).Length);
    }

    // Windows refuses to rename a folder while a file below it is open, which a virus scanner does for a moment.
    private static ContainerFileDownloader DownloaderThatHoldsAFileFor(CopyTestFolder folder, TimeSpan holdFor, byte[] tar)
    {
        var process = new FakeCopyProcess
        {
            Output = () => new MemoryStream(tar),
            AfterStreams = () =>
            {
                var holder = new FileStream(
                    Path.Combine(FolderSwap.StagingOf(folder), "data", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                _ = Task.Delay(holdFor).ContinueWith(_ => holder.Dispose(), TaskScheduler.Default);
                return Task.CompletedTask;
            }
        };
        return new ContainerFileDownloader(process);
    }

    [Fact]
    public async Task AProgramThatHoldsAFileOfTheCopyForAMomentDoesNotFailTheMoveIntoPlace()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "alpha"));
        // The tries are at 0, 100 and 350 ms, so the program lets go between the second and the third.
        var downloader = DownloaderThatHoldsAFileFor(folder, TimeSpan.FromMilliseconds(150), tar);

        var result = await downloader.DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(folder.Target, "data", "a.txt")));
        Assert.True(result.Cleanup!.Succeeded);
    }

    [Fact]
    public async Task ACancelWhileAProgramHoldsAFileEndsTheCopyInsteadOfWaitingForTheLastTry()
    {
        using var folder = new CopyTestFolder();
        var before = CopyTestFolder.Snapshot(folder.Target);
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "alpha"));
        // The program holds the file for longer than all the tries last, and lets go after the cancel, so that the folder
        // of the copy can be removed.
        var downloader = DownloaderThatHoldsAFileFor(folder, TimeSpan.FromMilliseconds(900), tar);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var result = await downloader.DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), NeverAsked, null, cancellation.Token);

        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(folder.Target));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(null, false, true)]
    public async Task ADriveThatCannotKeepTheMarkWhenTheReviewKeptQuietIsRefusedBeforeAnythingStarts(
        bool? reviewedCanMark, bool driveCanMark, bool copies)
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "alpha"));
        var process = new FakeCopyProcess { Output = () => new MemoryStream(tar) };
        var disk = new ContainerCopyDisk { CanMarkFilesIn = _ => driveCanMark };
        var request = CopyTestSession.Download(folder.Target, "/srv/report.txt") with { ReviewedCanMarkFiles = reviewedCanMark };

        var result = await new ContainerFileDownloader(process, disk).DownloadAsync(request, NeverAsked, null, CancellationToken.None);

        if (copies)
        {
            Assert.Equal(ContainerCopyStatus.Completed, result.Status);
            Assert.Equal(driveCanMark ? 0 : 1, result.MarksMissing);
            return;
        }

        // Nothing was asked of WSLc and no folder was made, so the result has nothing to clean up.
        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.DriveChangedSinceReview, false), (result.Status, result.Refusal, result.Started));
        Assert.Null(result.Cleanup);
        Assert.Empty(process.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }
}
