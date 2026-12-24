namespace PodWin.Presentation;

/// <summary>What one live turn did. A skipped turn found PodWin busy with another operation and read nothing.</summary>
public enum LiveReadOutcome
{
    Succeeded,
    Failed,
    Skipped
}

/// <summary>Why live usage ended. Each reason is named to the person in the status line.</summary>
public enum LiveStopReason
{
    Person,
    DialogClosed,
    WindowMinimized,
    SessionChanged,
    Inactive,
    ReadingFailed
}

/// <summary>What a stop does with a reading that is still in flight.</summary>
public enum ReadingCancellation
{
    /// <summary>
    /// Nothing. The reading ends by itself and its values are dropped. Canceling an admitted reading makes Core forget
    /// that the session runs, so an ordinary stop never does it.
    /// </summary>
    Never,

    /// <summary>
    /// PodWin is closing and the person has not said yet that the session may go. The reading gets
    /// <see cref="LiveStatsSession.ReadingGrace"/> to end by itself, which a normal reading does, and is canceled if it has
    /// not: a reading that hangs would hold up the close. A close that does not go on takes the grace back, see
    /// <see cref="LiveStatsSession.KeepReading"/>.
    /// </summary>
    AfterGrace,

    /// <summary>At once. Nothing is left to protect: the session no longer runs, or the person confirmed the close.</summary>
    Now
}

public enum LiveRunState
{
    Running,
    Paused,
    Stopped
}

public sealed record LiveStatsTransition(LiveRunState State, LiveStopReason? StopReason);

/// <summary>
/// Repeats one read for live resource usage. It is the only timer of the feature. The next read starts one interval
/// after the previous one ended, so readings never overlap and a slow one delays the next. A turn that finds PodWin
/// busy is skipped, which is neither a success nor a failure. A failed reading ends the run: Core no longer confirms
/// that the session runs after a failed reading, so another one could not get in. A run also stops when the person
/// says so, the dialog closes, the window is minimized, the session changes, or ten minutes pass without input.
/// </summary>
/// <remarks>
/// The loop keeps the synchronization context it starts on, so a run started on the UI thread reports there.
/// Time comes only from the <see cref="TimeProvider"/>, so tests move it by hand.
/// </remarks>
public sealed class LiveStatsSession : IAsyncDisposable
{
    public static readonly TimeSpan InactivityLimit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a reading gets to end by itself when PodWin is closing and the person has not decided yet. A normal
    /// reading takes a second or two, so only one that hangs is canceled.
    /// </summary>
    public static readonly TimeSpan ReadingGrace = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan minimumWait = TimeSpan.FromMilliseconds(1);
    private readonly TimeProvider time;
    private readonly TimeSpan interval;
    private readonly Func<CancellationToken, Task<LiveReadOutcome>> read;
    private readonly Func<LiveStopReason?>? externalStop;
    private readonly Lock gate = new();
    private readonly CancellationTokenSource stopSource = new();
    private readonly CancellationTokenSource readSource = new();
    private CancellationTokenSource? currentWake;
    private ITimer? graceTimer;
    private bool reading;
    private Task? loop;
    private LiveRunState state = LiveRunState.Stopped;
    private LiveStopReason? stopReason;
    private DateTimeOffset nextReadAt;
    private long lastInputTicks;
    private int skipped;
    private int completed;

    /// <param name="read">
    /// One reading. It reports its outcome, and an exception it throws is a failed reading. Its token is canceled only
    /// when the session is disposed or a stop asks for it: an ordinary stop lets a reading in flight finish and drops
    /// what it read.
    /// </param>
    /// <param name="externalStop">Asked before every turn: a reason to stop now, such as a changed session.</param>
    public LiveStatsSession(
        TimeProvider timeProvider, TimeSpan interval,
        Func<CancellationToken, Task<LiveReadOutcome>> read, Func<LiveStopReason?>? externalStop = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        time = timeProvider;
        this.interval = interval;
        this.read = read;
        this.externalStop = externalStop;
    }

