using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ContainerCopyTextTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly string id = new('a', 64);
    private static readonly ContainerSummary container = new(id, "web", "alpine:latest", "running", "Up", "");
    private static readonly RuntimeSession session = CopyTestSession.Session;

    [Fact]
    public void EveryResourceKeyTheCopyCodeUsesExistsInEnglishWithText()
    {
        var sources = new[] { "ContainerCopyText.cs", "ContainerCopyViewModels.cs", "ContainerCopyFlow.cs", "ContainersViewModel.Copy.cs" };
        var keys = sources
            .SelectMany(file => Regex.Matches(SourceTree.Read($@"src\PodWin.Presentation\{file}"), "\"(Containers?(?:Copy|ActionUnavailableCopy)\\w*)\"")
                .Select(match => match.Groups[1].Value))
            .Where(key => !key.EndsWith('_'))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.True(keys.Length > 60, $"Only {keys.Length} keys were found.");
        var missing = keys.Where(key =>
            !(LocalizationTests.resources.TryGetValue(key, out var text) && text.Length > 0) &&
            // The automation ID prefixes of the row menu are x:Uid names, not keys.
            !LocalizationTests.resources.Keys.Any(name => name.StartsWith(key + ".", StringComparison.Ordinal))).ToArray();
        Assert.True(missing.Length == 0, "Missing in en-US: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryRefusalHasFixedTextWithNoPlaceholderLeft()
    {
        foreach (var refusal in Enum.GetValues<ContainerCopyRefusal>())
        {
            var text = ContainerCopyText.DownloadRefusal(english, refusal, 100L << 20);
            Assert.NotEmpty(text);
            Assert.DoesNotMatch(@"\{\d", text);
        }

        foreach (var refusal in Enum.GetValues<ContainerUploadRefusal>())
        {
            var text = ContainerCopyText.UploadRefusal(english, refusal);
            Assert.NotEmpty(text);
            Assert.DoesNotMatch(@"\{\d", text);
        }
    }

    [Fact]
    public void ARefusalNamesItsLimitInWholeUnits()
    {
        Assert.Equal("The copy is larger than your limit of 100 MB.",
            ContainerCopyText.DownloadRefusal(english, ContainerCopyRefusal.TooManyBytes, 100L << 20));
        Assert.Equal("The copy is larger than your limit of 10 GB.",
            ContainerCopyText.DownloadRefusal(english, ContainerCopyRefusal.TooManyBytes, 10L << 30));
        Assert.Equal("The drive needs at least 1 GB of free space for a copy.",
            ContainerCopyText.DownloadRefusal(english, ContainerCopyRefusal.NotEnoughSpace, 1L << 30));
        Assert.Contains(ContainerCopyLimits.DefaultMaxEntries.ToString("N0", CultureInfo.CurrentCulture),
            ContainerCopyText.DownloadRefusal(english, ContainerCopyRefusal.TooManyEntries, 0), StringComparison.Ordinal);
        Assert.Contains(ContainerCopyLimits.DefaultMaxEntries.ToString("N0", CultureInfo.CurrentCulture),
            ContainerCopyText.UploadRefusal(english, ContainerUploadRefusal.TooManyEntries), StringComparison.Ordinal);
        // The names of all the entries have a limit of their own, and the text says that one and not the count of entries.
        Assert.Equal("The names of its files and folders add up to more than 64 MB.",
            ContainerCopyText.UploadRefusal(english, ContainerUploadRefusal.NamesTooLong));
        // The temporary file of a copy into a container needs room, and PodWin keeps the same free space as for a copy out.
        Assert.Equal(
            "There isn't enough free space on this PC. PodWin first packs the files into a temporary file, and then the container stores them as well, so the copy needs twice their size. PodWin keeps at least 1 GB free.",
            ContainerCopyText.UploadRefusal(english, ContainerUploadRefusal.NotEnoughSpace));
        Assert.Equal("PodWin couldn't write its temporary file on this PC.",
            ContainerCopyText.UploadRefusal(english, ContainerUploadRefusal.TemporaryFileFailed));
    }

    [Fact]
    public void ADriveThatChangedSinceTheReviewSaysSoAndHowToGoOn()
    {
        Assert.Equal(
            "This drive can't mark files as downloaded, and the review didn't say so. Start the copy again to see a new review.",
            ContainerCopyText.DownloadRefusal(english, ContainerCopyRefusal.DriveChangedSinceReview, 1L << 30));
    }

    [Theory]
    [InlineData(ContainerCopyRefusal.Symlink, "The container sent a link", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.Hardlink, "The container sent a link", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.Device, "The container sent a device", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.ParentFolder, "points outside the folder you chose", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.AbsoluteName, "points outside the folder you chose", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.UnexpectedTopLevel, "something other than the path you asked for", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.ReservedName, "a name that Windows can't store", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.CaseCollision, "two names that Windows treats as the same", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.TooManyEntries, "files and folders", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.TarDamaged, "isn't a valid archive", "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.FolderChanged, "changed a folder that PodWin was writing to", "PodWin stopped the copy")]
    [InlineData(ContainerCopyRefusal.MarkNotSaved, "couldn't mark a file as downloaded", "PodWin stopped the copy")]
    public void ARefusedDownloadSaysWhyAndThatTheFolderIsUnchanged(ContainerCopyRefusal refusal, string reason, string title)
    {
        var result = new ContainerDownloadResult(
            ContainerCopyStatus.Refused, refusal, Started: true, Cleanup: new ContainerCopyCleanup(true));

        var report = ContainerCopyText.FromResult(english, container, "/data/report.txt", result, 1L << 30);

        Assert.Equal(OperationResult.NeedsAttention, report.Result);
        Assert.Equal(title, report.Title);
        Assert.Contains(reason, report.Detail, StringComparison.Ordinal);
        Assert.Contains("Nothing was saved, and the folder is the way it was.", report.Detail, StringComparison.Ordinal);
        Assert.Contains("PodWin removed its temporary files.", report.Detail, StringComparison.Ordinal);
        Assert.True(report.NothingChanged);
    }

    [Theory]
    [InlineData(ContainerCopyRefusal.NotEnoughSpace, false, "PodWin didn't start the copy")]
    [InlineData(ContainerCopyRefusal.TargetMissing, false, "PodWin didn't start the copy")]
    [InlineData(ContainerCopyRefusal.TargetInPodWinStorage, false, "PodWin didn't start the copy")]
    [InlineData(ContainerCopyRefusal.ReservedName, false, "PodWin didn't start the copy")]
    [InlineData(ContainerCopyRefusal.DriveChangedSinceReview, false, "PodWin didn't start the copy")]
    [InlineData(ContainerCopyRefusal.NotEnoughSpace, true, "PodWin stopped the copy")]
    [InlineData(ContainerCopyRefusal.TargetMissing, true, "PodWin stopped the copy")]
    [InlineData(ContainerCopyRefusal.TooManyBytes, true, "PodWin refused what the container sent")]
    [InlineData(ContainerCopyRefusal.ReservedName, true, "PodWin refused what the container sent")]
    public void ARefusalBeforeWslcStartedIsNotAboutWhatTheContainerSent(ContainerCopyRefusal refusal, bool started, string title)
    {
        var result = new ContainerDownloadResult(ContainerCopyStatus.Refused, refusal, Started: started);

        var report = ContainerCopyText.FromResult(english, container, "/data/report.txt", result, 1L << 30);

        Assert.Equal(title, report.Title);
    }

    [Fact]
    public void ACompletedDownloadNamesWhatWasSavedWhereAndHowMuch()
    {
        var result = new ContainerDownloadResult(
            ContainerCopyStatus.Completed, FinalPath: @"C:\Dest\data (2)", KeptBoth: true, Files: 3, Folders: 2, Bytes: 5000,
            MarksMissing: 2, Cleanup: new ContainerCopyCleanup(true));

        var report = ContainerCopyText.FromResult(english, container, "/srv/data", result, 1L << 30);

        Assert.Equal(OperationResult.Succeeded, report.Result);
        Assert.Equal("Copied from the container", report.Title);
        Assert.Equal(
            @"Saved data from web to C:\Dest\data (2). Files: 3. Folders: 2. Total size: 4.88 KB. " +
            "The item that was there is unchanged. Files without the mark of the web: 2. " +
            "This drive can't keep it, so Windows won't warn you before you open them. PodWin removed its temporary files.",
            report.Detail);
        Assert.True(report.NothingChanged);
    }

    [Fact]
    public void AnItemThatCouldNotTakeThePermissionsOfItsFolderSaysSoBeforeTheCleanup()
    {
        var result = new ContainerDownloadResult(
            ContainerCopyStatus.Completed, FinalPath: @"C:\Dest\report.txt", Files: 1, Bytes: 5, MarksMissing: 1,
            AccessNotRestored: true, Cleanup: new ContainerCopyCleanup(true));

        var report = ContainerCopyText.FromResult(english, container, "/data/report.txt", result, 1L << 30);
        var quiet = ContainerCopyText.FromResult(
            english, container, "/data/report.txt", result with { AccessNotRestored = false }, 1L << 30);

        Assert.Equal(
            "Files without the mark of the web: 1. This drive can't keep it, so Windows won't warn you before you open them. " +
            "PodWin couldn't give the saved item the permissions of this folder, so only you and Windows can open it. " +
            "PodWin removed its temporary files.",
            report.Detail[(report.Detail.IndexOf("Files without", StringComparison.Ordinal))..]);
        Assert.DoesNotContain("permissions", quiet.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeftoverStagingFolderIsNamedAndNeedsAttention()
    {
        var left = new ContainerCopyCleanup(false, @"C:\Dest\.podwin-copy-0123456789abcdef");
        var completed = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Completed, FinalPath: @"C:\Dest\report.txt", Files: 1, Cleanup: left), 1L << 30);
        var canceled = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Canceled, Cleanup: left), 1L << 30);

        Assert.Equal(OperationResult.NeedsAttention, completed.Result);
        Assert.Contains(@"couldn't remove its temporary folder, C:\Dest\.podwin-copy-0123456789abcdef. You can delete it yourself.",
            completed.Detail, StringComparison.Ordinal);
        Assert.Equal(OperationResult.Canceled, canceled.Result);
        Assert.Equal(
            @"Nothing was saved. PodWin couldn't remove its temporary folder, C:\Dest\.podwin-copy-0123456789abcdef. You can delete it yourself.",
            canceled.Detail);
    }

    [Fact]
    public void ADownloadThatFailedOrFoundNothingSaysWhichOfTheTwo()
    {
        var failed = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Failed, Cleanup: new ContainerCopyCleanup(true)), 1L << 30);
        var missing = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.PathNotFound), 1L << 30);
        var gone = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.ContainerNotFound), 1L << 30);

        Assert.Equal(OperationResult.Failed, failed.Result);
        Assert.Equal("Copy didn't finish", failed.Title);
        Assert.Contains("Nothing was saved.", failed.Detail, StringComparison.Ordinal);
        // A failed copy says how to go on, after what happened and what is left.
        Assert.EndsWith("PodWin removed its temporary files. Check the session, then try again.", failed.Detail, StringComparison.Ordinal);
        Assert.Equal("Path not found in the container", missing.Title);
        Assert.Equal("/data/report.txt doesn't exist in the container. Check the path and try again.", missing.Detail);
        Assert.Equal("The container is gone", gone.Title);
        Assert.Equal(
            "web isn't in the session any more, so nothing was copied. Refresh the list to see which containers are there.",
            gone.Detail);
    }

    [Fact]
    public void ACopyThatCanNotStartSaysHowToGoOn()
    {
        var unavailable = ContainerCopyText.Unavailable(english);

        Assert.Equal("Copy isn't available", unavailable.Title);
        Assert.Equal(
            "The session that PodWin created isn't running or can't copy files now. Nothing was copied. " +
            "Check the session, then try again.", unavailable.Detail);
        Assert.True(unavailable.NothingChanged);
    }

    [Fact]
    public void AResultBeforeAnyTemporaryFolderExistedSaysNothingOfOne()
    {
        var refused = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Refused, ContainerCopyRefusal.NotEnoughSpace), 1L << 30);
        var canceled = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Canceled), 1L << 30);
        var failed = ContainerCopyText.FromResult(english, container, "/data/report.txt",
            new ContainerDownloadResult(ContainerCopyStatus.Failed), 1L << 30);

        Assert.Equal(
            "The drive needs at least 1 GB of free space for a copy. Nothing was saved, and the folder is the way it was.",
            refused.Detail);
        Assert.Equal("Nothing was saved, and the folder is the way it was.", canceled.Detail);
        Assert.DoesNotContain("temporary", failed.Detail, StringComparison.Ordinal);
    }

    // PodWin packs a file before WSLc starts, so a drive without room or a file that can't be written is a refusal before anything was sent.
    [Theory]
    [InlineData(ContainerUploadRefusal.NotEnoughSpace,
        "There isn't enough free space on this PC. PodWin first packs the files into a temporary file, and then the container stores them as well, so the copy needs twice their size. PodWin keeps at least 1 GB free.")]
    [InlineData(ContainerUploadRefusal.TemporaryFileFailed, "PodWin couldn't write its temporary file on this PC.")]
    public void AFileThatPodWinCouldNotPackIsRefusedAndNothingWasSent(ContainerUploadRefusal refusal, string reason)
    {
        using var folder = new CopyTestFolder();
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        var plan = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);

        var report = ContainerCopyText.ToResult(
            english, container, "/srv/app", plan, new ContainerUploadResult(ContainerCopyStatus.Refused, refusal));

        Assert.Equal("PodWin didn't copy this", report.Title);
        Assert.Equal(reason + " Nothing was sent to the container.", report.Detail);
        Assert.Equal(OperationResult.NeedsAttention, report.Result);
    }

    [Fact]
    public void AnUploadResultSaysWhatReachedTheContainerAndWhatMayHave()
    {
        using var folder = new CopyTestFolder();
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        var plan = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);

        var done = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Completed, Files: 1, Bytes: 12));
        var refusedFirst = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged));
        var refusedLater = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged, PartialCopyMayRemain: true));
        var failedBeforeStart = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Failed));
        var failedLater = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true));
        var canceledBeforeStart = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.Canceled));
        var missing = ContainerCopyText.ToResult(english, container, "/srv/app", plan,
            new ContainerUploadResult(ContainerCopyStatus.PathNotFound));

        Assert.Equal("Copied notes.txt into /srv/app in web. Files: 1. Folders: 0. Total size: 12 bytes.", done.Detail);
        Assert.Equal(OperationResult.Succeeded, done.Result);
        Assert.Equal(
            "Something changed while PodWin was reading it, so PodWin stopped. Nothing was sent to the container.", refusedFirst.Detail);
        Assert.Equal(
            "Something changed while PodWin was reading it, so PodWin stopped. " +
            "Some of the files may already be in /srv/app. PodWin doesn't remove them.", refusedLater.Detail);
        // Before anything was sent PodWin didn't copy this. Once something was sent, PodWin stopped the copy, as for a copy out.
        Assert.Equal("PodWin didn't copy this", refusedFirst.Title);
        Assert.Equal("PodWin stopped the copy", refusedLater.Title);
        Assert.Equal(
            "WSLc stopped before the copy was complete. Nothing was sent to the container. Check the session, then try again.",
            failedBeforeStart.Detail);
        Assert.Equal(
            "WSLc stopped before the copy was complete. Some of the files may already be in /srv/app. " +
            "PodWin doesn't remove them. Check the session, then try again.", failedLater.Detail);
        Assert.Equal("Nothing was sent to the container.", canceledBeforeStart.Detail);
        Assert.Equal("Folder not found in the container", missing.Title);
        Assert.Equal("/srv/app doesn't exist in the container. Choose a folder that exists.", missing.Detail);
        Assert.All([done, refusedFirst, refusedLater, failedBeforeStart, failedLater, canceledBeforeStart, missing],
            report => Assert.True(report.NothingChanged));
    }

    [Fact]
    public void AFileThatMayBeCutOffIsNamedWithItsWholePathInTheContainer()
    {
        using var folder = new CopyTestFolder();
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        var plan = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);
        ContainerUploadResult Stopped(ContainerCopyStatus status, ContainerUploadRefusal? refusal = null) =>
            new(status, refusal, PartialCopyMayRemain: true, IncompleteEntry: "tree/sub/b.bin");

        var canceled = ContainerCopyText.ToResult(english, container, "/srv/app", plan, Stopped(ContainerCopyStatus.Canceled));
        var failed = ContainerCopyText.ToResult(english, container, "/srv/app", plan, Stopped(ContainerCopyStatus.Failed));
        var refused = ContainerCopyText.ToResult(
            english, container, "/srv/app/", plan, Stopped(ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceUnreadable));
        var inTheRoot = ContainerCopyText.ToResult(english, container, "/", plan, Stopped(ContainerCopyStatus.Canceled));

        Assert.Equal(
            "Some of the files may already be in /srv/app. PodWin doesn't remove them. /srv/app/tree/sub/b.bin may be incomplete.",
            canceled.Detail);
        Assert.Equal(
            "WSLc stopped before the copy was complete. Some of the files may already be in /srv/app. PodWin doesn't remove them. " +
            "/srv/app/tree/sub/b.bin may be incomplete. Check the session, then try again.", failed.Detail);
        // A folder that was typed with a slash at its end doesn't give a path with two slashes.
        Assert.EndsWith("/srv/app/tree/sub/b.bin may be incomplete.", refused.Detail, StringComparison.Ordinal);
        Assert.EndsWith("/tree/sub/b.bin may be incomplete.", inTheRoot.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("//", inTheRoot.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewOfACopyIntoAContainerHasAShortConsequenceThatCopyIsDescribedWith()
    {
        using var folder = new CopyTestFolder();
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        var plan = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);

        var into = ContainerCopyText.ToReview(english, session, container, plan, "/srv/app");
        var from = ContainerCopyText.FromReview(english, session, container, "/data/report.txt", @"C:\Dest", 1L << 30);

        // The same words as the other consents that have one: a line above the fields, and the description of the primary button.
        Assert.Equal("Can replace or delete items in the container.", into.Consequence);
        Assert.True(ConsentConsequence.ShowsLine(into));
        Assert.Equal(into.Consequence, ConsentConsequence.DialogDescription(into));
        var copyButton = new List<string>();
        var written = ConsentConsequence.DescribePrimaryButton(
            into, name => name == "PrimaryButton" ? "Copy" : null, _ => "", (_, text) => copyButton.Add(text));
        Assert.True(written);
        Assert.Equal(["Can replace or delete items in the container."], copyButton);
        // The copy out changes nothing in the container, so it says nothing of the kind.
        Assert.False(ConsentConsequence.ShowsLine(from));
    }

    [Fact]
    public void ProgressShowsTheTotalWhenItIsKnown()
    {
        Assert.Equal("Starting…", ContainerCopyText.Progress(english, null));
        Assert.Equal("1.00 KB of 2.00 MB", ContainerCopyText.Progress(english, new ContainerCopyProgress(1024, 1, 2 << 20)));
        Assert.Equal("Files so far: 4. Size so far: 3.00 KB.", ContainerCopyText.Progress(english, new ContainerCopyProgress(3072, 4)));
    }

    // A copy into a container first packs its files, and then WSLc takes the packed file. The two parts say which one it is.
    [Fact]
    public void ProgressSaysThatTheFilesAreGettingReadyWhileTheyArePacked()
    {
        Assert.Equal("Getting the files ready: 1.00 KB of 2.00 MB",
            ContainerCopyText.Progress(english, new ContainerCopyProgress(1024, 1, 2 << 20, Preparing: true)));
        Assert.Equal("1.00 KB of 2.00 MB", ContainerCopyText.Progress(english, new ContainerCopyProgress(1024, 1, 2 << 20)));
    }

    [Theory]
    [InlineData("", ContainerCopyPathIssue.Empty, false)]
    [InlineData("data", ContainerCopyPathIssue.NotAbsolute, false)]
    [InlineData("./data", ContainerCopyPathIssue.NotAbsolute, false)]
    [InlineData("/", ContainerCopyPathIssue.Root, false)]
    [InlineData("///", ContainerCopyPathIssue.Root, false)]
    [InlineData("/", ContainerCopyPathIssue.None, true)]
    [InlineData("/a//b", ContainerCopyPathIssue.Parts, false)]
    [InlineData("/a/./b", ContainerCopyPathIssue.Parts, false)]
    [InlineData("/a/../b", ContainerCopyPathIssue.Parts, false)]
    [InlineData("/a/b/.", ContainerCopyPathIssue.Parts, false)]
    [InlineData("/a\nb", ContainerCopyPathIssue.Control, false)]
    [InlineData("/a\0b", ContainerCopyPathIssue.Control, false)]
    [InlineData("/data/report.txt", ContainerCopyPathIssue.None, false)]
    [InlineData("/data/dir/", ContainerCopyPathIssue.None, false)]
    [InlineData("/data/a:b c/-x/ü", ContainerCopyPathIssue.None, false)]
    public void ThePathCheckAgreesWithWhatTheCommandBuilderAccepts(string path, ContainerCopyPathIssue expected, bool allowRoot)
    {
        Assert.Equal(expected, ContainerCopyPathCheck.Check(path, allowRoot));
        if (expected == ContainerCopyPathIssue.None)
            _ = ContainerCopyCommandBuilder.NormalizeLinuxPath(path, allowRoot);
        else
            Assert.ThrowsAny<ArgumentException>(() => ContainerCopyCommandBuilder.NormalizeLinuxPath(path, allowRoot));
    }

    [Fact]
    public void APathLongerThanTheLimitIsInvalidNotSilentlyCut()
    {
        var path = "/" + new string('a', 4097);

        Assert.Equal(ContainerCopyPathIssue.Invalid, ContainerCopyPathCheck.Check(path, allowRoot: false));
        Assert.Equal(english.GetString("ContainerCopyIssuePathInvalid"),
            ContainerCopyPathCheck.Message(english, ContainerCopyPathIssue.Invalid));
    }

    [Fact]
    public void TheFromDialogChecksThePathTheFolderAndKeepsTheLimit()
    {
        using var folder = new CopyTestFolder();
        var model = new ContainerCopyFromViewModel(english, container);

        Assert.False(model.TryCheck(out _));
        Assert.Equal("Enter the path in the container.", model.Issue);
        // A problem with the path is fixed in the box of the path, and one with the folder by choosing a folder.
        Assert.Equal(ContainerCopyIssueTarget.ContainerBox, model.IssueTarget);
        model.Path = "/data/report.txt";
        Assert.False(model.TryCheck(out _));
        Assert.Equal("Choose the folder on this PC to save into.", model.Issue);
        Assert.Equal(ContainerCopyIssueTarget.ChooseButton, model.IssueTarget);
        Assert.Equal("No folder chosen", model.FolderText);
        model.TargetFolder = folder.Combine("missing");
        Assert.False(model.TryCheck(out _));
        Assert.Equal("The folder on this PC doesn't exist.", model.Issue);
        Assert.Equal(ContainerCopyIssueTarget.ChooseButton, model.IssueTarget);
        model.TargetFolder = "relative";
        Assert.False(model.TryCheck(out _));

        model.TargetFolder = folder.Target;
        model.Path = "/data/dir/";
        Assert.True(model.TryCheck(out var path));
        Assert.Equal("/data/dir", path);
        Assert.False(model.HasIssue);
        Assert.Equal(ContainerCopyIssueTarget.None, model.IssueTarget);
        Assert.Equal(1L << 30, model.SelectedLimitBytes);
        model.LimitIndex = 3;
        Assert.Equal(100L << 30, model.SelectedLimitBytes);
        model.LimitIndex = 99;
        Assert.Equal(100L << 30, model.SelectedLimitBytes);
    }

    [Fact]
    public async Task TheToDialogKeepsThePlanOrTheReasonThatThereIsNone()
    {
        using var folder = new CopyTestFolder();
        var log = new List<string>();
        var copier = new FakeFileCopier(log) { PlanRefusal = ContainerUploadRefusal.SourceIsLink };
        var model = new ContainerCopyToViewModel(english, container);

        await model.ChooseAsync(@"C:\Link", copier, CancellationToken.None);

        Assert.Null(model.Plan);
        Assert.False(model.HasPlan);
        Assert.Equal(english.GetString("ContainerCopyUploadReasonLink"), model.Issue);
        // A source that can't be copied is fixed by choosing another one.
        Assert.Equal(ContainerCopyIssueTarget.ChooseButton, model.IssueTarget);
        Assert.True(model.IsIdle);
        Assert.False(model.TryCheck(out _));
        Assert.Equal("Choose the file or folder on this PC to copy.", model.Issue);
        Assert.Equal(ContainerCopyIssueTarget.ChooseButton, model.IssueTarget);

        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        copier.PlanRefusal = null;
        copier.PlanResult = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);
        await model.ChooseAsync(source, copier, CancellationToken.None);

        Assert.True(model.HasPlan);
        Assert.False(model.HasIssue);
        Assert.Equal(ContainerCopyIssueTarget.None, model.IssueTarget);
        Assert.Equal("Files: 1. Folders: 0. Total size: 12 bytes.", model.PlanText);
        model.Folder = "relative";
        Assert.False(model.TryCheck(out _));
        // A problem with the folder in the container is fixed in its box.
        Assert.Equal(ContainerCopyIssueTarget.ContainerBox, model.IssueTarget);
        model.ClearIssue();
        Assert.Equal(ContainerCopyIssueTarget.None, model.IssueTarget);
        model.Folder = "/";
        Assert.True(model.TryCheck(out var linuxFolder));
        Assert.Equal("/", linuxFolder);
        model.Folder = "/srv/app/";
        Assert.True(model.TryCheck(out linuxFolder));
        Assert.Equal("/srv/app", linuxFolder);
    }

    [Fact]
    public async Task AnotherChoiceForgetsTheEarlierPlanBeforeTheNewOneIsKnown()
    {
        using var folder = new CopyTestFolder();
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        var copier = new FakeFileCopier([]) { PlanResult = ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None) };
        var model = new ContainerCopyToViewModel(english, container);
        await model.ChooseAsync(source, copier, CancellationToken.None);
        copier.PlanRefusal = ContainerUploadRefusal.SourceMissing;

        await model.ChooseAsync(folder.Combine("gone.txt"), copier, CancellationToken.None);

        Assert.Null(model.Plan);
        Assert.Equal(folder.Combine("gone.txt"), model.SourcePath);
        model.Folder = "/srv";
        Assert.False(model.TryCheck(out _));
    }

    [Fact]
    public async Task TheProgressOfACopyIsShownWhileItRunsAndCancelEndsItsToken()
    {
        var model = new ContainerCopyProgressViewModel(english);
        var seen = new List<(bool Running, string Detail)>();
        CancellationToken workToken = default;

        await model.RunAsync("Copying", async (progress, token) =>
        {
            workToken = token;
            seen.Add((model.IsRunning, model.Detail));
            Assert.True(model.CanCancel);
            progress.Report(new ContainerCopyProgress(1024, 1, 4096));
            // Progress<T> reports on another thread when no UI thread is there to ask.
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (model.Detail != "1.00 KB of 4.00 KB" && DateTime.UtcNow < deadline)
                await Task.Delay(10, CancellationToken.None);
            Assert.True(model.IsRunning);
            Assert.False(model.IsIndeterminate);
            Assert.Equal(25d, model.Value);
            Assert.Equal("1.00 KB of 4.00 KB", model.Detail);
            model.Cancel();
            Assert.True(token.IsCancellationRequested);
            Assert.False(model.CanCancel);
        }, CancellationToken.None);

        Assert.Equal([(true, "Starting…")], seen);
        Assert.False(model.IsRunning);
        Assert.False(model.CanCancel);
        Assert.True(workToken.IsCancellationRequested);
    }

    [Fact]
    public async Task TheProgressStopsEvenWhenTheWorkFailsAndOnlyOneCopyRunsAtATime()
    {
        var model = new ContainerCopyProgressViewModel(english);
        var release = new TaskCompletionSource();

        var first = model.RunAsync("one", async (_, _) => await release.Task, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => model.RunAsync("two", (_, _) => Task.CompletedTask, CancellationToken.None));
        Assert.True(model.IsRunning);
        release.SetException(new IOException("boom"));
        await Assert.ThrowsAsync<IOException>(() => first);

        Assert.False(model.IsRunning);
        Assert.Equal("one", model.Title);
    }

    [Fact]
    public async Task TheProgressTokenEndsWhenTheAppTokenEnds()
    {
        var model = new ContainerCopyProgressViewModel(english);
        using var app = new CancellationTokenSource();

        await model.RunAsync("Copying", (_, token) =>
        {
            app.Cancel();
            Assert.True(token.IsCancellationRequested);
            return Task.CompletedTask;
        }, app.Token);
    }

    private static ContainersViewModel ReadyModel(ContainerSummary row, bool owned = true, RuntimeCapabilityContext? capabilities = null)
    {
        var model = new ContainersViewModel(english) { CanRefresh = true };
        model.Apply([row], DateTimeOffset.UtcNow);
        model.SetMutationContext(session, session, capabilities ?? CopyTestSession.Capabilities);
        model.SetCopyContext(owned);
        return model;
    }

    [Fact]
    public void CopyIsAvailableOnlyForAFullIdInTheRunningSessionThatPodWinCreated()
    {
        var model = ReadyModel(container);
        var row = Assert.Single(model.Items);

        Assert.Equal("", model.CopyUnavailableReason(row));
        Assert.True(model.CanCopy(row));

        model.SetCopyContext(false);
        Assert.Equal("Copying files works only in the session that PodWin created, and only while it is running.",
            model.CopyUnavailableReason(row));
        Assert.False(model.CanCopy(row));
        model.SetCopyContext(true);

        model.SetManagedContainerIds([id]);
        Assert.Equal("Managed in Agent Sandboxes. Files can't be copied from here.", model.CopyUnavailableReason(row));
        model.SetManagedContainerIds([]);

        model.SetMutationContext(null, session, CopyTestSession.Capabilities);
        Assert.Equal("Connect to the same session that supplied this container inventory.", model.CopyUnavailableReason(row));
        model.SetMutationContext(session, session, CopyTestSession.Capabilities with { ClientVersion = "3.0.2", InstalledRuntimeVersion = "3.0.2" });
        Assert.StartsWith("Copying files is unavailable: ", model.CopyUnavailableReason(row), StringComparison.Ordinal);
    }

    // The operation of a copy runs inside the gate of the page, and the page is busy while it does: CanRefresh is off during every
    // read and every operation. The ask of the operation can't be the ask of the menu, which opens only on a page that is idle.
    // The hosted run of ec41c01e showed "Copy isn't available" at every click, because the operation asked CanUseIdentity.
    [Fact]
    public void TheOperationOfACopyJudgesTheRowByTheListWhileThePageIsBusy()
    {
        var model = ReadyModel(container);
        var row = Assert.Single(model.Items);

        // The menu and the click ask on the idle page, and say yes.
        Assert.Equal("", model.CopyUnavailableReason(row));
        Assert.True(model.CanCopy(row));

        // The operation begins and holds the gate. What the page asked before is no for every row, and the operation asks the list.
        model.CanRefresh = false;
        Assert.False(model.CanCopy(row));
        Assert.True(model.CanCopyDuringOperation(row));

        // It still refuses everything that must be refused.
        model.SetCopyContext(false);
        Assert.False(model.CanCopyDuringOperation(row));
        model.SetCopyContext(true);
        model.SetManagedContainerIds([id]);
        Assert.False(model.CanCopyDuringOperation(row));
        model.SetManagedContainerIds([]);
        model.SetMutationContext(null, session, CopyTestSession.Capabilities);
        Assert.False(model.CanCopyDuringOperation(row));
        model.SetMutationContext(session, session, CopyTestSession.Capabilities with { ClientVersion = "3.0.2", InstalledRuntimeVersion = "3.0.2" });
        Assert.False(model.CanCopyDuringOperation(row));
        model.SetMutationContext(session, session, CopyTestSession.Capabilities);
        Assert.True(model.CanCopyDuringOperation(row));

        // A row that a read replaced while the review was open is not the row that the person chose.
        model.Apply([container with { Status = "Up 2 minutes" }], DateTimeOffset.UtcNow);
        Assert.False(model.CanCopyDuringOperation(row));
        Assert.True(model.CanCopyDuringOperation(Assert.Single(model.Items)));

        // A row without a full ID is refused during the operation, too.
        var shortId = new ContainerSummary("abc123", "web", "alpine", "running", "Up", "");
        var shortModel = ReadyModel(shortId);
        shortModel.CanRefresh = false;
        Assert.False(shortModel.CanCopyDuringOperation(Assert.Single(shortModel.Items)));
    }

    [Fact]
    public void AContainerThatIsNotRunningCanBeCopiedOnlyWhenWslcMountsItsVolumes()
    {
        var stopped = new ContainerSummary(id, "web", "alpine", "exited", "Exited (0) 1 minute ago", "");
        var old = CopyTestSession.Capabilities with { ClientVersion = "3.0.3", InstalledRuntimeVersion = "3.0.3" };
        var newer = CopyTestSession.Capabilities with { ClientVersion = "3.0.4", InstalledRuntimeVersion = "3.0.4" };

        var blocked = ReadyModel(stopped, capabilities: old);
        var reason = blocked.CopyUnavailableReason(Assert.Single(blocked.Items));
        Assert.Equal(
            "Copying files from or to a container that isn't running needs WSLc 3.0.4 or later. Start the container first.",
            reason);
        Assert.False(blocked.CanCopy(Assert.Single(blocked.Items)));

        var allowed = ReadyModel(stopped, capabilities: newer);
        Assert.Equal("", allowed.CopyUnavailableReason(Assert.Single(allowed.Items)));

        var running = ReadyModel(container, capabilities: old);
        Assert.Equal("", running.CopyUnavailableReason(Assert.Single(running.Items)));
    }

    [Fact]
    public void ARowWithoutAFullUniqueIdCanNeverBeCopied()
    {
        var shortId = new ContainerSummary("abc123", "web", "alpine", "running", "Up", "");
        var model = ReadyModel(shortId);
        var row = Assert.Single(model.Items);

        Assert.Equal("The container needs a unique full ID from a current inventory.", model.CopyUnavailableReason(row));
        Assert.False(model.CanCopy(row));
    }

    [Fact]
    public void TheRowMenuItemsForCopyHaveTheirOwnAutomationIds()
    {
        Assert.Equal($"ContainerCopyFromAction_{id}", ContainersViewModel.RowCopyFromAutomationId(id));
        Assert.Equal($"ContainerCopyToAction_{id}", ContainersViewModel.RowCopyToAutomationId(id));
        Assert.True(ContainersViewModel.IsRowCopyAction(ContainersViewModel.RowCopyFromAutomationId(id)));
        Assert.True(ContainersViewModel.IsRowCopyAction(ContainersViewModel.RowCopyToAutomationId(id)));
        Assert.False(ContainersViewModel.IsRowCopyAction(ContainersViewModel.RowLogsAutomationId(id)));
        Assert.False(ContainersViewModel.IsRowCopyAction(null));
        Assert.Null(ContainersViewModel.RowMutationAction(ContainersViewModel.RowCopyFromAutomationId(id)));
    }

    [Fact]
    public void TheOpenFolderButtonBelongsToTheCopyResultAndNothingElse()
    {
        var model = ReadyModel(container);
        var report = new OperationReport(OperationResult.Succeeded, "Copied from the container", "Saved.", NothingChanged: true);

        model.ShowCopyOutcome(new ContainerCopyOutcome(report, @"C:\Dest"), session);
        Assert.Equal(@"C:\Dest", model.CopiedFolderToOpen);
        Assert.True(model.IsOpenFolderVisible);

        // A declined review, and the same result shown again after a refresh, leave it alone.
        model.ShowCopyOutcome(new ContainerCopyOutcome(null), session);
        model.SetMutationContext(session, session, CopyTestSession.Capabilities);
        Assert.True(model.IsOpenFolderVisible);

        // Another result replaces the banner, and closing it removes the button.
        model.Outcome.Show(new OperationReport(OperationResult.Succeeded, "Container started", "", NothingChanged: false), session);
        Assert.False(model.IsOpenFolderVisible);
        model.ShowCopyOutcome(new ContainerCopyOutcome(report, @"C:\Dest"), session);
        Assert.True(model.IsOpenFolderVisible);
        model.Outcome.Dismiss();
        Assert.False(model.IsOpenFolderVisible);
        model.ShowCopyOutcome(new ContainerCopyOutcome(report with { Result = OperationResult.Failed }, null), session);
        Assert.Null(model.CopiedFolderToOpen);
    }
}
