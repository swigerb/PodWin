using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace PodWin.App;

internal sealed class ResettableObservableCollection<T> : ObservableCollection<T>
{
    public void ResetFrom(IReadOnlyList<T> items)
    {
        if (Count == items.Count)
        {
            var unchanged = true;
            for (var index = 0; index < Count; index++)
                if (!ReferenceEquals(Items[index], items[index]))
                {
                    unchanged = false;
                    break;
                }

            if (unchanged)
                return;
        }

        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
            Items.Add(item);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(
            NotifyCollectionChangedAction.Reset));
    }
}
