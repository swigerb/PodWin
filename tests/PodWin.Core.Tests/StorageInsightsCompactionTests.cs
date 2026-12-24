using System.Globalization;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The Storage card compacts one disk at a time: checks, one review that defaults to Cancel, the compaction with the progress
// that Windows reports, and the sizes before and after. A fake compactor stands in for Windows, so no test opens a disk.
public sealed class StorageInsightsCompactionTests
{
    private static readonly DateTimeOffset measuredAt = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid sandbox = StorageEntries.Id(1);

    private sealed class Harness : IDisposable
    {
        public StorageFakeMeter Meter { get; } = new();
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageFakePrerequisites Prerequisites { get; } = new();
        public StorageFakeDiskSource Source { get; } = new();
        public StorageFakeCompactor Compactor { get; } = new();
        public StorageRecordingConfirmation Confirmation { get; } = new() { Accept = true };
        public StorageOperationGate Gate { get; } = new();
        public bool HoldsSession { get; set; }
        public StorageInsightsViewModel View { get; }

        public Harness(DiskCompactionAvailability? availability = null, bool withCompaction = true, bool attach = true)
        {
            var client = new WslcClient(Runner);
            var sandboxes = new RetainedSandboxStorageService(Store, Manager, client, Prerequisites)
            {
                DelayAsync = (_, _) => Task.CompletedTask
            };
            var compaction = withCompaction
                ? new DiskCompactionService(availability ?? DiskCompactionAvailability.On, sandboxes, Source, Compactor,
                    client, Prerequisites, () => HoldsSession)
                : null;
            Meter.Item = StorageFakeMeter.Measured(5_000_000);
            Store.Entries = [StorageEntries.Removable(sandbox, 3_000_000 + 4096, StorageEntries.Used)];
            View = new(new StorageInsightsService(Meter, sandboxes, new FixedClock(measuredAt)),
                LocalizationTests.English, new FixedClock(measuredAt), Gate, compaction, PodWinChannelCapabilities.Store)
            {
                ProgressFactory = report => new StorageImmediateProgress(report)
            };
            if (attach)
                View.AttachConfirmation(Confirmation);
        }

        public StorageRowViewModel Session => View.Rows[0];
        public StorageRowViewModel Sandbox => View.Rows[1];

        public void Dispose() => View.Dispose();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static async Task<Harness> OpenAsync(DiskCompactionAvailability? availability = null,
        bool withCompaction = true, bool attach = true)
    {
        var h = new Harness(availability, withCompaction, attach);
        await h.View.ActivateAsync();
        return h;
    }

    private static VirtualDiskCompactionResult Completed(long before, long after) =>
        new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, before, after, null);

    // ----- off -----

