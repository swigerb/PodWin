using System.Collections.Specialized;
using PodWin.App;

namespace PodWin.Core.Tests;

public sealed class ResettableObservableCollectionTests
{
    [Fact]
    public void UnchangedReferenceSequenceDoesNotResetTheList()
    {
        var first = new object();
        var second = new object();
        var collection = new ResettableObservableCollection<object>();
        collection.ResetFrom([first, second]);
        var resetCount = 0;
        collection.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
                resetCount++;
        };

        collection.ResetFrom([first, second]);

        Assert.Equal(0, resetCount);
        Assert.Same(first, collection[0]);
        Assert.Same(second, collection[1]);
    }

    [Fact]
    public void ChangedSequenceLengthStillResetsTheListOnce()
    {
        var first = new object();
        var collection = new ResettableObservableCollection<object>();
        collection.ResetFrom([first]);
        var resetCount = 0;
        collection.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
                resetCount++;
        };

        collection.ResetFrom([]);

        Assert.Equal(1, resetCount);
        Assert.Empty(collection);
    }

    [Fact]
    public void IdenticalThousandRowSnapshotRaisesNoCollectionChanges()
    {
        var rows = Enumerable.Range(0, 1000).Select(index => new object()).ToArray();
        var collection = new ResettableObservableCollection<object>();
        collection.ResetFrom(rows);
        var changes = 0;
        collection.CollectionChanged += (_, _) => changes++;

        collection.ResetFrom(rows.ToArray());

        Assert.Equal(0, changes);
        Assert.All(rows.Select((row, index) => (row, index)),
            pair => Assert.Same(pair.row, collection[pair.index]));
    }

    [Fact]
    public void SingleChangedRowIsReplacedWithoutMovingOtherRows()
    {
        var rows = Enumerable.Range(0, 1000).Select(index => new object()).ToArray();
        var collection = new ResettableObservableCollection<object>();
        collection.ResetFrom(rows);
        var replacement = new object();
        var update = rows.ToArray();
        update[500] = replacement;
        NotifyCollectionChangedEventArgs? change = null;
        collection.CollectionChanged += (_, args) => change = args;

        collection.ResetFrom(update);

        Assert.NotNull(change);
        Assert.Equal(NotifyCollectionChangedAction.Replace, change.Action);
        Assert.Equal(500, change.NewStartingIndex);
        Assert.Same(replacement, collection[500]);
        Assert.All(rows.Select((row, index) => (row, index)).Where(pair => pair.index != 500),
            pair => Assert.Same(pair.row, collection[pair.index]));
    }
}
