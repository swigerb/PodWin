using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record SessionEventRow(string LocalTime, string UtcTimestamp, string ResourceType, string Action, string Identifier)
{
    internal static (string LocalTime, string UtcTimestamp) FormatTimestamp(
        long unixSeconds, long unixNanoseconds, TimeZoneInfo localTimeZone, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localTimeZone);
        ArgumentNullException.ThrowIfNull(culture);
        var milliseconds = unixNanoseconds > 0
            ? unixNanoseconds / 1_000_000
            : checked(unixSeconds * 1_000);
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        var local = TimeZoneInfo.ConvertTime(utc, localTimeZone);
        return (local.ToString("HH':'mm':'ss'.'fff", culture),
            utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }
}

public partial class SessionEventsViewModel : ObservableObject, IAsyncDisposable
{
    /// <summary>The maximum number of accepted events retained in memory by an open watch.</summary>
    public const int EventCapacity = 100;

    private readonly RuntimeSession target;
    private readonly IRuntimeEventSource source;
    private readonly IUiStrings strings;
    private readonly Action<Action> dispatch;
    private readonly ConcurrentQueue<PendingEvent> pendingEvents = new();
    private readonly ConcurrentDictionary<long, byte> pendingDispatches = new();
    private readonly List<Task> pendingTeardowns = [];
    private readonly Func<RuntimeEventBackoff> createBackoff;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly TimeZoneInfo localTimeZone;
    private readonly CultureInfo displayCulture;
    private readonly SemaphoreSlim lifetime = new(1, 1);
    private RuntimeEventSubscription? subscription;
    private long generation;
    private bool disposed;