    [Fact]
    public async Task CompactionThatIsOffShowsItsReasonOffersNoButtonAndNeverReachesWindows()
    {
        using var h = await OpenAsync(new DiskCompactionAvailability(DiskCompactionUnavailableReason.NotProvenYet));

        Assert.True(h.View.HasCompaction);
        Assert.True(h.View.CompactionIsOff);
        Assert.False(h.View.CompactionIsOn);
        Assert.Equal("Compacting a disk is off. PodWin turns it on only after it has been proven on a real PC, and that hasn't happened yet.",
            h.View.CompactionOffText);
        Assert.All(h.View.Rows, row =>
        {
            Assert.False(row.OffersCompaction);
            Assert.False(row.CompactCommand.CanExecute(null));
        });

        await h.View.CompactAsync(h.Session);
        await h.View.CompactAsync(h.Sandbox);

        Assert.Empty(h.Compactor.Disks);
        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Equal(0, h.Source.SessionCalls);
        Assert.False(h.View.Outcome.IsOpen);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task ABuildWithoutCompactionHasNeitherTheOffTextNorAButton()
    {
        using var h = await OpenAsync(withCompaction: false);

        Assert.False(h.View.HasCompaction);
        Assert.False(h.View.CompactionIsOn);
        Assert.False(h.View.CompactionIsOff);
        Assert.Equal("", h.View.CompactionOffText);
        Assert.All(h.View.Rows, row => Assert.False(row.OffersCompaction));
    }

    // ----- what is offered -----

    [Fact]
    public async Task AButtonIsOfferedForEveryMeasuredDiskAndForNothingElse()
    {
        using var h = new Harness();
        h.Meter.Item = StorageFakeMeter.Measured(5_000_000);
        h.Store.Entries =
        [
            StorageEntries.Removable(sandbox, 3_000_000 + 4096),
            StorageEntries.Removable(StorageEntries.Id(2), 8192, partial: true),
            StorageEntries.Other(StorageEntries.Id(3), RetainedSandboxStorageState.InUse),
            StorageEntries.Removable(StorageEntries.Id(4), 0)
        ];

        await h.View.ActivateAsync();

        var expected = new Dictionary<string, bool>
        {
            ["session"] = true,
            [sandbox.ToString("N")] = true,
            [StorageEntries.Id(2).ToString("N")] = false,
            [StorageEntries.Id(3).ToString("N")] = false,
            [StorageEntries.Id(4).ToString("N")] = false
        };
        Assert.Equal(expected.Count, h.View.Rows.Count);
        foreach (var (key, offered) in expected)
            Assert.Equal(offered, h.View.Rows.Single(row => row.Key == key).OffersCompaction);
        var offeredSandbox = h.View.Rows.Single(row => row.Key == sandbox.ToString("N"));
        Assert.Equal("EnvironmentStorageCompact_Session", StorageRowViewModel.CompactAutomationId(h.Session.AutomationSuffix));
        Assert.Equal("Compact the disk of your PodWin session", h.Session.CompactName);
        Assert.Equal("Compact the disk of sandbox 00000001", offeredSandbox.CompactName);
        Assert.Equal(DiskCompactionTarget.ForSession, h.Session.CompactionTarget);
        Assert.Equal(DiskCompactionTarget.ForSandbox(sandbox), offeredSandbox.CompactionTarget);
    }

    // ----- the review -----

    [Fact]
    public async Task TheReviewDefaultsToCancelAndDecliningItOpensNothingAndMeasuresNothingAgain()
    {
        using var h = await OpenAsync();
        h.Confirmation.Accept = false;
        var measures = h.Meter.Calls;
        List<string> ended = [];
        h.View.CompactionEnded += ended.Add;

        await h.View.CompactAsync(h.Session);

        var review = Assert.Single(h.Confirmation.Contents);
        Assert.Equal("Compact the disk of your PodWin session?", review.Title);
        Assert.Equal("Cancel", review.CloseButton);
        Assert.Equal("Compact", review.PrimaryButton);
        Assert.Equal(ConsentTone.Informational, review.Tone);
        Assert.Equal(@"%USERPROFILE%\.podwin\PodWin.Sessions.Store\storage\storage.vhdx", review.Fields[0].Value);
        Assert.Empty(h.Compactor.Disks);
        Assert.Equal(measures, h.Meter.Calls);
        Assert.True(h.View.Outcome.IsOpen);
        Assert.Equal("Compaction canceled", h.View.Outcome.Title);
        Assert.Equal("Nothing was changed.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Informational, h.View.Outcome.Severity);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.View.IsBusy);
        Assert.Equal(["Session"], ended);
    }

    [Fact]
    public async Task WithoutAConfirmationNothingIsCompacted()
    {
        using var h = await OpenAsync(attach: false);

        await h.View.CompactAsync(h.Session);

        Assert.Empty(h.Compactor.Disks);
        Assert.Equal("Compaction canceled", h.View.Outcome.Title);
        Assert.False(h.View.IsBusy);
    }

    [Fact]
    public async Task TheGateIsHeldFromTheChecksThroughTheReviewSoNothingElseChangesStorage()
    {
        using var h = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.Action = (_, _) =>
        {
            entered.TrySetResult();
            return answer.Task;
        };

        var run = h.View.CompactAsync(h.Sandbox);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(h.View.IsCompacting);
        Assert.False(h.View.IsCompactionRunning);
        Assert.True(h.Gate.IsBusy);
        Assert.Null(h.Gate.TryEnter());
        Assert.False(h.View.MeasureCommand.CanExecute(null));
        Assert.All(h.View.Rows, row => Assert.False(row.CompactCommand.CanExecute(null)));
        Assert.False(h.View.IsWaitingForOther);
        // The person answers in the review; the card's own Cancel ends only the checks and the run.
        Assert.False(h.View.CancelCompactionCommand.CanExecute(null));
        Assert.Empty(h.Compactor.Disks);

        answer.SetResult(false);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.Gate.IsBusy);
        Assert.Empty(h.Compactor.Disks);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    // ----- what the compaction reports -----

    [Fact]
    public async Task ACompactionThatFreedSpaceSaysTheSizesBeforeAndAfterAndMeasuresAgainBeforeItEnds()
    {
        using var h = await OpenAsync();
        h.Compactor.Action = (_, _, _) =>
        {
            h.Meter.Item = StorageFakeMeter.Measured(3_000_000);
            return Task.FromResult(Completed(5_000_000, 3_000_000));
        };
        var measures = h.Meter.Calls;
        var order = new List<string>();
        h.View.CompactionEnded += suffix => order.Add("ended:" + suffix + ":" + h.Session.SizeText);

        await h.View.CompactAsync(h.Session);

        Assert.Equal(h.Source.Session.Disk!.Path, Assert.Single(h.Compactor.Disks).Path);
        Assert.Equal(measures + 1, h.Meter.Calls);
        Assert.Equal("Disk compacted", h.View.Outcome.Title);
        Assert.Equal("The disk of your PodWin session took 4.76 MB on disk before and takes 2.86 MB now. PodWin freed 1.90 MB. " +
            "Nothing in the disk was deleted.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Success, h.View.Outcome.Severity);
        Assert.Equal("2.86 MB", h.Session.SizeText);
        // The size on the card is the new one by the time that the card hears that the compaction ended.
        Assert.Equal(["ended:Session:2.86 MB"], order);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.View.IsCompactionRunning);
        Assert.False(h.View.IsBusy);
        Assert.Equal("", h.View.CompactionStatus);
    }

    [Fact]
    public async Task ACompactionThatFreedNothingSaysSoAndOneThatFailedSaysItsCodeAndBothMeasureAgain()
    {
        using var h = await OpenAsync();
        var measures = h.Meter.Calls;

        h.Compactor.Result = Completed(3_000_000, 3_000_000);
        await h.View.CompactAsync(h.Sandbox);

        Assert.Equal(measures + 1, h.Meter.Calls);
        Assert.Equal("Nothing could be freed", h.View.Outcome.Title);
        Assert.Equal("The disk of sandbox 00000001 still takes 2.86 MB on disk. Windows found no unused space to give back. " +
            "Nothing in the disk was deleted.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Warning, h.View.Outcome.Severity);

        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, 3_000_000, 3_000_000,
            unchecked((int)0x80070570));
        await h.View.CompactAsync(h.Sandbox);

        Assert.Equal(measures + 2, h.Meter.Calls);
        Assert.Equal("Compaction didn't finish", h.View.Outcome.Title);
        Assert.Equal("Windows stopped compacting the disk of sandbox 00000001 (0x80070570). Nothing was lost, and the disk " +
            "opens as before. It took 2.86 MB on disk before and takes 2.86 MB now. You can try again.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Error, h.View.Outcome.Severity);
    }

    [Fact]
    public async Task AnEndThatWindowsCouldNotReportIsSaidSoAndTheCardKeepsItsSizesAndMeasuresNothingMore()
    {
        using var h = await OpenAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, 5_000_000, 5_000_000, null);
        var measures = h.Meter.Calls;
        var sizeBefore = h.Session.SizeText;

        await h.View.CompactAsync(h.Session);

        Assert.Equal("Compaction result unknown", h.View.Outcome.Title);
        Assert.Equal("PodWin couldn't tell whether Windows finished. The disk keeps its data. Measure again.",
            h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Warning, h.View.Outcome.Severity);
        // Windows may still work on the disk, so the size that a measurement would read now means nothing yet.
        Assert.Equal(measures, h.Meter.Calls);
        Assert.Equal(sizeBefore, h.Session.SizeText);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.Gate.IsBusy);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task ACompactionThatWindowsRefusedIsExplainedAndDoesNotMeasureAgain()
    {
        using var h = await OpenAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Refused, DiskCompactionRefusal.InUse, 5_000_000, 5_000_000, null);
        var measures = h.Meter.Calls;

        await h.View.CompactAsync(h.Session);

        Assert.Equal(measures, h.Meter.Calls);
        Assert.Equal("PodWin didn't compact the disk", h.View.Outcome.Title);
        Assert.StartsWith("PodWin didn't compact the disk of your PodWin session, because something is using it.",
            h.View.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(OutcomeSeverity.Warning, h.View.Outcome.Severity);
    }

    [Fact]
    public async Task AFailureThatNobodyExpectedIsShownWithItsCodeAndTheCardRecovers()
    {
        using var h = await OpenAsync();
        var failure = new InvalidOperationException("synthetic");
        h.Compactor.Action = (_, _, _) => throw failure;

        await h.View.CompactAsync(h.Session);

        Assert.Equal("Compaction didn't finish", h.View.Outcome.Title);
        Assert.Equal("PodWin couldn't compact the disk of your PodWin session (0x" +
            failure.HResult.ToString("X8", CultureInfo.InvariantCulture) + "). Nothing was changed.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Error, h.View.Outcome.Severity);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.Gate.IsBusy);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
    }

    // ----- refusals before the review -----

    [Fact]
    public async Task ADiskThatTheChecksRefuseOpensNoReviewAndIsNeverCompacted()
    {
        using var h = await OpenAsync();
        h.Store.Entries = [StorageEntries.Removable(sandbox, 3_000_000 + 4096)];
        h.Manager.Live.Add(sandbox);
        var measures = h.Meter.Calls;

        await h.View.CompactAsync(h.Sandbox);

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Empty(h.Compactor.Disks);
        Assert.Equal(measures, h.Meter.Calls);
        Assert.Equal("PodWin didn't compact the disk", h.View.Outcome.Title);
        Assert.Contains("sandbox 00000001", h.View.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was changed.", h.View.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSessionIsNeverCompactedWhileThisLaunchStillHoldsIt()
    {
        using var h = await OpenAsync();
        h.HoldsSession = true;

        await h.View.CompactAsync(h.Session);

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Empty(h.Compactor.Disks);
        Assert.Contains("because PodWin still holds the session", h.View.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(0, h.Source.SessionCalls);
    }

    // ----- progress and cancel -----

    [Fact]
    public async Task TheProgressThatWindowsReportsFillsTheBarAndTheTextAndStaysWithinZeroAndOneHundred()
    {
        using var h = await OpenAsync();
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<(string Status, int Percent, bool Indeterminate)> seen = [];
        h.Compactor.Action = async (_, percent, _) =>
        {
            seen.Add((h.View.CompactionStatus, h.View.CompactionPercent, h.View.IsCompactionIndeterminate));
            percent!.Report(10);
            seen.Add((h.View.CompactionStatus, h.View.CompactionPercent, h.View.IsCompactionIndeterminate));
            percent.Report(250);
            seen.Add((h.View.CompactionStatus, h.View.CompactionPercent, h.View.IsCompactionIndeterminate));
            reported.TrySetResult();
            await release.Task;
            return Completed(5_000_000, 3_000_000);
        };

        var run = h.View.CompactAsync(h.Session);
        await reported.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(h.View.IsCompactionRunning);
        Assert.Equal(
            new[]
            {
                ("Compacting the disk of your PodWin session…", 0, true),
                ("Compacting the disk of your PodWin session… 10%", 10, false),
                ("Compacting the disk of your PodWin session… 100%", 100, false)
            }, seen);

        release.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.IsCompactionRunning);
        Assert.Equal("", h.View.CompactionStatus);
    }

    [Fact]
    public async Task CancelingARunningCompactionAsksWindowsToEndItAndNothingChangesTheStatusBack()
    {
        using var h = await OpenAsync();
        var measures = h.Meter.Calls;
        var running = new TaskCompletionSource<IProgress<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        h.Compactor.Action = async (_, percent, token) =>
        {
            seen = token;
            running.TrySetResult(percent!);
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { }
            return new(VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_000_000, 4_000_000, null);
        };

        var run = h.View.CompactAsync(h.Session);
        var progress = await running.Task.WaitAsync(TimeSpan.FromSeconds(5));
        progress.Report(30);

        Assert.True(h.View.CancelCompactionCommand.CanExecute(null));
        h.View.CancelCompactionCommand.Execute(null);

        Assert.True(seen.IsCancellationRequested);
        Assert.Equal("Canceling… Windows ends the compaction, and the disk keeps its data.", h.View.CompactionStatus);
        Assert.False(h.View.CancelCompactionCommand.CanExecute(null));
        // A percentage that arrives after the request must not replace the word that the person is waiting on.
        progress.Report(60);
        Assert.Equal("Canceling… Windows ends the compaction, and the disk keeps its data.", h.View.CompactionStatus);

        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Compaction canceled", h.View.Outcome.Title);
        Assert.Equal("Nothing was lost, and the disk of your PodWin session opens as before. It took 4.76 MB on disk before and " +
            "takes 3.81 MB now. You can run the compaction again.", h.View.Outcome.Message);
        Assert.Equal(OutcomeSeverity.Warning, h.View.Outcome.Severity);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.View.IsCompactionRunning);
        Assert.False(h.Gate.IsBusy);
        Assert.False(h.View.CancelCompactionCommand.CanExecute(null));
        // A canceled compaction may have left the file smaller, so the card measures it again.
        Assert.Equal(measures + 1, h.Meter.Calls);
    }

    [Fact]
    public async Task CancelingWhileTheChecksRunEndsThemBeforeAnyReviewOrCompaction()
    {
        using var h = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The session check asks WSLc which sessions are registered, and that call waits here until the person cancels.
        h.Runner.Action = async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var run = h.View.CompactAsync(h.Session);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(h.View.IsCompacting);
        Assert.Equal("Checking the disk of your PodWin session…", h.View.CompactionStatus);
        Assert.True(h.View.CancelCompactionCommand.CanExecute(null));

        h.View.CancelCompactionCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Empty(h.Compactor.Disks);
        Assert.Equal("Compaction canceled", h.View.Outcome.Title);
        Assert.Equal("Nothing was changed.", h.View.Outcome.Message);
        Assert.False(h.View.IsCompacting);
        Assert.False(h.Gate.IsBusy);
    }

    // ----- what the compaction tells the rest of PodWin -----

    // PodWin's own buttons would open the session disk while Windows compacts it, so the gate says what it is held for, from
    // the first check until the end, and never before or after.
    [Fact]
    public async Task TheSessionDiskCountsAsCompactedFromTheFirstCheckUntilTheEndAndNeverBeforeOrAfter()
    {
        using var h = await OpenAsync();
        List<string> seen = [];
        void Note(string step) => seen.Add(step + ":" + h.Gate.IsSessionDiskBeingCompacted);
        Note("before");
        h.Runner.Action = _ => { Note("check"); return Task.CompletedTask; };
        h.Confirmation.Action = (_, _) => { Note("review"); return Task.FromResult(true); };
        h.Compactor.Action = (_, _, _) => { Note("compact"); return Task.FromResult(Completed(5_000_000, 3_000_000)); };
        h.View.CompactionEnded += _ => Note("ended");

        await h.View.CompactAsync(h.Session);
        Note("after");

        // The checks run for the review and again right before the call.
        Assert.Equal(
            ["before:False", "check:True", "review:True", "check:True", "compact:True", "ended:False", "after:False"], seen);
    }

    [Fact]
    public async Task TheDiskOfASandboxHoldsTheGateButNeverCountsAsTheSessionDisk()
    {
        using var h = await OpenAsync();
        List<string> seen = [];
        void Note(string step) => seen.Add(step + ":" + h.Gate.IsBusy + ":" + h.Gate.IsSessionDiskBeingCompacted);
        h.Runner.Action = _ => { Note("check"); return Task.CompletedTask; };
        h.Confirmation.Action = (_, _) => { Note("review"); return Task.FromResult(true); };
        h.Compactor.Action = (_, _, _) => { Note("compact"); return Task.FromResult(Completed(3_000_000, 3_000_000)); };

        await h.View.CompactAsync(h.Sandbox);

        Assert.Equal(["check:True:False", "review:True:False", "check:True:False", "compact:True:False"], seen);
    }

    // PodWin can't tell whether Windows still works on the session's disk, and nothing in PodWin can find out. Nothing starts
    // that session until PodWin closes, and every other storage operation is free again.
    [Fact]
    public async Task AnUnknownEndOfTheSessionDiskKeepsTheSessionBlockedWhileTheGateIsFreeForEverythingElse()
    {
        using var h = await OpenAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, 5_000_000, 5_000_000, null);
        List<string> seen = [];
        void Note(string step) => seen.Add(step + ":" + h.Gate.IsBusy + ":" + h.Gate.IsSessionDiskBeingCompacted + ":" +
            h.Gate.IsSessionDiskUnknown);
        Note("before");
        h.Compactor.Action = (_, _, _) => { Note("compact"); return Task.FromResult(h.Compactor.Result); };
        h.View.CompactionEnded += _ => Note("ended");

        await h.View.CompactAsync(h.Session);
        Note("after");

        // The reason is told while the gate is still held, so the pages say "unknown" before the block outlives the gate.
        Assert.Equal(
            ["before:False:False:False", "compact:True:True:False", "ended:False:True:True", "after:False:True:True"], seen);
        Assert.True(h.View.MeasureCommand.CanExecute(null));
        Assert.True(h.Sandbox.CompactCommand.CanExecute(null));
        // Another compaction of that disk, and a measurement, end without lifting the block.
        h.Compactor.Action = null;
        h.Compactor.Result = Completed(5_000_000, 3_000_000);
        await h.View.CompactAsync(h.Session);
        await h.View.MeasureAsync();
        Assert.True(h.Gate.IsSessionDiskBeingCompacted);
        Assert.True(h.Gate.IsSessionDiskUnknown);
    }

    [Fact]
    public async Task AnUnknownEndOfASandboxDiskNeverBlocksTheSession()
    {
        using var h = await OpenAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, 3_000_000, 3_000_000, null);

        await h.View.CompactAsync(h.Sandbox);

        Assert.Equal("Compaction result unknown", h.View.Outcome.Title);
        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsSessionDiskUnknown);
        Assert.False(h.Gate.IsBusy);
    }

    [Theory]
    [InlineData(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, 5_000_000L, 3_000_000L)]
    [InlineData(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, 5_000_000L, 5_000_000L)]
    [InlineData(VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_000_000L, 5_000_000L)]
    [InlineData(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, 5_000_000L, 4_000_000L)]
    [InlineData(VirtualDiskCompactionOutcome.Refused, DiskCompactionRefusal.InUse, 5_000_000L, 5_000_000L)]
    public async Task EveryEndThatPodWinCanTellFreesTheSessionAgain(
        VirtualDiskCompactionOutcome outcome, DiskCompactionRefusal refusal, long before, long after)
    {
        using var h = await OpenAsync();
        h.Compactor.Result = new(outcome, refusal, before, after, outcome == VirtualDiskCompactionOutcome.Failed ? 5 : null);

        await h.View.CompactAsync(h.Session);

        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsSessionDiskUnknown);
        Assert.False(h.Gate.IsBusy);
    }

