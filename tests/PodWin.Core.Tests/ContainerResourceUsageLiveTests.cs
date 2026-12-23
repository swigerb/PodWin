using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Live resource usage in the view model (#342): the same single read, repeated on a clock the test moves by hand, after
// a confirmation, until the person stops it. Nothing sleeps. Waits end when the read happened or the loop is asleep.
public sealed class ContainerResourceUsageLiveTests
{
    private static readonly RuntimeSession target = new(70, "PodWin");
    private static readonly DateTimeOffset start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly IUiStrings english = LocalizationTests.English;

    [Fact]
    public void TheDefaultStateMakesNoCallOverFifteenSimulatedMinutes()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        // Everything a person can do before they switch live usage on, without confirming a read.
        _ = model.Consent(target);
        _ = model.LiveConsent(target);
        model.LiveIntervalSeconds = ContainerResourceUsageViewModel.LongLiveIntervalSeconds;
        model.UpdateContext(new(target, target, SessionState.Running, true));
        model.UpdateContext(new(null, null, SessionState.Unknown, false));
        Eligible(model);
        model.PauseLive();
        model.ResumeLive();
        model.StopLive(LiveStopReason.Person);
        model.NoteLiveInput();
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
        Assert.False(model.IsLive);
        Assert.Equal(ContainerResourceUsageState.NotRead, model.State);
    }

    [Fact]
    public async Task OneConfirmedReadReadsOnceAndNothingMoreHappensByItself()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(1, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public void TheConfirmationNamesTheExactSessionTheIntervalTheCostAndTheWayOut()
    {
        var model = Create(new CountingReads(), new LiveClock(start));
        Eligible(model);
        model.LiveIntervalSeconds = 5;

        var consent = model.LiveConsent(target);

        Assert.Equal("Turn on live usage for 'PodWin' (ID 70)?", consent.Title);
        Assert.Equal(
            [("Session", "PodWin"), ("Session ID", "70"), ("Interval", "Every 5 seconds")],
            consent.Fields.Select(field => (field.Label, field.Value)));
        Assert.Contains("every 5 seconds until you stop it", consent.Explanation);
        Assert.Contains("uses CPU and can keep the session's VM awake", consent.Explanation);
        Assert.Contains("close this dialog", consent.Explanation);
        Assert.Contains("minimized", consent.Explanation);
        Assert.Contains("after 10 minutes without input", consent.Explanation);
        Assert.Equal("Start live usage", consent.PrimaryButton);
        Assert.Equal("Cancel", consent.CloseButton);
    }

    [Fact]
    public async Task LiveReadsAtOnceThenEveryIntervalAndNothingAfterItStops()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        Assert.True(model.StartLive(target));
        Assert.Equal(1, reads.Calls);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);
        await StepAsync(clock, reads, 3);
        model.StopLive(LiveStopReason.Person);
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(3, reads.Calls);
        Assert.False(model.IsLive);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AStartThatIsRefusedReadsNothing()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);

        Assert.False(model.StartLive(target));
        Eligible(model);
        Assert.False(model.StartLive(new RuntimeSession(71, "Other")));
        Assert.True(model.StartLive(target));
        Assert.False(model.StartLive(target));

        Assert.Equal(1, reads.Calls);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AStartRunsTheIntervalThatTheConfirmationNamedOrReadsNothing()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        // The confirmation said every 2 seconds. Another interval chosen after it must not start under it.
        Assert.Contains("every 2 seconds", model.LiveConsent(target).Explanation);
        model.LiveIntervalSeconds = 5;
        Assert.False(model.StartLive(target));
        Assert.Equal(0, reads.Calls);
        Assert.False(model.IsLive);

        // A new confirmation names the new interval, and that one starts.
        Assert.Contains("every 5 seconds", model.LiveConsent(target).Explanation);
        Assert.True(model.StartLive(target));
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Calls);
        await StepAsync(clock, reads, 2, TimeSpan.FromMilliseconds(100));
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task CancelStartsNothingAndConfirmStartsTheExactSessionAtTheConfirmedInterval()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.LiveIntervalSeconds = 5;
        ConsentContent? shown = null;

        // Cancel: the confirmation is on screen before any reading, and nothing reads after it.
        Assert.False(await model.StartLiveWithConsentAsync((content, _) =>
        {
            shown = content;
            Assert.Equal(0, reads.Calls);
            return Task.FromResult(false);
        }, default));
        Assert.Equal("Turn on live usage for 'PodWin' (ID 70)?", shown!.Title);
        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);

        // Confirm: it starts at the interval the confirmation named, and the first reading comes at once.
        Assert.True(await model.StartLiveWithConsentAsync((content, _) =>
        {
            Assert.Equal(0, reads.Calls);
            Assert.Contains("every 5 seconds", content.Explanation);
            return Task.FromResult(true);
        }, default));
        Assert.True(model.IsLive);
        Assert.Equal(1, reads.Calls);
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Calls);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task NothingIsAskedWhereNothingCanStart()
    {
        var model = Create(new CountingReads(), new LiveClock(start));
        var asked = false;

        Assert.False(await model.StartLiveWithConsentAsync((_, _) =>
        {
            asked = true;
            return Task.FromResult(true);
        }, default));

        Assert.False(asked);
        Assert.False(model.IsLive);
    }

    [Fact]
    public async Task ASessionOrAnIntervalThatChangedWhileTheConfirmationWasOpenStartsNothing()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        Assert.False(await model.StartLiveWithConsentAsync((_, _) =>
        {
            model.UpdateContext(new(target, target, SessionState.Stopped, true));
            return Task.FromResult(true);
        }, default));
        Eligible(model);
        Assert.False(await model.StartLiveWithConsentAsync((_, _) =>
        {
            model.LiveIntervalSeconds = 5;
            return Task.FromResult(true);
        }, default));

        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AClosingWindowStartsNothingBeforeOrAfterTheConfirmation()
    {
        var reads = new CountingReads();
        var model = Create(reads, new LiveClock(start));
        Eligible(model);
        using var before = new CancellationTokenSource();
        before.Cancel();
        using var during = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.StartLiveWithConsentAsync(
            (_, _) => throw new InvalidOperationException("Nothing is asked of a closing window."), before.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.StartLiveWithConsentAsync(
            (_, _) =>
            {
                during.Cancel();
                return Task.FromResult(true);
            }, during.Token));

        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
    }

    [Fact]
    public async Task OnlyAMoveOfThePersonIsARequestAndTurningTheSwitchOffStopsTheRun()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        // The window sets the switch to what the run already is. That is not a request.
        Assert.False(model.SwitchMoved(false));
        // Turning it on asks for a confirmation and starts nothing.
        Assert.True(model.SwitchMoved(true));
        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);

        Assert.True(model.StartLive(target));
        await clock.WhenPendingAsync(1);
        Assert.False(model.SwitchMoved(true));
        Assert.True(model.IsLive);
        Assert.False(model.SwitchMoved(false));
        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedPerson"), model.Status);
    }

    [Fact]
    public async Task ThePauseButtonPausesARunningRunAndResumesAPausedOne()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        model.TogglePauseLive();
        Assert.True(model.IsLivePaused);
        model.TogglePauseLive();
        Assert.False(model.IsLivePaused);
        await reads.CalledAsync(2);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);

        model.TogglePauseLive();
        Assert.False(model.IsLive);
        Assert.False(model.IsLivePaused);
    }

    [Fact]
    public async Task ClosingTheDialogEndsTheRunUnlessItOnlySteppedAside()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        model.DialogClosed(steppedAside: true);
        Assert.True(model.IsLive);

        model.DialogClosed(steppedAside: false);
        Assert.False(model.IsLive);
        Assert.Equal(Format("ResourceUsageLiveStoppedDialogClosed", 10), model.Status);
    }

    [Fact]
    public async Task TheIntervalIsRememberedButCannotChangeWhileLiveIsOn()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        model.LiveIntervalSeconds = 3;
        Assert.Equal(2, model.LiveIntervalSeconds);
        model.LiveIntervalSeconds = 5;
        Assert.Equal("Every 5 seconds", model.LiveConsentSummary);
        Assert.True(model.StartLive(target));
        model.LiveIntervalSeconds = 2;
        Assert.Equal(5, model.LiveIntervalSeconds);
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Calls);
        await StepAsync(clock, reads, 2, TimeSpan.FromMilliseconds(100));
        model.StopLive(LiveStopReason.Person);

        // The choice is kept for the next run; the confirmation is not.
        Assert.Equal(5, model.LiveIntervalSeconds);
        model.LiveIntervalSeconds = 2;
        Assert.Equal(2, model.LiveIntervalSeconds);
        Assert.False(model.IsLive);
    }

    [Fact]
    public async Task TheStatusLineChangesOnlyWhenTheRunChangesNeverForAReading()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        var spoken = new List<string>();
        var rowsRaised = 0;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Status))
                spoken.Add(model.Status);
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Rows))
                rowsRaised++;
        };

        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        for (var read = 2; read <= 30; read++)
            await StepAsync(clock, reads, read);
        model.PauseLive();
        model.ResumeLive();
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);

        Assert.Equal(
            [Format("ResourceUsageLiveStarted", 2), english.GetString("ResourceUsageLivePaused"),
             Format("ResourceUsageLiveResumed", 2), english.GetString("ResourceUsageLiveStoppedPerson")],
            spoken);
        Assert.Equal(0, rowsRaised);
    }

    [Fact]
    public async Task AFailureKeepsTheLastValuesMarksThemOldAndSaysSoOnce()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var spoken = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Status))
                spoken.Add(model.Status);
        };

        model.StartLive(target);
        Assert.False(model.IsStale);
        var captured = model.CaptureTime;
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);

        Assert.True(model.IsStale);
        Assert.True(model.IsLiveValuesOld);
        Assert.False(model.IsSnapshotStale);
        Assert.Equal(captured, model.CaptureTime);
        Assert.Equal("web", Assert.Single(model.LiveRows).Name);
        Assert.Equal("12.50%", model.LiveRows[0].Cpu);
        Assert.Equal(model.Rows.Single().Cpu, model.LiveRows[0].Cpu);
        Assert.Equal(
            [Format("ResourceUsageLiveStarted", 2), Format("ResourceUsageLiveFailing", 2)], spoken);

        await StepAsync(clock, reads, 3);
        Assert.Equal(2, spoken.Count);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task ThreeFailuresInARowPauseWithAWayForwardAndResumeTriesAgainWithoutANewConfirmation()
    {
        var clock = new LiveClock(start);
        var failing = true;
        var reads = new CountingReads { Respond = call => failing && call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);
        await StepAsync(clock, reads, 3);
        await StepAsync(clock, reads, 4);

        Assert.True(model.IsLive);
        Assert.True(model.IsLivePaused);
        Assert.Equal("Resume", model.LivePauseButtonText);
        Assert.Equal(Format("ResourceUsageLivePausedFailures", 3), model.Status);
        Assert.Contains("Resume", model.Status);
        Assert.True(model.IsLiveValuesOld);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(4, reads.Calls);

        failing = false;
        model.ResumeLive();
        await reads.CalledAsync(5);
        await clock.WhenPendingAsync(1);

        Assert.False(model.IsLivePaused);
        Assert.False(model.IsStale);
        // The resume is the one message: the failure run is over, so there is no separate recovery message.
        Assert.Equal(Format("ResourceUsageLiveResumed", 2), model.Status);
        Assert.Equal("Pause", model.LivePauseButtonText);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task ARecoveryIsSaidOnceAndTheOldMarkGoes()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call == 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var spoken = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Status))
                spoken.Add(model.Status);
        };
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);
        await StepAsync(clock, reads, 3);
        await StepAsync(clock, reads, 4);

        Assert.False(model.IsStale);
        Assert.Equal(
            [Format("ResourceUsageLiveStarted", 2), Format("ResourceUsageLiveFailing", 2),
             Format("ResourceUsageLiveRecovered", 2)],
            spoken);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task ABusyOwnerSkipsTheTurnWithoutAFailureOrAnOldMark()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call == 2 ? throw new SessionOperationBusyException() : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);

        Assert.False(model.IsStale);
        Assert.False(model.IsLivePaused);
        Assert.Equal(english.GetString("ResourceUsageLiveBusyNote"), model.LiveBusyNote);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);

        await StepAsync(clock, reads, 3);
        Assert.Equal("", model.LiveBusyNote);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task ABusyOwnerForThreeTurnsNeverPausesTheRun()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = _ => throw new SessionOperationBusyException() };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        for (var read = 2; read <= 5; read++)
            await StepAsync(clock, reads, read);

        Assert.True(model.IsLive);
        Assert.False(model.IsLivePaused);
        Assert.False(model.IsStale);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AChangeOfSessionStopsTheRunAndNamesTheReason()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        model.UpdateContext(new(target, target, SessionState.Stopped, true));
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedSessionChanged"), model.Status);
        Assert.Equal(1, reads.Calls);
        // The status line speaks for the stop, so the stale fact is the silent old-values bar.
        Assert.True(model.IsLiveValuesOld);
        Assert.False(model.IsSnapshotStale);
        Assert.False(model.CanRead);
    }

    [Fact]
    public async Task TheSpeakingStaleWarningWaitsForTheLiveStatusToLeaveSoNoEventHasTwoVoices()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var speaking = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.IsSnapshotStale))
                speaking.Add(model.IsSnapshotStale);
        };
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);
        model.StopLive(LiveStopReason.Person);

        // A failed reading and the stop that followed were told by the status line alone.
        Assert.True(model.IsStale);
        Assert.True(model.IsLiveValuesOld);
        Assert.DoesNotContain(true, speaking);

        // A snapshot read takes the status line back, and the warning is the snapshot's again.
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(false), default));
        Assert.True(model.IsSnapshotStale);
        Assert.False(model.IsLiveValuesOld);
    }

    [Theory]
    [InlineData(LiveStopReason.Person)]
    [InlineData(LiveStopReason.DialogClosed)]
    [InlineData(LiveStopReason.WindowMinimized)]
    [InlineData(LiveStopReason.SessionChanged)]
    public async Task AStopDuringAReadLeavesTheReadAloneAndKeepsItsValuesOut(LiveStopReason reason)
    {
        var clock = new LiveClock(start);
        // The run starts off the test's context and the source completes inline, so the run has handled the end of
        // the read when TrySetResult returns.
        var pending = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>();
        CancellationToken readToken = default;
        var model = new ContainerResourceUsageViewModel(english, (_, token) =>
        {
            readToken = token;
            return pending.Task.WaitAsync(token);
        }, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        if (reason == LiveStopReason.SessionChanged)
            model.UpdateContext(new(target, target, SessionState.Stopped, true));
        else
            model.StopLive(reason);

        // Canceling a read would make Core forget that the session is running. The read ends by itself.
        Assert.False(readToken.IsCancellationRequested);
        Assert.Empty(model.LiveRows);
        Assert.False(model.IsLive);
        var status = model.Status;
        pending.TrySetResult(Rows(1));
        Assert.Empty(model.LiveRows);
        Assert.False(model.HasRows);
        Assert.Equal(status, model.Status);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AReadingThatEndsAfterLiveUsageWasTurnedOffAndOnAgainLandsInNoRowAndNoChartOfTheNewRun()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = new ContainerResourceUsageViewModel(english, reads.ReadAsync, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        Assert.False(model.SwitchMoved(false));
        Assert.False(model.IsLive);
        await Task.Run(() => model.StartLive(target));
        Assert.Equal(2, reads.Calls);

        // The slow reading of the first run ends while the second run waits for its own first reading.
        reads.Complete(1, [Sample("late", "late-web", "99.00%", "99MiB / 1GiB")]);

        Assert.True(model.IsLive);
        Assert.Empty(model.LiveRows);
        Assert.False(model.HasRows);
        Assert.Null(model.CaptureTime);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);

        reads.Complete(2, Rows(2));
        var row = Assert.Single(model.LiveRows);
        Assert.Equal("web", row.Name);
        Assert.Equal([12.5], row.CpuSeries.Values.ToArray());
        Assert.Equal(1, row.CpuSeries.Count);
        await Task.Run(() => model.StopLive(LiveStopReason.Person));
    }

    [Fact]
    public async Task AReadingThatFailsAfterLiveUsageWasTurnedOffAndOnAgainShowsNoFailureInTheNewRun()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = new ContainerResourceUsageViewModel(english, reads.ReadAsync, clock);
        Eligible(model);
        var looks = 0;
        model.RefreshContext = () => looks++;
        await Task.Run(() => model.StartLive(target));
        model.StopLive(LiveStopReason.Person);
        await Task.Run(() => model.StartLive(target));
        reads.Complete(2, Rows(2));

        // The failure belongs to the first run, and nothing in the second run shows it.
        reads.Fail(1);

        Assert.True(model.IsLive);
        Assert.False(model.IsStale);
        Assert.False(model.IsLiveValuesOld);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);
        Assert.Equal("web", Assert.Single(model.LiveRows).Name);
        // The session is the same for both runs, so the window still looks at it again.
        Assert.Equal(1, looks);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AReadingThatEndsWhileLiveUsageIsPausedIsDroppedBecauseThePausedRunSaysItDoesNotRead()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = new ContainerResourceUsageViewModel(english, reads.ReadAsync, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        model.PauseLive();
        reads.Complete(1, Rows(1));

        Assert.True(model.IsLivePaused);
        Assert.Empty(model.LiveRows);
        Assert.False(model.HasRows);
        Assert.Equal(english.GetString("ResourceUsageLivePaused"), model.Status);

        // Resume reads at once, and that reading is the one that counts.
        model.ResumeLive();
        await reads.StartedAsync(2);
        reads.Complete(2, Rows(2));
        Assert.Equal([12.5], Assert.Single(model.LiveRows).CpuSeries.Values.ToArray());
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AFailedReadingAsksTheWindowToLookAgainAndARunWhoseSessionIsGoneStopsWithThatReasonAlone()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var looks = 0;
        // As in the window: after a failed read Core no longer confirms the owner as running.
        model.RefreshContext = () =>
        {
            looks++;
            model.UpdateContext(new(target, target, SessionState.Unknown, true));
        };
        var spoken = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Status) &&
                (spoken.Count == 0 || spoken[^1] != model.Status))
                spoken.Add(model.Status);
        };
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.IsLive) && !model.IsLive)
                ended.TrySetResult();
        };

        clock.Advance(TimeSpan.FromSeconds(2));
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, looks);
        Assert.False(model.IsLive);
        Assert.Equal(
            [Format("ResourceUsageLiveStarted", 2), english.GetString("ResourceUsageLiveStoppedSessionChanged")], spoken);
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, reads.Calls);
    }

    [Fact]
    public async Task AFailedReadingOfASessionThatIsStillConfirmedKeepsTheRunAndSaysSoOnce()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var looks = 0;
        model.RefreshContext = () => looks++;
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        await StepAsync(clock, reads, 2);

        Assert.Equal(1, looks);
        Assert.True(model.IsLive);
        Assert.True(model.IsLiveValuesOld);
        Assert.Equal(Format("ResourceUsageLiveFailing", 2), model.Status);
        model.StopLive(LiveStopReason.Person);
    }

    [Theory]
    [InlineData(LiveStopReason.Person, "ResourceUsageLiveStoppedPerson")]
    [InlineData(LiveStopReason.DialogClosed, "ResourceUsageLiveStoppedDialogClosed")]
    [InlineData(LiveStopReason.WindowMinimized, "ResourceUsageLiveStoppedMinimized")]
    [InlineData(LiveStopReason.SessionChanged, "ResourceUsageLiveStoppedSessionChanged")]
    [InlineData(LiveStopReason.Inactive, "ResourceUsageLiveStoppedInactive")]
    public async Task EachStopReasonHasItsOwnWordsAndTheLastValuesStayOnScreen(LiveStopReason reason, string key)
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        model.StopLive(reason);

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, english.GetString(key), 10), model.Status);
        Assert.False(model.IsLive);
        Assert.Single(model.LiveRows);
        Assert.True(model.HasRows);
        Assert.True(model.CanRead);
    }

    [Fact]
    public void TheStopTextsNameWhatToDoNext()
    {
        foreach (var key in new[]
                 {
                     "ResourceUsageLiveStoppedDialogClosed", "ResourceUsageLiveStoppedMinimized",
                     "ResourceUsageLiveStoppedInactive", "ResourceUsageLiveStoppedSessionChanged"
                 })
            Assert.Matches("(?i)(turn it on again|connect)", english.GetString(key));
        Assert.Contains("Resume", english.GetString("ResourceUsageLivePausedFailures"));
        Assert.Contains("only when you ask", english.GetString("ResourceUsageLiveStoppedPerson"));
    }

    [Fact]
    public async Task ContainersAreKeptAndUpdatedInPlaceAndOneThatLeavesTakesItsRowAway()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads
        {
            Respond = call => call switch
            {
                1 => [Sample("a", "web", "10.00%", "10MiB / 1GiB"), Sample("b", "db", "20.00%", "20MiB / 1GiB")],
                2 => [Sample("b", "db", "30.00%", "30MiB / 1GiB"), Sample("a", "web", "11.00%", "11MiB / 1GiB")],
                _ => [Sample("a", "web", "12.00%", "12MiB / 1GiB")]
            }
        };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        var web = model.LiveRows.Single(row => row.Id == "a");
        var db = model.LiveRows.Single(row => row.Id == "b");
        await clock.WhenPendingAsync(1);

        await StepAsync(clock, reads, 2);
        Assert.Same(web, model.LiveRows.Single(row => row.Id == "a"));
        Assert.Equal(["a", "b"], model.LiveRows.Select(row => row.Id));
        Assert.Equal("30.00%", db.Cpu);
        Assert.Equal(2, web.CpuSeries.Count);
        Assert.Equal([10d, 11d], web.CpuSeries.Values.ToArray());

        await StepAsync(clock, reads, 3);
        Assert.Equal(["a"], model.LiveRows.Select(row => row.Id));
        Assert.Same(web, model.LiveRows[0]);
        Assert.Equal([10d, 11d, 12d], web.CpuSeries.Values.ToArray());
        Assert.Single(model.Rows);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AValueThatIsNotReportedIsAGapInItsChartAndNeverZero()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads
        {
            Respond = call => call switch
            {
                1 => [Sample("a", "web", "10.00%", "10MiB / 1GiB")],
                2 => [Sample("a", "web", "--", "")],
                _ => [Sample("a", "web", "14.00%", "14MiB / 1GiB")]
            }
        };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);

        // The reading with no values says so in the row and leaves a gap in each chart.
        var row = Assert.Single(model.LiveRows);
        Assert.Equal(english.GetString("ResourceUsageNotReported"), row.Cpu);
        Assert.Equal(english.GetString("ResourceUsageNotReported"), row.Memory);
        Assert.Equal([10d, null], row.CpuSeries.Values.ToArray());
        Assert.StartsWith("CPU: now Not reported, lowest 10%", row.CpuChartText);

        await StepAsync(clock, reads, 3);
        Assert.Equal([10d, null, 14d], row.CpuSeries.Values.ToArray());
        Assert.Equal([10d * 1_048_576, null, 14d * 1_048_576], row.MemorySeries.Values.ToArray());
        Assert.Contains("lowest 10%", row.CpuChartText);
        model.StopLive(LiveStopReason.Person);
    }

    [Theory]
    [InlineData("12.5%", "10MiB/1GiB", 12.5, 10d)]
    [InlineData(" 12.5% ", "10MiB /1GiB", 12.5, 10d)]
    [InlineData("12.5%", "10MiB/ 1GiB", 12.5, 10d)]
    [InlineData("12.5%", "10 MiB / 1 GiB", 12.5, 10d)]
    [InlineData("12.5%", "10MiB", 12.5, 10d)]
    [InlineData("12.5 %", "10MiB / 1GiB", null, 10d)]
    [InlineData("12.5", "MiB / 1GiB", null, null)]
    [InlineData("%", "10MiB//1GiB", null, null)]
    [InlineData("-1%", "-10MiB / 1GiB", null, null)]
    public void TheChartsReadTheValuesWhateverSpacesSurroundTheSignsAndNeverMakeAZeroOfWhatIsNotAValue(
        string cpu, string memory, double? expectedCpu, double? expectedMebibytes)
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = _ => [Sample("a", "web", cpu, memory)] };
        var model = Create(reads, clock);
        Eligible(model);

        model.StartLive(target);

        var row = Assert.Single(model.LiveRows);
        Assert.Equal([expectedCpu], row.CpuSeries.Values.ToArray());
        Assert.Equal([expectedMebibytes * 1_048_576], row.MemorySeries.Values.ToArray());
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AChartKeepsOnlyTheLastSixtyReadings()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => [Sample("a", "web", $"{call}.00%", "1MiB / 1GiB")] };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        for (var read = 2; read <= 70; read++)
            await StepAsync(clock, reads, read);

        var series = Assert.Single(model.LiveRows).CpuSeries;
        Assert.Equal(UsageSeries.Capacity, series.Count);
        Assert.Equal(11d, series.Values[0]);
        Assert.Equal(70d, series.Current);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task NoAccessibleNameOrStatusCarriesAValueSoNothingIsAnnouncedPerReading()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => [Sample("a", "web", $"{call}.50%", $"{call}MiB / 1GiB")] };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        var row = Assert.Single(model.LiveRows);
        var name = row.AccessibleName;
        var status = model.Status;
        var raised = new List<string?>();
        row.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        await clock.WhenPendingAsync(1);

        for (var read = 2; read <= 10; read++)
            await StepAsync(clock, reads, read);

        Assert.Equal("web, container ID a", name);
        Assert.Equal(name, row.AccessibleName);
        Assert.Equal(status, model.Status);
        Assert.DoesNotContain(nameof(LiveUsageRow.AccessibleName), raised);
        Assert.Contains(nameof(LiveUsageRow.CpuChartText), raised);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task RefreshIsOffWhileLiveIsOnWithItsReasonAndBackAfterTheStop()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        Assert.True(model.CanRead);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);

        Assert.False(model.CanRead);
        Assert.Equal(english.GetString("ResourceUsageLiveRefreshOff"), model.UnavailableReason);
        Assert.Equal(english.GetString("ResourceUsageLiveLockNote"), model.LiveLockNote);
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(1, reads.Calls);

        model.StopLive(LiveStopReason.Person);
        Assert.True(model.CanRead);
        Assert.Equal("", model.UnavailableReason);
        Assert.Equal("", model.LiveLockNote);
    }

    [Fact]
    public async Task ASnapshotReadAfterLiveTakesTheStatusLineAndTheListBack()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
        Assert.True(model.HasLiveRows);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));

        Assert.False(model.HasLiveRows);
        Assert.Equal(english.GetString("ResourceUsageRead"), model.Status);
        Assert.Equal(2, reads.Calls);
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, reads.Calls);
    }

    [Fact]
    public async Task TwoDialogsOneAfterTheOtherStartCleanAndLeaveNoTimerBehind()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);
        model.StopLive(LiveStopReason.DialogClosed);
        await clock.WhenPendingAsync(0);
        Assert.Equal(2, reads.Calls);

        model.LiveIntervalSeconds = 5;
        Assert.True(model.StartLive(target));
        Assert.Equal(3, reads.Calls);
        await clock.WhenPendingAsync(1);
        Assert.Single(model.LiveRows);
        Assert.Equal(1, model.LiveRows[0].CpuSeries.Count);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(3, reads.Calls);
        await StepAsync(clock, reads, 4, TimeSpan.FromMilliseconds(100));
        model.StopLive(LiveStopReason.DialogClosed);
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(4, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task InputKeepsTheTenMinuteLimitAwayAndSilenceEndsTheRunWithItsReason()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        model.PauseLive();
        await clock.WhenPendingAsync(1);

        clock.Advance(TimeSpan.FromMinutes(9));
        model.NoteLiveInput();
        clock.Advance(TimeSpan.FromMinutes(1));
        await clock.WhenPendingAsync(1);
        Assert.True(model.IsLive);

        clock.Advance(TimeSpan.FromMinutes(8) + TimeSpan.FromSeconds(59));
        Assert.True(model.IsLive);
        clock.Advance(TimeSpan.FromSeconds(1));
        await clock.WhenPendingAsync(0);

        Assert.False(model.IsLive);
        Assert.Equal(Format("ResourceUsageLiveStoppedInactive", 10), model.Status);
    }

    [Fact]
    public void ThePauseButtonSaysWhatItDoes()
    {
        var model = Create(new CountingReads(), new LiveClock(start));

        Assert.Equal("Pause", model.LivePauseButtonText);
        Assert.Equal("", model.LiveBusyNote);
        Assert.Equal("", model.LiveLockNote);
        Assert.Equal("", model.LiveEmptyNote);
    }

    private static ContainerResourceUsageViewModel Create(CountingReads reads, LiveClock clock) =>
        new(english, reads.ReadAsync, clock);

    private static void Eligible(ContainerResourceUsageViewModel model) =>
        model.UpdateContext(new(target, target, SessionState.Running, true));

    private static string Format(string key, int number) =>
        string.Format(CultureInfo.CurrentCulture, english.GetString(key), number);

    private static async Task StepAsync(LiveClock clock, CountingReads reads, int call, TimeSpan? by = null)
    {
        clock.Advance(by ?? TimeSpan.FromSeconds(2));
        await reads.CalledAsync(call);
        await clock.WhenPendingAsync(1);
    }

    private static IReadOnlyList<ContainerStatsSample> Rows(int call) =>
        [Sample("a", "web", "12.50%", $"{call}MiB / 1GiB")];

    private static ContainerStatsSample Sample(string id, string name, string cpu, string memory) =>
        new()
        {
            ID = id,
            Name = name,
            CPUPerc = cpu,
            MemUsage = memory,
            MemPerc = cpu,
            NetIO = "",
            BlockIO = "",
            PIDs = 0
        };

    /// <summary>
    /// A read that stays in flight until the test completes or fails it. Its task completes inline, so the view model
    /// has handled the end of a reading when the call returns.
    /// </summary>
    private sealed class ManualReads
    {
        private readonly object sync = new();
        private readonly List<TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>> calls = [];
        private TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls
        {
            get
            {
                lock (sync)
                    return calls.Count;
            }
        }

        public Task<IReadOnlyList<ContainerStatsSample>> ReadAsync(RuntimeSession session, CancellationToken token)
        {
            var result = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>();
            lock (sync)
            {
                calls.Add(result);
                var previous = started;
                started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                previous.TrySetResult();
            }
            return result.Task;
        }

        public void Complete(int call, IReadOnlyList<ContainerStatsSample> rows) => Result(call).TrySetResult(rows);

        public void Fail(int call) => Result(call).TrySetException(new IOException("The reading failed."));

        public async Task StartedAsync(int count)
        {
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (calls.Count >= count)
                        return;
                    wait = started.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        private TaskCompletionSource<IReadOnlyList<ContainerStatsSample>> Result(int call)
        {
            lock (sync)
                return calls[call - 1];
        }
    }

    /// <summary>The read of the view model. It counts its calls and answers as the test scripts it.</summary>
    private sealed class CountingReads
    {
        private readonly object sync = new();
        private TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;

        public int Calls
        {
            get
            {
                lock (sync)
                    return calls;
            }
        }

        public Func<int, IReadOnlyList<ContainerStatsSample>> Respond { get; set; } = Rows;

        public Task<IReadOnlyList<ContainerStatsSample>> ReadAsync(RuntimeSession session, CancellationToken token)
        {
            int call;
            lock (sync)
            {
                call = ++calls;
                var previous = called;
                called = new(TaskCreationOptions.RunContinuationsAsynchronously);
                previous.TrySetResult();
            }
            return Task.FromResult(Respond(call));
        }

        public async Task CalledAsync(int call)
        {
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (calls >= call)
                        return;
                    wait = called.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }
}
