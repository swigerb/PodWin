using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerLogsState { Idle, Reading, Completed, Stopped, Failed }
public enum ContainerLogsFailure { None, SourceFailed, StopTimedOut, ContainersBlockedByPolicy }
public sealed record LogMatch(int Start, int Length);
public sealed record PresentedLogLine(LogLine Line, IReadOnlyList<LogMatch> Matches);

/// <summary>View-local, memory-only presenter. The UI drives Refresh and localizes enum states.</summary>
public sealed partial class ContainerLogsViewModel : ObservableObject, IAsyncDisposable
{
    private readonly Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>> factory;
    private readonly SynchronizationContext? synchronizationContext;
    private readonly TimeProvider timeProvider;
    private readonly SemaphoreSlim lifecycle = new(1);
    private readonly object endingGate = new();
    private readonly object snapshotGate = new();
    private Dictionary<long, PresentedLogLine> presented = new();
    private string presentedSearch = "";
    private ContainerLogSubscription? subscription;
    private LogSnapshot latest = new([], 0, 0);
    private Task? ending;
    private long stopGeneration;
    private bool startupInProgress;
    private bool stopStartupRequested;
    private volatile bool disposed;
    private bool secretsAcknowledged;
    private bool showStdout = true;
    private bool showStderr = true;
    private string exportErrorMessage = "";
    private bool exportErrorRequiresSecretsAcknowledgment;
    private static readonly TimeSpan stopTimeout = TimeSpan.FromSeconds(5);
    public Task Completion { get; private set; } = Task.CompletedTask;
    public bool SecretsAcknowledged
    {
        get => secretsAcknowledged;
        set
        {
            if (!SetProperty(ref secretsAcknowledged, value)) return;
            if (value && exportErrorRequiresSecretsAcknowledgment)
            {
                exportErrorRequiresSecretsAcknowledgment = false;
                SetProperty(ref exportErrorMessage, "", nameof(ExportErrorMessage));
            }
        }
    }
    public string ExportErrorMessage
    {
        get => exportErrorMessage;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            exportErrorRequiresSecretsAcknowledgment = false;
            SetProperty(ref exportErrorMessage, value);
        }
    }

    public void SetExportErrorMessage(string message, bool requiresSecretsAcknowledgment = false)
    {
        ArgumentNullException.ThrowIfNull(message);
        exportErrorRequiresSecretsAcknowledgment = requiresSecretsAcknowledgment;
        SetProperty(ref exportErrorMessage, message, nameof(ExportErrorMessage));
    }

    public ContainerLogsViewModel(Func<ContainerLogOptions, IContainerLogSource> factory)
        : this((options, _) => Task.FromResult(factory(options))) { }

    public ContainerLogsViewModel(
        Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>> factory)
        : this(factory, TimeProvider.System) { }

    internal ContainerLogsViewModel(
        Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>> factory,
        TimeProvider timeProvider)
    {
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        synchronizationContext = SynchronizationContext.Current;
    }

    [ObservableProperty]
    public partial ContainerLogOptions Options { get; set; } = new();
    partial void OnOptionsChanging(ContainerLogOptions value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(value.Tail);
    }
    [ObservableProperty]
    public partial string Search { get; set; } = "";
    partial void OnSearchChanging(string value) => ArgumentNullException.ThrowIfNull(value);
    partial void OnSearchChanged(string value) => Refresh();
    [ObservableProperty]
    public partial bool Wrap { get; set; } = true;
    [ObservableProperty]
    public partial bool PauseAutoScroll { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsPolling))]
    [NotifyPropertyChangedFor(nameof(ShowsIdlePrompt))]
    [NotifyPropertyChangedFor(nameof(ShowsTopBarFollow))]
    [NotifyPropertyChangedFor(nameof(ShowsTopBarStop))]
    public partial ContainerLogsState State { get; private set; }
    [ObservableProperty]
    public partial ContainerLogsFailure Failure { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchCount))]
    [NotifyPropertyChangedFor(nameof(LineCount))]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    [NotifyPropertyChangedFor(nameof(ShowsIdlePrompt))]
    [NotifyPropertyChangedFor(nameof(FilterHidesAllLines))]
    [NotifyPropertyChangedFor(nameof(ShowsTerminalHint))]
    public partial IReadOnlyList<PresentedLogLine> Lines { get; private set; } = [];
    /// <summary>Lines the viewer holds before the stream filter. The filter changes only what is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterHidesAllLines))]
    [NotifyPropertyChangedFor(nameof(ShowsTerminalHint))]
    public partial int BufferedLineCount { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBufferLimited))]
    public partial long DroppedLines { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBufferLimited))]
    public partial long TruncatedLines { get; private set; }
    public int LineCount => Lines.Count;
    public bool HasLines => LineCount > 0;
    public int MatchCount => Lines.Sum(line => line.Matches.Count);
    public bool IsBufferLimited => DroppedLines > 0 || TruncatedLines > 0;
    public bool NeedsPolling => State == ContainerLogsState.Reading;
    public bool ShowsIdlePrompt => State == ContainerLogsState.Idle && !HasLines;
    public bool ShowsTopBarFollow => State != ContainerLogsState.Idle;
    public bool ShowsTopBarStop => State != ContainerLogsState.Idle;

    /// <summary>The resource key of the status line for a state. A refusal of WSLc says why, in the one sentence that every place uses.</summary>
    public static string StatusKey(ContainerLogsState state, ContainerLogsFailure failure) => state switch
    {
        ContainerLogsState.Reading => "ContainerLogsStateReading",
        ContainerLogsState.Completed => "ContainerLogsStateCompleted",
        ContainerLogsState.Stopped => "ContainerLogsStateStopped",
        ContainerLogsState.Failed when failure == ContainerLogsFailure.StopTimedOut => "ContainerLogsStateStopTimedOut",
        ContainerLogsState.Failed when failure == ContainerLogsFailure.ContainersBlockedByPolicy =>
            WslcSdkFailureText.MessageKey(WslcSdkFailure.ContainersBlockedByPolicy)!,
        ContainerLogsState.Failed => "ContainerLogsStateFailed",
        _ => "ContainerLogsStateIdle"
    };

    /// <summary>Shows standard output lines. Turning off the last shown stream is refused.</summary>
    public bool ShowStdout
    {
        get => showStdout;
        set => SetStream(ref showStdout, value, nameof(ShowStdout), showStderr);
    }

    /// <summary>Shows standard error lines. Turning off the last shown stream is refused.</summary>
    public bool ShowStderr
    {
        get => showStderr;
        set => SetStream(ref showStderr, value, nameof(ShowStderr), showStdout);
    }

    public bool IsFiltered => !showStdout || !showStderr;
    public bool FilterHidesAllLines => IsFiltered && BufferedLineCount > 0 && LineCount == 0;
    /// <summary>Stderr alone shows nothing while other lines exist. A container with a TTY sends everything to stdout.</summary>
    public bool ShowsTerminalHint => FilterHidesAllLines && !showStdout;

    public string FilterNote(IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return ShowsTerminalHint ? strings.GetString("ContainerLogsFilterEmptyStderr")
            : FilterHidesAllLines ? strings.GetString("ContainerLogsFilterEmptyStdout")
            : "";
    }

    // Copy and Save use the lines that are shown, so their text and names say so while a stream is hidden.
    // Without a filter they return what the view passes in, which is the text its resources gave.
    public string CopyActionText(IUiStrings strings, string unfiltered) =>
        IsFiltered ? Required(strings).GetString("ContainerLogsCopyFilteredText") : unfiltered;

    public string SaveActionText(IUiStrings strings, string unfiltered) =>
        IsFiltered ? Required(strings).GetString("ContainerLogsSaveFilteredText") : unfiltered;

    public string CopyActionName(IUiStrings strings, string unfiltered) =>
        IsFiltered ? Required(strings).GetString("ContainerLogsCopyFilteredName") : unfiltered;

    public string SaveActionName(IUiStrings strings, string unfiltered) =>
        IsFiltered ? Required(strings).GetString("ContainerLogsSaveFilteredName") : unfiltered;

    private static IUiStrings Required(IUiStrings strings) =>
        strings ?? throw new ArgumentNullException(nameof(strings));

    private void SetStream(ref bool field, bool value, string name, bool otherStream)
    {
        if (!value && !otherStream)
        {
            // Both off would show nothing. Notify again so a bound toggle returns to on.
            OnPropertyChanged(name);
            return;
        }
        if (!SetProperty(ref field, value, name))
            return;
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(FilterHidesAllLines));
        OnPropertyChanged(nameof(ShowsTerminalHint));
        Refresh();
    }

    public static string FormatMatchCount(string search, int count, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (search.Length == 0)
            return "";
        return count == 1
            ? strings.GetString("ContainerLogsMatchCountOne")
            : string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ContainerLogsMatchCount"),
                count);
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        long startGeneration;
        lock (endingGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (startupInProgress) return;
            if (ending is { IsCompleted: false }) return;
            startGeneration = stopGeneration;
        }
        await lifecycle.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            lock (endingGate)
                if (startGeneration != stopGeneration) return;
            // A stream that still goes is followed already. One that ended or whose source failed is replaced: Stop is off
            // by then, so Follow is the person's way to read again. PodWin never reads again by itself, and the factory checks
            // the prerequisites and the exact session again. A stop that timed out keeps its stream and the old process may
            // still run, so Follow starts nothing then.
            if (subscription is { } current)
            {
                if (Failure == ContainerLogsFailure.StopTimedOut || !current.Completion.IsCompleted) return;
                await ReleaseEndedAsync(current);
            }
            lock (snapshotGate)
            {
                Failure = ContainerLogsFailure.None;
                State = ContainerLogsState.Reading;
                Completion = Task.CompletedTask;
            }
            lock (endingGate)
            {
                startupInProgress = true;
                stopStartupRequested = false;
            }

            ContainerLogSubscription started;
            try
            {
                var source = await factory(Options, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                started = new(source, new ContainerLogBuffer(), timeProvider, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (endingGate)
                {
                    startupInProgress = false;
                    stopStartupRequested = false;
                }
                lock (snapshotGate) State = ContainerLogsState.Stopped;
                return;
            }
            catch (Exception exception)
            {
                lock (endingGate)
                {
                    startupInProgress = false;
                    stopStartupRequested = false;
                }
                lock (snapshotGate)
                {
                    State = ContainerLogsState.Failed;
                    // WSLc refuses every call once the organization turned off containers, and the reason is plain.
                    if (Failure != ContainerLogsFailure.StopTimedOut)
                        Failure = PolicyRefusal.Is(exception)
                            ? ContainerLogsFailure.ContainersBlockedByPolicy
                            : ContainerLogsFailure.SourceFailed;
                }
                return;
            }

            bool stop;
            lock (endingGate)
            {
                stop = stopStartupRequested || startGeneration != stopGeneration || disposed;
                if (!stop)
                {
                    startupInProgress = false;
                    stopStartupRequested = false;
                }
            }
            lock (snapshotGate)
            {
                // The lines of the old stream stay until the new stream exists, so that a check that fails, or a stop or a close
                // during the start, leaves them to read and copy. They go here, with their counters and caches, in the lock that
                // swaps the stream, so that no refresh shows the lines of one stream with the counters of the other. The view
                // refreshes from inside the change of Lines while a stream is read, so Lines changes last, after the snapshot
                // that such a refresh reads is empty.
                latest = new([], 0, 0);
                presented = new();
                presentedSearch = "";
                BufferedLineCount = 0;
                DroppedLines = TruncatedLines = 0;
                Lines = [];
                subscription = started;
                Completion = ObserveAsync(started.Completion);
            }
            if (stop) await FinishStartupStopAsync(started);
        }
        finally { lifecycle.Release(); }
    }

    // A stream that ended or failed by itself only needs to be disposed: its lines stay until the new stream exists and then
    // go with it, and the disposal repeats the failure of its source, which is dropped here and never shown.
    private async Task ReleaseEndedAsync(ContainerLogSubscription ended)
    {
        try { await ended.DisposeAsync(); }
        catch (Exception) { }
        lock (snapshotGate)
        {
            if (ReferenceEquals(subscription, ended)) subscription = null;
        }
    }

    private async Task FinishStartupStopAsync(ContainerLogSubscription started)
    {
        try
        {
            var stopping = started.DisposeAsync().AsTask();
            _ = ObserveAsync(stopping);
            bool failed = false;
            try { await stopping.ConfigureAwait(false); }
            catch (Exception) { failed = true; }
            await CompleteStartupStopOnCapturedContextAsync(() =>
            {
                lock (snapshotGate)
                {
                    if (failed)
                    {
                        State = ContainerLogsState.Failed;
                        Failure = ContainerLogsFailure.SourceFailed;
                    }
                    Refresh();
                    if (ReferenceEquals(subscription, started)) subscription = null;
                    if (State != ContainerLogsState.Failed) State = ContainerLogsState.Stopped;
                }
            });
        }
        finally
        {
            lock (endingGate)
            {
                startupInProgress = false;
                stopStartupRequested = false;
            }
        }
    }

    private Task CompleteStartupStopOnCapturedContextAsync(Action action)
    {
        if (synchronizationContext is null || ReferenceEquals(SynchronizationContext.Current, synchronizationContext))
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        synchronizationContext.Post(_ =>
        {
            try
            {
                action();
                completion.TrySetResult();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }, null);
        return completion.Task;
    }

    // Observe the external failure without exposing its untrusted message or leaving an unobserved task.
    private static async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception) { }
    }

    public void Refresh()
    {
        lock (snapshotGate)
        {
            var snapshot = latest = subscription?.Buffer.Snapshot() ?? latest;
            var search = Search;
            var previous = string.Equals(presentedSearch, search, StringComparison.Ordinal)
                ? presented : new Dictionary<long, PresentedLogLine>();
            Dictionary<long, PresentedLogLine> next = new(snapshot.Lines.Count);
            var lines = new PresentedLogLine[snapshot.Lines.Count];
            for (var index = 0; index < lines.Length; index++)
            {
                var line = snapshot.Lines[index];
                lines[index] = previous.TryGetValue(line.Id, out var hit) && hit.Line == line
                    ? hit
                    : new PresentedLogLine(line, FindMatches(line.Text, search));
                next[line.Id] = lines[index];
            }
            presented = next;
            presentedSearch = search;
            BufferedLineCount = lines.Length;
            var shown = showStdout && showStderr ? lines : VisibleLines(lines);
            if (!SameLines(Lines, shown))
                Lines = shown;
            DroppedLines = snapshot.DroppedLines;
            TruncatedLines = snapshot.TruncatedLines;
            if (subscription?.Completion.IsFaulted == true)
            {
                State = ContainerLogsState.Failed;
                Failure = ContainerLogsFailure.SourceFailed;
            }
            else if (Failure == ContainerLogsFailure.None && subscription?.Completion.IsCompleted == true)
                State = subscription.Completion.IsCanceled ? ContainerLogsState.Stopped : ContainerLogsState.Completed;
        }
    }

    private PresentedLogLine[] VisibleLines(PresentedLogLine[] lines) =>
        [.. lines.Where(line => line.Line.Stream == LogOutput.StandardOutput ? showStdout : showStderr)];

    private static bool SameLines(IReadOnlyList<PresentedLogLine> current, PresentedLogLine[] next)
    {
        if (current.Count != next.Length)
            return false;
        for (var index = 0; index < next.Length; index++)
            if (!ReferenceEquals(current[index], next[index]))
                return false;
        return true;
    }

    private static List<LogMatch> FindMatches(string text, string search)
    {
        List<LogMatch> matches = [];
        if (search.Length == 0)
            return matches;
        for (var offset = text.IndexOf(search, 0, StringComparison.OrdinalIgnoreCase);
             offset >= 0;
             offset = text.IndexOf(search, offset + 1, StringComparison.OrdinalIgnoreCase))
            matches.Add(new(offset, search.Length));
        return matches;
    }

    public Task StopAsync() => EndAsync(false, drain: true);
    public Task StopForLifecycleAsync() => EndLifecycleAsync(false, drain: false);
    public ValueTask DisposeAsync() => new(EndLifecycleAsync(true, drain: false));

    private async Task EndLifecycleAsync(bool dispose, bool drain)
    {
        try
        {
            await EndAsync(dispose, drain).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // EndCoreAsync already recorded the sanitized StopTimedOut state.
        }
    }

    private Task EndAsync(bool dispose, bool drain)
    {
        if (dispose) disposed = true;
        lock (endingGate)
        {
            stopGeneration++;
            if (startupInProgress) stopStartupRequested = true;
            if (ending is { IsCompleted: false }) return ending;
            return ending = EndCoreAsync(drain);
        }
    }

    private async Task EndCoreAsync(bool drain)
    {
        var elapsed = Stopwatch.StartNew();
        bool entered = false;
        try
        {
            var remaining = stopTimeout - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero || !await lifecycle.WaitAsync(remaining))
                throw new TimeoutException();
            entered = true;
            if (subscription is null) return;
            var stopping = drain ? subscription.StopAsync() : subscription.DisposeAsync().AsTask();
            _ = ObserveAsync(stopping);
            try
            {
                remaining = stopTimeout - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    if (!stopping.IsCompleted) throw new TimeoutException();
                    await stopping;
                }
                else await stopping.WaitAsync(remaining);
            }
            catch (TimeoutException) when (!stopping.IsCompleted)
            {
                throw;
            }
            catch (Exception)
            {
                State = ContainerLogsState.Failed;
                Failure = ContainerLogsFailure.SourceFailed;
            }
            lock (snapshotGate)
            {
                Refresh();
                subscription = null;
                if (State != ContainerLogsState.Failed) State = ContainerLogsState.Stopped;
            }
        }
        catch (TimeoutException)
        {
            lock (snapshotGate)
            {
                State = ContainerLogsState.Failed;
                Failure = ContainerLogsFailure.StopTimedOut;
            }
            throw;
        }
        finally
        {
            if (entered) lifecycle.Release();
        }
    }

    public string BuildCopyText(bool secretsWarningAcknowledged) => BuildText(secretsWarningAcknowledged);
    public string BuildSaveText(bool secretsWarningAcknowledged) => BuildText(secretsWarningAcknowledged);
    private string BuildText(bool acknowledged)
    {
        if (!acknowledged) throw new InvalidOperationException("Secrets warning acknowledgment required.");
        lock (snapshotGate)
        {
            Refresh();
            if (!HasLines)
                throw new InvalidOperationException("Log output is required before export.");
            return string.Join(Environment.NewLine, Lines.Select(line =>
                $"[{(line.Line.Stream == LogOutput.StandardOutput ? "stdout" : "stderr")}] {line.Line.Text}"));
        }
    }
}
