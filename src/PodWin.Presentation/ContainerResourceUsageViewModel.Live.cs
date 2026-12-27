using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

// Live usage: the same single read, repeated on a clock after the person confirmed it, until they stop it.
public sealed partial class ContainerResourceUsageViewModel
{
    public const int ShortLiveIntervalSeconds = 2;
    public const int LongLiveIntervalSeconds = 5;

    private readonly Dictionary<string, LiveUsageRow> liveRowsById = new(StringComparer.Ordinal);
    private LiveStatsSession? live;
    // The most recent run, also after it ended. A reading can outlive its run and hang, and then it is reached through
    // this field, because an ended run is no longer `live`.
    private LiveStatsSession? lastRun;
    private int liveIntervalSeconds = ShortLiveIntervalSeconds;
    private int? consentedIntervalSeconds;
    private string liveStatus = "";
    private string liveStatusDetails = "";
    private bool liveStatusShown;
    private bool lastTurnSkipped;
    // WSLc refused the reading that ended the run, because the organization turned off WSL containers, and the status says
    // so. Every reading that ends a run sets it again, so one run never keeps the answer of the one before.
    private bool liveReadingRefused;

    /// <summary>The containers of the live run. The rows are updated in place and never rebuilt for a reading.</summary>
    public ObservableCollection<LiveUsageRow> LiveRows { get; } = [];

    public bool HasLiveRows => LiveRows.Count > 0;

    /// <summary>True from the confirmation until live usage stops, also while it is paused.</summary>
    public bool IsLive => live is { State: LiveRunState.Running or LiveRunState.Paused };

    public bool IsLivePaused => live is { State: LiveRunState.Paused };

    /// <summary>The switch can be turned on only where a read is allowed, and off at any time while live usage is on.</summary>
    public bool CanToggleLive => IsLive || CanRead;

    /// <summary>The exact session that live usage would read, or null while a read is not allowed.</summary>
    public RuntimeSession? LiveTarget => CanRead ? context.ConnectedTarget : null;

    /// <summary>Asked before every live turn. The window sets it so that a minimized window ends the run.</summary>
    public Func<bool>? IsWindowMinimized { get; set; }

    /// <summary>
    /// Asked after a failed reading, so that the window looks at the session again. Core does not confirm a session as
    /// running after a failed reading, so the session may have changed for the person too. The run that had the failed
    /// reading has already ended with that reason, which is the cause that the person is told.
    /// </summary>
    public Action? RefreshContext { get; set; }

    /// <summary>
    /// The stale warning of a snapshot, which speaks. While the status line of a live run is shown it speaks for the
    /// run, so the same fact is the silent old-values label instead: one voice for one event.
    /// </summary>
    public bool IsSnapshotStale => IsStale && !liveStatusShown;

    public bool IsLiveValuesOld => IsStale && liveStatusShown;

    /// <summary>
    /// The longer explanations are behind Details, so that they never take the room of the table. The short facts stay
    /// outside: what the status line says, the mark on old values, and the note of a skipped turn.
    /// </summary>
    public bool HasUsageDetails => IsStale || IsLive || LiveStatusDetails.Length > 0;

    /// <summary>How to go on after a run that ended by itself, step by step. The status line says it in a few words.</summary>
    public string LiveStatusDetails => liveStatusShown ? liveStatusDetails : "";

