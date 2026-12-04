using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record SessionEventRow(string Timestamp, string ResourceType, string Action, string Identifier);

public partial class SessionEventsViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>The maximum number of accepted events retained in memory by an open watch.</summary>
    public const int EventCapacity = 100;

    private readonly RuntimeSession target;
    private readonly IRuntimeEventSource source;
    private readonly IUiStrings strings;
    private readonly Action<Action> dispatch;
    private readonly ConcurrentQueue<RuntimeEvent> pendingEvents = new();
    private readonly List<Task> pendingTeardowns = [];
    private readonly SemaphoreSlim lifetime = new(1, 1);
    private RuntimeEventSubscription? subscription;
    private long generation;
    private int eventDispatchPending;
    private bool disposed;

    public ObservableCollection<SessionEventRow> Events { get; } = [];
    public string TargetName => target.Name;
    public string TargetId => target.Id.ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private bool hasNoEvents = true;
    [ObservableProperty] private bool discardedOlderEvents;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string emptyMessage = "";

    public SessionEventsViewModel(
        RuntimeSession target, IRuntimeEventSource source, IUiStrings strings, Action<Action> dispatch)
    {
        this.target = target;
        this.source = source;
        this.strings = strings;
        this.dispatch = dispatch;
        Status = strings.GetString("SessionEventsIdleStatus");
        EmptyMessage = strings.GetString("SessionEventsIdleEmpty");
    }

    public bool IsConsentRequired => subscription is null && !disposed;

    public async Task<bool> StartAsync(RuntimeSession? consentedTarget, CancellationToken cancellationToken = default)
    {
        if (consentedTarget != target)
            return false;
        await lifetime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (subscription is not null)
            {
                if (IsRunning)
                    return false;
                pendingTeardowns.Add(DrainAsync(subscription));
                subscription = null;
            }
            var current = ++generation;
            Events.Clear();
            HasNoEvents = true;
            DiscardedOlderEvents = false;
            var watch = new RuntimeEventSubscription(
                source, static _ => Task.CompletedTask, TimeSpan.Zero,
                new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)),
                eventReceivedAsync: (runtimeEvent, token) =>
                {
                    if (Volatile.Read(ref generation) != current)
                        return ValueTask.CompletedTask;
                    pendingEvents.Enqueue(runtimeEvent);
                    ScheduleEventDispatch(current, token);
                    return ValueTask.CompletedTask;
                },
                reconnect: false);
            watch.StateChanged += (state, failure) =>
            {
                if (Volatile.Read(ref generation) != current)
                    return;
                dispatch(() =>
                {
                    if (!disposed && Volatile.Read(ref generation) == current)
                        ApplyStatus(state, failure);
                });
            };
            subscription = watch;
            IsRunning = true;
            Status = strings.GetString("SessionEventsWatchingStatus");
            EmptyMessage = strings.GetString("SessionEventsWatchingEmpty");
            watch.Start(cancellationToken);
            return true;
        }
        finally { lifetime.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        RuntimeEventSubscription? watch;
        await lifetime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            generation++;
            watch = subscription;
            subscription = null;
            IsRunning = false;
            Status = strings.GetString("SessionEventsStoppedStatus");
            EmptyMessage = Events.Count == 0
                ? strings.GetString("SessionEventsStoppedEmpty")
                : "";
            if (watch is not null)
            {
                var teardown = DrainAsync(watch);
                pendingTeardowns.Add(teardown);
                await teardown.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            lifetime.Release();
        }
    }

    public async Task TargetChangedAsync()
    {
        if (!IsRunning)
            return;
        await StopAsync().ConfigureAwait(false);
        Status = strings.GetString("SessionEventsDisconnectedStatus");
        EmptyMessage = Events.Count == 0
            ? strings.GetString("SessionEventsDisconnectedEmpty")
            : "";
    }

    public void ReportStoppedAfterTeardownFailure()
    {
        IsRunning = false;
        Status = strings.GetString("SessionEventsStoppedStatus");
        EmptyMessage = Events.Count == 0
            ? strings.GetString("SessionEventsStoppedEmpty")
            : "";
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        await StopAsync().ConfigureAwait(false);
        await Task.WhenAll(pendingTeardowns).ConfigureAwait(false);
        lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    private static async Task DrainAsync(RuntimeEventSubscription subscription)
    {
        await subscription.StopAsync().ConfigureAwait(false);
        await subscription.DisposeAsync().ConfigureAwait(false);
    }

    private void AddEvent(RuntimeEvent runtimeEvent)
    {
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(runtimeEvent.Time).ToString(
            "yyyy-MM-dd HH:mm:ss.fff 'UTC'", CultureInfo.InvariantCulture);
        Events.Add(new(timestamp, runtimeEvent.Type, runtimeEvent.Action, runtimeEvent.Actor.ID));
        HasNoEvents = false;
        while (Events.Count > EventCapacity)
        {
            Events.RemoveAt(0);
            DiscardedOlderEvents = true;
        }
        EmptyMessage = "";
    }

    private void ScheduleEventDispatch(long generationAtStart, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref eventDispatchPending, 1) != 0)
            return;
        _ = FlushEventsAfterWindowAsync(generationAtStart, cancellationToken);
    }

    private async Task FlushEventsAfterWindowAsync(
        long generationAtStart, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Interlocked.Exchange(ref eventDispatchPending, 0);
            return;
        }
        dispatch(() =>
        {
            while (pendingEvents.TryDequeue(out var runtimeEvent))
            {
                if (!disposed && Volatile.Read(ref generation) == generationAtStart)
                    AddEvent(runtimeEvent);
            }
            Interlocked.Exchange(ref eventDispatchPending, 0);
            if (!pendingEvents.IsEmpty)
                ScheduleEventDispatch(generationAtStart, cancellationToken);
        });
    }

    private void ApplyStatus(RuntimeEventStreamState state, RuntimeEventStreamFailure failure)
    {
        if (state == RuntimeEventStreamState.Live)
        {
            IsRunning = true;
            Status = strings.GetString("SessionEventsWatchingStatus");
            return;
        }
        IsRunning = false;
        Status = failure switch
        {
            RuntimeEventStreamFailure.StreamEnded => strings.GetString("SessionEventsEndedStatus"),
            RuntimeEventStreamFailure.StreamFailed => strings.GetString("SessionEventsFailedStatus"),
            _ => Status
        };
    }
}
