using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// Files and folders that OneDrive or another cloud service keeps. They are normal files for a person, so a copy accepts
/// them and reads them the way Windows does. No cloud service runs on a test machine: a file gets the reparse tag by
/// hand, and the second open that makes Windows download a file is replaced by a test.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerUploadCloudTests
{
    private const uint cloudTag = 0x9000001A;
    private const uint cloudTagOfAProvider = 0x9000F01A;

    private static ContainerUploadPlan Plan(string path) => ContainerUploadPlanner.Plan(path, PodWinStorageGuard.None);

    private static ContainerUploadRefusal RefusalOf(Action plan) => Assert.Throws<ContainerUploadRefusedException>(plan).Reason;

    // What a cloud service does when it has the content: the file is read as itself.
    private static SafeFileHandle OpenAsItself(string path) => NativeFiles.OpenOrThrow(
        path, NativeFiles.GenericRead, NativeFiles.ShareRead, NativeFiles.OpenExisting,
        NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint);

    private static async Task<byte[]> WriteAsync(ContainerUploadPlan plan, CloudReader? reader = null)
    {
        using var output = new MemoryStream();
        await ContainerUploadWriter.WriteAsync(plan, output, null, reader, CancellationToken.None);
        return output.ToArray();
    }

    [Fact]
    public void AFileAndAFolderOfACloudServiceArePlannedLikeAnyOther()
    {
        using var source = new UploadSource();
        var cloudFile = source.Write("a.txt", "alpha");
        var providerFile = source.Write(Path.Combine("sub", "b.txt"), "bravo");
        source.Write(Path.Combine("sub", "c.txt"), "charlie");
        FolderSwap.SetReparseTag(cloudFile, cloudTag);
        FolderSwap.SetReparseTag(providerFile, 0x9000101A);

        var folder = Plan(source.Folder);
        var single = Plan(cloudFile);

        Assert.Equal((3, 2, 17L), (folder.FileCount, folder.FolderCount, folder.TotalBytes));
        Assert.Equal((1, 0, 5L), (single.FileCount, single.FolderCount, single.TotalBytes));
        Assert.Equal(0, folder.OnlineOnlyFiles);
    }

    [Fact]
    public void AFolderThatACloudServiceKeepsIsWalkedAndItsFilesAreCopied()
    {
        using var source = new UploadSource();
        var cloudFolder = Path.Combine(source.Folder, "synced");
        Directory.CreateDirectory(cloudFolder);
        FolderSwap.SetReparseTag(cloudFolder, cloudTagOfAProvider);
        File.WriteAllText(Path.Combine(cloudFolder, "x.txt"), "inside");

        var plan = Plan(source.Folder);
        var direct = Plan(cloudFolder);

        Assert.Equal(["src", "src/synced", "src/synced/x.txt"], plan.Entries.Select(entry => entry.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["synced", "synced/x.txt"], direct.Entries.Select(entry => entry.Name));
    }

    [Theory]
    [InlineData(0x9000001Bu)]
    [InlineData(0x80000023u)]
    public void AnyTagThatIsNotACloudTagIsALinkAndRefusesTheCopyAsBefore(uint tag)
    {
        using var source = new UploadSource();
        var file = source.Write(Path.Combine("deep", "a.txt"), "alpha");
        source.Write("fine.txt", "fine");
        FolderSwap.SetReparseTag(file, tag);

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(file)));
        Assert.Equal(ContainerUploadRefusal.SourceIsLink, RefusalOf(() => Plan(source.Folder)));
    }

    [Fact]
    public void FilesThatAreOnlyOnlineAreCountedAndFoldersAndOtherFilesAreNot()
    {
        using var source = new UploadSource();
        foreach (var name in new[] { "a.txt", Path.Combine("sub", "b.txt"), Path.Combine("sub", "c.txt") })
            File.SetAttributes(source.Write(name, "x"), FileAttributes.Offline | FileAttributes.Archive);
        source.Write("local.txt", "x");
        var folder = Directory.CreateDirectory(Path.Combine(source.Folder, "empty"));
        folder.Attributes |= FileAttributes.Offline;

        var plan = Plan(source.Folder);
        var one = Plan(Path.Combine(source.Folder, "a.txt"));

        Assert.Equal((4, 3), (plan.FileCount, plan.FolderCount));
        Assert.Equal(3, plan.OnlineOnlyFiles);
        Assert.Equal(1, one.OnlineOnlyFiles);
        Assert.Equal(0, Plan(Path.Combine(source.Folder, "local.txt")).OnlineOnlyFiles);
    }

    [Theory]
    [InlineData(0x400000u, true)]
    [InlineData(0x1000u, true)]
    [InlineData(0x400420u, true)]
    [InlineData(0x40000u, false)]
    [InlineData(0x420u, false)]
    [InlineData(0x20u, false)]
    public void OnlyTheAttributesThatSayTheContentIsInTheCloudMakeAFileOnlyOnline(uint attributes, bool online)
    {
        Assert.Equal(online, new FileFacts(attributes, 0, default, 0).IsOnlineOnly);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "1 file is only online. Windows downloads it while PodWin copies.")]
    [InlineData(3, "3 files are only online. Windows downloads them while PodWin copies.")]
    public void TheReviewSaysHowManyFilesAreOnlyOnline(int online, string sentence)
    {
        using var source = new UploadSource();
        for (var index = 0; index < 3; index++)
        {
            var file = source.Write($"f{index}.txt", "x");
            if (index < online)
                File.SetAttributes(file, FileAttributes.Offline);
        }

        var plan = Plan(source.Folder);
        var review = ContainerCopyText.ToReview(
            LocalizationTests.English, CopyTestSession.Session,
            new ContainerSummary(new string('a', 64), "web", "alpine:latest", "running", "Up", ""), plan, "/srv/app");

        Assert.Equal(online, plan.OnlineOnlyFiles);
        if (sentence.Length == 0)
        {
            Assert.DoesNotContain("only online", review.Explanation, StringComparison.Ordinal);
            return;
        }
        Assert.EndsWith(" " + sentence, review.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("PodWin packs exactly this file or folder into a private temporary file", review.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACloudFileIsOpenedAgainToBeReadAndItsContentIsWhatReachesTheContainer()
    {
        using var source = new UploadSource();
        var cloud = source.Write("a.txt", "alpha");
        source.Write("b.txt", "bravo");
        FolderSwap.SetReparseTag(cloud, cloudTag);
        var plan = Plan(source.Folder);
        var reopened = new List<string>();

        var tar = await WriteAsync(plan, path =>
        {
            reopened.Add(Path.GetFileName(path));
            return OpenAsItself(path);
        });

        var text = Encoding.ASCII.GetString(tar);
        Assert.Contains("alpha", text, StringComparison.Ordinal);
        Assert.Contains("bravo", text, StringComparison.Ordinal);
        Assert.Equal(["a.txt"], reopened);
    }

    [Fact]
    public async Task ACloudFileThatWasSwappedForAnotherFileBetweenTheTwoOpensIsNotRead()
    {
        using var source = new UploadSource();
        var cloud = source.Write("a.txt", "alpha");
        var other = source.Write("other.txt", "SECRET");
        FolderSwap.SetReparseTag(cloud, cloudTag);
        var plan = Plan(cloud);
        using var output = new MemoryStream();

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(
            () => ContainerUploadWriter.WriteAsync(plan, output, null, _ => OpenAsItself(other), CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task ACloudFileThatWindowsCannotDownloadIsUnreadableAndNothingOfItIsSent()
    {
        using var source = new UploadSource();
        var cloud = source.Write("a.txt", "alpha");
        FolderSwap.SetReparseTag(cloud, cloudTag);
        var plan = Plan(cloud);
        using var output = new MemoryStream();

        // No cloud service is registered for the file, so Windows can't open it as its content: the real second open fails.
        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(
            () => ContainerUploadWriter.WriteAsync(plan, output, null, CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceUnreadable, exception.Reason);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task ACloudFileThatBecameALinkAfterThePlanIsRefusedAndItsTargetIsNeverRead()
    {
        using var source = new UploadSource();
        var cloud = source.Write("a.txt", "alpha");
        var secret = Path.Combine(source.Root, "secret.txt");
        File.WriteAllText(secret, "alpha");
        FolderSwap.SetReparseTag(cloud, cloudTag);
        var plan = Plan(cloud);
        File.Delete(cloud);
        File.CreateSymbolicLink(cloud, secret);
        var reopened = 0;

        var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => WriteAsync(plan, path =>
        {
            reopened++;
            return OpenAsItself(path);
        }));

        Assert.Equal(ContainerUploadRefusal.SourceIsLink, exception.Reason);
        Assert.Equal(0, reopened);
    }

    [Fact]
    public async Task AFolderThatACloudServiceKeepsIsAnOrdinaryTargetOfACopyOutOfAContainer()
    {
        using var folder = new CopyTestFolder();
        FolderSwap.SetReparseTag(folder.Target, cloudTag);
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "alpha"), TarFixtureEntry.File("data/b.txt", "bravo"));
        var copier = new WindowsContainerFileCopier(new FakeCopyProcess { Output = () => new MemoryStream(tar) });

        var target = await copier.InspectTargetAsync(folder.Target, CancellationToken.None);
        var result = await copier.DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"),
            (_, _) => throw new Xunit.Sdk.XunitException("The copy asked about a name that does not exist."),
            null, CancellationToken.None);

        Assert.True(target.CanMarkFiles);
        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
        Assert.Equal((2, 1, 0), (result.Files, result.Folders, result.MarksMissing));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(folder.Target, "data", "a.txt")));
        Assert.Equal(["data"], Directory.EnumerateFileSystemEntries(folder.Target).Select(Path.GetFileName));
    }
}
