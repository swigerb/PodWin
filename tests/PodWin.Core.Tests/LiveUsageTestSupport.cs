using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// A clock that moves only when the test says so. A timer fires when the clock passes it. A waiter ends when the number
/// of pending timers is what it waits for, so a test learns that a loop is asleep again without sleeping itself.
/// </summary>
internal sealed class LiveClock(DateTimeOffset start) : TimeProvider
{
    private readonly object sync = new();
    private readonly List<LiveTimer> timers = [];
    private DateTimeOffset now = start;
    private TaskCompletionSource changed = NewSignal();

    public override DateTimeOffset GetUtcNow()
    {
        lock (sync)
            return now;
    }

    public int PendingTimers
    {
        get
        {
            lock (sync)
                return timers.Count;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new LiveTimer(this, callback, state);
        lock (sync)
        {
            timer.Due = dueTime == Timeout.InfiniteTimeSpan ? null : now + dueTime;
            if (timer.Due is not null)
                timers.Add(timer);
            Signal();
        }
        return timer;
    }

    /// <summary>Moves the clock and fires each timer in the order of its due time, at that time.</summary>
    public void Advance(TimeSpan amount)
    {
        DateTimeOffset target;
        lock (sync)
            target = now + amount;
        while (true)
        {
            LiveTimer? next;
            lock (sync)
            {
                next = timers.Where(timer => timer.Due <= target).OrderBy(timer => timer.Due).FirstOrDefault();
                if (next is null)
                {
                    now = target;
                    Signal();
                    return;
                }
                if (next.Due > now)
                    now = next.Due!.Value;
                timers.Remove(next);
                Signal();
            }
            next.Fire();
        }
    }

    /// <summary>Ends when exactly this many timers are pending. A wait that cannot end fails after ten seconds.</summary>
    public async Task WhenPendingAsync(int count)
    {
        while (true)
        {
            Task wait;
            lock (sync)
            {
                if (timers.Count == count)
                    return;
                wait = changed.Task;
            }
            await wait.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    internal void Forget(LiveTimer timer)
    {
        lock (sync)
        {
            if (timers.Remove(timer))
                Signal();
        }
    }

    private void Signal()
    {
        var previous = changed;
        changed = NewSignal();
        previous.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal sealed class LiveTimer(LiveClock owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due { get; set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => owner.Forget(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// The read of a live run, under the test's control. Each call is counted and tracked while it is in flight. A manual
/// read stays in flight until the test completes it, and ends when its token is canceled. A hung read ignores the
/// token, as a stuck child process would. A scripted read ends at once with the next outcome, and the last repeats.
/// </summary>
internal sealed class ScriptedReads
{
    private readonly object sync = new();
    private readonly List<Call> calls = [];
    private readonly Queue<LiveReadOutcome>? script;
    private readonly LiveReadOutcome repeat;
    private TaskCompletionSource startedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int inFlight;
    private int maxInFlight;

    private ScriptedReads(LiveReadOutcome[]? outcomes)
    {
        if (outcomes is null)
            return;
        script = new(outcomes);
        repeat = outcomes[^1];
    }

    public static ScriptedReads Manual() => new(null);

    public static ScriptedReads Sequence(params LiveReadOutcome[] outcomes) => new(outcomes);

    public int Started
    {
        get
        {
            lock (sync)
                return calls.Count;
        }
    }

    public int MaxInFlight
    {
        get
        {
            lock (sync)
                return maxInFlight;
        }
    }

    public bool HungRead { get; set; }

    public CancellationToken TokenOf(int callNumber)
    {
        lock (sync)
            return calls[callNumber - 1].Token;
    }

    public async Task<LiveReadOutcome> ReadAsync(CancellationToken token)
    {
        Call call;
        LiveReadOutcome? outcome = null;
        lock (sync)
        {
            call = new Call(token);
            calls.Add(call);
            inFlight++;
            maxInFlight = Math.Max(maxInFlight, inFlight);
            if (script is not null)
                outcome = script.Count > 0 ? script.Dequeue() : repeat;
            var previous = startedSignal;
            startedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.TrySetResult();
        }
        try
        {
            if (outcome is { } scripted)
                return scripted;
            return HungRead
                ? await call.Result.Task
                : await call.Result.Task.WaitAsync(token);
        }
        finally
        {
            lock (sync)
                inFlight--;
        }
    }

    public void Complete(int callNumber, LiveReadOutcome outcome)
    {
        Call call;
        lock (sync)
            call = calls[callNumber - 1];
        call.Result.TrySetResult(outcome);
    }

    /// <summary>Ends when at least this many calls have started.</summary>
    public async Task StartedAsync(int count)
    {
        while (true)
        {
            Task wait;
            lock (sync)
            {
                if (calls.Count >= count)
                    return;
                wait = startedSignal.Task;
            }
            await wait.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class Call(CancellationToken token)
    {
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource<LiveReadOutcome> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
