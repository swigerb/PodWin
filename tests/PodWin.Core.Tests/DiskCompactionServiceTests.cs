namespace PodWin.Core.Tests;

public sealed class DiskCompactionServiceTests
{
    private static readonly Guid sandbox = StorageEntries.Id(1);
    private static readonly DateTimeOffset used = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageFakePrerequisites Prerequisites { get; } = new();
        public StorageFakeDiskSource Source { get; } = new();
        public StorageFakeCompactor Compactor { get; } = new();
        public bool HoldsSession { get; set; }
        public DiskCompactionService Service { get; }

        public Harness(DiskCompactionAvailability? availability = null)
        {
            var client = new WslcClient(Runner);
            var sandboxes = new RetainedSandboxStorageService(Store, Manager, client, Prerequisites)
            {
                DelayAsync = (_, _) => Task.CompletedTask
            };
            Service = new(availability ?? DiskCompactionAvailability.On, sandboxes, Source, Compactor, client,
                Prerequisites, () => HoldsSession);
            Store.Entries = [StorageEntries.Removable(sandbox, 5_000_000 + 4096, used)];
        }

        public Task<DiskCompactionReview> ReviewSandboxAsync() =>
            Service.ReviewAsync(DiskCompactionTarget.ForSandbox(sandbox), default);
    }

    // ----- the review -----

    [Fact]
    public async Task CompactionThatIsOffRefusesBeforeAnyCheckRuns()
    {
        var h = new Harness(new DiskCompactionAvailability(DiskCompactionUnavailableReason.NotProvenYet));

        var session = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);
        var sandboxReview = await h.ReviewSandboxAsync();

        Assert.Equal(DiskCompactionRefusal.NotQualified, session.Refusal);
        Assert.Equal(DiskCompactionRefusal.NotQualified, sandboxReview.Refusal);
        Assert.False(session.IsReady);
        Assert.Equal(0, h.Runner.Calls);
        Assert.Equal(0, h.Store.ReadCalls);
        Assert.Equal(0, h.Source.SessionCalls);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task TheSessionIsNotOfferedWhilePodWinHoldsIt()
    {
        var h = new Harness { HoldsSession = true };

        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        Assert.Equal(DiskCompactionRefusal.SessionHeld, review.Refusal);
        Assert.Equal(0, h.Source.SessionCalls);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task TheSessionDiskPassesWhenPodWinHoldsNothingAndWslcListsNoSessionOfItsName()
    {
        var h = new Harness();
        h.Runner.RegisteredSessions.Add("UI smoke");

        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        Assert.True(review.IsReady);
        Assert.Equal(DiskCompactionTarget.ForSession, review.Disk!.Target);
        Assert.Equal(@"C:\fake\session\storage\storage.vhdx", review.Disk.Path);
        Assert.Equal(5_000_000, review.Disk.AllocatedBytes);
        Assert.Equal("PodWin", review.Disk.RegisteredName);
        Assert.Equal(1, h.Source.SessionCalls);
        Assert.Equal(1, h.Runner.Calls);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ASessionThatWslcListsIsRefusedWhateverCaseItsNameHas()
    {
        var h = new Harness();
        h.Runner.RegisteredSessions.Add("PODWIN");

        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        Assert.Equal(DiskCompactionRefusal.Registered, review.Refusal);
        Assert.Null(review.Disk);
    }

    [Fact]
    public async Task AWslcThatCannotBeAskedRefusesAsUnknownAndNeverAsFree()
    {
        var down = new Harness();
        down.Runner.Failure = new InvalidOperationException("wslc is not there");
        var notReady = new Harness();
        notReady.Prerequisites.Ready = false;

        var failed = await down.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);
        var blocked = await notReady.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        Assert.Equal(DiskCompactionRefusal.RegistrationUnknown, failed.Refusal);
        Assert.Equal(DiskCompactionRefusal.RegistrationUnknown, blocked.Refusal);
        Assert.Equal(unchecked((int)0x80070002), blocked.ErrorCode);
    }

    [Theory]
    [InlineData(DiskCompactionRefusal.NotFound)]
    [InlineData(DiskCompactionRefusal.NoDisk)]
    [InlineData(DiskCompactionRefusal.Unverifiable)]
    [InlineData(DiskCompactionRefusal.InUse)]
    [InlineData(DiskCompactionRefusal.StorageUnavailable)]
    public async Task ARefusalOfTheSessionSourceIsPassedOnWithoutAskingWslc(DiskCompactionRefusal refusal)
    {
        var h = new Harness();
        h.Source.Session = new(refusal, null, null);

        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        Assert.Equal(refusal, review.Refusal);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task ASandboxPassesWithTheChecksOfItsRemovalAndKeepsTheIdentityOfItsDisk()
    {
        var h = new Harness();

        var review = await h.ReviewSandboxAsync();

        Assert.True(review.IsReady);
        var disk = review.Disk!;
        Assert.Equal(DiskCompactionTarget.ForSandbox(sandbox), disk.Target);
        Assert.Equal(Path.Combine(@"C:\fake\sandboxes", sandbox.ToString("N"), "storage", "storage.vhdx"), disk.Path);
        Assert.Equal(1u, disk.VolumeSerial);
        Assert.Equal(10ul, disk.FileIndex);
        Assert.Equal(5_000_000, disk.AllocatedBytes);
        Assert.Equal(used, disk.LastUsed);
        Assert.Equal(sandbox.ToString("N"), disk.RegisteredName);
        Assert.Equal(1, h.Runner.Calls);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ASandboxThatIsListedByWslcOrActiveOrInUseIsRefusedForTheReasonOfItsRemoval()
    {
        var registered = new Harness();
        registered.Runner.RegisteredSessions.Add(sandbox.ToString("N"));
        var live = new Harness();
        live.Manager.Live.Add(sandbox);
        var inUse = new Harness();
        inUse.Store.Entries = [StorageEntries.Other(sandbox, RetainedSandboxStorageState.InUse)];
        var link = new Harness();
        link.Store.Entries = [StorageEntries.Other(sandbox, RetainedSandboxStorageState.Unverifiable,
            RetainedSandboxStorageIssue.Link)];
        var unreadable = new Harness();
        unreadable.Store.Entries = [StorageEntries.Other(sandbox, RetainedSandboxStorageState.Unreadable,
            errorCode: unchecked((int)0x80070005))];
        var missing = new Harness();
        missing.Store.Entries = [];
        var noStorage = new Harness();
        noStorage.Store.IsAvailable = false;

        Assert.Equal(DiskCompactionRefusal.Registered, (await registered.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.Live, (await live.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.InUse, (await inUse.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.Unverifiable, (await link.ReviewSandboxAsync()).Refusal);
        var read = await unreadable.ReviewSandboxAsync();
        Assert.Equal(DiskCompactionRefusal.Unreadable, read.Refusal);
        Assert.Equal(unchecked((int)0x80070005), read.ErrorCode);
        Assert.Equal(DiskCompactionRefusal.NotFound, (await missing.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.StorageUnavailable, (await noStorage.ReviewSandboxAsync()).Refusal);
    }

    [Fact]
    public async Task APartlyRemovedSandboxOrOneWithoutADiskIsNotCompacted()
    {
        var partial = new Harness();
        partial.Store.Entries = [StorageEntries.Removable(sandbox, 8192, used, partial: true)];
        var noDisk = new Harness();
        noDisk.Store.Entries =
        [
            new(sandbox, RetainedSandboxStorageState.Removable, RetainedSandboxStorageIssue.None,
            [
                new("owner-v2.json", false, 1, 12, 4096, used),
                new("storage", true, 1, 11, 0, used),
                new("", true, 1, 13, 0, used)
            ], null)
        ];
        var noFolder = new Harness();
        noFolder.Source.SandboxFolder = null;

        Assert.Equal(DiskCompactionRefusal.Unverifiable, (await partial.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.NoDisk, (await noDisk.ReviewSandboxAsync()).Refusal);
        Assert.Equal(DiskCompactionRefusal.StorageUnavailable, (await noFolder.ReviewSandboxAsync()).Refusal);
    }

    // ----- the compaction -----

    [Fact]
    public async Task ACompactionChecksAgainAndCompactsTheDiskThatItChecked()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, 5_000_000, 3_200_000, null);

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.Freed, result.Outcome);
        Assert.Equal(5_000_000, result.BytesBefore);
        Assert.Equal(3_200_000, result.BytesAfter);
        Assert.Equal(1_800_000, result.BytesFreed);
        Assert.Equal(review.Disk, Assert.Single(h.Compactor.Disks));
        // One question to WSLc for the review and one more right before the call.
        Assert.Equal(2, h.Runner.Calls);
        Assert.Equal(2, h.Store.ReadCalls);
    }

    [Theory]
    [InlineData(5_000_000L, 5_000_000L)]
    [InlineData(5_000_000L, 5_100_000L)]
    public async Task ACompactionThatGivesNothingBackSaysSoAndNeverReportsANegativeAmount(long before, long after)
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, before, after, null);

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.NothingFreed, result.Outcome);
        Assert.Equal(0, result.BytesFreed);
    }

    // The compactor opens the disk that the second check found, so this comparison is the only guard that the disk is the one
    // that the person reviewed. Every part of the identity has to count: the volume, the index of the file, and the path.
    [Theory]
    [InlineData("index")]
    [InlineData("volume")]
    [InlineData("path")]
    public async Task ADiskThatIsNotTheReviewedOneIsRefusedWhicheverPartOfItsIdentityChangedAndNeverCompacted(string changed)
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        switch (changed)
        {
            // The folder now holds another file under the same name: its index is not the one that the person reviewed.
            case "index":
                h.Store.Entries = [EntryWithDisk(item => item with { FileIndex = 99 })];
                break;
            // The same index on another volume is another file.
            case "volume":
                h.Store.Entries = [EntryWithDisk(item => item with { VolumeSerialNumber = 2 })];
                break;
            default:
                h.Source.SandboxFolder = @"C:\fake\moved";
                break;
        }

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.Changed, result.Refusal);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ASandboxThatWslcListsAfterTheReviewIsRefusedAndNeverCompacted()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        h.Runner.RegisteredSessions.Add(sandbox.ToString("N"));

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.Registered, result.Refusal);
        Assert.Equal(5_000_000, result.BytesBefore);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ASessionThatPodWinHoldsAfterTheReviewIsRefusedAndNeverCompacted()
    {
        var h = new Harness();
        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);
        h.HoldsSession = true;

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionRefusal.SessionHeld, result.Refusal);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ARefusedReviewCanNeverBeCompacted()
    {
        var h = new Harness { HoldsSession = true };
        var review = await h.Service.ReviewAsync(DiskCompactionTarget.ForSession, default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.CompactAsync(review, null, default));
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task ACompactionThatIsOffAtTheCallIsRefusedEvenWithAReadyReview()
    {
        var ready = new Harness();
        var review = await ready.ReviewSandboxAsync();
        var off = new Harness(new DiskCompactionAvailability(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk));

        var result = await off.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionRefusal.NotQualified, result.Refusal);
        Assert.Empty(off.Compactor.Disks);
        Assert.Equal(0, off.Runner.Calls);
    }

    [Fact]
    public async Task CancelingEndsTheCompactionThroughTheTokenAndTheDiskIsReportedAsItIs()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        h.Compactor.Action = (_, _, token) =>
        {
            started.SetResult();
            var gone = new TaskCompletionSource<VirtualDiskCompactionResult>();
            token.Register(() => gone.SetResult(new(
                VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_000_000, 4_900_000, null)));
            return gone.Task;
        };

        var running = h.Service.CompactAsync(review, null, cancel.Token);
        await started.Task.Within();
        await cancel.CancelAsync();
        var result = await running.Within();

        Assert.Equal(DiskCompactionOutcome.Canceled, result.Outcome);
        Assert.Equal(5_000_000, result.BytesBefore);
        Assert.Equal(4_900_000, result.BytesAfter);
    }

    [Fact]
    public async Task ACancelBeforeTheCallNeverStartsIt()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        var result = await h.Service.CompactAsync(review, null, cancel.Token);

        Assert.Equal(DiskCompactionOutcome.Canceled, result.Outcome);
        Assert.Equal(5_000_000, result.BytesBefore);
        Assert.Equal(5_000_000, result.BytesAfter);
        Assert.Empty(h.Compactor.Disks);
    }

    [Fact]
    public async Task AFailureOfWindowsAndARefusalOfTheCallPassTheirCodeAndReason()
    {
        var failed = new Harness();
        var failedReview = await failed.ReviewSandboxAsync();
        failed.Compactor.Result = new(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, 5_000_000, 5_000_000,
            unchecked((int)0x80070570));
        var refused = new Harness();
        var refusedReview = await refused.ReviewSandboxAsync();
        refused.Compactor.Result = new(VirtualDiskCompactionOutcome.Refused, DiskCompactionRefusal.InUse, 5_000_000, 5_000_000, null);

        var failure = await failed.Service.CompactAsync(failedReview, null, default);
        var refusal = await refused.Service.CompactAsync(refusedReview, null, default);

        Assert.Equal(DiskCompactionOutcome.Failed, failure.Outcome);
        Assert.Equal(unchecked((int)0x80070570), failure.ErrorCode);
        Assert.Equal(DiskCompactionOutcome.Refused, refusal.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, refusal.Refusal);
    }

    [Fact]
    public async Task AnEndThatTheCompactorCouldNotTellIsPassedOnAsUnknownWithNoCodeAndNoFreedSpace()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        // The compactor gave sizes, as it must for any result, but they say nothing about how the compaction ended.
        h.Compactor.Result = new(VirtualDiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, 5_000_000, 3_000_000, null);

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.Unknown, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.None, result.Refusal);
        Assert.Null(result.ErrorCode);
        Assert.Equal(5_000_000, result.BytesBefore);
        Assert.Equal(5_000_000, result.BytesAfter);
        Assert.Equal(0, result.BytesFreed);
    }

    [Fact]
    public async Task OnlyOneCompactionRunsAtATimeAndTheOtherIsRefusedAsInUse()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        h.Compactor.Action = async (_, _, _) =>
        {
            started.SetResult();
            await release.Task;
            return new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, 5_000_000, 4_000_000, null);
        };

        var first = h.Service.CompactAsync(review, null, default);
        await started.Task.Within();
        var second = await h.Service.CompactAsync(review, null, default).Within();
        release.SetResult();
        var finished = await first.Within();

        Assert.Equal(DiskCompactionRefusal.InUse, second.Refusal);
        Assert.Equal(DiskCompactionOutcome.Freed, finished.Outcome);
        Assert.Single(h.Compactor.Disks);
    }

    [Fact]
    public async Task TheProgressThatWindowsReportsReachesTheCaller()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        h.Compactor.Action = (_, percent, _) =>
        {
            percent!.Report(10);
            percent.Report(60);
            percent.Report(100);
            return Task.FromResult(h.Compactor.Result);
        };
        List<int> seen = [];

        await h.Service.CompactAsync(review, new Immediate(seen), default);

        Assert.Equal([10, 60, 100], seen);
    }

    [Fact]
    public async Task ACheckThatThrowsIsAnUnreadableDiskAndNeverStartsTheCompactor()
    {
        var h = new Harness();
        var review = await h.ReviewSandboxAsync();
        h.Store.ReadException = new IOException("disk is gone");

        var result = await h.Service.CompactAsync(review, null, default);

        Assert.Equal(DiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.Unreadable, result.Refusal);
        Assert.Empty(h.Compactor.Disks);
    }

    private sealed class Immediate(List<int> seen) : IProgress<int>
    {
        public void Report(int value) => seen.Add(value);
    }

    private static RetainedSandboxStorageEntry EntryWithDisk(
        Func<RetainedSandboxStorageObject, RetainedSandboxStorageObject> change)
    {
        var entry = StorageEntries.Removable(sandbox, 5_000_000 + 4096, used);
        return entry with
        {
            Objects = [.. entry.Objects.Select(item => item.RelativePath == @"storage\storage.vhdx" ? change(item) : item)]
        };
    }
}
