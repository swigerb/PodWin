using Serilog.Core;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>
/// The newest events of this PodWin process, in memory, for the diagnostics view (#358). When it is full, the oldest event
/// makes room for the new one.
/// </summary>
public sealed class RecentLogEvents : ILogEventSink
{
    public const int DefaultCapacity = 2000;
    private readonly Lock gate = new();
    private readonly LogEvent[] ring;
    private int next;
    private int count;

    public RecentLogEvents(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ring = new LogEvent[capacity];
    }

    /// <summary>Raised on the thread that logged, after the event is stored. A view must move to its own thread.</summary>
    public event Action<LogEvent>? Added;

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        lock (gate)
        {
            ring[next] = logEvent;
            next = (next + 1) % ring.Length;
            count = Math.Min(count + 1, ring.Length);
        }

        // Outside the lock, so a view that reads the snapshot from here can't block a thread that logs.
        Added?.Invoke(logEvent);
    }

    /// <summary>The stored events, oldest first.</summary>
    public IReadOnlyList<LogEvent> Snapshot()
    {
        lock (gate)
        {
            var snapshot = new LogEvent[count];
            var first = (next - count + ring.Length) % ring.Length;
            for (var index = 0; index < count; index++)
                snapshot[index] = ring[(first + index) % ring.Length];
            return snapshot;
        }
    }

    /// <summary>Empties the memory. The files stay as they are.</summary>
    public void Clear()
    {
        lock (gate)
        {
            Array.Clear(ring);
            next = 0;
            count = 0;
        }
    }
}
