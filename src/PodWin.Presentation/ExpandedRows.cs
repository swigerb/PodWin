namespace PodWin.Presentation;

/// <summary>Remembers which stacked rows are open. A row that leaves the list closes.</summary>
public sealed class ExpandedRows
{
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);

    public bool IsEmpty => keys.Count == 0;

    public bool Contains(string key) => keys.Contains(key);

    public void Set(string key, bool expanded)
    {
        if (expanded)
            keys.Add(key);
        else
            keys.Remove(key);
    }

    public void Keep(IEnumerable<string> present) => keys.IntersectWith(present);
}
