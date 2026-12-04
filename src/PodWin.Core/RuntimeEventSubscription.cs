using System.Runtime.ExceptionServices;

namespace PodWin.Core;

public enum RuntimeEventStreamState { Stale, Live }
public enum RuntimeEventStreamFailure { None, StreamEnded, StreamFailed, RefreshFailed }

public interface IRuntimeEventSource
{
    IAsyncEnumerable<RuntimeEvent> SubscribeAsync(CancellationToken cancellationToken);
}

public sealed class RuntimeEventBackoff
{
    private readonly TimeSpan initialDelay;
    private readonly TimeSpan maximumDelay;
    private TimeSpan currentDelay;

    public RuntimeEventBackoff(TimeSpan initialDelay, TimeSpan maximumDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(initialDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumDelay, initialDelay);
        this.initialDelay = currentDelay = initialDelay;
        this.maximumDelay = maximumDelay;
    }

    public TimeSpan NextDelay()
    {
        var result = currentDelay;
        currentDelay = currentDelay.Ticks >= maximumDelay.Ticks / 2
            ? maximumDelay
            : TimeSpan.FromTicks(Math.Min(maximumDelay.Ticks, currentDelay.Ticks * 2));
        return result;
    }

    public void Reset() => currentDelay = initialDelay;
}

/// <summary>Coalesces runtime events into refreshes and tracks stream freshness.</summary>
/// <remarks>
/// The refresh delegate can run concurrently for background and manual refreshes and must be
/// concurrency-safe. Awaiting <see cref="StopAsync"/> inside the refresh delegate or a
/// <see cref="StateChanged"/> handler deadlocks. A failed manual refresh propagates to its caller
/// and does not mark the stream Stale.
/// </remarks>
public sealed class RuntimeEventSubscription : IAsyncDisposable
{
    private readonly IRuntimeEventSource source;
    private readonly Func<CancellationToken, Task> refreshAsync;
    private readonly Func<RuntimeEvent, CancellationToken, ValueTask> eventReceivedAsync;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly bool reconnect;
    private readonly TimeSpan refreshWindow;
    private readonly RuntimeEventBackoff backoff;
    private readonly SemaphoreSlim refreshSignal = new(0, 1);
    private readonly object lifetimeLock = new();
    private readonly object stateLock = new();
    private readonly Queue<StateChangedNotification> stateNotifications = new();
    private TaskCompletionSource? manualRefreshesDone;
    private CancellationTokenSource? stop;
    private Task? streamTask;
    private Task? refreshTask;
    private Task? stopTask;
    private StateSnapshot currentState = new(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.None);
    private int manualRefreshCount;
    private bool started;
    private bool stopping;
    private bool dispatchingStateChanges;

    public RuntimeEventSubscription(
        IRuntimeEventSource source, Func<CancellationToken, Task> refreshAsync,
        TimeSpan refreshWindow, RuntimeEventBackoff backoff,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<RuntimeEvent, CancellationToken, ValueTask>? eventReceivedAsync = null,
        bool reconnect = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(refreshAsync);
        ArgumentNullException.ThrowIfNull(backoff);
        ArgumentOutOfRangeException.ThrowIfLessThan(refreshWindow, TimeSpan.Zero);
        this.source = source;
        this.refreshAsync = refreshAsync;
        this.eventReceivedAsync = eventReceivedAsync ?? ((_, _) => ValueTask.CompletedTask);
        this.refreshWindow = refreshWindow;
        this.backoff = backoff;
        this.delayAsync = delayAsync ?? Task.Delay;
        this.reconnect = reconnect;
    }

    /// <summary>Gets the current state and failure from one atomic snapshot.</summary>
    public (RuntimeEventStreamState State, RuntimeEventStreamFailure Failure) CurrentStatus
    {
        get
        {
            var snapshot = Volatile.Read(ref currentState);
            return (snapshot.State, snapshot.Failure);
        }
    }

    public RuntimeEventStreamState State => CurrentStatus.State;
    public RuntimeEventStreamFailure Failure => CurrentStatus.Failure;
    public event Action<RuntimeEventStreamState, RuntimeEventStreamFailure>? StateChanged;

