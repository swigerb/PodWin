using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// What a copy does when a folder that it works in is changed by something else while it runs. Every test makes the
/// change with real folders, files and junctions in a folder of its own and says what must hold afterwards: the copy ends
/// and nothing is written outside the folders that PodWin holds.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerCopyRobustnessTests
{
    private static Task<ContainerCopyClashChoice> CancelClash(ContainerCopyClash clash, CancellationToken token) =>
        Task.FromResult(ContainerCopyClashChoice.Cancel);

    private static async Task<ContainerDownloadResult> DownloadAsync(CopyTestFolder folder, IEnumerable<TarFixtureEntry> entries, string path = "/data") =>
        await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(entries) }).DownloadAsync(
            CopyTestSession.Download(folder.Target, path), CancelClash, null, CancellationToken.None);

    private static string Outside(CopyTestFolder folder)
    {
        var outside = folder.Combine("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        return outside;
    }

    // Property: every written path stays inside the chosen folder, also when something else that can write there
    // changes the staging tree while the copy runs.
    [Fact]
    public async Task AStagedFolderThatBecomesAJunctionDuringTheCopyNeverLeadsAWriteOutsideTheChosenFolder()
    {
        using var folder = new CopyTestFolder();
        var outside = folder.Combine("outside");
        Directory.CreateDirectory(outside);

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data/sub");
            // A concurrent writer exchanges the folder that the copy has just created.
            var sub = Path.Combine(FolderSwap.StagingOf(folder), "data", "sub");
            Directory.Delete(sub);
            PrivateSessionStorageTests.CreateJunction(sub, outside);
            yield return TarFixtureEntry.File("data/sub/x.txt", "x");
        }

        var result = await DownloadAsync(folder, Entries());

        var landed = Path.Combine(folder.Target, "data", "sub");
        var facts = $"status={result.Status}; resultSubIsLink={Directory.Exists(landed) && (File.GetAttributes(landed) & FileAttributes.ReparsePoint) != 0}; " +
            $"outside={string.Join(",", Directory.EnumerateFileSystemEntries(outside).Select(Path.GetFileName))}";
        Assert.True(!Directory.EnumerateFileSystemEntries(outside).Any(), facts);
        Assert.NotEqual(ContainerCopyStatus.Completed, result.Status);
    }

    // Property: cleanup is reported as done only when the staging folder is known to be gone. A state that can't be
    // read, as on a network drive that went away, is not "removed".
    [Fact]
    public async Task CleanupThatCannotReadTheFolderDoesNotReportItAsRemoved()
    {
        using var folder = new CopyTestFolder();
        using var target = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(target, folder.Target);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        var stagingInfo = new DirectoryInfo(staging.Path);
        var targetInfo = new DirectoryInfo(folder.Target);
        var denyAttributes = new FileSystemAccessRule(user, FileSystemRights.ReadAttributes, AccessControlType.Deny);
        var denyList = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var stagingSecurity = stagingInfo.GetAccessControl();
        stagingSecurity.AddAccessRule(denyAttributes);
        stagingInfo.SetAccessControl(stagingSecurity);
        var targetSecurity = targetInfo.GetAccessControl();
        targetSecurity.AddAccessRule(denyList);
        targetInfo.SetAccessControl(targetSecurity);

        ContainerCopyCleanup cleanup;
        try
        {
            cleanup = await staging.RemoveAsync(ContainerCopyDisk.Real);
        }
        finally
        {
            targetSecurity.RemoveAccessRule(denyList);
            targetInfo.SetAccessControl(targetSecurity);
            // PodWin holds the folder open, so it can remove it although other programs can't read it any more.
            if (Directory.Exists(staging.Path))
            {
                stagingSecurity.RemoveAccessRule(denyAttributes);
                stagingInfo.SetAccessControl(stagingSecurity);
            }
        }

        Assert.False(cleanup.Succeeded && Directory.Exists(staging.Path),
            "The cleanup said that the staging folder is gone, but it is still there.");
    }

    // A removal is only reported when Windows says that nothing has the name any more. Any other answer is not "gone",
    // whatever the removal did: a drive that went away, a folder that can't be read and a delete that is pending look so.
    [Theory]
    [InlineData("Unknown")]
    [InlineData("Present")]
    public async Task AnAnswerOtherThanNotFoundIsNeverReportedAsRemoved(string answer)
    {
        using var folder = new CopyTestFolder();
        using var target = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(target, folder.Target);
        var disk = new ContainerCopyDisk { ProbeFolder = _ => Enum.Parse<FolderPresence>(answer) };

        var cleanup = await staging.RemoveAsync(disk);

        Assert.False(cleanup.Succeeded);
        Assert.Equal(staging.Path, cleanup.Path);
    }

    [Fact]
    public async Task ANotFoundAnswerWhileTheFolderAroundItDoesNotAnswerIsNotReportedAsRemoved()
    {
        using var folder = new CopyTestFolder();
        var target = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(target, folder.Target);
        // A path that is not found says nothing when the folder around it can't be asked, as on a drive that went away.
        // Letting go of the chosen folder stands in for that drive.
        target.Dispose();

        var cleanup = await staging.RemoveAsync(ContainerCopyDisk.Real);

        Assert.False(cleanup.Succeeded);
        Assert.Equal(staging.Path, cleanup.Path);
    }

    [Fact]
    public async Task WhileACopyRunsNothingCanMoveOrDeleteTheFoldersThatItWritesInto()
    {
        using var folder = new CopyTestFolder();
        var blocked = new Dictionary<string, bool>();

        bool Blocks(Action change)
        {
            try
            {
                change();
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data");
            yield return TarFixtureEntry.Directory("data/sub");
            // The chosen folder, the staging folder, the folder that holds the chosen folder, and two folders of the tree.
            var staging = FolderSwap.StagingOf(folder);
            blocked["chosen folder"] = Blocks(() => Directory.Move(folder.Target, folder.Root + "-moved"));
            blocked["staging folder"] = Blocks(() => Directory.Move(staging, staging + "-moved"));
            blocked["folder above the chosen folder"] = Blocks(() => Directory.Move(folder.Root, folder.Root + "-moved"));
            blocked["folder of the tree"] = Blocks(() => Directory.Delete(Path.Combine(staging, "data", "sub")));
            blocked["folder above it"] = Blocks(() => Directory.Move(Path.Combine(staging, "data"), Path.Combine(staging, "other")));
            yield return TarFixtureEntry.File("data/sub/x.txt", "x");
        }

        var result = await DownloadAsync(folder, Entries());

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal(
            ["chosen folder", "folder above it", "folder above the chosen folder", "folder of the tree", "staging folder"],
            blocked.Where(pair => pair.Value).Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal(5, blocked.Count);
        Assert.Equal("x", File.ReadAllText(Path.Combine(folder.Target, "data", "sub", "x.txt")));
    }

    [Theory]
    [InlineData("junction")]
    [InlineData("another folder with the same name")]
    public async Task AFolderThatIsExchangedAfterPodWinLetGoOfItEndsTheCopyAndNothingIsWrittenOutside(string exchange)
    {
        using var folder = new CopyTestFolder();
        var outside = Outside(folder);
        var before = CopyTestFolder.Snapshot(outside);

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data/a");
            // A second folder, so that PodWin lets go of the first one.
            yield return TarFixtureEntry.Directory("data/b");
            var a = Path.Combine(FolderSwap.StagingOf(folder), "data", "a");
            if (exchange == "junction")
            {
                FolderSwap.ReplaceWithJunction(a, outside);
            }
            else
            {
                Directory.Delete(a);
                Directory.CreateDirectory(a);
            }
            yield return TarFixtureEntry.File("data/a/x.txt", "x");
        }

        var result = await DownloadAsync(folder, Entries());

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Equal(ContainerCopyRefusal.FolderChanged, result.Refusal);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(outside));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Fact]
    public async Task AnEmptyFolderThatTurnsIntoALinkWhereItStandsNeverTakesAFile()
    {
        using var folder = new CopyTestFolder();
        var outside = Outside(folder);
        var before = CopyTestFolder.Snapshot(outside);

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data/sub");
            // PodWin holds the folder, and a held folder can still be changed into a link where it stands.
            FolderSwap.ConvertToJunctionInPlace(Path.Combine(FolderSwap.StagingOf(folder), "data", "sub"), outside);
            yield return TarFixtureEntry.File("data/sub/x.txt", "x");
        }

        var result = await DownloadAsync(folder, Entries());

        Assert.Equal(ContainerCopyRefusal.FolderChanged, result.Refusal);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(outside));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
    }

    [Theory]
    [InlineData("a file that another program adds")]
    [InlineData("a file that is exchanged for another one")]
    [InlineData("a file that is removed")]
    [InlineData("a folder that another program adds")]
    [InlineData("a link that another program adds")]
    public async Task AFinishedTreeThatIsNotExactlyWhatPodWinCreatedNeverMovesIntoTheChosenFolder(string change)
    {
        using var folder = new CopyTestFolder();
        var outside = Outside(folder);
        var before = CopyTestFolder.Snapshot(outside);

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data");
            yield return TarFixtureEntry.File("data/a.txt", "alpha");
            var tree = Path.Combine(FolderSwap.StagingOf(folder), "data");
            switch (change)
            {
                case "a file that another program adds":
                    File.WriteAllText(Path.Combine(tree, "extra.txt"), "extra");
                    break;
                case "a file that is exchanged for another one":
                    File.Delete(Path.Combine(tree, "a.txt"));
                    File.WriteAllText(Path.Combine(tree, "a.txt"), "alpha");
                    break;
                case "a file that is removed":
                    File.Delete(Path.Combine(tree, "a.txt"));
                    break;
                case "a folder that another program adds":
                    Directory.CreateDirectory(Path.Combine(tree, "extra"));
                    break;
                default:
                    PrivateSessionStorageTests.CreateJunction(Path.Combine(tree, "link"), outside);
                    break;
            }
        }

        var result = await DownloadAsync(folder, Entries());

        Assert.Equal(ContainerCopyStatus.Refused, result.Status);
        Assert.Equal(ContainerCopyRefusal.FolderChanged, result.Refusal);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
        // The cleanup removes a link as a link. What it pointed at is still there.
        Assert.Equal(before, CopyTestFolder.Snapshot(outside));
    }

    [Fact]
    public async Task TheCleanupRemovesALinkAndNeverWhatItPointsAt()
    {
        using var folder = new CopyTestFolder();
        var outside = Outside(folder);
        using var target = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(target, folder.Target);
        var tree = Path.Combine(staging.Path, "deep", "deeper");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "a");
        File.WriteAllText(Path.Combine(staging.Path, "read-only.txt"), "r");
        File.SetAttributes(Path.Combine(staging.Path, "read-only.txt"), FileAttributes.ReadOnly);
        PrivateSessionStorageTests.CreateJunction(Path.Combine(tree, "link"), outside);
        File.CreateSymbolicLink(Path.Combine(staging.Path, "file-link"), Path.Combine(outside, "keep.txt"));
        Directory.CreateSymbolicLink(Path.Combine(staging.Path, "folder-link"), outside);

        var cleanup = await staging.RemoveAsync(ContainerCopyDisk.Real);

        Assert.True(cleanup.Succeeded);
        Assert.False(Directory.Exists(staging.Path));
        Assert.Equal(["keep.txt"], Directory.EnumerateFileSystemEntries(outside).Select(Path.GetFileName));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public async Task AnUnexpectedFailureWhoseTemporaryFolderStaysNamesItInsteadOfThrowing()
    {
        using var folder = new CopyTestFolder();
        var tar = TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt"));
        var process = new FakeCopyProcess
        {
            Output = () => new MemoryStream(tar),
            AfterStreams = () => throw new InvalidOperationException("The process failed in a way that nobody planned for.")
        };
        var disk = new ContainerCopyDisk { BeforeRemoveFolder = _ => throw new IOException("in use") };

        var result = await new ContainerFileDownloader(process, disk).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), CancelClash, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Failed, result.Status);
        Assert.False(result.Cleanup!.Succeeded);
        Assert.Equal(FolderSwap.StagingOf(folder), result.Cleanup.Path);
    }

    [Fact]
    public async Task AFolderThatIsChosenThroughAJunctionIsTheFolderThatItLeadsTo()
    {
        using var folder = new CopyTestFolder();
        var junction = folder.Combine("via-junction");
        PrivateSessionStorageTests.CreateJunction(junction, folder.Target);
        var tar = TarFixtures.Build(TarFixtureEntry.File("report.txt", "report"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }).DownloadAsync(
            CopyTestSession.Download(junction, "/srv/report.txt"), CancelClash, null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal("report", File.ReadAllText(Path.Combine(folder.Target, "report.txt")));
        Assert.Equal(Path.Combine(junction, "report.txt"), result.FinalPath);
        Assert.True(result.Cleanup!.Succeeded);
    }

    [Fact]
    public async Task APodWinStorageFolderThatIsChosenThroughAJunctionIsNeverAWriteTarget()
    {
        using var folder = new CopyTestFolder();
        var storage = folder.Combine("PodWin.Sessions");
        Directory.CreateDirectory(storage);
        var junction = folder.Combine("innocent-name");
        PrivateSessionStorageTests.CreateJunction(junction, storage);
        var process = new FakeCopyProcess();

        var result = await new ContainerFileDownloader(process, null, new PodWinStorageGuard([storage])).DownloadAsync(
            CopyTestSession.Download(junction, "/srv/data"), CancelClash, null, CancellationToken.None);

        Assert.Equal(ContainerCopyRefusal.TargetInPodWinStorage, result.Refusal);
        Assert.Empty(process.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(storage));
    }

    [Theory]
    [InlineData("Report for March.pdf", "REPORT~1.PDF", false)]
    [InlineData("report.pdf", "REPORT.PDF", true)]
    [InlineData("Report.pdf", "Report.pdf", true)]
    public void OnlyTheNameThatIsThereMayBeReplacedNotAShortNameOfAnotherFile(string realName, string requested, bool canReplace)
    {
        Assert.Equal(canReplace, DownloadCommit.CanReplace(newIsFolder: false, new DownloadCommit.ExistingItem(false, false, realName), requested));
    }

    [Fact]
    public async Task ANameThatMatchesAShortNameOfAnotherFileIsNotReplacedAndKeepBothLeavesThatFileAlone()
    {
        using var folder = new CopyTestFolder();
        var longName = Path.Combine(folder.Target, "Report for March.pdf");
        File.WriteAllText(longName, "march");
        var shortName = Path.GetFileName(ShortPath(longName));
        if (string.Equals(shortName, "Report for March.pdf", StringComparison.Ordinal))
        {
            // This drive creates no short names, so no name can match one.
            return;
        }

        var tar = TarFixtures.Build(TarFixtureEntry.File(shortName, "new"));
        ContainerCopyClash? asked = null;

        var replaced = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/" + shortName),
            (clash, _) =>
            {
                asked = clash;
                return Task.FromResult(ContainerCopyClashChoice.Replace);
            }, null, CancellationToken.None);

        Assert.False(asked!.CanReplace);
        Assert.Equal(ContainerCopyStatus.Canceled, replaced.Status);
        Assert.Equal("march", File.ReadAllText(longName));

        var kept = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/" + shortName),
            (_, _) => Task.FromResult(ContainerCopyClashChoice.KeepBoth), null, CancellationToken.None);

        Assert.Equal(ContainerCopyStatus.Completed, kept.Status);
        Assert.True(kept.KeptBoth);
        Assert.Equal("march", File.ReadAllText(longName));
        Assert.Equal("new", File.ReadAllText(kept.FinalPath!));
    }

    private static string ShortPath(string path)
    {
        var buffer = new char[1024];
        var length = GetShortPathNameW(path, buffer, buffer.Length);
        return length == 0 ? path : new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, [Out] char[] shortPath, int length);
}
