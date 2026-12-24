namespace PodWin.Core.RegistryLookup;

/// <summary>
/// A short, bounded cache in memory only: 5 minutes, at most 64 entries. A failure is never cached, because a value is
/// added only after its action succeeded. Time comes from the <see cref="TimeProvider"/>.
/// </summary>
internal sealed class RegistryCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public const int Capacity = 64;

    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    public async Task<T> GetOrAddAsync<T>(string key, Func<Task<T>> create) where T : class
    {
        if (TryGet(key) is T hit)
            return hit;
        var value = await create().ConfigureAwait(false);
        Add(key, value);
        return value;
    }

    private object? TryGet(string key)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(key, out var entry))
                return null;
            if (entry.Expires > time.GetUtcNow())
                return entry.Value;
            entries.Remove(key);
            return null;
        }
    }

    private void Add(string key, object value)
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            if (!entries.ContainsKey(key) && entries.Count >= Capacity)
            {
                foreach (var expired in entries.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
                    entries.Remove(expired);
                if (entries.Count >= Capacity)
                    entries.Remove(entries.MinBy(pair => pair.Value.Expires).Key);
            }
            entries[key] = new Entry(now + Lifetime, value);
        }
    }

    private readonly record struct Entry(DateTimeOffset Expires, object Value);
}