    /// <summary>Raised when the run starts, pauses, resumes or stops, never for a reading.</summary>
    public event Action<LiveStatsTransition>? Transitioned;

    public LiveRunState State
    {
        get { lock (gate) return state; }
    }

    public LiveStopReason? StopReason
    {
        get { lock (gate) return stopReason; }
    }

    public int SkippedTurns
    {
        get { lock (gate) return skipped; }
    }

    public int SucceededReads
    {
        get { lock (gate) return completed; }
    }

    /// <summary>Begins the run. The first reading comes at once; the person has just confirmed it.</summary>
    public void Start()
    {
        lock (gate)
        {
            if (loop is not null)
                throw new InvalidOperationException("Live usage was already started.");
            var now = time.GetUtcNow();
            Volatile.Write(ref lastInputTicks, now.UtcTicks);
            nextReadAt = now;
            state = LiveRunState.Running;
        }
        Raise();
        loop = RunAsync();
    }

    /// <summary>Records that the person used PodWin. Ten minutes without it stop the run.</summary>
    public void NoteInput() => Volatile.Write(ref lastInputTicks, time.GetUtcNow().UtcTicks);

    public void Pause()
    {
        lock (gate)
        {
            if (state != LiveRunState.Running)
                return;
            state = LiveRunState.Paused;
            currentWake?.Cancel();
        }
        Raise();
    }

    /// <summary>Resumes after a pause. The next reading comes at once.</summary>
    public void Resume()
    {
        lock (gate)
        {
            if (state != LiveRunState.Paused)
                return;
            state = LiveRunState.Running;
            nextReadAt = time.GetUtcNow();
            currentWake?.Cancel();
        }
        Raise();
    }

    /// <summary>
    /// Ends the run. The first reason wins. A reading in flight is not canceled unless the caller says so: it ends by
    /// itself and its result is dropped. Canceling an admitted reading makes Core forget that the session is running,
    /// so an ordinary stop would leave the session unknown. When PodWin closes or the session no longer runs, that
    /// proof matters less, and waiting for a reading that may hang would only hold up the person.
    /// </summary>
    /// <param name="cancelReading">
    /// What to do with the reading in flight. It can be asked for on a run that has already ended, because a reading can
    /// outlive its run. <see cref="ReadingCancellation.AfterGrace"/> starts the grace once: a second request does not
    /// give the reading more time, unless <see cref="KeepReading"/> took the grace back in between.
    /// </param>
    public void Stop(LiveStopReason reason, ReadingCancellation cancelReading = ReadingCancellation.Never)
    {
        Finish(reason);
        Cancel(stopSource);
        switch (cancelReading)
        {
            case ReadingCancellation.Now:
                Cancel(readSource);
                break;
            case ReadingCancellation.AfterGrace:
                CancelReadingAfterGrace();
                break;
        }
    }

    public async Task StopAsync(LiveStopReason reason)
    {
        Stop(reason);
        if (loop is { } running)
            await running.ConfigureAwait(false);
    }

    /// <summary>
    /// The close that gave a reading its grace did not go on: the person declined, so PodWin stays. The reading is no
    /// longer on that clock and ends by itself, however long it takes, and Core keeps the proof that the session runs. A
    /// close that is asked again starts a new grace.
    /// </summary>
    public void KeepReading()
    {
        ITimer? timer;
        lock (gate)
        {
            timer = graceTimer;
            graceTimer = null;
        }
        timer?.Dispose();
    }

    /// <summary>Tearing the session down also cancels a reading in flight.</summary>
    public async ValueTask DisposeAsync()
    {
        Stop(LiveStopReason.DialogClosed, ReadingCancellation.Now);
        if (loop is { } running)
            await running.ConfigureAwait(false);
        stopSource.Dispose();
        readSource.Dispose();
    }