    [Fact]
    public async Task TheSessionDiskIsFreeAgainWhateverWayTheCompactionEnds()
    {
        using var h = await OpenAsync();

        // Refused by the checks.
        h.HoldsSession = true;
        await h.View.CompactAsync(h.Session);
        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsBusy);
        h.HoldsSession = false;

        // Declined at the review.
        h.Confirmation.Accept = false;
        await h.View.CompactAsync(h.Session);
        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsBusy);
        h.Confirmation.Accept = true;

        // Failed in a way that nobody expected.
        h.Compactor.Action = (_, _, _) => throw new InvalidOperationException("synthetic");
        await h.View.CompactAsync(h.Session);
        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsBusy);

        // Canceled while Windows works.
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Compactor.Action = async (_, _, token) =>
        {
            running.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { }
            return new(VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_000_000, 5_000_000, null);
        };
        var run = h.View.CompactAsync(h.Session);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(h.Gate.IsSessionDiskBeingCompacted);
        h.View.CancelCompactionCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(h.Gate.IsSessionDiskBeingCompacted);
        Assert.False(h.Gate.IsBusy);
    }

    // ----- one operation at a time -----

    [Fact]
    public async Task WhileACompactionRunsNothingElseMeasuresOrCompactsAndTheCardDoesNotClaimThatAnotherOperationRuns()
    {
        using var h = await OpenAsync();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Compactor.Action = async (_, _, _) =>
        {
            running.TrySetResult();
            await release.Task;
            return Completed(5_000_000, 5_000_000);
        };
        var measures = h.Meter.Calls;

        var run = h.View.CompactAsync(h.Session);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(h.View.IsBusy);
        Assert.True(h.View.IsCompactionRunning);
        Assert.False(h.View.IsWaitingForOther);
        Assert.False(h.View.MeasureCommand.CanExecute(null));
        Assert.Null(h.Gate.TryEnter());
        await h.View.MeasureAsync();
        await h.View.CompactAsync(h.Sandbox);
        // Opening the page again during the compaction doesn't read anything now; the compaction's own measurement serves it.
        await h.View.ActivateAsync();
        Assert.Equal(measures, h.Meter.Calls);
        Assert.Single(h.Compactor.Disks);
        Assert.Equal(1, h.Confirmation.Calls);

        release.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(h.View.IsBusy);
        Assert.Equal(measures + 1, h.Meter.Calls);
    }

    [Fact]
    public async Task ACardThatOpenedWhileTheReviewWasOpenMeasuresOnceTheGateIsFreeWhenNothingWasCompacted()
    {
        using var h = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.Action = (_, _) =>
        {
            entered.TrySetResult();
            return answer.Task;
        };
        var measures = h.Meter.Calls;

        var run = h.View.CompactAsync(h.Session);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.View.ActivateAsync();
        Assert.Equal(measures, h.Meter.Calls);
        answer.SetResult(false);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        // The state, not the call that the meter counted: the measurement ends after that call.
        await StorageTestWait.UntilAsync(
            () => h.Meter.Calls == measures + 1 && !h.View.IsMeasuring && !h.Gate.IsBusy, "the card measured once");

        Assert.Equal(measures + 1, h.Meter.Calls);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task AnotherStorageOperationTurnsTheButtonsOffAndNothingIsCompactedUntilItEnds()
    {
        using var h = await OpenAsync();
        var hold = h.Gate.TryEnter();

        Assert.NotNull(hold);
        Assert.All(h.View.Rows, row => Assert.False(row.CompactCommand.CanExecute(null)));
        await h.View.CompactAsync(h.Session);
        Assert.Equal(0, h.Confirmation.Calls);
        Assert.Empty(h.Compactor.Disks);

        hold.Dispose();

        Assert.All(h.View.Rows, row => Assert.True(row.CompactCommand.CanExecute(null)));
    }

    // ----- closing -----

    [Fact]
    public async Task ClosingTheWindowWhileTheReviewIsOpenClosesItAndCompactsNothing()
    {
        var h = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.Action = async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return true;
        };

        var run = h.View.CompactAsync(h.Session);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.View.Dispose();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(h.Compactor.Disks);
        Assert.False(h.Gate.IsBusy);
    }

    [Fact]
    public async Task ClosingTheWindowDuringACompactionAsksWindowsToEndItAndTheGateIsFreed()
    {
        var h = await OpenAsync();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        h.Compactor.Action = async (_, _, token) =>
        {
            seen = token;
            running.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { }
            return new(VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_000_000, 5_000_000, null);
        };

        var run = h.View.CompactAsync(h.Session);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.View.Dispose();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(seen.IsCancellationRequested);
        Assert.False(h.Gate.IsBusy);
    }
}