    /// <summary>What else ends the run that is going. It is not a live region.</summary>
    public string LiveLimitsNote => IsLive
        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageLiveLimits"),
            (int)LiveStatsSession.InactivityLimit.TotalMinutes)
        : "";

    /// <summary>The interval is remembered for the next live run. It cannot change while live usage is on.</summary>
    public int LiveIntervalSeconds
    {
        get => liveIntervalSeconds;
        set
        {
            if (IsLive || value is not (ShortLiveIntervalSeconds or LongLiveIntervalSeconds) || value == liveIntervalSeconds)
                return;
            liveIntervalSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LiveConsentSummary));
        }
    }

    public string LiveIntervalText(int seconds) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageLiveIntervalOption"), seconds);

    public string LiveConsentSummary => LiveIntervalText(liveIntervalSeconds);

    public string LivePauseButtonText => strings.GetString(IsLivePaused ? "ResourceUsageLiveResume" : "ResourceUsageLivePause");

    /// <summary>Why the interval and Refresh are off, while live usage is on. It is not a live region.</summary>
    public string LiveLockNote => IsLive ? strings.GetString("ResourceUsageLiveLockNote") : "";

    /// <summary>Shown while the last turn found PodWin busy and read nothing. It is not a live region.</summary>
    public string LiveBusyNote => IsLive && lastTurnSkipped ? strings.GetString("ResourceUsageLiveBusyNote") : "";

    public string LiveEmptyNote => liveStatusShown && State == ContainerResourceUsageState.Empty
        ? strings.GetString("ResourceUsageEmpty")
        : "";

    public ConsentContent LiveConsent(RuntimeSession target)
    {
        // What the person reads is what starts: the interval of this text is the one StartLive will run.
        consentedIntervalSeconds = liveIntervalSeconds;
        return new(
            string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageLiveConsentTitle"), target.Name, target.Id),
            [
                new(strings.GetString("ResourceUsageConsentSessionLabel"), target.Name),
                new(strings.GetString("ResourceUsageConsentIdLabel"), target.Id.ToString(CultureInfo.InvariantCulture)),
                new(strings.GetString("ResourceUsageLiveIntervalLabel"), LiveConsentSummary)
            ],
            string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageLiveConsentExplanation"),
                liveIntervalSeconds, (int)LiveStatsSession.InactivityLimit.TotalMinutes),
            strings.GetString("ResourceUsageLiveConsentConfirm"),
            strings.GetString("ResourceUsageCancel"));
    }

    /// <summary>
    /// Starts live usage for the exact session that the person confirmed, at the interval that the confirmation named.
    /// Nothing reads before this call, and a refused start reads nothing. The dialog calls it once its status line is on
    /// screen (see <see cref="ConfirmLiveAsync"/>), so that "Live usage is on" is a change that a screen reader hears.
    /// </summary>
    public bool StartLive(RuntimeSession confirmedTarget)
    {
        var shownInterval = consentedIntervalSeconds;
        consentedIntervalSeconds = null;
        if (live is not null || !CanRead || !MatchesTarget(confirmedTarget) ||
            (shownInterval is { } shown && shown != liveIntervalSeconds))
            return false;

        ClearLiveRows();
        lastTurnSkipped = false;
        // A reading asks which run began it, so the closure names the session that is created in this statement.
        LiveStatsSession session = null!;
        session = new LiveStatsSession(
            timeProvider, TimeSpan.FromSeconds(liveIntervalSeconds),
            token => ReadLiveTurnAsync(session, confirmedTarget, token),
            () => !MatchesTarget(confirmedTarget)
                ? LiveStopReason.SessionChanged
                : IsWindowMinimized?.Invoke() == true ? LiveStopReason.WindowMinimized : null);
        session.Transitioned += OnLiveTransition;
        live = session;
        lastRun = session;
        liveStatusShown = true;
        // The start of the run is the first transition, and it says everything that changes: the switch is not on
        // before it, so nothing says "not live" for a run that is about to begin.
        session.Start();
        return true;
    }

    public void PauseLive() => live?.Pause();

    public void ResumeLive() => live?.Resume();

    /// <summary>The Pause button of a run: it pauses a running run and resumes a paused one.</summary>
    public void TogglePauseLive()
    {
        if (IsLivePaused)
            ResumeLive();
        else
            PauseLive();
    }

    /// <summary>
    /// The person moved the live switch. Turning it on needs a confirmation, so this returns true and starts nothing.
    /// Turning it off stops the run. The window also sets the switch when a run starts or ends, and that is not a request.
    /// </summary>
    public bool SwitchMoved(bool isOn)
    {
        if (isOn == IsLive)
            return false;
        if (isOn)
            return true;
        StopLive(LiveStopReason.Person);
        return false;
    }

    /// <summary>
    /// The dialog closed. A run ends with it, unless the dialog only stepped aside for the confirmation of a run or a
    /// refresh and opens again.
    /// </summary>
    public void DialogClosed(bool steppedAside)
    {
        if (!steppedAside)
            StopLive(LiveStopReason.DialogClosed);
    }

    /// <summary>
    /// Asks for the confirmation of live usage. Cancel starts nothing, and a yes starts nothing yet: it returns the exact
    /// session that the person read, and the window gives it to the dialog that opens next. That dialog calls
    /// <see cref="StartLive"/> once its status line is on screen. A status line takes the text that it shows when it
    /// opens for old news, so a run that started while the dialog was away would never be announced. What starts is what
    /// the person read: that session and the interval of the confirmation. Nothing is read before the person confirms.
    /// </summary>
    public async Task<RuntimeSession?> ConfirmLiveAsync(
        Func<ConsentContent, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (LiveTarget is not { } target)
            return null;
        if (!await confirm(LiveConsent(target), cancellationToken))
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        return target;
    }

    /// <summary>
    /// Ends live usage and says why. The last values stay on screen until the person reads again. A reading in flight
    /// ends by itself and its values are dropped. Pass <paramref name="cancelReading"/> when nobody should wait for a
    /// reading that may hang:
    /// <see cref="ReadingCancellation.AfterGrace"/> when PodWin is closing and the person has not decided yet, and
    /// <see cref="ReadingCancellation.Now"/> when the person confirmed the close or the session no longer runs. A
    /// reading can outlive its run, so this reaches the reading of the last run when that run has already ended: the
    /// dialog closes first, then the window closes or the session ends.
    /// </summary>
    public void StopLive(LiveStopReason reason, ReadingCancellation cancelReading = ReadingCancellation.Never)
    {
        // An ordinary stop is about the run that is going. It has nothing to say to a run that has ended.
        var run = live ?? (cancelReading == ReadingCancellation.Never ? null : lastRun);
        run?.Stop(reason, cancelReading);
    }

    /// <summary>
    /// The close that gave the reading of the last run its grace did not go on: the person declined, or the close stopped
    /// for another reason. PodWin stays, so that reading is no longer on the clock of the close. It ends by itself, however
    /// long it takes. A close that is asked again starts a new grace.
    /// </summary>
    public void KeepLiveReading() => lastRun?.KeepReading();

    /// <summary>Tells the live run that the person used PodWin, which keeps the ten-minute limit from ending it.</summary>
    public void NoteLiveInput() => live?.NoteInput();

    /// <summary>The status line of a live run is not about a reading. It changes only when the run changes.</summary>
    private void OnLiveTransition(LiveStatsTransition transition)
    {
        if (transition.State == LiveRunState.Stopped && live is { } ended)
        {
            ended.Transitioned -= OnLiveTransition;
            // Not disposed: disposing cancels a reading in flight. The ended run lets that reading finish and drops what
            // it read.
            live = null;
            lastTurnSkipped = false;
        }
        liveStatusDetails = transition.StopReason switch
        {
            LiveStopReason.ReadingFailed when !liveReadingRefused => strings.GetString("ResourceUsageLiveStoppedFailedDetails"),
            LiveStopReason.SessionChanged => strings.GetString("ResourceUsageLiveStoppedSessionChangedDetails"),
            _ => ""
        };
        SetLiveStatus(transition.State switch
        {
            LiveRunState.Paused => strings.GetString("ResourceUsageLivePaused"),
            LiveRunState.Stopped when transition.StopReason == LiveStopReason.ReadingFailed && liveReadingRefused =>
                strings.GetString(WslcSdkFailureText.MessageKey(WslcSdkFailure.ContainersBlockedByPolicy)!),
            LiveRunState.Stopped => string.Format(CultureInfo.CurrentCulture, strings.GetString(transition.StopReason switch
            {
                LiveStopReason.DialogClosed => "ResourceUsageLiveStoppedDialogClosed",
                LiveStopReason.WindowMinimized => "ResourceUsageLiveStoppedMinimized",
                LiveStopReason.SessionChanged => "ResourceUsageLiveStoppedSessionChanged",
                LiveStopReason.Inactive => "ResourceUsageLiveStoppedInactive",
                LiveStopReason.ReadingFailed => "ResourceUsageLiveStoppedFailed",
                _ => "ResourceUsageLiveStoppedPerson"
            }), (int)LiveStatsSession.InactivityLimit.TotalMinutes),
            _ => string.Format(CultureInfo.CurrentCulture, strings.GetString(
                lastLiveState == LiveRunState.Paused ? "ResourceUsageLiveResumed" : "ResourceUsageLiveStarted"),
                liveIntervalSeconds)
        });
        lastLiveState = transition.State;
        NotifyLiveChanged();
    }

    private LiveRunState lastLiveState = LiveRunState.Stopped;

    private async Task<LiveReadOutcome> ReadLiveTurnAsync(
        LiveStatsSession session, RuntimeSession target, CancellationToken cancellationToken)
    {
        if (IsBusy || !MatchesTarget(target))
            return LiveReadOutcome.Skipped;
        try
        {
            var samples = await read(target, cancellationToken);
            // A reading counts for the run that began it, while that run reads. One that ends after its run ended,
            // after a newer run began, or while the run is paused is dropped: a paused run says that PodWin does not
            // read until the person resumes.
            if (!IsReading(session) || !MatchesTarget(target))
                return LiveReadOutcome.Skipped;
            ApplyLiveSamples(samples);
            SetTurnSkipped(false);
            return LiveReadOutcome.Succeeded;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SessionOperationBusyException)
        {
            if (IsReading(session))
                SetTurnSkipped(true);
            return LiveReadOutcome.Skipped;
        }
        catch (Exception exception)
        {
            // Core no longer confirms the session after a failed reading, whichever run began it, so the window looks
            // again. The run of this reading ends first, with its own reason, so that the person is told the cause
            // and not that the session changed. A reading of an earlier run changes nothing in the run that is going.
            if (IsCurrent(session))
            {
                liveReadingRefused = PolicyRefusal.Is(exception);
                MarkLiveValuesOld();
                session.Stop(LiveStopReason.ReadingFailed);
            }
            RefreshContext?.Invoke();
            return LiveReadOutcome.Failed;
        }
    }

    private bool IsCurrent(LiveStatsSession session) =>
        ReferenceEquals(live, session) && session.State != LiveRunState.Stopped;

    private bool IsReading(LiveStatsSession session) =>
        ReferenceEquals(live, session) && session.State == LiveRunState.Running;

    /// <summary>
    /// The last values stay, marked old. The status line says why the run ended, so the label that marks them is silent.
    /// With no values, nothing is old.
    /// </summary>
    private void MarkLiveValuesOld()
    {
        SetTurnSkipped(false);
        if (!HasRows && CaptureTime is null)
            return;
        IsStale = true;
        OnPropertyChanged(nameof(IsStale));
        OnPropertyChanged(nameof(IsSnapshotStale));
        OnPropertyChanged(nameof(IsLiveValuesOld));
        OnPropertyChanged(nameof(HasUsageDetails));
    }

    private void ApplyLiveSamples(IReadOnlyList<ContainerStatsSample> samples)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sample in samples)
        {
            if (!present.Add(sample.ID))
                continue;
            if (!liveRowsById.TryGetValue(sample.ID, out var row))
            {
                row = new LiveUsageRow(sample.ID, sample.Name, strings);
                liveRowsById[sample.ID] = row;
                LiveRows.Add(row);
            }
            row.AddReading(CpuMetric(sample.CPUPerc), MemoryMetric(sample.MemUsage),
                CpuValue(sample.CPUPerc), MemoryUsedBytes(sample.MemUsage));
        }
        // A container that is no longer reported is not running, so its row and chart go.
        foreach (var gone in liveRowsById.Where(pair => !present.Contains(pair.Key)).Select(pair => pair.Value).ToArray())
        {
            liveRowsById.Remove(gone.Id);
            LiveRows.Remove(gone);
        }

        var rows = samples
            .GroupBy(sample => sample.ID, StringComparer.Ordinal).Select(group => group.First())
            .Select(sample => new ContainerResourceUsageRow(
                sample.ID, sample.Name, CpuMetric(sample.CPUPerc), MemoryMetric(sample.MemUsage)))
            .ToImmutableArray();
        Rows = rows;
        CaptureTime = timeProvider.GetUtcNow();
        IsStale = false;
        State = rows.Length == 0 ? ContainerResourceUsageState.Empty : ContainerResourceUsageState.Ready;
        OnPropertyChanged(nameof(HasLiveRows));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(CaptureTime));
        OnPropertyChanged(nameof(HasCapture));
        OnPropertyChanged(nameof(CaptureText));
        OnPropertyChanged(nameof(IsStale));
        OnPropertyChanged(nameof(IsSnapshotStale));
        OnPropertyChanged(nameof(IsLiveValuesOld));
        OnPropertyChanged(nameof(HasUsageDetails));
        OnPropertyChanged(nameof(LiveEmptyNote));
    }

    private static double? CpuValue(string? value)
    {
        var text = value?.Trim();
        return text is not null && CpuPattern().IsMatch(text) && TryParseNonnegative(text[..^1], out var cpu)
            ? (double)cpu
            : null;
    }

    private static double? MemoryUsedBytes(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || !MemoryPattern().IsMatch(text))
            return null;
        var used = text.Split('/', 2, StringSplitOptions.TrimEntries)[0];
        return BinarySizeFormatter.TryParse(used, out var bytes) ? bytes : null;
    }

    private void SetTurnSkipped(bool skipped)
    {
        if (lastTurnSkipped == skipped)
            return;
        lastTurnSkipped = skipped;
        OnPropertyChanged(nameof(LiveBusyNote));
    }

    private void SetLiveStatus(string text)
    {
        liveStatus = text;
        liveStatusShown = true;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(LiveStatusDetails));
        OnPropertyChanged(nameof(HasUsageDetails));
        OnPropertyChanged(nameof(LiveEmptyNote));
    }

    /// <summary>A snapshot read takes the status line back from the live run.</summary>
    private void EndLiveStatus()
    {
        if (!liveStatusShown)
            return;
        liveStatusShown = false;
        ClearLiveRows();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(LiveStatusDetails));
        OnPropertyChanged(nameof(LiveEmptyNote));
        OnPropertyChanged(nameof(IsSnapshotStale));
        OnPropertyChanged(nameof(IsLiveValuesOld));
        OnPropertyChanged(nameof(HasUsageDetails));
    }

    private void ClearLiveRows()
    {
        liveRowsById.Clear();
        LiveRows.Clear();
        OnPropertyChanged(nameof(HasLiveRows));
    }

    private void NotifyLiveChanged()
    {
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(CanToggleLive));
        OnPropertyChanged(nameof(LiveTarget));
        OnPropertyChanged(nameof(IsLivePaused));
        OnPropertyChanged(nameof(IsSnapshotStale));
        OnPropertyChanged(nameof(IsLiveValuesOld));
        OnPropertyChanged(nameof(HasUsageDetails));
        OnPropertyChanged(nameof(LivePauseButtonText));
        OnPropertyChanged(nameof(LiveLockNote));
        OnPropertyChanged(nameof(LiveLimitsNote));
        OnPropertyChanged(nameof(LiveBusyNote));
        NotifyCanReadChanged();
    }
}
