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
    public void ChangedReferenceSequenceStillResetsTheListOnce()
    {
        var first = new object();
        var replacement = new object();
        var collection = new ResettableObservableCollection<object>();
        collection.ResetFrom([first]);
        var resetCount = 0;
        collection.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
                resetCount++;
        };

        collection.ResetFrom([replacement]);

        Assert.Equal(1, resetCount);
        Assert.Same(replacement, Assert.Single(collection));
    }
}
