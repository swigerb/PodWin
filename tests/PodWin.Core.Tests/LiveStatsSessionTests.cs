using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Live usage runs on a clock that the test moves by hand (#342). Nothing sleeps: every wait ends when the session or the
// clock reaches the state the test waits for, and the steps are small enough that no wait depends on thread timing.
public sealed class LiveStatsSessionTests
{
    private static readonly DateTimeOffset start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan twoSeconds = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task NothingIsScheduledUntilTheRunStartsAndAnUnstartedSessionNeverReads()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = new LiveStatsSession(clock, twoSeconds, reads.ReadAsync);

        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(0, reads.Started);
        Assert.Equal(0, clock.PendingTimers);
        Assert.Equal(LiveRunState.Stopped, session.State);
    }

    [Fact]
    public async Task TheFirstReadComesAtOnceAndEachNextOneAnIntervalAfterTheLastEnded()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        await clock.WhenPendingAsync(1);

        clock.Advance(TimeSpan.FromMilliseconds(1_900));
        Assert.Equal(1, reads.Started);

        for (var read = 2; read <= 6; read++)
        {
            clock.Advance(read == 2 ? TimeSpan.FromMilliseconds(100) : twoSeconds);
            await reads.StartedAsync(read);
            await clock.WhenPendingAsync(1);
        }

        Assert.Equal(6, reads.Started);
        Assert.Equal(6, session.SucceededReads);
        Assert.Equal(LiveRunState.Running, session.State);
    }

    [Fact]
    public async Task ASlowReadDelaysTheNextOneAndReadsNeverOverlap()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);

        // Ten seconds pass while the first read is still running. No second read starts beside it.
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(1, reads.Started);
        Assert.Equal(0, clock.PendingTimers);

        reads.Complete(1, LiveReadOutcome.Succeeded);
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(1_900));
        Assert.Equal(1, reads.Started);

        clock.Advance(TimeSpan.FromMilliseconds(100));
        await reads.StartedAsync(2);
        Assert.Equal(1, reads.MaxInFlight);
        reads.Complete(2, LiveReadOutcome.Succeeded);
        await clock.WhenPendingAsync(1);
    }

    [Fact]
    public async Task AFiveSecondIntervalWaitsFiveSeconds()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads, TimeSpan.FromSeconds(5));
        await clock.WhenPendingAsync(1);

        clock.Advance(TimeSpan.FromMilliseconds(4_900));
        Assert.Equal(1, reads.Started);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await reads.StartedAsync(2);
    }

    [Fact]
    public async Task ASkippedTurnIsNeitherAFailureNorASuccessAndTheRunKeepsGoing()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Skipped);
        await using var session = await StartedAsync(clock, reads);
        await clock.WhenPendingAsync(1);

        for (var read = 2; read <= 8; read++)
            await StepAsync(clock, reads, read);

        Assert.Equal(8, session.SkippedTurns);
        Assert.Equal(0, session.SucceededReads);
        Assert.Equal(LiveRunState.Running, session.State);
        Assert.Null(session.StopReason);
    }

    [Fact]
    public async Task AFailedReadingEndsTheRunAtOnceAndNothingReadsAgain()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded, LiveReadOutcome.Failed);
        await using var session = await StartedAsync(clock, reads);
        var stopped = StoppedSignal(session);
        var transitions = Record(session);
        await clock.WhenPendingAsync(1);

        clock.Advance(twoSeconds);

        Assert.Equal(LiveStopReason.ReadingFailed, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        Assert.Equal(LiveRunState.Stopped, session.State);
        Assert.Equal(LiveStopReason.ReadingFailed, session.StopReason);
        Assert.Equal(1, session.SucceededReads);
        // One end, once. A retry would be a second reading, and Core could not admit it.
        Assert.Equal(
            [(LiveRunState.Stopped, (LiveStopReason?)LiveStopReason.ReadingFailed)],
            transitions.Select(transition => (transition.State, transition.StopReason)));
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, reads.Started);
    }

    [Fact]
    public async Task AReadThatThrowsEndsTheRunLikeAFailedReading()
    {
        var clock = new LiveClock(start);
        var calls = 0;
        await using var session = new LiveStatsSession(clock, twoSeconds, _ =>
        {
            calls++;
            throw new InvalidOperationException("The reading failed.");
        });
        var stopped = StoppedSignal(session);

        await Task.Run(session.Start);

        Assert.Equal(LiveStopReason.ReadingFailed, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, calls);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task ASkippedTurnBeforeAFailureDoesNotHideItAndEndsNothingByItself()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Skipped, LiveReadOutcome.Skipped, LiveReadOutcome.Failed);
        await using var session = await StartedAsync(clock, reads);
        var stopped = StoppedSignal(session);
        await clock.WhenPendingAsync(1);
        await StepAsync(clock, reads, 2);

        Assert.Equal(LiveRunState.Running, session.State);
        clock.Advance(twoSeconds);

        Assert.Equal(LiveStopReason.ReadingFailed, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        Assert.Equal(2, session.SkippedTurns);
    }

    [Fact]
    public async Task AFailedReadingThatEndsWhileThePersonPausedStillEndsTheRun()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        var stopped = StoppedSignal(session);
        await reads.StartedAsync(1);

        session.Pause();
        reads.Complete(1, LiveReadOutcome.Failed);

        Assert.Equal(LiveStopReason.ReadingFailed, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        await clock.WhenPendingAsync(0);
    }

    [Fact]
    public async Task APersonPauseStopsReadingAndResumeReadsAtOnce()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        await clock.WhenPendingAsync(1);

        session.Pause();
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(1, reads.Started);
        Assert.Equal(LiveRunState.Paused, session.State);

        session.Resume();
        await reads.StartedAsync(2);
        await clock.WhenPendingAsync(1);
        clock.Advance(twoSeconds);
        await reads.StartedAsync(3);
    }

    [Fact]
    public async Task APauseDuringAReadLetsItEndAndReadsNothingMore()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);

        session.Pause();
        reads.Complete(1, LiveReadOutcome.Succeeded);
        await clock.WhenPendingAsync(1);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(1, reads.Started);
        Assert.Equal(LiveRunState.Paused, session.State);
        session.Resume();
        await reads.StartedAsync(2);
    }

    [Fact]
    public async Task APauseThatIsResumedAtOnceDoesNotLeaveTheRunAsleep()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        await clock.WhenPendingAsync(1);

        session.Pause();
        session.Resume();

        await reads.StartedAsync(2);
        await clock.WhenPendingAsync(1);
        Assert.Equal(LiveRunState.Running, session.State);
    }

    [Fact]
    public async Task TenMinutesWithoutInputStopAPausedRunButNotOneSecondBefore()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        var stopped = StoppedSignal(session);
        await clock.WhenPendingAsync(1);
        session.Pause();
        await clock.WhenPendingAsync(1);

        clock.Advance(LiveStatsSession.InactivityLimit - TimeSpan.FromTicks(1));
        Assert.Equal(LiveRunState.Paused, session.State);
        clock.Advance(TimeSpan.FromTicks(1));

        Assert.Equal(LiveStopReason.Inactive, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task TenMinutesWithoutInputStopARunningRunAndItReadsNothingAfterThat()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads, TimeSpan.FromMinutes(4));
        var stopped = StoppedSignal(session);
        await clock.WhenPendingAsync(1);

        await StepAsync(clock, reads, 2, TimeSpan.FromMinutes(4));
        await StepAsync(clock, reads, 3, TimeSpan.FromMinutes(4));
        clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(LiveStopReason.Inactive, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(3, reads.Started);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task InputMovesTheTenMinuteLimitForward()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads, TimeSpan.FromMinutes(30));
        var stopped = StoppedSignal(session);
        await clock.WhenPendingAsync(1);

        clock.Advance(TimeSpan.FromMinutes(9));
        session.NoteInput();
        clock.Advance(TimeSpan.FromMinutes(1));
        await clock.WhenPendingAsync(1);
        Assert.Equal(LiveRunState.Running, session.State);

        clock.Advance(TimeSpan.FromMinutes(8) + TimeSpan.FromSeconds(59));
        Assert.Equal(LiveRunState.Running, session.State);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(LiveStopReason.Inactive, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
    }

    [Theory]
    [InlineData(LiveStopReason.Person)]
    [InlineData(LiveStopReason.DialogClosed)]
    [InlineData(LiveStopReason.WindowMinimized)]
    [InlineData(LiveStopReason.SessionChanged)]
    [InlineData(LiveStopReason.Inactive)]
    [InlineData(LiveStopReason.ReadingFailed)]
    public async Task EachPushedStopReasonEndsTheRunLeavesTheReadAloneAndSchedulesNothing(LiveStopReason reason)
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);
        await reads.StartedAsync(1);

        session.Stop(reason);

        Assert.Equal(LiveRunState.Stopped, session.State);
        Assert.Equal(reason, session.StopReason);
        // Canceling a read would make Core forget that the session is running, so an ordinary stop never cancels one.
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        var stop = Assert.Single(transitions, transition => transition.State == LiveRunState.Stopped);
        Assert.Equal(reason, stop.StopReason);
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, reads.Started);
        reads.Complete(1, LiveReadOutcome.Succeeded);
    }

    [Fact]
    public async Task AStopThatSaysNothingIsLeftToProtectCancelsTheReadAndTheRunEndsWithoutWaitingForIt()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);
        await reads.StartedAsync(1);

        session.Stop(LiveStopReason.SessionChanged, ReadingCancellation.Now);

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(LiveRunState.Stopped, session.State);
        // The read honors its token, so the loop ends by itself. Nothing completes the read, and nothing waits for ever.
        await session.StopAsync(LiveStopReason.Person).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(LiveStopReason.SessionChanged, session.StopReason);
        Assert.Equal(0, session.SucceededReads);
        var stop = Assert.Single(transitions);
        Assert.Equal(LiveStopReason.SessionChanged, stop.StopReason);
        Assert.Equal(0, clock.PendingTimers);
    }

    // PodWin is closing and the person has not decided yet. A normal reading ends within a second or two, so it gets its
    // two seconds, and Core keeps the proof that the session runs if the person then decides to stay.
    [Fact]
    public async Task AReadingThatEndsWithinItsGraceIsNeverCanceledAndLeavesNothingToCancelLater()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);

        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);

        // The run is over at once. The reading is still going, with the grace as its own clock.
        Assert.Equal(LiveRunState.Stopped, session.State);
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(1, clock.PendingTimers);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);

        reads.Complete(1, LiveReadOutcome.Succeeded);
        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromHours(1));

        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(0, session.SucceededReads);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AReadingThatHangsIsCanceledWhenItsGraceEndsAndTheLoopEndsWithoutWaitingForIt()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);

        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        // The reading honors its token, so the loop ends by itself and nothing completes the reading.
        await session.StopAsync(LiveStopReason.Person).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(LiveStopReason.DialogClosed, session.StopReason);
        Assert.Equal(0, session.SucceededReads);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AskingAgainDoesNotGiveTheReadingMoreTime()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(TimeSpan.FromMilliseconds(1_500));

        // A second close request, or the dialog's own end after the window's: the first request started the clock.
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        Assert.Equal(1, clock.PendingTimers);
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(500));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
    }

    // The person declined, and a reading that still hangs is not protected from a later close: the next request is a new one.
    [Fact]
    public async Task ACloseThatIsAskedAgainAfterADeclineStartsANewGraceAndTheDeclineLeftNoClockBehind()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(TimeSpan.FromSeconds(1));

        session.KeepReading();
        Assert.Equal(0, clock.PendingTimers);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);

        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        Assert.Equal(1, clock.PendingTimers);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
    }

    [Fact]
    public async Task ConfirmingTheCloseDuringTheGraceCancelsAtOnce()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);

        // The person said yes: the proof that the session runs no longer matters, and nobody waits out the rest.
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.Now);

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        await session.StopAsync(LiveStopReason.Person).WaitAsync(TimeSpan.FromSeconds(10));
        await clock.WhenPendingAsync(0);
    }

    [Fact]
    public async Task TheGraceIsMeasuredFromTheRequestAndAnEarlierOrdinaryStopLeavesTheReadingAlone()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);

        // The person turned live usage off while the reading hung. An ordinary stop never cancels, however long it takes.
        session.Stop(LiveStopReason.Person);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(0, clock.PendingTimers);

        // Later PodWin is asked to close. The reason of the first stop stays, and the reading gets its own two seconds.
        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
        Assert.Equal(LiveStopReason.Person, session.StopReason);
        clock.Advance(LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
        Assert.False(reads.TokenOf(1).IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
    }

    [Fact]
    public async Task AGraceForAReadingThatIsNotInFlightArmsNothing()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        // The loop sleeps until the next turn: no reading is in flight, so there is nothing to give a grace to.
        await clock.WhenPendingAsync(1);

        session.Stop(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);

        await clock.WhenPendingAsync(0);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, clock.PendingTimers);
        Assert.Equal(1, reads.Started);
    }

    [Fact]
    public async Task AReadThatEndsAfterTheStopCountsNothingAndRaisesNothing()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);
        await reads.StartedAsync(1);
        session.Stop(LiveStopReason.DialogClosed);

        reads.Complete(1, LiveReadOutcome.Failed);
        await session.StopAsync(LiveStopReason.Person);

        Assert.Equal(0, session.SucceededReads);
        Assert.Equal(0, session.SkippedTurns);
        Assert.Equal(LiveStopReason.DialogClosed, session.StopReason);
        Assert.Single(transitions);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task TearingTheSessionDownAlsoCancelsAReadInFlight()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        var session = await StartedAsync(clock, reads);
        await reads.StartedAsync(1);
        Assert.False(reads.TokenOf(1).IsCancellationRequested);

        // A read that is not canceled would keep the loop, and so this call, waiting for ever.
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(reads.TokenOf(1).IsCancellationRequested);
        Assert.Equal(LiveRunState.Stopped, session.State);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task ASignalThatTheSessionChangedStopsTheRunBeforeTheNextRead()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        LiveStopReason? signal = null;
        await using var session = await StartedAsync(clock, reads, external: () => signal);
        var stopped = StoppedSignal(session);
        await clock.WhenPendingAsync(1);

        signal = LiveStopReason.SessionChanged;
        clock.Advance(twoSeconds);

        Assert.Equal(LiveStopReason.SessionChanged, (await stopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        Assert.Equal(1, reads.Started);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task TheFirstStopReasonWinsAndTheEndIsReportedOnce()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);

        session.Stop(LiveStopReason.WindowMinimized);
        session.Stop(LiveStopReason.Person);
        await session.StopAsync(LiveStopReason.DialogClosed);

        Assert.Equal(LiveStopReason.WindowMinimized, session.StopReason);
        Assert.Single(transitions, transition => transition.State == LiveRunState.Stopped);
    }

    [Fact]
    public async Task AReadThatNeverEndsStillLetsTheRunStopAndNothingStartsAgain()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Manual();
        reads.HungRead = true;
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);
        await reads.StartedAsync(1);

        session.Stop(LiveStopReason.DialogClosed);

        Assert.Equal(LiveRunState.Stopped, session.State);
        Assert.Single(transitions, transition => transition.State == LiveRunState.Stopped);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, reads.Started);
        Assert.Equal(0, clock.PendingTimers);
        reads.Complete(1, LiveReadOutcome.Succeeded);
    }

    [Fact]
    public async Task OnlyAStateChangeIsReportedNeverAReading()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);
        var transitions = Record(session);
        await clock.WhenPendingAsync(1);
        for (var read = 2; read <= 21; read++)
            await StepAsync(clock, reads, read);
        Assert.Empty(transitions);

        session.Pause();
        session.Resume();
        await session.StopAsync(LiveStopReason.Person);

        Assert.Equal(
            [(LiveRunState.Paused, (LiveStopReason?)null),
             (LiveRunState.Running, null),
             (LiveRunState.Stopped, LiveStopReason.Person)],
            transitions.Select(transition => (transition.State, transition.StopReason)));
    }

    [Fact]
    public async Task TwoRunsOneAfterTheOtherDoNotShareATimerOrAnEnd()
    {
        var clock = new LiveClock(start);
        var firstReads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded, LiveReadOutcome.Failed);
        var first = await StartedAsync(clock, firstReads);
        var firstStopped = StoppedSignal(first);
        await clock.WhenPendingAsync(1);
        clock.Advance(twoSeconds);
        Assert.Equal(LiveStopReason.ReadingFailed, (await firstStopped.WaitAsync(TimeSpan.FromSeconds(10))).StopReason);
        await clock.WhenPendingAsync(0);

        var secondReads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var second = await StartedAsync(clock, secondReads, TimeSpan.FromSeconds(5));
        await clock.WhenPendingAsync(1);
        Assert.Null(second.StopReason);
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, secondReads.Started);
        clock.Advance(TimeSpan.FromSeconds(1));
        await secondReads.StartedAsync(2);

        Assert.Equal(2, firstReads.Started);
        Assert.Equal(LiveRunState.Stopped, first.State);
        Assert.Equal(LiveRunState.Running, second.State);
        await first.DisposeAsync();
    }

    [Fact]
    public async Task AStartedSessionCannotStartTwice()
    {
        var clock = new LiveClock(start);
        var reads = ScriptedReads.Sequence(LiveReadOutcome.Succeeded);
        await using var session = await StartedAsync(clock, reads);

        Assert.Throws<InvalidOperationException>(session.Start);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AnIntervalMustBePositive(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LiveStatsSession(
            new LiveClock(start), TimeSpan.FromSeconds(seconds), ScriptedReads.Manual().ReadAsync));
    }

    private static async Task<LiveStatsSession> StartedAsync(
        LiveClock clock, ScriptedReads reads, TimeSpan? interval = null, Func<LiveStopReason?>? external = null)
    {
        var session = new LiveStatsSession(clock, interval ?? twoSeconds, reads.ReadAsync, external);
        // Started on a pool thread, so the loop keeps no synchronization context of the test runner.
        await Task.Run(session.Start);
        return session;
    }

    // One step of a run with a fast read: the clock moves, the read starts, and the loop sleeps again.
    private static async Task StepAsync(LiveClock clock, ScriptedReads reads, int read, TimeSpan? by = null)
    {
        clock.Advance(by ?? twoSeconds);
        await reads.StartedAsync(read);
        await clock.WhenPendingAsync(1);
    }

    private static List<LiveStatsTransition> Record(LiveStatsSession session)
    {
        var transitions = new List<LiveStatsTransition>();
        session.Transitioned += transition =>
        {
            lock (transitions)
                transitions.Add(transition);
        };
        return transitions;
    }

    private static Task<LiveStatsTransition> StoppedSignal(LiveStatsSession session)
    {
        var stopped = new TaskCompletionSource<LiveStatsTransition>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Transitioned += transition =>
        {
            if (transition.State == LiveRunState.Stopped)
                stopped.TrySetResult(transition);
        };
        return stopped.Task;
    }
}
