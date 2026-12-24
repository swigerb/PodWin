using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StorageOperationGateTests
{
    [Fact]
    public void OnlyOneOperationHoldsTheGateAtATime()
    {
        var gate = new StorageOperationGate();

        var first = gate.TryEnter();
        var second = gate.TryEnter();

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.True(gate.IsBusy);

        first.Dispose();

        Assert.False(gate.IsBusy);
        Assert.NotNull(gate.TryEnter());
    }

    [Fact]
    public void EveryPageIsToldWhenTheGateIsEnteredAndWhenItIsLeft()
    {
        var gate = new StorageOperationGate();
        List<bool> seen = [];
        gate.Changed += (_, _) => seen.Add(gate.IsBusy);

        var hold = gate.TryEnter();
        Assert.Null(gate.TryEnter());
        hold!.Dispose();

        Assert.Equal([true, false], seen);
    }

    [Fact]
    public void ReleasingAHolderTwiceNeverFreesTheGateOfTheNextOne()
    {
        var gate = new StorageOperationGate();
        var first = gate.TryEnter()!;
        first.Dispose();
        var second = gate.TryEnter();

        first.Dispose();

        Assert.NotNull(second);
        Assert.True(gate.IsBusy);
        Assert.Null(gate.TryEnter());
    }

    [Fact]
    public async Task OnlyOneOfManyParallelCallersWinsTheGate()
    {
        var gate = new StorageOperationGate();
        var winners = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(() => gate.TryEnter())));

        Assert.Single(winners, holder => holder is not null);
    }

    [Fact]
    public void OnlyACompactionOfTheSessionDiskCountsAsCompactingTheSessionDisk()
    {
        var gate = new StorageOperationGate();
        Assert.False(gate.IsSessionDiskBeingCompacted);

        // A measurement, a removal and the compaction of a sandbox's disk hold the gate, and none of them has the session disk.
        using (gate.TryEnter())
        {
            Assert.True(gate.IsBusy);
            Assert.False(gate.IsSessionDiskBeingCompacted);
        }
        using (gate.TryEnter(StorageOperationKind.General))
            Assert.False(gate.IsSessionDiskBeingCompacted);

        var compaction = gate.TryEnter(StorageOperationKind.SessionDiskCompaction);
        Assert.True(gate.IsBusy);
        Assert.True(gate.IsSessionDiskBeingCompacted);
        // Nobody can take the gate meanwhile, so the kind can't be replaced by another operation.
        Assert.Null(gate.TryEnter());
        Assert.True(gate.IsSessionDiskBeingCompacted);

        compaction!.Dispose();

        Assert.False(gate.IsBusy);
        Assert.False(gate.IsSessionDiskBeingCompacted);
        // The next operation starts as an ordinary one: the kind never outlives its holder.
        using var next = gate.TryEnter();
        Assert.False(gate.IsSessionDiskBeingCompacted);
    }

    [Fact]
    public void EveryPageSeesTheKindAtTheMomentItIsToldThatTheGateChanged()
    {
        var gate = new StorageOperationGate();
        List<(bool Busy, bool Compacting)> seen = [];
        gate.Changed += (_, _) => seen.Add((gate.IsBusy, gate.IsSessionDiskBeingCompacted));

        var hold = gate.TryEnter(StorageOperationKind.SessionDiskCompaction);
        hold!.Dispose();
        hold.Dispose();
        gate.TryEnter(StorageOperationKind.General)!.Dispose();

        Assert.Equal([(true, true), (false, false), (true, false), (false, false)], seen);
    }

    [Fact]
    public void AnEndOfTheSessionDiskThatPodWinCouldNotTellKeepsItCountedAsCompactedUntilPodWinCloses()
    {
        var gate = new StorageOperationGate();
        var compaction = gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!;

        gate.MarkSessionDiskUnknown();
        compaction.Dispose();

        // The gate is free for the next measurement, removal or compaction, and none of them lifts the block.
        Assert.False(gate.IsBusy);
        Assert.True(gate.IsSessionDiskBeingCompacted);
        Assert.True(gate.IsSessionDiskUnknown);
        using (gate.TryEnter(StorageOperationKind.General))
            Assert.True(gate.IsSessionDiskBeingCompacted);
        gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();
        Assert.True(gate.IsSessionDiskBeingCompacted);
        Assert.True(gate.IsSessionDiskUnknown);
    }

    [Fact]
    public void AnOrdinaryCompactionNeverLeavesTheSessionDiskUnknown()
    {
        var gate = new StorageOperationGate();

        gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!.Dispose();

        Assert.False(gate.IsSessionDiskBeingCompacted);
        Assert.False(gate.IsSessionDiskUnknown);
    }

    [Fact]
    public void EveryPageIsToldOnceWhenTheSessionDiskBecomesUnknownAndNeverAgainForTheSameState()
    {
        var gate = new StorageOperationGate();
        List<(bool Busy, bool Compacting, bool Unknown)> seen = [];
        gate.Changed += (_, _) => seen.Add((gate.IsBusy, gate.IsSessionDiskBeingCompacted, gate.IsSessionDiskUnknown));
        var hold = gate.TryEnter(StorageOperationKind.SessionDiskCompaction)!;

        gate.MarkSessionDiskUnknown();
        gate.MarkSessionDiskUnknown();
        hold.Dispose();

        // The gate is still held while the page learns that the end is unknown, and the block stays after it is freed.
        Assert.Equal([(true, true, false), (true, true, true), (false, true, true)], seen);
    }
}
