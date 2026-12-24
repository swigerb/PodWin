using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed class RetainedSandboxBatchCheckTests
{
    private sealed class Harness
    {
        public StorageFakeStore Store { get; } = new();
        public StorageFakeManager Manager { get; } = new();
        public StorageFakeRunner Runner { get; } = new();
        public StorageFakePrerequisites Prerequisites { get; } = new();
        public RetainedSandboxStorageService Service { get; }

        public Harness() => Service = new(Store, Manager, new WslcClient(Runner), Prerequisites);
    }

    [Fact]
    public async Task EveryResultFollowsTheOrderOfTheIdsAndMatchesTheCheckOfOneSandbox()
    {
        var h = new Harness();
        var removable = StorageEntries.Id(1);
        var inUse = StorageEntries.Id(2);
        var link = StorageEntries.Id(3);
        var unreadable = StorageEntries.Id(4);
        var missing = StorageEntries.Id(5);
        var live = StorageEntries.Id(6);
        var registered = StorageEntries.Id(7);
        var partial = StorageEntries.Id(8);
        h.Store.Entries =
        [
            StorageEntries.Removable(removable), StorageEntries.Other(inUse, RetainedSandboxStorageState.InUse),
            StorageEntries.Other(link, RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link),
            StorageEntries.Other(unreadable, RetainedSandboxStorageState.Unreadable, errorCode: unchecked((int)0x80070005)),
            StorageEntries.Removable(live), StorageEntries.Removable(registered),
            StorageEntries.Removable(partial, partial: true)
        ];
        h.Manager.Live.Add(live);
        h.Runner.RegisteredSessions.Add(registered.ToString("N"));
        Guid[] ids = [removable, inUse, link, unreadable, missing, live, registered, partial];

        var batch = await h.Service.CheckRemovalsAsync(ids, default);

        Assert.Equal(
            [RetainedSandboxRemovalRefusal.None, RetainedSandboxRemovalRefusal.InUse,
                RetainedSandboxRemovalRefusal.Unverifiable, RetainedSandboxRemovalRefusal.Unreadable,
                RetainedSandboxRemovalRefusal.NotFound, RetainedSandboxRemovalRefusal.Live,
                RetainedSandboxRemovalRefusal.Registered, RetainedSandboxRemovalRefusal.None],
            batch.Select(check => check.Refusal));
        for (var index = 0; index < ids.Length; index++)
        {
            var single = await h.Service.CheckRemovalAsync(ids[index], default);
            Assert.Equal(single.Refusal, batch[index].Refusal);
            Assert.Equal(single.ErrorCode, batch[index].ErrorCode);
            Assert.Equal(single.Entry?.SandboxId, batch[index].Entry?.SandboxId);
        }
        Assert.Equal(unchecked((int)0x80070005), batch[3].ErrorCode);
        Assert.Null(batch[4].Entry);
        Assert.Null(batch[5].Entry);
        Assert.NotNull(batch[6].Entry);
    }

    [Fact]
    public async Task OneQuestionToWslcAnswersForEverySandboxThatPassedTheOtherChecks()
    {
        var h = new Harness();
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1)), StorageEntries.Removable(StorageEntries.Id(2)),
            StorageEntries.Removable(StorageEntries.Id(3)), StorageEntries.Other(StorageEntries.Id(4), RetainedSandboxStorageState.InUse)];

        var checks = await h.Service.CheckRemovalsAsync(
            [StorageEntries.Id(1), StorageEntries.Id(2), StorageEntries.Id(3), StorageEntries.Id(4)], default);

        Assert.Equal(1, h.Runner.Calls);
        Assert.Equal(3, checks.Count(check => check.Refusal == RetainedSandboxRemovalRefusal.None));
        Assert.Equal(1, h.Manager.ListCalls);
    }

    [Fact]
    public async Task NoQuestionIsAskedWhenNothingPassedTheOtherChecks()
    {
        var h = new Harness();
        h.Store.Entries = [StorageEntries.Other(StorageEntries.Id(1), RetainedSandboxStorageState.InUse)];

        var checks = await h.Service.CheckRemovalsAsync([StorageEntries.Id(1), StorageEntries.Id(2)], default);

        Assert.Equal(0, h.Runner.Calls);
        Assert.Equal([RetainedSandboxRemovalRefusal.InUse, RetainedSandboxRemovalRefusal.NotFound],
            checks.Select(check => check.Refusal));
    }

    [Fact]
    public async Task EveryCallAsksWslcAgainAndNeverReusesEarlierAnswers()
    {
        var h = new Harness();
        var id = StorageEntries.Id(1);
        h.Store.Entries = [StorageEntries.Removable(id)];

        var first = await h.Service.CheckRemovalsAsync([id], default);
        h.Runner.RegisteredSessions.Add(id.ToString("N"));
        var second = await h.Service.CheckRemovalsAsync([id], default);

        Assert.Equal(RetainedSandboxRemovalRefusal.None, first[0].Refusal);
        Assert.Equal(RetainedSandboxRemovalRefusal.Registered, second[0].Refusal);
        Assert.Equal(2, h.Runner.Calls);
    }

    [Fact]
    public async Task AFailedQuestionRefusesOnlyTheSandboxesThatWerePendingAnAnswer()
    {
        var h = new Harness();
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1)),
            StorageEntries.Other(StorageEntries.Id(2), RetainedSandboxStorageState.InUse)];
        h.Runner.Failure = new IOException("wslc is gone");

        var checks = await h.Service.CheckRemovalsAsync([StorageEntries.Id(1), StorageEntries.Id(2)], default);

        Assert.Equal(RetainedSandboxRemovalRefusal.RegistrationUnknown, checks[0].Refusal);
        Assert.NotNull(checks[0].Entry);
        Assert.Equal(RetainedSandboxRemovalRefusal.InUse, checks[1].Refusal);
    }

    [Fact]
    public async Task MissingPrerequisitesMeanTheRegistrationIsUnknown()
    {
        var h = new Harness();
        h.Prerequisites.Ready = false;
        h.Store.Entries = [StorageEntries.Removable(StorageEntries.Id(1))];

        var checks = await h.Service.CheckRemovalsAsync([StorageEntries.Id(1)], default);

        Assert.Equal(RetainedSandboxRemovalRefusal.RegistrationUnknown, checks[0].Refusal);
        Assert.Equal(unchecked((int)0x80070002), checks[0].ErrorCode);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task TheSameNameListedTwiceMeansTheRegistrationIsNotKnown()
    {
        var h = new Harness();
        var id = StorageEntries.Id(1);
        h.Store.Entries = [StorageEntries.Removable(id)];
        h.Runner.RegisteredSessions.Add(id.ToString("N"));
        h.Runner.Duplicates.Add(id.ToString("N").ToUpperInvariant());

        var checks = await h.Service.CheckRemovalsAsync([id], default);
        var single = await h.Service.CheckRemovalAsync(id, default);

        Assert.Equal(RetainedSandboxRemovalRefusal.RegistrationUnknown, checks[0].Refusal);
        Assert.Equal(single.Refusal, checks[0].Refusal);
    }

    [Fact]
    public async Task UnavailableStorageRefusesEverySandboxWithoutReadingAnything()
    {
        var h = new Harness();
        h.Store.IsAvailable = false;

        var checks = await h.Service.CheckRemovalsAsync([StorageEntries.Id(1), StorageEntries.Id(2)], default);

        Assert.All(checks, check => Assert.Equal(RetainedSandboxRemovalRefusal.StorageUnavailable, check.Refusal));
        Assert.Equal(0, h.Store.ReadCalls);
        Assert.Equal(0, h.Manager.ListCalls);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task AFailedReadTurnsIntoUnreadableAndCancellationIsNotSwallowed()
    {
        var h = new Harness();
        h.Store.ReadException = new IOException("disk", unchecked((int)0x80070020));

        var checks = await h.Service.CheckRemovalsAsync([StorageEntries.Id(1), StorageEntries.Id(2)], default);

        Assert.All(checks, check =>
        {
            Assert.Equal(RetainedSandboxRemovalRefusal.Unreadable, check.Refusal);
            Assert.Equal(unchecked((int)0x80070020), check.ErrorCode);
        });

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Service.CheckRemovalsAsync([StorageEntries.Id(1)], canceled.Token));
    }

    [Fact]
    public async Task ASandboxThatIsLiveIsRefusedWithoutReadingItsFolder()
    {
        var h = new Harness();
        var id = StorageEntries.Id(1);
        h.Store.Entries = [StorageEntries.Removable(id)];
        h.Manager.Live.Add(id);

        var checks = await h.Service.CheckRemovalsAsync([id], default);

        Assert.Equal(RetainedSandboxRemovalRefusal.Live, checks[0].Refusal);
        Assert.Equal(0, h.Store.ReadCalls);
        Assert.Equal(0, h.Runner.Calls);
    }

    [Fact]
    public async Task AnEmptyListChecksNothing()
    {
        var h = new Harness();

        var checks = await h.Service.CheckRemovalsAsync([], default);

        Assert.Empty(checks);
        Assert.Equal(0, h.Runner.Calls);
    }
}
