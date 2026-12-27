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
    // Events that arrived while paused, oldest first. It never holds more than the buffer limit.
    private readonly Queue<SessionEventRow> heldEvents = new();
    private RuntimeEventSubscription? subscription;
    private long generation;
    private bool disposed;

    public ObservableCollection<SessionEventRow> Events { get; } = [];
    public string TargetName => target.Name;
    public string TargetId => target.Id.ToString(CultureInfo.CurrentCulture);
    [NotifyPropertyChangedFor(nameof(CanPause))]
    [ObservableProperty] private bool isRunning;
    /// <summary>A watch was started in this dialog, so there is something to explain about it.</summary>
    [ObservableProperty] private bool hasStarted;
    [NotifyPropertyChangedFor(nameof(CanCopyEvents))]
    [ObservableProperty] private bool hasNoEvents = true;
    [NotifyPropertyChangedFor(nameof(ShowsCapNotice))]
    [ObservableProperty] private bool discardedOlderEvents;
    [ObservableProperty] private bool isStreamWarningVisible;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string emptyMessage = "";
    /// <summary>Pause stops showing events. The watch keeps reading, and new events are held and counted.</summary>
    [NotifyPropertyChangedFor(nameof(PauseButtonText))]
    [NotifyPropertyChangedFor(nameof(PauseActionName))]
    [NotifyPropertyChangedFor(nameof(PauseCountDescription))]
    [ObservableProperty] private bool isPaused;
    /// <summary>Events that arrived since the pause began, including those that no longer fit.</summary>
    [NotifyPropertyChangedFor(nameof(PauseButtonText))]
    [NotifyPropertyChangedFor(nameof(PauseCountDescription))]
    [ObservableProperty] private long newWhilePausedCount;
    /// <summary>Events that arrived during the pause and were dropped because the buffer limit was reached.</summary>
    [NotifyPropertyChangedFor(nameof(PausedDroppedNote))]
    [NotifyPropertyChangedFor(nameof(PausedDroppedSummary))]
    [NotifyPropertyChangedFor(nameof(ShowsCapNotice))]
    [NotifyPropertyChangedFor(nameof(HasPausedDropped))]
    [ObservableProperty] private long droppedWhilePausedCount;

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
    /// <summary>Pause and Resume are offered only while a watch is running.</summary>
    public bool CanPause => IsRunning;

    public string PauseButtonText => !IsPaused
        ? strings.GetString("SessionEventsPause")
        : NewWhilePausedCount == 0
            ? strings.GetString("SessionEventsResume")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionEventsResumeNew"), NewWhilePausedCount);

    /// <summary>
    /// The accessible name changes only between Pause and Resume. A name that counted would be announced again
    /// for every event, so the count is in the visible label and in <see cref="PauseCountDescription"/>.
    /// </summary>
    public string PauseActionName => strings.GetString(IsPaused ? "SessionEventsResume" : "SessionEventsPause");

    public string PauseCountDescription => !IsPaused ? "" : NewWhilePausedCount switch
    {
        0 => "",
        1 => strings.GetString("SessionEventsPausedCountOne"),
        _ => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsPausedCount"), NewWhilePausedCount)
    };

    public string PauseHelpText => strings.GetString("SessionEventsPauseHelp");
    public bool HasPausedDropped => DroppedWhilePausedCount > 0;

    /// <summary>One short note stands beside the status. Events dropped during the pause matter more than the limit.</summary>
    public bool ShowsCapNotice => DiscardedOlderEvents && !HasPausedDropped;

    public string CapSummary => string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionEventsCapShort"), EventCapacity);

    /// <summary>The fact, in a few words beside the status. The reason is in <see cref="PausedDroppedNote"/>.</summary>
    public string PausedDroppedSummary => DroppedWhilePausedCount switch
    {
        0 => "",
        1 => strings.GetString("SessionEventsPausedDroppedShortOne"),
        _ => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsPausedDroppedShort"), DroppedWhilePausedCount)
    };

    public string PausedDroppedNote => DroppedWhilePausedCount switch
    {
        0 => "",
        1 => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsPausedDroppedOne"), EventCapacity),
        _ => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsPausedDropped"), DroppedWhilePausedCount, EventCapacity)
    };

    /// <summary>Stops showing new events. Reading goes on, and Resume shows what arrived.</summary>
    public void Pause()
    {
        if (!IsRunning || IsPaused)
            return;
        heldEvents.Clear();
        NewWhilePausedCount = 0;
        DroppedWhilePausedCount = 0;
        IsPaused = true;
        Status = strings.GetString("SessionEventsPausedStatus");
        if (Events.Count == 0)
            EmptyMessage = strings.GetString("SessionEventsPausedEmpty");
    }

    public void Resume()
    {
        if (!IsPaused)
            return;
        ShowHeldEvents();
        Status = strings.GetString("SessionEventsWatchingStatus");
        EmptyMessage = Events.Count == 0 ? strings.GetString("SessionEventsWatchingEmpty") : "";
    }

    public void TogglePause()
    {
        if (IsPaused)
            Resume();
        else
            Pause();
    }

    // The watch ended or the person stopped it, so nothing stays hidden: the events that were read are shown.
    // Returns whether the view was paused.
    private bool ShowHeldEvents()
    {
        var wasPaused = IsPaused;
        var dropped = DroppedWhilePausedCount > 0;
        IsPaused = false;
        while (heldEvents.TryDequeue(out var row))
            Append(row);
        if (dropped)
            DiscardedOlderEvents = true;
        NewWhilePausedCount = 0;
        DroppedWhilePausedCount = 0;
        return wasPaused;
    }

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
                heldEvents.Clear();
                IsPaused = false;
                NewWhilePausedCount = 0;
                DroppedWhilePausedCount = 0;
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
                HasStarted = true;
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
                ShowHeldEvents();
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
            ShowHeldEvents();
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
        var row = new SessionEventRow(timestamp.LocalTime, timestamp.UtcTimestamp,
            runtimeEvent.Type, runtimeEvent.Action, runtimeEvent.Actor.ID);
        if (IsPaused)
            Hold(row);
        else
            Append(row);
    }

    private void Append(SessionEventRow row)
    {
        Events.Add(row);
        HasNoEvents = false;
        while (Events.Count > EventCapacity)
        {
            Events.RemoveAt(0);
            DiscardedOlderEvents = true;
        }
        EmptyMessage = "";
    }

    // The buffer limit holds while paused: the newest events are kept, and the ones that fall out are counted.
    private void Hold(SessionEventRow row)
    {
        heldEvents.Enqueue(row);
        NewWhilePausedCount++;
        while (heldEvents.Count > EventCapacity)
        {
            heldEvents.Dequeue();
            DroppedWhilePausedCount++;
        }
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
            // The first event can arrive after the person paused; the status keeps saying so.
            Status = strings.GetString(IsPaused ? "SessionEventsPausedStatus" : "SessionEventsWatchingStatus");
            return;
        }
        // The paused text no longer applies once the watch has ended.
        if (ShowHeldEvents() && Events.Count == 0)
            EmptyMessage = strings.GetString("SessionEventsWatchingEmpty");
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