    public ObservableCollection<SessionEventRow> Events { get; } = [];
    public string TargetName => target.Name;
    public string TargetId => target.Id.ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] private bool isRunning;
    [NotifyPropertyChangedFor(nameof(CanCopyEvents))]
    [ObservableProperty] private bool hasNoEvents = true;
    [ObservableProperty] private bool discardedOlderEvents;
    [ObservableProperty] private bool isStreamWarningVisible;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string emptyMessage = "";

    public SessionEventsViewModel(
        RuntimeSession target, IRuntimeEventSource source, IUiStrings strings, Action<Action> dispatch)
        : this(target, source, strings, dispatch,
            static () => new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)))
    {
    }

    internal SessionEventsViewModel(
        RuntimeSession target, IRuntimeEventSource source, IUiStrings strings, Action<Action> dispatch,
        Func<RuntimeEventBackoff> createBackoff,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeZoneInfo? localTimeZone = null,
        CultureInfo? displayCulture = null)
    {
        this.target = target;
        this.source = source;
        this.strings = strings;
        this.dispatch = dispatch;
        this.createBackoff = createBackoff;
        this.delayAsync = delayAsync ?? Task.Delay;
        this.localTimeZone = localTimeZone ?? TimeZoneInfo.Local;
        this.displayCulture = displayCulture ?? CultureInfo.CurrentCulture;
        Status = strings.GetString("SessionEventsIdleStatus");
        EmptyMessage = strings.GetString("SessionEventsIdleEmpty");
    }

    public static string RowAccessibleName(SessionEventRow row, IUiStrings strings)
    {
        // The displayed time carries milliseconds that only add noise when read aloud.
        var time = row.LocalTime.Split('.')[0];
        // Only identifiers with a recognized short form are shortened; everything else is read as displayed.
        var identifier = ContainersViewModel.IsFullRuntimeId(row.Identifier)
            ? ContainersViewModel.ShortId(row.Identifier)
            : ImageIdText.Shorten(row.Identifier);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionEventsRowAccessibleName"),
            time, ContainersViewModel.Display(row.ResourceType, strings), ContainersViewModel.Display(row.Action, strings),
            ContainersViewModel.Display(identifier, strings));
    }

    public bool IsConsentRequired => subscription is null && !disposed;
    public bool CanCopyEvents => !HasNoEvents;

    public string EventsText() => string.Join(
        Environment.NewLine,
        Events.Select(row => string.Join("\t", row.UtcTimestamp, row.ResourceType, row.Action, row.Identifier)));

    public bool CopyEvents(IClipboardTextWriter clipboard) =>
        ClipboardCopy.TryCopy(clipboard, EventsText, ClipboardWriteOptions.Private);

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
            var current = Interlocked.Increment(ref generation);
            pendingEvents.Clear();
            pendingDispatches.Clear();
            await DispatchAsync(() =>
            {
                Events.Clear();
                HasNoEvents = true;
                DiscardedOlderEvents = false;
                IsStreamWarningVisible = false;
            }).ConfigureAwait(false);
            var watch = new RuntimeEventSubscription(
                source, static _ => Task.CompletedTask, TimeSpan.Zero,
                createBackoff(),
                eventReceivedAsync: (runtimeEvent, token) =>
                {
                    if (Volatile.Read(ref generation) != current)
                        return ValueTask.CompletedTask;
                    pendingEvents.Enqueue(new(current, runtimeEvent));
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
            await DispatchAsync(() =>
            {
                IsRunning = true;
                Status = strings.GetString("SessionEventsWatchingStatus");
                EmptyMessage = strings.GetString("SessionEventsWatchingEmpty");
            }).ConfigureAwait(false);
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
            Interlocked.Increment(ref generation);
            watch = subscription;
            subscription = null;
            await DispatchAsync(() =>
            {
                IsRunning = false;
                IsStreamWarningVisible = false;
                Status = strings.GetString("SessionEventsStoppedStatus");
                EmptyMessage = Events.Count == 0
                    ? strings.GetString("SessionEventsStoppedEmpty")
                    : "";
            }).ConfigureAwait(false);
            if (watch is not null)
            {
                var teardown = DrainAsync(watch);
                pendingTeardowns.Add(teardown);
                await teardown.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            pendingEvents.Clear();
            pendingDispatches.Clear();
            lifetime.Release();
        }
    }

    public async Task TargetChangedAsync()
    {
        if (subscription is null)
            return;
        await StopAsync().ConfigureAwait(false);
        await DispatchAsync(() =>
        {
            Status = strings.GetString("SessionEventsDisconnectedStatus");
            IsStreamWarningVisible = true;
            EmptyMessage = Events.Count == 0
                ? strings.GetString("SessionEventsDisconnectedEmpty")
                : "";
        }).ConfigureAwait(false);
    }

    public void ReportStoppedAfterTeardownFailure()
    {
        dispatch(() =>
        {
            IsRunning = false;
            IsStreamWarningVisible = false;
            Status = strings.GetString("SessionEventsStoppedStatus");
            EmptyMessage = Events.Count == 0
                ? strings.GetString("SessionEventsStoppedEmpty")
                : "";
        });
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
        var timestamp = SessionEventRow.FormatTimestamp(
            runtimeEvent.Time, runtimeEvent.TimeNano, localTimeZone, displayCulture);
        Events.Add(new(timestamp.LocalTime, timestamp.UtcTimestamp,
            runtimeEvent.Type, runtimeEvent.Action, runtimeEvent.Actor.ID));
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
        if (!pendingDispatches.TryAdd(generationAtStart, 0))
            return;
        _ = FlushEventsAfterWindowAsync(generationAtStart, cancellationToken);
    }

    private async Task FlushEventsAfterWindowAsync(
        long generationAtStart, CancellationToken cancellationToken)
    {
        try
        {
            await delayAsync(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            pendingDispatches.TryRemove(generationAtStart, out _);
            return;
        }
        dispatch(() =>
        {
            try
            {
                while (pendingEvents.TryPeek(out var pending) &&
                    pending.Generation == generationAtStart &&
                    pendingEvents.TryDequeue(out pending))
                {
                    if (!disposed && Volatile.Read(ref generation) == generationAtStart &&
                        pending.Generation == generationAtStart)
                        AddEvent(pending.Event);
                }
            }
            finally
            {
                pendingDispatches.TryRemove(generationAtStart, out _);
                if (!pendingEvents.IsEmpty && Volatile.Read(ref generation) == generationAtStart)
                    ScheduleEventDispatch(generationAtStart, cancellationToken);
            }
        });
    }

    private void ApplyStatus(RuntimeEventStreamState state, RuntimeEventStreamFailure failure)
    {
        if (state == RuntimeEventStreamState.Live)
        {
            IsRunning = true;
            IsStreamWarningVisible = false;
            Status = strings.GetString("SessionEventsWatchingStatus");
            return;
        }
        IsRunning = false;
        IsStreamWarningVisible = true;
        Status = failure switch
        {
            RuntimeEventStreamFailure.StreamEnded => strings.GetString("SessionEventsEndedStatus"),
            RuntimeEventStreamFailure.StreamFailed => strings.GetString("SessionEventsFailedStatus"),
            _ => Status
        };
    }

    private Task DispatchAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            dispatch(() =>
            {
                try
                {
                    action();
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
        return completion.Task;
    }

    private sealed record PendingEvent(long Generation, RuntimeEvent Event);
}
