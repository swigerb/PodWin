namespace PodWin.Core.Tests;

public sealed class StorageInsightsServiceTests
{
    private static readonly DateTimeOffset now = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public StorageFakeMeter Meter { get; } = new();
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageInsightsService Service { get; }

        public Harness()
        {
            var sandboxes = new RetainedSandboxStorageService(
                Store, Manager, new WslcClient(Runner), new StorageFakePrerequisites());
            Service = new(Meter, sandboxes, new FixedClock(now));
        }
    }

    private sealed class FixedClock(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }

    [Fact]
    public async Task MeasuresTheSessionAndEveryRetainedSandboxInOneSnapshotWithATotal()
    {
        var h = new Harness();
        h.Meter.Item = StorageFakeMeter.Measured(10_000_000_000, maximum: 1_099_511_627_776);
        var first = StorageEntries.Id(1);
        var second = StorageEntries.Id(2);
        h.Store.Entries = [StorageEntries.Removable(first, 3_000), StorageEntries.Removable(second, 5_000, partial: true)];

        var snapshot = await h.Service.MeasureAsync(default);

        Assert.Equal(now, snapshot.MeasuredAt);
        Assert.Equal(10_000_000_000, snapshot.Session.AllocatedBytes);
        Assert.Equal(1_099_511_627_776, snapshot.Session.MaximumBytes);
        Assert.Equal([first, second], snapshot.Sandboxes.Select(item => item.SandboxId!.Value).OrderBy(id => id));
        Assert.All(snapshot.Sandboxes, item => Assert.Equal(StorageItemKind.Sandbox, item.Kind));
        Assert.Equal(10_000_008_000, snapshot.MeasuredBytes);
        Assert.Equal(0, snapshot.UnmeasuredCount);
        Assert.True(snapshot.Sandboxes.Single(item => item.SandboxId == second).IsPartial);
        Assert.False(snapshot.Sandboxes.Single(item => item.SandboxId == first).IsPartial);
        Assert.Equal(StorageItemKind.Session, snapshot.Items.First().Kind);
        Assert.Equal(3, snapshot.Items.Count());
    }

    [Fact]
    public async Task AnItemThatCannotBeReadKeepsItsReasonAndAddsNothingToTheTotal()
    {
        var h = new Harness();
        h.Meter.Item = StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.Unreadable,
            errorCode: unchecked((int)0x80070005));
        h.Store.Entries =
        [
            StorageEntries.Removable(StorageEntries.Id(1), 4_096),
            StorageEntries.Other(StorageEntries.Id(2), RetainedSandboxStorageState.InUse),
            StorageEntries.Other(StorageEntries.Id(3), RetainedSandboxStorageState.Unverifiable,
                RetainedSandboxStorageIssue.Link),
            StorageEntries.Other(StorageEntries.Id(4), RetainedSandboxStorageState.Unreadable,
                errorCode: unchecked((int)0x80070003))
        ];

        var snapshot = await h.Service.MeasureAsync(default);

        Assert.Equal(StorageItemState.Unreadable, snapshot.Session.State);
        Assert.Equal(unchecked((int)0x80070005), snapshot.Session.ErrorCode);
        Assert.Null(snapshot.Session.AllocatedBytes);
        var states = snapshot.Sandboxes.ToDictionary(item => item.SandboxId!.Value, item => item);
        Assert.Equal(4_096, states[StorageEntries.Id(1)].AllocatedBytes);
        Assert.Equal(StorageItemState.InUse, states[StorageEntries.Id(2)].State);
        Assert.Equal(StorageItemState.Unverifiable, states[StorageEntries.Id(3)].State);
        Assert.Equal(RetainedSandboxStorageIssue.Link, states[StorageEntries.Id(3)].Issue);
        Assert.Equal(unchecked((int)0x80070003), states[StorageEntries.Id(4)].ErrorCode);
        Assert.All(Enumerable.Range(2, 3), number => Assert.Null(states[StorageEntries.Id(number)].AllocatedBytes));
        Assert.Equal(4_096, snapshot.MeasuredBytes);
        Assert.Equal(4, snapshot.UnmeasuredCount);
    }

    [Fact]
    public async Task AMissingSessionFolderIsNothingStoredAndNotAnUnmeasuredItem()
    {
        var h = new Harness();
        h.Meter.Item = StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.NotPresent);

        var snapshot = await h.Service.MeasureAsync(default);

        Assert.Equal(StorageItemState.NotPresent, snapshot.Session.State);
        Assert.Equal(0, snapshot.UnmeasuredCount);
        Assert.Equal(0, snapshot.MeasuredBytes);
    }

    [Fact]
    public async Task ReadingSizesReadsOnlyFilesAndStartsNothing()
    {
        var h = new Harness();
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1))];
        h.Runner.RegisteredSessions.Add("a-session");

        await h.Service.MeasureAsync(default);

        // No discovery, no WSLc command, no lock on any folder: the sizes come from reads of file information only.
        Assert.Equal(0, h.Runner.Calls);
        Assert.Equal(0, h.Store.AcquireCalls);
        Assert.Equal(1, h.Meter.Calls);
        Assert.Equal(1, h.Manager.ListCalls);
        Assert.Equal(1, h.Store.ReadCalls);
    }

    [Fact]
    public async Task ARunningSandboxIsNotCountedAsRetained()
    {
        var h = new Harness();
        var live = StorageEntries.Id(7);
        h.Manager.Live.Add(live);
        h.Store.Entries = [StorageEntries.Removable(live, 9_000), StorageEntries.Removable(StorageEntries.Id(8), 1_000)];

        var snapshot = await h.Service.MeasureAsync(default);

        Assert.Equal([StorageEntries.Id(8)], snapshot.Sandboxes.Select(item => item.SandboxId!.Value));
        Assert.Equal(1_000_000 + 1_000, snapshot.MeasuredBytes);
    }

    [Fact]
    public async Task UnavailableSandboxStorageIsSaidAndNothingIsRead()
    {
        var h = new Harness();
        h.Store.IsAvailable = false;

        var snapshot = await h.Service.MeasureAsync(default);

        Assert.False(snapshot.SandboxStorageAvailable);
        Assert.Empty(snapshot.Sandboxes);
        Assert.Equal(0, h.Store.ReadCalls);
        Assert.Equal(1_000_000, snapshot.MeasuredBytes);
    }

    [Fact]
    public async Task AFailedReadOfTheSandboxFolderFailsTheWholeMeasurementInsteadOfShowingNone()
    {
        var h = new Harness();
        h.Store.ReadException = new IOException("synthetic");

        await Assert.ThrowsAsync<IOException>(() => h.Service.MeasureAsync(default));
    }

    [Fact]
    public async Task ACanceledMeasurementThrowsAndReadsNothingFurther()
    {
        var h = new Harness();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Service.MeasureAsync(canceled.Token));

        Assert.Equal(0, h.Meter.Calls);
        Assert.Equal(0, h.Store.ReadCalls);

        using var late = new CancellationTokenSource();
        h.Meter.Action = token =>
        {
            late.Cancel();
            return StorageFakeMeter.Measured(5);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Service.MeasureAsync(late.Token));
        Assert.Equal(0, h.Store.ReadCalls);
    }

    [Fact]
    public void ARemovableAndAPartiallyRemovedEntryDescribeTheirSizeAndLastUse()
    {
        var id = StorageEntries.Id(5);
        var removable = StorageEntries.Removable(id, 12_288, new DateTimeOffset(2026, 11, 22, 0, 0, 0, TimeSpan.Zero));

        var item = StorageInsightsService.Describe(removable);

        Assert.Equal(12_288, item.AllocatedBytes);
        Assert.Equal(removable.LastUsed, item.LastUsed);
        Assert.Equal(id, item.SandboxId);
        Assert.True(item.HasSize);
        Assert.False(StorageInsightsService.Describe(StorageEntries.Other(id, RetainedSandboxStorageState.InUse)).HasSize);
        Assert.False(item.IsPartial);
        Assert.True(StorageInsightsService.Describe(StorageEntries.Removable(id, partial: true)).IsPartial);
    }

    [Fact]
    public void ASnapshotWithNoSandboxListStillHoldsTheSession()
    {
        var snapshot = new StorageSnapshot(now, StorageFakeMeter.Measured(42), default);

        Assert.Equal([StorageItemKind.Session], snapshot.Items.Select(item => item.Kind));
        Assert.Equal(42, snapshot.MeasuredBytes);
        Assert.True(snapshot.Sandboxes.IsDefault);
    }
}