    public void Start(CancellationToken cancellationToken = default)
    {
        lock (lifetimeLock)
        {
            if (started || stopping)
                throw new InvalidOperationException("The event subscription can only be started once.");
            started = true;
            stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            refreshTask = RunRefreshLoopAsync(stop.Token);
            streamTask = RunStreamLoopAsync(stop.Token);
        }
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource linked;
        lock (lifetimeLock)
        {
            if (!started || stopping || stop!.IsCancellationRequested)
                throw new InvalidOperationException("The event subscription is not running.");
            linked = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
            if (manualRefreshCount++ == 0)
                manualRefreshesDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try { await refreshAsync(linked.Token).ConfigureAwait(false); }
        finally
        {
            linked.Dispose();
            lock (lifetimeLock)
            {
                if (--manualRefreshCount == 0)
                    manualRefreshesDone!.SetResult();
            }
        }
    }

    public Task StopAsync()
    {
        TaskCompletionSource completion;
        Task? pending;
        Task? manualRefreshes;
        CancellationTokenSource? cancellation;
        lock (lifetimeLock)
        {
            if (stopTask is not null)
                return stopTask;
            stopping = true;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            stopTask = completion.Task;
            cancellation = stop;
            pending = started ? Task.WhenAll(streamTask!, refreshTask!) : null;
            manualRefreshes = manualRefreshesDone?.Task;
        }
        _ = CompleteStopAsync(cancellation, pending, manualRefreshes, completion);
        return completion.Task;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private static async Task CompleteStopAsync(
        CancellationTokenSource? cancellation, Task? pending, Task? manualRefreshes,
        TaskCompletionSource completion)
    {
        Exception? failure = null;
        try { cancellation?.Cancel(); } catch (Exception exception) { failure = exception; }
        try
        {
            await Task.WhenAll(pending ?? Task.CompletedTask, manualRefreshes ?? Task.CompletedTask)
                .ConfigureAwait(false);
        }
        catch (Exception exception) { failure ??= exception; }
        finally { cancellation?.Dispose(); }
        if (failure is null)
            completion.SetResult();
        else
        {
            completion.SetException(failure);
        }
    }

    private async Task RunStreamLoopAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var runtimeEvent in source.SubscribeAsync(cancellationToken)
                    .WithCancellation(cancellationToken).ConfigureAwait(false))
                {
                    await eventReceivedAsync(runtimeEvent, cancellationToken).ConfigureAwait(false);
                    backoff.Reset();
                    SetState(RuntimeEventStreamState.Live, RuntimeEventStreamFailure.None);
                    if (refreshSignal.CurrentCount == 0)
                        refreshSignal.Release();
                }
                if (!cancellationToken.IsCancellationRequested)
                    SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamEnded);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception) { SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamFailed); }

            if (cancellationToken.IsCancellationRequested || !reconnect)
                break;
            try { await delayAsync(backoff.NextDelay(), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
        }
    }

    private async Task RunRefreshLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await refreshSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
                await delayAsync(refreshWindow, cancellationToken).ConfigureAwait(false);
                while (refreshSignal.Wait(0, cancellationToken)) { }
                try { await refreshAsync(cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception) { SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.RefreshFailed); }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    internal void SetState(RuntimeEventStreamState state, RuntimeEventStreamFailure failure)
    {
        var drainNotifications = false;
        lock (stateLock)
        {
            var previous = currentState;
            if (previous.State == state && previous.Failure == failure)
                return;

            Volatile.Write(ref currentState, new(state, failure));
            var handlers = StateChanged;
            if (handlers is null)
                return;

            stateNotifications.Enqueue(new(handlers, state, failure));
            if (!dispatchingStateChanges)
            {
                dispatchingStateChanges = true;
                drainNotifications = true;
            }
        }

        if (drainNotifications)
            DrainStateChangedNotifications();
    }

    private void DrainStateChangedNotifications()
    {
        Exception? failure = null;
        while (true)
        {
            StateChangedNotification notification;
            lock (stateLock)
            {
                if (stateNotifications.Count == 0)
                {
                    dispatchingStateChanges = false;
                    break;
                }

                notification = stateNotifications.Dequeue();
            }

            try { notification.Handlers(notification.State, notification.Failure); }
            catch (Exception exception) { failure ??= exception; }
        }

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed record StateSnapshot(RuntimeEventStreamState State, RuntimeEventStreamFailure Failure);
    private sealed record StateChangedNotification(
        Action<RuntimeEventStreamState, RuntimeEventStreamFailure> Handlers,
        RuntimeEventStreamState State,
        RuntimeEventStreamFailure Failure);
}
