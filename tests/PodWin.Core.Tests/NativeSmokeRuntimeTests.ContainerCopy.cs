using System.Collections.Concurrent;
using System.Runtime.Versioning;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    // The scenario folder that the harness makes, and the runtime of the container-copy scenario over it. The real copy
    // code runs against the folder, so a fixture that is kinder than the real thing shows up here and not in the VM.
    [SupportedOSPlatform("windows")]
    private sealed class CopyScenario : IDisposable
    {
        public CopyScenario()
        {
            Root = Path.Combine(Path.GetTempPath(), "podwin-smoke-copy-" + Guid.NewGuid().ToString("N")[..12]);
            foreach (var name in new[] { "out", "full", "locked", "vanish", "nomarks" })
                Directory.CreateDirectory(Path.Combine(Root, "targets", name));
            Directory.CreateDirectory(Path.Combine(Root, "src", "tree", "sub"));
            File.WriteAllText(Path.Combine(Root, "src", "notes.txt"), "twelve bytes");
            File.WriteAllText(Path.Combine(Root, "src", "tree", "a.txt"), "aaa");
            File.WriteAllText(Path.Combine(Root, "src", "tree", "sub", "b.txt"), "bb");
            File.WriteAllBytes(Path.Combine(Root, "src", "big.bin"), new byte[4 << 20]);
            Runtime = NativeSmokeRuntime.FromArguments(
                [NativeSmokeRuntime.ContainerCopyArgument, NativeSmokeRuntime.CopyRootArgumentPrefix + Root]);
            Copier = Runtime.CreateContainerFileCopier();
            Picker = Runtime.CreateContainerCopyPicker();
            Capabilities = Runtime.ContainerActionsCapabilityContext(RuntimeChannel.Store);
        }

        public string Root { get; }

        public NativeSmokeRuntime Runtime { get; }

        public IContainerFileCopier Copier { get; }

        public IContainerCopyPicker Picker { get; }

        public RuntimeCapabilityContext Capabilities { get; }

        public string Target(string name) => Path.Combine(Root, "targets", name);

        public string Source(string name) => Path.Combine(Root, "src", name);

        /// <summary>The temporary files of copies into the container that are still there: none once a copy has ended in any way.</summary>
        public string[] TemporaryFiles()
        {
            var folder = Path.Combine(Root, "private");
            return Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
        }

        public ContainerDownloadRequest Download(
            string target, string linuxPath, long maxBytes = 1L << 30, string? containerId = null) => new(
            new RuntimeSession(70, "PodWin"), containerId ?? NativeSmokeRuntime.CopyContainerId, linuxPath, Target(target),
            new ContainerCopyLimits { MaxBytes = maxBytes }, Capabilities);

        [SupportedOSPlatform("windows")]
        public async Task<ContainerUploadRequest> UploadAsync(string source, string linuxFolder) => new(
            new RuntimeSession(70, "PodWin"), NativeSmokeRuntime.CopyContainerId, linuxFolder,
            await Copier.PlanUploadAsync(Source(source), default), Capabilities);

        public static Task<ContainerCopyClashChoice> Always(ContainerCopyClashChoice choice) => Task.FromResult(choice);

        public int Count(string entry) => RunTraceCount(Runtime, entry);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> Answer(
        ContainerCopyClashChoice choice, List<ContainerCopyClash>? asked = null) => (clash, _) =>
    {
        asked?.Add(clash);
        return Task.FromResult(choice);
    };

    [Fact]
    [SupportedOSPlatform("windows")]
    public void TheContainerCopyArgumentNeedsItsFolderAndRunsAlone()
    {
        using var scenario = new CopyScenario();
        var root = NativeSmokeRuntime.CopyRootArgumentPrefix + scenario.Root;

        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerCopyArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments([root]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, NativeSmokeRuntime.CopyRootArgumentPrefix + "relative"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, NativeSmokeRuntime.CopyRootArgumentPrefix + scenario.Root + "-missing"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, root]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, NativeSmokeRuntime.LargeInventoryArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, NativeSmokeRuntime.ContainerRunArgument]));
        Assert.True(scenario.Runtime.IsContainerCopy);
        Assert.False(NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerRunArgument]).IsContainerCopy);
    }

    [Theory]
    [InlineData("--native-smoke-pseudo-locale")]
    [InlineData("--native-smoke-language=de-DE")]
    [SupportedOSPlatform("windows")]
    public void TheContainerCopyScenarioAcceptsOnlyTheLanguageAndThePseudoLocaleBesidesItsFolder(string modifier)
    {
        using var scenario = new CopyScenario();
        var root = NativeSmokeRuntime.CopyRootArgumentPrefix + scenario.Root;

        Assert.True(NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, modifier]).IsContainerCopy);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, modifier, "--native-smoke-rtl"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerCopyArgument, root, modifier, NativeSmokeRuntime.ContainerRunArgument]));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task TheContainerCopyScenarioListsOneRunningContainerInTheOwnedSession()
    {
        using var scenario = new CopyScenario();
        scenario.Runtime.CreateNew(NativeSmokeRuntime.OwnedRequest).Dispose();
        scenario.Runtime.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath).Start();

        var containers = (await new WslcClient(scenario.Runtime).ReadInventoryAsync(runTarget, default)).Containers;

        var row = Assert.Single(containers);
        Assert.Equal(NativeSmokeRuntime.CopyContainerId, row.Id);
        Assert.Equal(64, row.Id.Length);
        Assert.Equal("running", row.State);
        Assert.True(RuntimeCapabilities.Evaluate(scenario.Capabilities, RuntimeOperation.ContainerCopy).IsAvailable);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task TheFakeWslcAcceptsOnlyTheArgumentListsThatPodWinBuilds()
    {
        using var scenario = new CopyScenario();
        var other = scenario.Download("out", "/data/report.txt", containerId: new string('d', 64));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => scenario.Copier.DownloadAsync(other, Answer(ContainerCopyClashChoice.Cancel), null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/report.txt") with { Session = new RuntimeSession(70, "Other") },
            Answer(ContainerCopyClashChoice.Cancel), null, default));
        Assert.Empty(Directory.GetFileSystemEntries(scenario.Target("out")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AFileAndAFolderFromTheContainerAreSavedWithTheMarkOfTheWeb()
    {
        using var scenario = new CopyScenario();

        var file = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/report.txt"), Answer(ContainerCopyClashChoice.Cancel), null, default);
        var tree = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/tree"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.Equal(ContainerCopyStatus.Completed, file.Status);
        Assert.Equal((1, 0, 25L, 0), (file.Files, file.Folders, file.Bytes, file.MarksMissing));
        Assert.Equal(Path.Combine(scenario.Target("out"), "report.txt"), file.FinalPath);
        Assert.Equal("hello from the container\n", File.ReadAllText(file.FinalPath!));
        Assert.Contains("ZoneId=3", File.ReadAllText(file.FinalPath + ":Zone.Identifier"), StringComparison.Ordinal);
        Assert.True(file.Cleanup!.Succeeded);
        Assert.Equal(ContainerCopyStatus.Completed, tree.Status);
        Assert.Equal((2, 2, 5L), (tree.Files, tree.Folders, tree.Bytes));
        Assert.Equal("aaa", File.ReadAllText(Path.Combine(scenario.Target("out"), "tree", "a.txt")));
        Assert.Equal("bb", File.ReadAllText(Path.Combine(scenario.Target("out"), "tree", "sub", "b.txt")));
        Assert.DoesNotContain(Directory.GetFileSystemEntries(scenario.Target("out")),
            entry => Path.GetFileName(entry).StartsWith(".podwin-copy-", StringComparison.Ordinal));
        Assert.Equal(2, scenario.Count("copy:from-end"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ANameThatIsTakenIsAskedAboutAndEachAnswerHasItsOwnResult()
    {
        using var scenario = new CopyScenario();
        var report = Path.Combine(scenario.Target("out"), "report.txt");
        File.WriteAllText(report, "old content");
        var before = CopyTestFolder.Snapshot(scenario.Target("out"));
        var asked = new List<ContainerCopyClash>();

        var canceled = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/report.txt"), Answer(ContainerCopyClashChoice.Cancel, asked), null, default);

        Assert.Equal(ContainerCopyStatus.Canceled, canceled.Status);
        Assert.Equal(before, CopyTestFolder.Snapshot(scenario.Target("out")));
        var question = Assert.Single(asked);
        Assert.Equal(("report.txt", false, false, true), (question.Name, question.ExistingIsFolder, question.NewIsFolder, question.CanReplace));

        var both = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/report.txt"), Answer(ContainerCopyClashChoice.KeepBoth), null, default);

        Assert.Equal(ContainerCopyStatus.Completed, both.Status);
        Assert.True(both.KeptBoth);
        Assert.Equal(Path.Combine(scenario.Target("out"), "report (2).txt"), both.FinalPath);
        Assert.Equal("old content", File.ReadAllText(report));

        var replaced = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/report.txt"), Answer(ContainerCopyClashChoice.Replace), null, default);

        Assert.Equal(ContainerCopyStatus.Completed, replaced.Status);
        Assert.True(replaced.Replaced);
        Assert.Equal("hello from the container\n", File.ReadAllText(report));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ACopyFromTheContainerThatIsCanceledInTheMiddleLeavesTheFolderAsItWas()
    {
        using var scenario = new CopyScenario();
        var before = CopyTestFolder.Snapshot(scenario.Target("out"));
        using var cancellation = new CancellationTokenSource();
        var progress = new Progress<ContainerCopyProgress>(report =>
        {
            if (report.Bytes > 0)
                cancellation.Cancel();
        });

        var result = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/slow.bin"), Answer(ContainerCopyClashChoice.Cancel), progress, cancellation.Token);

        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(scenario.Target("out")));
        Assert.Equal(1, scenario.Count("copy:from-canceled"));
        Assert.Equal(0, scenario.Count("copy:from-end"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ASlowCopyToTheContainerReportsOnceAndThenWaitsForCancelWhateverTheSpeedOfThePc()
    {
        using var scenario = new CopyScenario();
        using var cancellation = new CancellationTokenSource();
        var reports = new Reports();
        var upload = scenario.Copier.UploadAsync(await scenario.UploadAsync("big.bin", "/slow"), reports, cancellation.Token);

        // The report of the first data is recorded by the call that makes it, and the copy waits in its next write, so
        // nothing is on its way when this returns. A copy that is only slow goes on, 80 KiB at a time, and reports again.
        await reports.WaitForDataAsync();
        var seen = reports.Count;
        await Task.Delay(700);

        Assert.False(upload.IsCompleted);
        Assert.Equal(seen, reports.Count);
        await cancellation.CancelAsync();
        var result = await upload;
        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.PartialCopyMayRemain);
        // The file was being sent, so the result names it.
        Assert.Equal("big.bin", result.IncompleteEntry);
        Assert.Equal(1, scenario.Count("copy:to-canceled"));
        Assert.Equal(0, scenario.Count("copy:to-end"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ASlowCopyFromTheContainerReportsOnceAndThenWaitsForCancelWhateverTheSpeedOfThePc()
    {
        using var scenario = new CopyScenario();
        var before = CopyTestFolder.Snapshot(scenario.Target("out"));
        using var cancellation = new CancellationTokenSource();
        var reports = new Reports();
        var download = scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/slow.bin"), Answer(ContainerCopyClashChoice.Cancel), reports, cancellation.Token);

        await reports.WaitForDataAsync();
        var seen = reports.Count;
        await Task.Delay(700);

        Assert.False(download.IsCompleted);
        Assert.Equal(seen, reports.Count);
        await cancellation.CancelAsync();
        var result = await download;
        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(scenario.Target("out")));
        Assert.Equal(1, scenario.Count("copy:from-canceled"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ASlowCopyThatNobodyCancelsGoesOnWhenItsHoldIsOverSoARunCanNotHang()
    {
        using var scenario = new CopyScenario();
        var copier = scenario.Runtime.CreateContainerFileCopier(TimeSpan.FromMilliseconds(400));

        var upload = await copier.UploadAsync(await scenario.UploadAsync("big.bin", "/slow"), null, default);
        var download = await copier.DownloadAsync(
            scenario.Download("out", "/data/slow.bin"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.Equal((ContainerCopyStatus.Completed, 1, 4L << 20), (upload.Status, upload.Files, upload.Bytes));
        Assert.Equal((ContainerCopyStatus.Completed, 4L << 20), (download.Status, download.Bytes));
    }

    // What a copy reports, in the order it comes. The call that reports records the report itself: Progress<T> hands it to a
    // thread of the pool when no UI thread is there, and a report that was made would not be counted yet on a loaded runner.
    private sealed class Reports : IProgress<ContainerCopyProgress>
    {
        private readonly ConcurrentQueue<long> bytes = new();
        private readonly TaskCompletionSource firstData = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Report(ContainerCopyProgress value)
        {
            bytes.Enqueue(value.Bytes);
            // A copy into the container packs its files first and reports that, too. It is not what WSLc took.
            if (!value.Preparing && value.Bytes > 0)
                firstData.TrySetResult();
        }

        public int Count => bytes.Count;

        public async Task WaitForDataAsync()
        {
            try
            {
                await firstData.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (TimeoutException)
            {
                Assert.Fail("The copy never reported any data.");
            }
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WhatTheHostileArchiveTheLimitAndTheMissingPathDoIsWhatTheHarnessExpects()
    {
        using var scenario = new CopyScenario();
        var before = CopyTestFolder.Snapshot(scenario.Target("out"));

        var hostile = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/hostile"), Answer(ContainerCopyClashChoice.Cancel), null, default);
        var tooBig = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/big.bin", maxBytes: 100L << 20), Answer(ContainerCopyClashChoice.Cancel), null, default);
        var missing = await scenario.Copier.DownloadAsync(
            scenario.Download("out", "/data/missing.txt"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.Symlink), (hostile.Status, hostile.Refusal));
        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.TooManyBytes), (tooBig.Status, tooBig.Refusal));
        Assert.Equal(ContainerCopyStatus.PathNotFound, missing.Status);
        // WSLc ran for all three, so the harness expects the title about what the container sent.
        Assert.True(hostile.Started && tooBig.Started);
        Assert.True(hostile.Cleanup!.Succeeded && tooBig.Cleanup!.Succeeded);
        Assert.Equal(before, CopyTestFolder.Snapshot(scenario.Target("out")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ADriveWithoutRoomIsRefusedBeforeWslcStartsAndALockedStagingFolderIsNamed()
    {
        using var scenario = new CopyScenario();

        var full = await scenario.Copier.DownloadAsync(
            scenario.Download("full", "/data/report.txt"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.Equal((ContainerCopyStatus.Refused, ContainerCopyRefusal.NotEnoughSpace), (full.Status, full.Refusal));
        Assert.Null(full.Cleanup);
        // The harness expects the title "PodWin didn't start the copy" for it.
        Assert.False(full.Started);
        Assert.Equal(0, scenario.Count("copy:from"));

        var locked = await scenario.Copier.DownloadAsync(
            scenario.Download("locked", "/data/report.txt"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.Equal(ContainerCopyStatus.Completed, locked.Status);
        Assert.False(locked.Cleanup!.Succeeded);
        Assert.StartsWith(Path.Combine(scenario.Target("locked"), ".podwin-copy-"), locked.Cleanup.Path, StringComparison.Ordinal);
        Assert.True(Directory.Exists(locked.Cleanup.Path));
        Assert.Equal("hello from the container\n", File.ReadAllText(Path.Combine(scenario.Target("locked"), "report.txt")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ADriveThatCannotKeepTheMarkIsFoundOutBeforeTheCopyAndTheFileIsCountedAfterIt()
    {
        using var scenario = new CopyScenario();
        var file = Path.Combine(scenario.Target("nomarks"), "report.txt");

        var drive = await scenario.Copier.InspectTargetAsync(scenario.Target("nomarks"), default);
        var normal = await scenario.Copier.InspectTargetAsync(scenario.Target("out"), default);
        var result = await scenario.Copier.DownloadAsync(
            scenario.Download("nomarks", "/data/report.txt"), Answer(ContainerCopyClashChoice.Cancel), null, default);

        Assert.False(drive.CanMarkFiles);
        Assert.True(normal.CanMarkFiles);
        Assert.Equal((ContainerCopyStatus.Completed, 1), (result.Status, result.MarksMissing));
        Assert.Equal("hello from the container\n", File.ReadAllText(file));
        Assert.False(File.Exists(file + ":Zone.Identifier"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AFileAndAFolderToTheContainerReachItAsExactlyWhatWasPlanned()
    {
        using var scenario = new CopyScenario();

        var file = await scenario.Copier.UploadAsync(await scenario.UploadAsync("notes.txt", "/srv/inbox"), null, default);
        var tree = await scenario.Copier.UploadAsync(await scenario.UploadAsync("tree", "/srv/inbox"), null, default);

        Assert.Equal(ContainerCopyStatus.Completed, file.Status);
        Assert.Equal((1, 0, 12L), (file.Files, file.Folders, file.Bytes));
        Assert.Equal((ContainerCopyStatus.Completed, 2, 2, 5L), (tree.Status, tree.Files, tree.Folders, tree.Bytes));
        Assert.Equal("folder /srv/inbox\nF notes.txt 12\n", File.ReadAllText(Path.Combine(scenario.Root, "received", "1.txt")));
        Assert.Equal(
            ["D tree", "D tree/sub", "F tree/a.txt 3", "F tree/sub/b.txt 2", "folder /srv/inbox"],
            File.ReadAllText(Path.Combine(scenario.Root, "received", "2.txt")).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.Ordinal));
        Assert.Equal(2, scenario.Count("copy:to-end"));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AFolderOfTheContainerThatIsNotThereIsReportedAndNothingIsSent()
    {
        using var scenario = new CopyScenario();

        var result = await scenario.Copier.UploadAsync(await scenario.UploadAsync("notes.txt", "/missing"), null, default);

        Assert.Equal(ContainerCopyStatus.PathNotFound, result.Status);
        Assert.False(result.PartialCopyMayRemain);
        Assert.False(Directory.Exists(Path.Combine(scenario.Root, "received")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ACopyToTheContainerThatIsCanceledInTheMiddleSaysThatSomeFilesMayBeThere()
    {
        using var scenario = new CopyScenario();
        using var cancellation = new CancellationTokenSource();
        // The packing is reported first, and cancels nothing here: only what WSLc took is "in the middle of the copy".
        var progress = new Progress<ContainerCopyProgress>(report =>
        {
            if (!report.Preparing && report.Bytes > 0)
                cancellation.Cancel();
        });

        var result = await scenario.Copier.UploadAsync(
            await scenario.UploadAsync("big.bin", "/slow"), progress, cancellation.Token);

        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(result.PartialCopyMayRemain);
        Assert.Equal("big.bin", result.IncompleteEntry);
        Assert.Equal(1, scenario.Count("copy:to-canceled"));
        Assert.Equal(0, scenario.Count("copy:to-end"));
        Assert.Empty(scenario.TemporaryFiles());
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ACopyToTheContainerReportsThePackingFirstAndThenWhatWslcTookAndLeavesNoTemporaryFile()
    {
        using var scenario = new CopyScenario();
        var reports = new List<ContainerCopyProgress>();

        var result = await scenario.Copier.UploadAsync(
            await scenario.UploadAsync("big.bin", "/srv/inbox"), new SynchronousProgress(reports.Add), default);

        Assert.Equal((ContainerCopyStatus.Completed, 1, 4L << 20), (result.Status, result.Files, result.Bytes));
        var firstTaken = reports.FindIndex(report => !report.Preparing);
        Assert.True(firstTaken > 0);
        Assert.All(reports[..firstTaken], report => Assert.True(report.Preparing));
        Assert.All(reports[firstTaken..], report => Assert.False(report.Preparing));
        Assert.Equal(new ContainerCopyProgress(4L << 20, 1, 4L << 20, Preparing: true), reports[firstTaken - 1]);
        Assert.Equal(new ContainerCopyProgress(0, 0, 4L << 20), reports[firstTaken]);
        Assert.Equal(new ContainerCopyProgress(4L << 20, 1, 4L << 20), reports[^1]);
        Assert.Empty(scenario.TemporaryFiles());
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ASourceThatChangesAfterThePlanIsRefusedAndAJunctionIsRefusedWhenItIsChosen()
    {
        using var scenario = new CopyScenario();
        var plan = await scenario.UploadAsync("notes.txt", "/srv/inbox");
        File.WriteAllText(scenario.Source("notes.txt"), "twelve bytes, and more");

        var changed = await scenario.Copier.UploadAsync(plan, null, default);

        Assert.Equal((ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged), (changed.Status, changed.Refusal));
        // The file is checked before its header is written, so nothing reached the container.
        Assert.False(changed.PartialCopyMayRemain);
        var treePlan = await scenario.UploadAsync("tree", "/srv/inbox");
        File.WriteAllText(scenario.Source(Path.Combine("tree", "sub", "b.txt")), "bb, and more");

        var later = await scenario.Copier.UploadAsync(treePlan, null, default);

        Assert.Equal((ContainerCopyStatus.Refused, ContainerUploadRefusal.SourceChanged), (later.Status, later.Refusal));
        // The files are packed before WSLc starts, and the file that changed ended the packing, so nothing was sent at all.
        Assert.False(later.PartialCopyMayRemain);
        Assert.Equal(0, scenario.Count("copy:to"));
        Assert.Empty(scenario.TemporaryFiles());
        var junction = scenario.Source("jlink");
        PrivateSessionStorageTests.CreateJunction(junction, scenario.Source("tree"));
        try
        {
            var refusal = await Assert.ThrowsAsync<ContainerUploadRefusedException>(
                () => scenario.Copier.PlanUploadAsync(junction, default));
            Assert.Equal(ContainerUploadRefusal.SourceIsLink, refusal.Reason);
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ThePickersNameOnlyPlacesInsideTheScenarioFolder()
    {
        using var scenario = new CopyScenario();

        Assert.Equal(scenario.Target("out"), await scenario.Picker.PickTargetFolderAsync(default));
        Assert.Equal(scenario.Source("notes.txt"), await scenario.Picker.PickSourceFileAsync(default));
        Assert.Equal(scenario.Source("tree"), await scenario.Picker.PickSourceFolderAsync(default));
        File.WriteAllText(Path.Combine(scenario.Root, "next-target.txt"), "full\r\n");
        File.WriteAllText(Path.Combine(scenario.Root, "next-source.txt"), "tree/sub");
        Assert.Equal(scenario.Target("full"), await scenario.Picker.PickTargetFolderAsync(default));
        Assert.Equal(Path.Combine(scenario.Source("tree"), "sub"), await scenario.Picker.PickSourceFolderAsync(default));

        foreach (var hostile in new[] { "..", @"..\out", @"C:\Windows", "", "tree/../../targets" })
        {
            File.WriteAllText(Path.Combine(scenario.Root, "next-target.txt"), hostile);
            File.WriteAllText(Path.Combine(scenario.Root, "next-source.txt"), hostile);
            await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.Picker.PickTargetFolderAsync(default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.Picker.PickSourceFileAsync(default));
        }

        Assert.Null(await NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerRunArgument])
            .CreateContainerCopyPicker().PickTargetFolderAsync(default));
    }
}