    private async Task RunAsync()
    {
        var token = stopSource.Token;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (externalStop?.Invoke() is { } requested)
                {
                    Finish(requested);
                    return;
                }

                var now = time.GetUtcNow();
                var idleAt = new DateTimeOffset(Volatile.Read(ref lastInputTicks), TimeSpan.Zero) + InactivityLimit;
                if (now >= idleAt)
                {
                    Finish(LiveStopReason.Inactive);
                    return;
                }

                // The wake source is registered together with the state it belongs to, so a pause or resume
                // that arrives after this point always ends the wait instead of being missed.
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(token);
                bool running;
                DateTimeOffset readAt;
                lock (gate)
                {
                    if (state == LiveRunState.Stopped)
                        return;
                    running = state == LiveRunState.Running;
                    readAt = nextReadAt;
                    currentWake = wake;
                }
                try
                {
                    if (running && now >= readAt)
                    {
                        await TakeTurnAsync();
                    }
                    else
                    {
                        // Never a wait shorter than a millisecond, so a rounding error cannot make a busy loop.
                        var wait = (running && readAt < idleAt ? readAt : idleAt) - now;
                        await Task.Delay(wait > minimumWait ? wait : minimumWait, time, wake.Token);
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                }
                finally
                {
                    lock (gate)
                        currentWake = null;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private async Task TakeTurnAsync()
    {
        // The reading is marked in flight under the lock that a stop also takes: a stop either finds the reading and can
        // give it its grace, or it comes first and no reading starts.
        lock (gate)
        {
            if (state == LiveRunState.Stopped)
                return;
            reading = true;
        }

        LiveReadOutcome outcome;
        try
        {
            outcome = await read(readSource.Token);
        }
        catch (OperationCanceledException) when (readSource.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            outcome = LiveReadOutcome.Failed;
        }
        finally
        {
            EndReading();
        }

        var failed = false;
        lock (gate)
        {
            // A run that ended while the reading was in flight takes nothing from it.
            if (state == LiveRunState.Stopped)
                return;
            nextReadAt = time.GetUtcNow() + interval;
            switch (outcome)
            {
                case LiveReadOutcome.Succeeded:
                    completed++;
                    break;
                case LiveReadOutcome.Failed:
                    failed = true;
                    break;
                default:
                    skipped++;
                    break;
            }
        }
        // Core no longer confirms the session after a failed reading, so the run ends instead of trying again, also
        // when the person paused it while the reading was in flight.
        if (failed)
            Finish(LiveStopReason.ReadingFailed);
    }

    // The first request starts the clock and later ones keep it, so a close that is asked twice never gives the reading
    // more time. The clock is the injected one, and nothing is armed for a reading that is not in flight.
    private void CancelReadingAfterGrace()
    {
        lock (gate)
        {
            if (!reading || graceTimer is not null || readSource.IsCancellationRequested)
                return;
            graceTimer = time.CreateTimer(
                static state => Cancel(((LiveStatsSession)state!).readSource), this, ReadingGrace, Timeout.InfiniteTimeSpan);
        }
    }

    // A reading that ends within its grace is not canceled, and nothing is left behind that could cancel anything.
    private void EndReading()
    {
        ITimer? timer;
        lock (gate)
        {
            reading = false;
            timer = graceTimer;
            graceTimer = null;
        }
        timer?.Dispose();
    }

    private void Finish(LiveStopReason reason)
    {
        bool changed;
        lock (gate)
        {
            changed = state != LiveRunState.Stopped;
            if (changed)
            {
                state = LiveRunState.Stopped;
                stopReason = reason;
            }
        }
        if (changed)
            Raise();
    }

    private void Raise()
    {
        LiveStatsTransition transition;
        lock (gate)
            transition = new(state, stopReason);
        Transitioned?.Invoke(transition);
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException)
        {
            // A callback of what was canceled failed. That belongs to the reading, which reports its own end.
        }
    }
}
