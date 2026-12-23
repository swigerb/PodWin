using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A dialog that fills a status line while it loads must wait for its content. The platform raises Opened first and Loaded
// on the next frame, and the wait does not depend on that.
public sealed class ContentLoadedGateTests
{
    private static readonly TimeSpan limit = TimeSpan.FromSeconds(2);

    // Opened first: the dialog asks, and the content loads afterwards.
    [Fact]
    public async Task AWaitThatStartsBeforeTheContentLoadsEndsWhenItLoads()
    {
        var gate = new ContentLoadedGate();

        var wait = gate.WaitAsync(CancellationToken.None);
        Assert.False(wait.IsCompleted);

        gate.Loaded();
        await wait.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(gate.IsLoaded);
    }

    // Loaded first: the content has loaded when the dialog asks.
    [Fact]
    public void AWaitThatStartsAfterTheContentLoadedEndsAtOnce()
    {
        var gate = new ContentLoadedGate();
        gate.Loaded();

        var wait = gate.WaitAsync(CancellationToken.None);

        Assert.True(wait.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ALoadedEventThatComesTwiceDoesNoHarm()
    {
        var gate = new ContentLoadedGate();
        var wait = gate.WaitAsync(CancellationToken.None);

        gate.Loaded();
        gate.Loaded();

        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(gate.WaitAsync(CancellationToken.None).IsCompletedSuccessfully);
    }

    // A content that never loads must not leave the dialog empty.
    [Fact]
    public async Task AContentThatNeverLoadsEndsTheWaitAfterTheLimit()
    {
        var clock = new TimerClock();
        var gate = new ContentLoadedGate(limit, clock);

        var wait = gate.WaitAsync(CancellationToken.None);
        clock.Advance(limit - TimeSpan.FromMilliseconds(1));
        Assert.False(wait.IsCompleted);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        await wait.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(gate.IsLoaded);
    }

    [Fact]
    public async Task ACanceledWaitThrowsInsteadOfLoadingTheDataOfAClosedDialog()
    {
        var gate = new ContentLoadedGate();
        using var closed = new CancellationTokenSource();

        var wait = gate.WaitAsync(closed.Token);
        await closed.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.WaitAsync(closed.Token));

        // The content loads after the dialog closed. Closing still wins.
        gate.Loaded();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.WaitAsync(closed.Token));
    }

    private sealed class TimerClock : TimeProvider
    {
        private readonly List<ManualTimer> timers = [];
        private DateTimeOffset now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, now + dueTime);
            timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan span)
        {
            now += span;
            foreach (var timer in timers.Where(timer => timer.IsDue(now)).ToArray())
                timer.Fire();
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset due) : ITimer
    {
        private bool fired;
        private bool disposed;

        public bool IsDue(DateTimeOffset now) => !fired && !disposed && due <= now;

        public void Fire()
        {
            fired = true;
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => !disposed;

        public void Dispose() => disposed = true;

        public ValueTask DisposeAsync()
        {
            disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
