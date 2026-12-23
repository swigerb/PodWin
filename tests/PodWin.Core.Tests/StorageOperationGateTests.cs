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
}
