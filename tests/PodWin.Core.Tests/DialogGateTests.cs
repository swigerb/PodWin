using System.Reflection;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DialogGateTests
{
    private static readonly TimeSpan safetyTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public void CloseSealPreventsTheWaitingDialogFromOpening()
    {
        var tracker = new DialogPresentationTracker();
        tracker.Seal();
        Assert.True(tracker.Gate.TryEnter());
        using var active = tracker.Begin(() => true, () => { }, action => { action(); return true; });

        Assert.False(active.CanShow);
        tracker.Gate.Exit();
    }

    [Fact]
    public void CloseConsentMayShowWhileCloseSealsOrdinaryDialogs()
    {
        var tracker = new DialogPresentationTracker();
        tracker.Seal();
        Assert.True(tracker.Gate.TryEnter());
        using var consent = tracker.Begin(
            () => true,
            () => { },
            action => { action(); return true; },
            closeConsent: true);

        Assert.True(consent.CanShow);
        tracker.Gate.Exit();
    }

    // The lines behind a dialog keep quiet only for a dialog that gives the result of what finished behind it, the Run
    // result and the result of a trial. Every other dialog hides the page and says nothing about it, so what changed behind
    // it is said when it closes. The tracker is what the pages ask.
    [Fact]
    public void OnlyTheDialogThatWasBegunAsAResultGivesTheResultAndOnlyWhileItIsOnScreen()
    {
        var tracker = new DialogPresentationTracker();
        Assert.False(tracker.ActiveGivesResult);

        using (tracker.Begin(() => true, () => { }, action => { action(); return true; }))
        {
            Assert.True(tracker.IsActive);
            Assert.False(tracker.ActiveGivesResult);
        }

        var result = tracker.Begin(() => true, () => { }, action => { action(); return true; }, givesResult: true);
        Assert.True(tracker.IsActive);
        Assert.True(tracker.ActiveGivesResult);
        result.Dispose();

        Assert.False(tracker.IsActive);
        Assert.False(tracker.ActiveGivesResult);
    }

    // A dialog that opens another one (the command palette that opens the user guide) leaves a moment between them with none
    // open, and a voice that waits for a dialog must not speak in it. The voices ask for the pause that status lines wait: a
    // dialog counts as open while it is open and for that long after it closed, and the time runs from the last one.
    [Fact]
    public void ADialogCountsAsOpenForAPauseAfterItClosedAndOneThatOpensInThatTimeStartsThePauseAgain()
    {
        var time = new ManualTimeProvider();
        var tracker = new DialogPresentationTracker(new DialogGate(safetyTimeout, time));
        var pause = StatusLineAnnouncement.Pause;
        var millisecond = TimeSpan.FromMilliseconds(1);
        Assert.False(tracker.IsActiveWithin(pause));

        Assert.True(tracker.Gate.TryEnter());
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsActiveWithin(pause));

        tracker.Gate.Exit();
        Assert.False(tracker.IsActive);
        Assert.True(tracker.IsActiveWithin(pause));
        time.Advance(pause - millisecond);
        Assert.True(tracker.IsActiveWithin(pause));

        // The second dialog opens in that time. The pause runs from when it closes, not from when the first one did.
        Assert.True(tracker.Gate.TryEnter());
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(tracker.IsActiveWithin(pause));
        tracker.Gate.Exit();
        time.Advance(pause - millisecond);
        Assert.True(tracker.IsActiveWithin(pause));
        time.Advance(millisecond);
        Assert.False(tracker.IsActiveWithin(pause));
        Assert.False(tracker.IsActive);
    }

    // A dialog that is on screen is open for any pause, also where the gate itself is not the one that holds it.
    [Fact]
    public void ADialogThatIsBeingPresentedCountsAsOpenWhateverThePause()
    {
        var tracker = new DialogPresentationTracker(new DialogGate(safetyTimeout, new ManualTimeProvider()));

        using (tracker.Begin(() => true, () => { }, action => { action(); return true; }))
            Assert.True(tracker.IsActiveWithin(TimeSpan.Zero));

        Assert.False(tracker.IsActiveWithin(TimeSpan.Zero));
    }

    [Fact]
    public async Task HideWaitsForAsyncDisposalAndGateRelease()
    {
        var tracker = new DialogPresentationTracker();
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishShow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishDispose = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new FakeDialog(async () =>
        {
            disposeStarted.SetResult();
            await finishDispose.Task;
        });
        DialogPresentationTracker.ActivePresentation? active = null;
        var hideCalls = 0;

        var presenting = tracker.Gate.ShowOwnedAsync(
            () => dialog,
            async _ =>
            {
                try
                {
                    active = tracker.Begin(
                        () => true,
                        () => Interlocked.Increment(ref hideCalls),
                        action => { action(); return true; });
                    shown.SetResult();
                    await finishShow.Task;
                }
                finally
                {
                    active!.Dispose();
                }
            },
            CancellationToken.None);
        await shown.Task.WaitAsync(safetyTimeout);

        var hidden = tracker.HideActiveAndWaitAsync(safetyTimeout);
        Assert.Equal(1, hideCalls);
        finishShow.SetResult();
        await disposeStarted.Task.WaitAsync(safetyTimeout);
        Assert.False(hidden.IsCompleted);

        finishDispose.SetResult();
        Assert.True(await presenting.WaitAsync(safetyTimeout));
        await hidden.WaitAsync(safetyTimeout);
    }

    [Fact]
    public async Task QueuedDialogCannotShowAfterCloseSealsPresentation()
    {
        var tracker = new DialogPresentationTracker(new DialogGate(safetyTimeout));
        Assert.True(tracker.Gate.TryEnter());
        var entered = tracker.Gate.TryEnterAsync(CancellationToken.None);
        var hideCalls = 0;
        using var active = tracker.Begin(
            () => true,
            () => Interlocked.Increment(ref hideCalls),
            action => { action(); return true; });

        var hiding = tracker.HideActiveAndWaitAsync(safetyTimeout);
        Assert.Equal(1, hideCalls);
        active.Dispose();
        tracker.Gate.Exit();
        Assert.True(await entered.WaitAsync(safetyTimeout));
        var queuedHideCalls = 0;
        using var queued = tracker.Begin(
            () => true,
            () => Interlocked.Increment(ref queuedHideCalls),
            action => { action(); return true; });

        Assert.False(queued.CanShow);
        queued.Dispose();
        tracker.Gate.Exit();
        await hiding.WaitAsync(safetyTimeout);
        Assert.InRange(queuedHideCalls, 0, 1);
    }

    [Fact]
    public async Task HideStillPostsWhenAnAttachedWindowIsClosing()
    {
        var tracker = new DialogPresentationTracker();
        Assert.True(tracker.Gate.TryEnter());
        var attachedWhileClosing = true;
        var hidden = false;
        var active = tracker.Begin(
            () => attachedWhileClosing,
            () => hidden = true,
            action => { action(); return true; });

        var hiding = tracker.HideActiveAndWaitAsync(safetyTimeout);
        await Task.Yield();
        Assert.True(hidden);
        active.Dispose();
        tracker.Gate.Exit();
        await hiding.WaitAsync(safetyTimeout);
    }

    [Fact]
    public void HideRequestRemainsStickyAfterThePostedHideRuns()
    {
        var tracker = new DialogPresentationTracker();
        Action? postedHide = null;
        var hideCalls = 0;
        using var active = tracker.Begin(
            () => true,
            () => Interlocked.Increment(ref hideCalls),
            action =>
            {
                postedHide = action;
                return true;
            });

        Assert.True(active.CanShow);
        active.RequestHide();
        Assert.False(active.CanShow);
        postedHide!();
        Assert.False(active.CanShow);
        Assert.Equal(1, hideCalls);
    }

    [Fact]
    public async Task HideTimesOutToAnHonestFailureInsteadOfHanging()
    {
        var tracker = new DialogPresentationTracker();
        Assert.True(tracker.Gate.TryEnter());

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => tracker.HideActiveAndWaitAsync(TimeSpan.FromMilliseconds(30)));

        Assert.Contains("did not finish closing", error.Message, StringComparison.Ordinal);
        tracker.Gate.Exit();
    }

    [Fact]
    public void RefusesASecondDialogUntilTheCurrentDialogReleasesTheGate()
    {
        var gate = new DialogGate();

        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());

        gate.Exit();

        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task WaitForExitAcquiresAVisuallyClosedDialogAfterAsyncCleanup()
    {
        var gate = new DialogGate(safetyTimeout);
        Assert.True(gate.TryEnter());

        var waiting = gate.WaitForExitAsync(CancellationToken.None);
        await Task.Yield();
        Assert.False(waiting.IsCompleted);

        gate.Exit();

        Assert.True(await waiting.WaitAsync(safetyTimeout));
    }

    [Fact]
    public async Task WaitForExitHonorsTheInjectedTimeout()
    {
        var time = new ManualTimeProvider();
        var gate = new DialogGate(TimeSpan.FromMinutes(5), time);
        Assert.True(gate.TryEnter());

        var waiting = gate.WaitForExitAsync(CancellationToken.None);
        await Task.Yield();
        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        await Task.Yield();
        Assert.False(waiting.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(await waiting.WaitAsync(safetyTimeout));
        gate.Exit();
    }

    [Fact]
    public async Task WaitForExitExpiresWithoutCallerCancellation()
    {
        var gate = new DialogGate(TimeSpan.FromMilliseconds(30));
        Assert.True(gate.TryEnter());

        Assert.False(await gate.WaitForExitAsync(CancellationToken.None).WaitAsync(safetyTimeout));
        gate.Exit();
    }

    [Fact]
    public void DefaultGateWaitsOneSecondForAClosingDialog()
    {
        var field = typeof(DialogGate).GetField(
            "waitForExitTimeout", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(field);
        Assert.Equal(TimeSpan.FromSeconds(1), (TimeSpan)field.GetValue(new DialogGate())!);
    }

    [Fact]
    public void InjectedGateTimeoutReplacesTheDefault()
    {
        var field = typeof(DialogGate).GetField(
            "waitForExitTimeout", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(field);
        Assert.Equal(TimeSpan.FromMinutes(5), (TimeSpan)field.GetValue(new DialogGate(TimeSpan.FromMinutes(5)))!);
        Assert.Equal(
            TimeSpan.FromMinutes(5),
            (TimeSpan)field.GetValue(new DialogGate(TimeSpan.FromMinutes(5), TimeProvider.System))!);
    }

    [Fact]
    public async Task ExitJustBeforeTheInjectedTimeoutStillSucceeds()
    {
        var time = new ManualTimeProvider();
        var gate = new DialogGate(TimeSpan.FromMinutes(5), time);
        Assert.True(gate.TryEnter());

        var waiting = gate.WaitForExitAsync(CancellationToken.None);
        await Task.Yield();
        gate.Exit();
        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));

        Assert.True(await waiting.WaitAsync(safetyTimeout));
    }

    [Fact]
    public void TrackerUsesTheInjectedGate()
    {
        var gate = new DialogGate(safetyTimeout);

        Assert.Same(gate, new DialogPresentationTracker(gate).Gate);
    }

    [Fact]
    public async Task CancelledHideIsRetriedWhileWaitingForClose()
    {
        var tracker = new DialogPresentationTracker();
        Assert.True(tracker.Gate.TryEnter());
        var hideCalls = 0;
        DialogPresentationTracker.ActivePresentation? active = null;
        active = tracker.Begin(
            () => true,
            () =>
            {
                if (Interlocked.Increment(ref hideCalls) >= 2)
                {
                    active!.Dispose();
                    tracker.Gate.Exit();
                }
            },
            action => { action(); return true; });

        await tracker.HideActiveAndWaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, hideCalls);
    }

    [Fact]
    public async Task LaterCloseAttemptPostsHideAgain()
    {
        var tracker = new DialogPresentationTracker();
        Assert.True(tracker.Gate.TryEnter());
        var hideCalls = 0;
        using var active = tracker.Begin(
            () => true,
            () => Interlocked.Increment(ref hideCalls),
            action => { action(); return true; });

        await Assert.ThrowsAsync<TimeoutException>(() =>
            tracker.HideActiveAndWaitAsync(TimeSpan.FromMilliseconds(50)));
        var afterFirst = Volatile.Read(ref hideCalls);
        tracker.Resume();
        await Assert.ThrowsAsync<TimeoutException>(() =>
            tracker.HideActiveAndWaitAsync(TimeSpan.FromMilliseconds(50)));
        Assert.True(
            Volatile.Read(ref hideCalls) > afterFirst,
            $"second close attempt posted no Hide (calls stayed {afterFirst})");
        active.Dispose();
        tracker.Gate.Exit();
    }

    [Fact]
    public async Task OwnedPresentationWaitsForThePreviousDialogToFinishCleanup()
    {
        var gate = new DialogGate(safetyTimeout);
        var dialog = new FakeDialog();
        var constructed = 0;
        var shown = false;
        Assert.True(gate.TryEnter());

        var presenting = gate.ShowOwnedAsync(
            () =>
            {
                constructed++;
                return dialog;
            },
            _ =>
            {
                shown = true;
                return Task.CompletedTask;
            },
            CancellationToken.None);
        await Task.Delay(25);
        Assert.False(presenting.IsCompleted);
        Assert.Equal(0, constructed);
        Assert.False(shown);

        gate.Exit();

        Assert.True(await presenting.WaitAsync(safetyTimeout));
        Assert.Equal(1, constructed);
        Assert.True(shown);
        Assert.Equal(1, dialog.DisposeCount);
    }

    [Fact]
    public async Task RejectedAndCanceledRequestsDoNotConstructResourceOwners()
    {
        var gate = new DialogGate(TimeSpan.FromMilliseconds(30));
        var constructed = 0;
        using var cancellation = new CancellationTokenSource();
        Assert.True(gate.TryEnter());

        var admitted = await gate.ShowOwnedAsync(
            () => { constructed++; return new FakeDialog(); }, _ => Task.CompletedTask, CancellationToken.None)
            .WaitAsync(safetyTimeout);
        Assert.False(admitted);
        Assert.Equal(0, constructed);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gate.ShowOwnedAsync(() => { constructed++; return new FakeDialog(); },
                _ => Task.CompletedTask, cancellation.Token));
        Assert.Equal(0, constructed);
        gate.Exit();
    }

    [Fact]
    public async Task SuccessfulPresentationDisposesTheAdmittedDialog()
    {
        var gate = new DialogGate();
        var dialog = new FakeDialog();
        var shown = false;

        Assert.True(await gate.ShowOwnedAsync(() => dialog, value =>
        {
            Assert.Same(dialog, value);
            shown = true;
            return Task.CompletedTask;
        }, CancellationToken.None));

        Assert.True(shown);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task FailedPresentationAwaitsCleanupBeforeReleasingAdmission()
    {
        var gate = new DialogGate();
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new FakeDialog(async () => { cleanupStarted.SetResult(); await finishCleanup.Task; });
        var failure = new InvalidOperationException("presentation failed");
        var presenting = gate.ShowOwnedAsync(() => dialog, _ => Task.FromException(failure), CancellationToken.None);

        await cleanupStarted.Task.WaitAsync(safetyTimeout);
        Assert.False(presenting.IsCompleted);
        Assert.False(gate.TryEnter());
        finishCleanup.SetResult();
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => presenting));
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task CompletedPresentationCleansUpAndReleasesEvenWhenDisposalFails()
    {
        var gate = new DialogGate();
        var failure = new IOException("cleanup failed");
        var dialog = new FakeDialog(() => Task.FromException(failure));

        var actual = await Assert.ThrowsAsync<IOException>(() =>
            gate.ShowOwnedAsync(() => dialog, _ => Task.CompletedTask, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task CancellationAfterConstructionDisposesWithoutPresenting()
    {
        var gate = new DialogGate();
        using var cancellation = new CancellationTokenSource();
        var dialog = new FakeDialog();
        var shown = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.ShowOwnedAsync(
            () => { cancellation.Cancel(); return dialog; },
            _ => { shown = true; return Task.CompletedTask; }, cancellation.Token));

        Assert.False(shown);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    private sealed class FakeDialog(Func<Task>? dispose = null) : IAsyncDisposable
    {
        public int DisposeCount { get; private set; }

        public async ValueTask DisposeAsync()
        {
            DisposeCount++;
            if (dispose is not null)
                await dispose();
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object sync = new();
        private readonly List<ManualTimer> timers = [];
        private long timestamp;
        private DateTimeOffset utc = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow()
        {
            lock (sync)
                return utc;
        }

        public override long GetTimestamp()
        {
            lock (sync)
                return timestamp;
        }

        public override long TimestampFrequency => 1_000_000_000;

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            lock (sync)
                timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan amount)
        {
            List<ManualTimer> due;
            lock (sync)
            {
                timestamp += checked(amount.Ticks * 100);
                utc += amount;
                due = timers.Where(timer => timer.IsDue(timestamp)).ToList();
            }
            foreach (var timer in due)
                timer.Fire(timestamp);
        }

        public void Remove(ManualTimer timer)
        {
            lock (sync)
                timers.Remove(timer);
        }
    }

    private sealed class ManualTimer(
        ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private long due = -1;
        private long period;

        public bool Change(TimeSpan dueTime, TimeSpan periodTime)
        {
            due = ToTimestamp(dueTime);
            if (due >= 0)
                due += owner.GetTimestamp();
            period = ToTimestamp(periodTime);
            return true;
        }

        public bool IsDue(long now) => due >= 0 && due <= now;

        public void Fire(long now)
        {
            due = period > 0 ? now + period : -1;
            callback(state);
        }

        public void Dispose()
        {
            due = -1;
            owner.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        private static long ToTimestamp(TimeSpan value) =>
            value == Timeout.InfiniteTimeSpan ? -1 : checked(value.Ticks * 100);
    }
}
