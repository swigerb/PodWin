using System.Globalization;
using System.Runtime.CompilerServices;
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
            [("Session", "PodWin"), ("Session ID", "70"), ("Interval", "About every 5 seconds")],
            consent.Fields.Select(field => (field.Label, field.Value)));
        Assert.Contains("about every 5 seconds until you stop it", consent.Explanation);
        Assert.Contains("uses CPU and can keep the session's VM awake", consent.Explanation);
        // The confirmation is its own dialog, so "this dialog" would mean the confirmation. The rule is about the one that
        // the person turned live usage on in.
        Assert.Contains("when you close the Resource usage dialog", consent.Explanation);
        Assert.DoesNotContain("this dialog", consent.Explanation);
        Assert.Contains("minimized", consent.Explanation);
        Assert.Contains("when a reading fails", consent.Explanation);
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

        // The confirmation said about every 2 seconds. Another interval chosen after it must not start under it.
        Assert.Contains("about every 2 seconds", model.LiveConsent(target).Explanation);
        model.LiveIntervalSeconds = 5;
        Assert.False(model.StartLive(target));
        Assert.Equal(0, reads.Calls);
        Assert.False(model.IsLive);

        // A new confirmation names the new interval, and that one starts.
        Assert.Contains("about every 5 seconds", model.LiveConsent(target).Explanation);
        Assert.True(model.StartLive(target));
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Calls);
        await StepAsync(clock, reads, 2, TimeSpan.FromMilliseconds(100));
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task CancelConfirmsNothingAndAConfirmationNamesTheExactSessionButStartsNothingYet()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        model.LiveIntervalSeconds = 5;
        ConsentContent? shown = null;

        // Cancel: the confirmation is on screen before any reading, and nothing reads after it.
        Assert.Null(await model.ConfirmLiveAsync((content, _) =>
        {
            shown = content;
            Assert.Equal(0, reads.Calls);
            return Task.FromResult(false);
        }, default));
        Assert.Equal("Turn on live usage for 'PodWin' (ID 70)?", shown!.Title);
        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);

        // Confirm: the answer is the exact session that was read out, and still nothing runs. The dialog that opens next
        // starts it once its status line is on screen.
        var confirmed = await model.ConfirmLiveAsync((content, _) =>
        {
            Assert.Equal(0, reads.Calls);
            Assert.Contains("about every 5 seconds", content.Explanation);
            return Task.FromResult(true);
        }, default);
        Assert.Equal(target, confirmed);
        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);

        // It starts at the interval the confirmation named, and the first reading comes at once.
        Assert.True(model.StartLive(confirmed!));
        Assert.True(model.IsLive);
        Assert.Equal(1, reads.Calls);
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Calls);
        model.StopLive(LiveStopReason.Person);
    }

    // The status line of a dialog takes the text that it shows when it opens for old news, so "Live usage is on" must be
    // a change that happens after the dialog is on screen. The confirmation, which is shown while the dialog is hidden,
    // changes nothing that the dialog shows.
    [Fact]
    public async Task TheConfirmationChangesNothingTheDialogShowsAndOnlyTheStartSaysThatLiveUsageIsOn()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        var status = model.Status;
        var raised = new List<string?>();
        model.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        var confirmed = await model.ConfirmLiveAsync((_, _) => Task.FromResult(true), default);

        Assert.Equal(status, model.Status);
        Assert.DoesNotContain(nameof(ContainerResourceUsageViewModel.Status), raised);
        Assert.DoesNotContain(nameof(ContainerResourceUsageViewModel.IsLive), raised);

        Assert.True(model.StartLive(confirmed!));
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);
        Assert.Contains(nameof(ContainerResourceUsageViewModel.Status), raised);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    // The window turns the switch off, and a harness that follows a run reads "off" as "the run ended". Whatever is said
    // about the switch while a run starts says that it is on.
    [Fact]
    public async Task NothingSaysThatTheSwitchIsOffWhileARunStartsSoNoOneTakesTheStartForAnEnd()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);
        var told = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.IsLive))
                told.Add(model.IsLive);
        };

        Assert.True(model.StartLive(target));
        await clock.WhenPendingAsync(1);

        Assert.NotEmpty(told);
        Assert.All(told, isLive => Assert.True(isLive));
        model.StopLive(LiveStopReason.Person);
        Assert.False(told[^1]);
    }

    [Fact]
    public async Task NothingIsAskedWhereNothingCanStart()
    {
        var model = Create(new CountingReads(), new LiveClock(start));
        var asked = false;

        Assert.Null(await model.ConfirmLiveAsync((_, _) =>
        {
            asked = true;
            return Task.FromResult(true);
        }, default));

        Assert.False(asked);
        Assert.False(model.IsLive);
    }

    [Fact]
    public async Task ASessionOrAnIntervalThatChangedAfterTheConfirmationStartsNothing()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads();
        var model = Create(reads, clock);
        Eligible(model);

        // The session changed while the confirmation was open, or while the dialog was reopening: the start refuses it.
        var confirmed = await model.ConfirmLiveAsync((_, _) =>
        {
            model.UpdateContext(new(target, target, SessionState.Stopped, true));
            return Task.FromResult(true);
        }, default);
        Assert.False(model.StartLive(confirmed!));
        Eligible(model);
        confirmed = await model.ConfirmLiveAsync((_, _) => Task.FromResult(true), default);
        model.LiveIntervalSeconds = 5;
        Assert.False(model.StartLive(confirmed!));

        Assert.False(model.IsLive);
        Assert.Equal(0, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AClosingWindowConfirmsNothingBeforeOrAfterTheConfirmation()
    {
        var reads = new CountingReads();
        var model = Create(reads, new LiveClock(start));
        Eligible(model);
        using var before = new CancellationTokenSource();
        before.Cancel();
        using var during = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.ConfirmLiveAsync(
            (_, _) => throw new InvalidOperationException("Nothing is asked of a closing window."), before.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.ConfirmLiveAsync(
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
        Assert.Equal("About every 5 seconds", model.LiveConsentSummary);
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
    public async Task AFailedReadingEndsLiveUsageKeepsTheLastValuesMarkedOldAndTellsTheRealCauseOnce()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call) };
        var model = Create(reads, clock);
        Eligible(model);
        var looks = CountLooks(model);
        var spoken = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            // What a live region sees: a change of the text, not a repeated notification of the same text.
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.Status) &&
                (spoken.Count == 0 || spoken[^1] != model.Status))
                spoken.Add(model.Status);
        };

        model.StartLive(target);
        Assert.False(model.IsStale);
        var captured = model.CaptureTime;
        await clock.WhenPendingAsync(1);
        var ended = WhenLiveEndsAsync(model);
        clock.Advance(TimeSpan.FromSeconds(2));
        await ended;

        // The values stay, marked old by the silent bar. The status line names the real cause once, and the cause is
        // the failed reading, not a changed session, although Core no longer confirms the session either.
        Assert.False(model.IsLive);
        Assert.True(model.IsStale);
        Assert.True(model.IsLiveValuesOld);
        Assert.False(model.IsSnapshotStale);
        Assert.Equal(captured, model.CaptureTime);
        Assert.Equal("web", Assert.Single(model.LiveRows).Name);
        Assert.Equal("12.50%", model.LiveRows[0].Cpu);
        Assert.Equal(
            [Format("ResourceUsageLiveStarted", 2), english.GetString("ResourceUsageLiveStoppedFailed")], spoken);
        // As in Core: the session is no longer confirmed, the window looked again once, and Refresh and the switch are off.
        Assert.Equal(SessionState.Unknown, reads.Owner.State);
        Assert.Equal(1, looks.Value);
        Assert.False(model.CanRead);
        Assert.False(model.CanToggleLive);
        // Nothing tries again, by itself or on a timer.
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AFailedReadingEndsTheRunAlsoWhenThePersonCanStillSeeTheSessionRunningAndTheSwitchWorksAgain()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads
        {
            Respond = call => call >= 2 ? throw new IOException("failed") : Rows(call),
            FailureDropsProof = false
        };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        var ended = WhenLiveEndsAsync(model);
        clock.Advance(TimeSpan.FromSeconds(2));
        await ended;

        // The decision does not depend on what Core remembers: a failed reading ends the run, and there is no retry.
        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);

        // The session is still confirmed, so the person can turn live usage on again. That is a new run.
        Assert.True(model.CanToggleLive);
        reads.Respond = Rows;
        Assert.True(model.StartLive(target));
        Assert.Equal(3, reads.Calls);
        Assert.False(model.IsStale);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public void AFirstReadingThatFailsEndsTheRunWithNoValuesAndNothingIsCalledOld()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = _ => throw new IOException("failed") };
        var model = Create(reads, clock);
        Eligible(model);

        model.StartLive(target);

        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
        Assert.False(model.HasRows);
        Assert.False(model.IsStale);
        Assert.False(model.IsLiveValuesOld);
        Assert.Equal(1, reads.Calls);
        Assert.Equal(0, clock.PendingTimers);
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
    public async Task ABusyOwnerForManyTurnsNeverEndsTheRun()
    {
        var clock = new LiveClock(start);
        var reads = new CountingReads { Respond = _ => throw new SessionOperationBusyException() };
        var model = Create(reads, clock);
        Eligible(model);
        model.StartLive(target);
        await clock.WhenPendingAsync(1);
        for (var read = 2; read <= 8; read++)
            await StepAsync(clock, reads, read);

        // A turn that finds PodWin busy is no failure: the proof stays, nothing is old, and nothing ends.
        Assert.True(model.IsLive);
        Assert.False(model.IsLivePaused);
        Assert.False(model.IsStale);
        Assert.Equal(SessionState.Running, reads.Owner.State);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);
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
        var ended = WhenLiveEndsAsync(model);
        clock.Advance(TimeSpan.FromSeconds(2));
        await ended;

        // A failed reading and the end that it caused were told by the status line alone.
        Assert.True(model.IsStale);
        Assert.True(model.IsLiveValuesOld);
        Assert.DoesNotContain(true, speaking);

        // The person checks the session, as the text says, and Core confirms it again. A snapshot read then takes the
        // status line back, and the warning is the snapshot's again.
        reads.Owner.Recover();
        Eligible(model);
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(false), default));
        Assert.True(model.IsSnapshotStale);
        Assert.False(model.IsLiveValuesOld);
    }

    [Theory]
    [InlineData(LiveStopReason.Person)]
    [InlineData(LiveStopReason.DialogClosed)]
    [InlineData(LiveStopReason.WindowMinimized)]
    public async Task AStopDuringAReadLeavesTheReadAloneAndKeepsItsValuesOut(LiveStopReason reason)
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        model.StopLive(reason);

        // Canceling a read would make Core forget that the session is running. The read ends by itself.
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Empty(model.LiveRows);
        Assert.False(model.IsLive);
        var status = model.Status;
        reads.Complete(1, Rows(1));
        Assert.Empty(model.LiveRows);
        Assert.False(model.HasRows);
        Assert.Equal(status, model.Status);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Theory]
    [InlineData(SessionState.Stopped, false)]
    [InlineData(SessionState.Unknown, false)]
    [InlineData(SessionState.Stopped, true)]
    [InlineData(SessionState.Unknown, true)]
    public async Task ASessionThatNoLongerRunsCancelsTheReadingSoNobodyWaitsForItAlsoWhenTheDialogClosedFirst(
        SessionState now, bool dialogClosedFirst)
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        if (dialogClosedFirst)
        {
            // As a person does: the dialog closes, which ends the run and leaves the reading alone, and then the session ends.
            model.DialogClosed(steppedAside: false);
            Assert.False(reads.TokenOf(1).IsCancellationRequested);
        }

        model.UpdateContext(new(target, target, now, true));

        // A hung reading would otherwise hold up whatever waits for the session. The proof that it runs is gone anyway.
        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        Assert.False(model.IsLive);
        // The first reason stays: a run that ended with its dialog does not claim that the session changed.
        Assert.Equal(
            english.GetString(dialogClosedFirst ? "ResourceUsageLiveStoppedDialogClosed" : "ResourceUsageLiveStoppedSessionChanged"),
            model.Status);
        Assert.Empty(model.LiveRows);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task ASessionThatStillRunsKeepsItsReadingWhenOnlyTheConnectionChanged()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        // The person disconnected. The owner still runs, and canceling its reading would make Core forget that.
        model.UpdateContext(new(null, target, SessionState.Running, true));

        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedSessionChanged"), model.Status);
        reads.Complete(1, Rows(1));
        Assert.Empty(model.LiveRows);
    }

    // The order of a person who closes PodWin with the dialog open, which is the order of the window: the dialog closes
    // first, and its run ends and leaves the reading alone. Then the window asks for the close. A reading that is stuck
    // holds the owner gate, and the close waits for that gate before it asks anything, so the reading is what must end.
    [Fact]
    public async Task ClosingPodWinLeavesAReadingAloneThatEndsWithinItsTwoSecondsSoDecliningTheCloseLosesNothing()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        var closeWaitsForIt = reads.EndedAsync(1);

        model.DialogClosed(steppedAside: false);
        Assert.False(model.IsLive);
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        model.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);

        // A normal reading ends within a second or two, by itself.
        clock.Advance(TimeSpan.FromMilliseconds(1_500));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        reads.Complete(1, Rows(1));
        await closeWaitsForIt.WaitAsync(TimeSpan.FromSeconds(10));
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(SessionState.Running, reads.Owner.State);
        // The person declines to close. The window looks at the session again, and there is nothing to repair.
        Eligible(model);
        Assert.True(model.CanRead);
        Assert.Empty(model.LiveRows);
    }

    // PodWin was asked to close, and the reading that outlived its dialog got its grace. The person declines before the grace
    // is over, so PodWin stays and the reading is not on the clock of that close any more. It ends in its own time, after
    // the two seconds, and Core keeps the proof that the session runs.
    [Fact]
    public async Task DecliningTheCloseTakesTheGraceBackSoASlowReadingThatEndsAfterTwoSecondsIsNotCanceled()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        var readingEnds = reads.EndedAsync(1);

        model.DialogClosed(steppedAside: false);
        model.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(1, clock.PendingTimers);

        // The run ended with its dialog, so the reading is reached through the last run.
        Assert.False(model.IsLive);
        model.KeepLiveReading();
        Assert.Equal(0, clock.PendingTimers);

        // The grace would have ended at two seconds. The reading ends at two and a half.
        clock.Advance(TimeSpan.FromMilliseconds(1_500));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        reads.Complete(1, Rows(1));
        await readingEnds.WaitAsync(TimeSpan.FromSeconds(10));
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(SessionState.Running, reads.Owner.State);
        Assert.Empty(model.LiveRows);
    }

    [Fact]
    public async Task ClosingPodWinCancelsAReadingThatHangsAfterTwoSecondsAndTheCloseGoesOn()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        var closeWaitsForIt = reads.EndedAsync(1);

        model.DialogClosed(steppedAside: false);
        model.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.False(closeWaitsForIt.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        // The close was waiting for this reading, and it goes on.
        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        await closeWaitsForIt.WaitAsync(TimeSpan.FromSeconds(10));
        // Core forgets that the session runs after a canceled reading, as the fake does too.
        Assert.Equal(SessionState.Unknown, reads.Owner.State);
        Assert.Empty(model.LiveRows);
        Assert.Equal(0, clock.PendingTimers);

        // The person declines to close. The window looks again, and the page says that the session is unconfirmed.
        var unconfirmed = english.GetString("ResourceUsageOwnerNotRunning");
        model.UpdateContext(new(target, target, reads.Owner.State, true, unconfirmed));
        Assert.False(model.CanRead);
        Assert.Equal(unconfirmed, model.UnavailableReason);
        // Checking the session confirms it, and reading works again without anything else.
        reads.Owner.Recover();
        Eligible(model);
        Assert.True(model.CanRead);
        Assert.Equal("", model.UnavailableReason);
    }

    // A reading can outlive its dialog. The person closed the dialog, and a long time later PodWin is asked to close: the
    // grace is two seconds from that request, and nothing before it cancels anything.
    [Fact]
    public async Task TheGraceStartsWhenPodWinIsAskedToCloseNotWhenTheDialogClosed()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        model.DialogClosed(steppedAside: false);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);

        model.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
    }

    [Fact]
    public async Task ConfirmingTheCloseCancelsAReadingAtOnceAlsoWhenTheDialogClosedFirstAndAnEarlierRunStaysOut()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        // An earlier run ended in the ordinary way and its reading ended by itself.
        await Task.Run(() => model.StartLive(target));
        model.StopLive(LiveStopReason.DialogClosed);
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        reads.Complete(1, Rows(1));

        // The dialog of the second run closes first, and then the person confirms that PodWin may close.
        await Task.Run(() => model.StartLive(target));
        model.DialogClosed(steppedAside: false);
        Assert.False(reads.TokenOf(2).IsCancellationRequested);
        model.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.Now);

        // The window said that PodWin is closing, and nobody waits for a reading that may hang.
        Assert.True(reads.TokenOf(2).IsCancellationRequested);
        Assert.False(model.IsLive);
        Assert.Empty(model.LiveRows);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AnOrdinaryStopNeverCancelsAReadingWhateverTheLastRunDid()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        model.DialogClosed(steppedAside: false);

        // Nothing ordinary reaches into a run that has ended: not a second stop, not a stop of another reason.
        model.StopLive(LiveStopReason.DialogClosed);
        model.StopLive(LiveStopReason.Person);
        model.StopLive(LiveStopReason.WindowMinimized, ReadingCancellation.Never);
        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(SessionState.Running, reads.Owner.State);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedDialogClosed"), model.Status);
        reads.Complete(1, Rows(1));
    }

    [Fact]
    public async Task AReadingThatEndsAfterLiveUsageWasTurnedOffAndOnAgainLandsInNoRowAndNoChartOfTheNewRun()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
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
        var model = CreateManual(reads, clock);
        Eligible(model);
        var looks = CountLooks(model);
        await Task.Run(() => model.StartLive(target));
        model.StopLive(LiveStopReason.Person);
        await Task.Run(() => model.StartLive(target));
        reads.Complete(2, Rows(2));

        // This failure did not drop the proof in Core. It belongs to the first run, and nothing in the second shows it.
        reads.Fail(1, dropProof: false);

        Assert.True(model.IsLive);
        Assert.False(model.IsStale);
        Assert.False(model.IsLiveValuesOld);
        Assert.Equal(Format("ResourceUsageLiveStarted", 2), model.Status);
        Assert.Equal("web", Assert.Single(model.LiveRows).Name);
        // Core's state is not about a run, so the window still looks again.
        Assert.Equal(1, looks.Value);
        await clock.WhenPendingAsync(1);
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AReadingOfAnEarlierRunThatFailsAndDropsTheProofEndsTheNewRunForTheSessionNotForAFailure()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));
        model.StopLive(LiveStopReason.Person);
        await Task.Run(() => model.StartLive(target));
        reads.Complete(2, Rows(2));

        // This one did drop the proof, as Core does. The new run really lost its session, and it says that.
        reads.Fail(1, dropProof: true);

        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedSessionChanged"), model.Status);
        Assert.NotEqual(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
    }

    [Fact]
    public async Task AReadingThatEndsWhileLiveUsageIsPausedIsDroppedBecauseThePausedRunSaysItDoesNotRead()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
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
        // The run wakes on its own thread after Resume, so its rows are certain only once it waits for the next reading.
        await clock.WhenPendingAsync(1);
        Assert.Equal([12.5], Assert.Single(model.LiveRows).CpuSeries.Values.ToArray());
        model.StopLive(LiveStopReason.Person);
    }

    [Fact]
    public async Task AReadingThatFailsWhileLiveUsageIsPausedStillEndsTheRun()
    {
        var clock = new LiveClock(start);
        var reads = new ManualReads();
        var model = CreateManual(reads, clock);
        Eligible(model);
        await Task.Run(() => model.StartLive(target));

        model.PauseLive();
        reads.Fail(1, dropProof: true);

        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Theory]
    [InlineData(LiveStopReason.Person, "ResourceUsageLiveStoppedPerson")]
    [InlineData(LiveStopReason.DialogClosed, "ResourceUsageLiveStoppedDialogClosed")]
    [InlineData(LiveStopReason.WindowMinimized, "ResourceUsageLiveStoppedMinimized")]
    [InlineData(LiveStopReason.SessionChanged, "ResourceUsageLiveStoppedSessionChanged")]
    [InlineData(LiveStopReason.Inactive, "ResourceUsageLiveStoppedInactive")]
    [InlineData(LiveStopReason.ReadingFailed, "ResourceUsageLiveStoppedFailed")]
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
        // The longer steps are behind Details for the two stops that lead back through the session, and nowhere else.
        Assert.Equal(
            reason is LiveStopReason.ReadingFailed or LiveStopReason.SessionChanged ? english.GetString(key + "Details") : "",
            model.LiveStatusDetails);
        Assert.Equal(model.LiveStatusDetails.Length > 0 || model.IsStale, model.HasUsageDetails);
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
            Assert.Matches("(?i)(turn it on again|check the session, then read again)", english.GetString(key));
        Assert.Contains("connect or check the session", english.GetString("ResourceUsageLiveStoppedSessionChangedDetails"));
        // A failed reading also loses the session in Core, so the way forward is the way back through the session.
        var failed = english.GetString("ResourceUsageLiveStoppedFailed");
        Assert.StartsWith("Live usage stopped because a reading failed.", failed);
        Assert.Contains("Check the session, then read again.", failed);
        var steps = english.GetString("ResourceUsageLiveStoppedFailedDetails");
        Assert.Contains("check the session", steps);
        Assert.Contains("Read resource usage", steps);
        Assert.Contains("turn live usage on again", steps);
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
        Assert.Equal(Format("ResourceUsageLiveLimits", 10), model.LiveLimitsNote);
        Assert.True(model.HasUsageDetails);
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
        // The last timer is gone a moment before the run has ended. On a busy PC that moment can be long.
        for (var i = 0; i < 400 && model.IsLive; i++)
            await Task.Delay(25);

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

    private static ContainerResourceUsageViewModel Create(CountingReads reads, LiveClock clock)
    {
        var model = new ContainerResourceUsageViewModel(english, reads.ReadAsync, clock);
        // As the window does after a failed reading: it looks at the owner again.
        model.RefreshContext = () => model.UpdateContext(new(target, target, reads.Owner.State, true));
        return model;
    }

    private static ContainerResourceUsageViewModel CreateManual(ManualReads reads, LiveClock clock)
    {
        var model = new ContainerResourceUsageViewModel(english, reads.ReadAsync, clock);
        model.RefreshContext = () => model.UpdateContext(new(target, target, reads.Owner.State, true));
        return model;
    }

    private static StrongBox<int> CountLooks(ContainerResourceUsageViewModel model)
    {
        var looks = new StrongBox<int>();
        var refresh = model.RefreshContext!;
        model.RefreshContext = () =>
        {
            looks.Value++;
            refresh();
        };
        return looks;
    }

    // Ends when live usage is no longer on. A run that never ends fails the test after ten seconds.
    private static Task WhenLiveEndsAsync(ContainerResourceUsageViewModel model)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerResourceUsageViewModel.IsLive) && !model.IsLive)
                ended.TrySetResult();
        };
        return ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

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
    /// The owner as Core keeps it. A reading that got in and then fails, or is canceled, drops the proof that the
    /// session runs. A reading that is refused as busy never got in, so the proof stays.
    /// </summary>
    private sealed class CoreOwner
    {
        private int state = (int)SessionState.Running;

        public SessionState State => (SessionState)Volatile.Read(ref state);

        public void DropProof() => Volatile.Write(ref state, (int)SessionState.Unknown);

        /// <summary>The person checked the session, and Core confirmed that it runs.</summary>
        public void Recover() => Volatile.Write(ref state, (int)SessionState.Running);
    }

    /// <summary>
    /// A read that stays in flight until the test completes or fails it, or its token is canceled. Its task completes
    /// inline, so the view model has handled the end of a reading when the call returns. A canceled or failed reading
    /// drops the proof in Core, unless the test says that this failure did not.
    /// </summary>
    private sealed class ManualReads
    {
        private readonly object sync = new();
        private readonly List<(TaskCompletionSource<IReadOnlyList<ContainerStatsSample>> Result, CancellationToken Token)> calls = [];
        private TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CoreOwner Owner { get; } = new();

        public int Calls
        {
            get
            {
                lock (sync)
                    return calls.Count;
            }
        }

        public CancellationToken TokenOf(int call)
        {
            lock (sync)
                return calls[call - 1].Token;
        }

        public Task<IReadOnlyList<ContainerStatsSample>> ReadAsync(RuntimeSession session, CancellationToken token)
        {
            var result = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>();
            lock (sync)
            {
                calls.Add((result, token));
                var previous = started;
                started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                previous.TrySetResult();
            }
            token.Register(() =>
            {
                Owner.DropProof();
                result.TrySetCanceled(token);
            });
            return result.Task;
        }

        public void Complete(int call, IReadOnlyList<ContainerStatsSample> rows) =>
            EndHere(() => Result(call).TrySetResult(rows));

        /// <summary>Ends when the reading is over, however it ended. It is what a close waits for in Core: the gate.</summary>
        public Task EndedAsync(int call) => Result(call).Task.ContinueWith(
            static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        public void Fail(int call, bool dropProof)
        {
            if (dropProof)
                Owner.DropProof();
            EndHere(() => Result(call).TrySetException(new IOException("The reading failed.")));
        }

        /// <summary>
        /// Ends a reading so that the view model has handled it when this returns. A test can still be on a thread with
        /// the synchronization context of xUnit, and there .NET queues what waits for the reading instead of running it.
        /// </summary>
        private static void EndHere(Action end)
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                end();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
            }
        }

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
                return calls[call - 1].Result;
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

        public CoreOwner Owner { get; } = new();

        /// <summary>True as in Core: a failed reading that got in drops the proof. False for a failure that did not.</summary>
        public bool FailureDropsProof { get; set; } = true;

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
            try
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Respond(call));
            }
            catch (SessionOperationBusyException)
            {
                throw;
            }
            catch
            {
                if (FailureDropsProof)
                    Owner.DropProof();
                throw;
            }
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
