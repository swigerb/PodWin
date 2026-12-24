using System.Runtime.Versioning;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ContainerCopyFlowTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly string id = new('a', 64);
    private static readonly ContainerSummary container = new(id, "web", "alpine:latest", "running", "Up", "");

    private static ContainerCopyFromRequest FromRequest(long limit = 1L << 30) => new(
        CopyTestSession.Session, container, "/data/report.txt", @"C:\Dest", limit, CopyTestSession.Capabilities);

    private static ContainerCopyToRequest ToRequest(ContainerUploadPlan plan) => new(
        CopyTestSession.Session, container, "/srv/app", plan, CopyTestSession.Capabilities);

    private static ContainerUploadPlan PlanOf(CopyTestFolder folder)
    {
        var source = folder.Combine("notes.txt");
        File.WriteAllText(source, "twelve bytes");
        return ContainerUploadPlanner.Plan(source, PodWinStorageGuard.None);
    }

    [Fact]
    public async Task CopyFromReviewsFirstThenReadsTheContainerAgainThenCopies()
    {
        var harness = new FlowHarness();

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Equal(
            ["owner:True", "confirm", "owner:True", "read", "progress:Copying from web", "download"], harness.Log);
        Assert.Equal(OperationResult.Succeeded, outcome.Report!.Result);
        Assert.Equal(@"C:\Dest", outcome.FolderToOpen);
        var request = harness.Copier.LastDownload!;
        Assert.Equal(id, request.ContainerId);
        Assert.Equal("/data/report.txt", request.LinuxPath);
        Assert.Equal(@"C:\Dest", request.TargetFolder);
        Assert.Equal(1L << 30, request.Limits.MaxBytes);
    }

    // The copier answers and asks from another thread. The host shows dialogs and progress, and WinUI throws when that is not
    // done on the UI thread: Copy from container then ended with "operation failed" before the review.
    [Fact]
    public Task EveryCallToTheHostComesFromTheThreadThatStartedTheCopy() => SingleThread.RunAsync(async ui =>
    {
        var harness = new FlowHarness(ui: ui);
        harness.Progress.PropertyChanged += (_, _) => ui.Note("progress");
        harness.Copier.InsideCopy = async (progress, token) =>
        {
            progress!.Report(new ContainerCopyProgress(1, 5));
            await harness.Copier.ResolveClash!(new ContainerCopyClash("report.txt", false, false, true), token);
        };

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);
        ui.Note("the end of a copy from the container");
        Assert.Equal(
            ["owner:True", "confirm", "owner:True", "read", "progress:Copying from web", "download", "clash"], harness.Log);

        harness.Copier.InsideCopy = null;
        harness.Log.Clear();
        using var folder = new CopyTestFolder();
        await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)), harness.Host, CancellationToken.None);
        ui.Note("the end of a copy to the container");
        Assert.Equal(
            ["owner:True", "confirm", "owner:True", "read", "progress:Copying into web", "upload"], harness.Log);

        Assert.Empty(ui.CalledFromElsewhere);
    });

    [Fact]
    public async Task AQuestionThatAClosingWindowNeverShowsEndsWithTheCancel()
    {
        using var cancel = new CancellationTokenSource();
        var harness = new FlowHarness(ui: new ClosingUiThread());
        harness.Copier.InsideCopy = async (_, token) =>
        {
            var question = harness.Copier.ResolveClash!(new ContainerCopyClash("report.txt", false, false, true), token);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => question.WaitAsync(TimeSpan.FromSeconds(20)));
        };

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, cancel.Token);

        Assert.DoesNotContain("clash", harness.Log);
    }

    [Fact]
    public async Task TheFromReviewShowsWhatWillRunAndTheDefaultIsToCancel()
    {
        var harness = new FlowHarness();

        await harness.Flow.CopyFromAsync(FromRequest(limit: 100L << 20), harness.Host, CancellationToken.None);

        var review = harness.Review!;
        Assert.Equal(
            [("Container", "web"), ("Container ID", id), ("Session", "podwin-test"),
                ("Path in the container", "/data/report.txt"), ("Folder on this PC", @"C:\Dest"), ("Size limit", "100 MB")],
            review.Fields.Select(field => (field.Label, field.Value)));
        Assert.Contains("If the folder already has an item with this name, PodWin asks you what to do first",
            review.Explanation, StringComparison.Ordinal);
        Assert.Equal("Copy", review.PrimaryButton);
        Assert.Equal("Cancel", review.CloseButton);
    }

    [Fact]
    public async Task ADriveThatCannotMarkFilesIsSaidInTheReviewBeforeAnythingStarts()
    {
        var harness = new FlowHarness();
        harness.Copier.Target = new ContainerCopyTarget(CanMarkFiles: false);

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        const string noMarks = "This drive can't mark files as downloaded, so Windows won't warn you before you open them.";
        Assert.EndsWith(noMarks, harness.Review!.Explanation, StringComparison.Ordinal);
        Assert.Contains("If the folder already has an item with this name", harness.Review.Explanation, StringComparison.Ordinal);
        Assert.Equal(@"C:\Dest", harness.Copier.InspectedFolder);
    }

    [Fact]
    public async Task ADriveThatKeepsTheMarkHasNoLineAboutIt()
    {
        var harness = new FlowHarness();

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.DoesNotContain("can't mark files as downloaded", harness.Review!.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheReviewSaidAboutTheMarkOfTheWebGoesWithTheRequest(bool driveCanMark)
    {
        var harness = new FlowHarness();
        harness.Copier.Target = new ContainerCopyTarget(CanMarkFiles: driveCanMark);

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        // The copy checks the drive again, and it refuses a drive that can't keep the mark when the review kept quiet about it.
        Assert.Equal(driveCanMark, harness.Copier.LastDownload!.ReviewedCanMarkFiles);
    }

    [Fact]
    public async Task AReviewThatIsDeclinedStartsNothingAndSaysNothing()
    {
        var harness = new FlowHarness { Confirms = false };

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Null(outcome.Report);
        Assert.Null(outcome.FolderToOpen);
        Assert.Equal(["owner:True", "confirm"], harness.Log);
        using var folder = new CopyTestFolder();
        var upload = await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)), harness.Host, CancellationToken.None);
        Assert.Null(upload.Report);
        Assert.DoesNotContain("upload", harness.Log);
    }

    [Fact]
    public async Task ASessionThatIsNotReadyIsRefusedBeforeAnyDialog()
    {
        var harness = new FlowHarness { OwnerReady = false };

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Equal(["owner:False"], harness.Log);
        Assert.Equal("Copy isn't available", outcome.Report!.Title);
        Assert.True(outcome.Report.NothingChanged);
        Assert.Equal(OperationResult.NeedsAttention, outcome.Report.Result);
    }

    [Fact]
    public async Task ASessionThatStopsDuringTheReviewIsRefusedAndNothingStarts()
    {
        var harness = new FlowHarness();
        harness.AfterConfirm = () => harness.OwnerReady = false;

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Equal(["owner:True", "confirm", "owner:False"], harness.Log);
        Assert.Equal("Copy isn't available", outcome.Report!.Title);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("other-id")]
    public async Task AContainerThatIsNotTheConfirmedOneIsNeverCopied(string change)
    {
        var harness = new FlowHarness
        {
            Reread = row => change == "gone" ? null : row with { Id = new string('b', 64) }
        };

        var from = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);
        using var folder = new CopyTestFolder();
        var to = await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)), harness.Host, CancellationToken.None);

        Assert.DoesNotContain("download", harness.Log);
        Assert.DoesNotContain("upload", harness.Log);
        Assert.All([from, to], outcome =>
        {
            Assert.Equal("The container is gone", outcome.Report!.Title);
            Assert.Contains("web isn't in the session any more", outcome.Report.Detail, StringComparison.Ordinal);
            Assert.True(outcome.Report.NothingChanged);
        });
    }

    [Fact]
    public async Task AStoppedContainerCanBeCopied()
    {
        var harness = new FlowHarness { Reread = row => row with { State = "exited", Status = "Exited (0) 1 minute ago" } };

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Contains("download", harness.Log);
        Assert.Equal(OperationResult.Succeeded, outcome.Report!.Result);
    }

    [Fact]
    public async Task AContainerThatStoppedDuringTheReviewIsNotCopiedByAWslcThatDoesNotMountItsVolumes()
    {
        var old = CopyTestSession.Capabilities with { ClientVersion = "3.0.3", InstalledRuntimeVersion = "3.0.3" };
        var harness = new FlowHarness { Reread = row => row with { State = "exited", Status = "Exited (0) 1 minute ago" } };
        using var folder = new CopyTestFolder();

        var from = await harness.Flow.CopyFromAsync(FromRequest() with { Capabilities = old }, harness.Host, CancellationToken.None);
        var to = await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)) with { Capabilities = old }, harness.Host, CancellationToken.None);

        Assert.DoesNotContain("download", harness.Log);
        Assert.DoesNotContain("upload", harness.Log);
        Assert.All([from, to], outcome =>
        {
            Assert.Equal("Start the container first", outcome.Report!.Title);
            Assert.Contains("web isn't running", outcome.Report.Detail, StringComparison.Ordinal);
            Assert.EndsWith("Nothing was copied.", outcome.Report.Detail, StringComparison.Ordinal);
            Assert.Equal(OperationResult.NeedsAttention, outcome.Report.Result);
            Assert.True(outcome.Report.NothingChanged);
        });

        // The same WSLc copies a container that is running.
        var running = new FlowHarness();
        await running.Flow.CopyFromAsync(FromRequest() with { Capabilities = old }, running.Host, CancellationToken.None);
        Assert.Contains("download", running.Log);
    }

    [Fact]
    public async Task CopyToReviewsTheSourceTheContainerAndTheReplacementRuleThenCopies()
    {
        using var folder = new CopyTestFolder();
        var plan = PlanOf(folder);
        var harness = new FlowHarness();

        var outcome = await harness.Flow.CopyToAsync(ToRequest(plan), harness.Host, CancellationToken.None);

        Assert.Equal(["owner:True", "confirm", "owner:True", "read", "progress:Copying into web", "upload"], harness.Log);
        var review = harness.Review!;
        Assert.Equal(ConsentTone.Caution, review.Tone);
        Assert.Equal(
            [("Source on this PC", plan.SourcePath), ("Contents", "Files: 1. Folders: 0. Total size: 12 bytes."),
                ("Container", "web"), ("Container ID", id), ("Session", "podwin-test"),
                ("Folder in the container", "/srv/app")],
            review.Fields.Select(field => (field.Label, field.Value)));
        Assert.Contains("Files with the same names in the container are replaced. If a folder there has the name of a file " +
            "that you send, the folder is deleted with everything in it. A folder with the same name as yours keeps its " +
            "other files, and its owner becomes root.", review.Explanation, StringComparison.Ordinal);
        Assert.Contains("chmod", review.Explanation, StringComparison.Ordinal);
        Assert.Equal("Copied to the container", outcome.Report!.Title);
        Assert.Null(outcome.FolderToOpen);
        Assert.Same(plan, harness.Copier.LastUpload!.Plan);
        Assert.Equal("/srv/app", harness.Copier.LastUpload.LinuxFolder);
    }

    [Fact]
    public async Task ACanceledCopyToAContainerSaysThatSomeFilesMayAlreadyBeThere()
    {
        using var folder = new CopyTestFolder();
        var harness = new FlowHarness();
        harness.Copier.InsideCopy = (_, _) =>
        {
            harness.Progress.Cancel();
            return Task.CompletedTask;
        };

        var outcome = await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)), harness.Host, CancellationToken.None);

        Assert.Equal(OperationResult.Canceled, outcome.Report!.Result);
        Assert.Equal("Copy canceled", outcome.Report.Title);
        Assert.Contains("Some of the files may already be in /srv/app", outcome.Report.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACanceledCopyFromAContainerLeavesNothingBehind()
    {
        var harness = new FlowHarness();
        harness.Copier.InsideCopy = (_, _) =>
        {
            harness.Progress.Cancel();
            return Task.CompletedTask;
        };

        var outcome = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Equal(OperationResult.Canceled, outcome.Report!.Result);
        Assert.Contains("Nothing was saved", outcome.Report.Detail, StringComparison.Ordinal);
        Assert.Null(outcome.FolderToOpen);
        Assert.False(harness.Progress.IsRunning);
    }

    [Fact]
    public async Task OnlyACompletedCopyFromAContainerOffersTheFolder()
    {
        var harness = new FlowHarness();
        harness.Copier.DownloadResult = new ContainerDownloadResult(
            ContainerCopyStatus.Refused, ContainerCopyRefusal.Symlink, Cleanup: new ContainerCopyCleanup(true));

        var refused = await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Null(refused.FolderToOpen);
        Assert.Equal(OperationResult.NeedsAttention, refused.Report!.Result);
        Assert.Contains("The container sent a link", refused.Report.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACanceledReviewIsNotAnOutcomeButAnException()
    {
        var harness = new FlowHarness();
        using var source = new CancellationTokenSource();
        harness.AfterConfirm = source.Cancel;

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => harness.Flow.CopyFromAsync(FromRequest(), harness.Host, source.Token));

        Assert.DoesNotContain("download", harness.Log);
    }

    [Fact]
    public async Task TheLogHoldsOnlyTheDirectionAndTheResultAsFixedEventNames()
    {
        using var folder = new CopyTestFolder();
        var diagnostics = new LocalDiagnostics(folder.Combine("logs"));
        var harness = new FlowHarness(diagnostics);
        harness.Copier.DownloadResult = new ContainerDownloadResult(
            ContainerCopyStatus.Completed, FinalPath: @"C:\Dest\secret-report.txt", Files: 3, Bytes: 4096,
            Cleanup: new ContainerCopyCleanup(true));
        harness.Copier.UploadResult = new ContainerUploadResult(ContainerCopyStatus.Failed, PartialCopyMayRemain: true);

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);
        await harness.Flow.CopyToAsync(ToRequest(PlanOf(folder)), harness.Host, CancellationToken.None);

        var lines = File.ReadAllLines(Path.Combine(folder.Combine("logs"), "diagnostics.log"));
        Assert.Equal(2, lines.Length);
        Assert.EndsWith(" ContainerCopyFromCompleted HResult=none", lines[0], StringComparison.Ordinal);
        Assert.EndsWith(" ContainerCopyToFailed HResult=none", lines[1], StringComparison.Ordinal);
        // The published promise is event names and HRESULTs only: no name, no path, and no count or size either.
        foreach (var forbidden in new[] { "secret", "report", "web", "notes", "/data", "/srv", @"C:\", id, "4096", "Files", "Bytes" })
            Assert.DoesNotContain(forbidden, string.Join('\n', lines), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheClashQuestionReachesTheShellWithTheChosenFolder()
    {
        var harness = new FlowHarness();
        ContainerCopyClashChoice? answer = null;
        harness.Copier.InsideCopy = async (_, token) =>
            answer = await harness.Copier.ResolveClash!(new ContainerCopyClash("report.txt", false, false, true), token);

        await harness.Flow.CopyFromAsync(FromRequest(), harness.Host, CancellationToken.None);

        Assert.Equal(ContainerCopyClashChoice.KeepBoth, answer);
        Assert.Contains("clash", harness.Log);
    }

    [Fact]
    public async Task ALimitThatIsAskedForReachesTheCopyAndTheReview()
    {
        var harness = new FlowHarness();

        await harness.Flow.CopyFromAsync(FromRequest(limit: 10L << 30), harness.Host, CancellationToken.None);

        Assert.Equal(10L << 30, harness.Copier.LastDownload!.Limits.MaxBytes);
        Assert.Equal("10 GB", harness.Review!.Fields[^1].Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/path")]
    [InlineData("/")]
    [InlineData("/a/../b")]
    public async Task APathThatIsNotValidNeverReachesTheReview(string path)
    {
        var harness = new FlowHarness();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => harness.Flow.CopyFromAsync(
            FromRequest() with { LinuxPath = path }, harness.Host, CancellationToken.None));

        Assert.Empty(harness.Log);
    }
}
