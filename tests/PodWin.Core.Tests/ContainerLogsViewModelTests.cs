using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerLogsViewModelTests
{
    private static readonly TimeSpan deadline = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan fiveSecondTeardownReference = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan teardownReferenceTolerance = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan sharedTeardownBound = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task IdlePromptShowsOnlyBeforeAnExplicitFollow()
    {
        var source = new FollowingSource();
        await using var model = new ContainerLogsViewModel(_ => source);
        Assert.True(model.ShowsIdlePrompt);
        await model.StartAsync();
        Assert.False(model.ShowsIdlePrompt);
        await model.StopAsync();
        Assert.False(model.ShowsIdlePrompt);
    }

    [Fact]
    public async Task AcknowledgingSecretsClearsOnlyTheAcknowledgmentExportError()
    {
        await using var model = new ContainerLogsViewModel(_ => new FollowingSource());

        model.SetExportErrorMessage("acknowledge secrets", true);
        model.SecretsAcknowledged = true;
        Assert.Empty(model.ExportErrorMessage);

        model.SecretsAcknowledged = false;
        Assert.Empty(model.ExportErrorMessage);
        model.ExportErrorMessage = "clipboard unavailable";
        model.SecretsAcknowledged = true;
        Assert.Equal("clipboard unavailable", model.ExportErrorMessage);
    }

    [Fact]
    public async Task CommandsAndExportsStayUnavailableUntilLinesArePresent()
    {
        var source = new Source("line\n");
        await using var model = new ContainerLogsViewModel(_ => source);

        Assert.Equal(ContainerLogsState.Idle, model.State);
        Assert.Equal(0, model.LineCount);
        Assert.False(model.HasLines);
        Assert.True(model.ShowsIdlePrompt);
        Assert.False(model.ShowsTopBarFollow);
        Assert.False(model.ShowsTopBarStop);
        Assert.Throws<InvalidOperationException>(() => model.BuildCopyText(true));
        Assert.Throws<InvalidOperationException>(() => model.BuildSaveText(true));

        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);
        model.Refresh();

        Assert.Equal(1, model.LineCount);
        Assert.True(model.HasLines);
        Assert.True(model.ShowsTopBarFollow);
        Assert.True(model.ShowsTopBarStop);
        Assert.False(model.ShowsIdlePrompt);
    }

    [Fact]
    public async Task NeedsPollingTracksReadingAndStoppedStates()
    {
        var source = new FollowingSource();
        await using var model = new ContainerLogsViewModel(_ => source);
        var changes = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.NeedsPolling))
                changes.Add(model.NeedsPolling);
        };

        Assert.False(model.NeedsPolling);
        await model.StartAsync();
        Assert.True(model.NeedsPolling);
        Assert.Equal([true], changes);

        await model.StopAsync();
        Assert.False(model.NeedsPolling);
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public async Task TopBarStopIsHiddenOnlyWhileIdleAndRaisesChangeNotification()
    {
        var source = new FollowingSource();
        await using var model = new ContainerLogsViewModel(_ => source);
        var changes = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.ShowsTopBarStop))
                changes.Add(model.ShowsTopBarStop);
        };

        Assert.False(model.ShowsTopBarStop);
        await model.StartAsync();
        Assert.True(model.ShowsTopBarStop);
        Assert.Equal([true], changes);

        await model.StopAsync();
        Assert.True(model.ShowsTopBarStop);
        Assert.Equal([true, true], changes);
    }

    [Fact]
    public async Task StartupStopRaisesStateChangedOnCapturedSynchronizationContext()
    {
        var context = new QueuedContext();
        var factoryEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FollowingSource();
        ContainerLogsViewModel model;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            model = new ContainerLogsViewModel(async (_, _) =>
            {
                factoryEntered.TrySetResult();
                await releaseFactory.Task;
                return source;
            });
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }

        try
        {
            var stateChanges = new List<(ContainerLogsState State, bool OnCapturedContext)>();
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(model.State))
                    stateChanges.Add((model.State, ReferenceEquals(SynchronizationContext.Current, context)));
            };

            Task starting = Task.Run(async () =>
            {
                var workerContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(null);
                try { await model.StartAsync(); }
                finally { SynchronizationContext.SetSynchronizationContext(workerContext); }
            });
            await factoryEntered.Task.WaitAsync(deadline);
            Task stopping = model.StopAsync();
            releaseFactory.TrySetResult();

            Assert.True(SpinWait.SpinUntil(() => context.Pending > 0, deadline));
            Assert.Equal(ContainerLogsState.Reading, model.State);
            context.Drain();

            await Task.WhenAll(starting, stopping).WaitAsync(deadline);
            Assert.Equal(ContainerLogsState.Stopped, model.State);
            Assert.Contains(stateChanges, change =>
                change == (ContainerLogsState.Stopped, true));
            Assert.DoesNotContain(stateChanges, change =>
                change == (ContainerLogsState.Stopped, false));
        }
        finally
        {
            releaseFactory.TrySetResult();
            await model.DisposeAsync();
        }
    }

    [Fact]
    public async Task CompletedSubscriptionStopsPollingAfterTheFinalRefreshAndKeepsAllLines()
    {
        await using var model = new ContainerLogsViewModel(_ => new Source("one\ntwo\nthree\n", complete: true));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);

        Assert.True(model.NeedsPolling);
        model.Refresh();

        Assert.Equal(ContainerLogsState.Completed, model.State);
        Assert.False(model.NeedsPolling);
        Assert.Equal(["one", "two", "three"], model.Lines.Select(line => line.Line.Text));
    }

    [Fact]
    public async Task StopDrainsCompletedSourceBufferAndFlushesFinalPartialLine()
    {
        var source = new QueuedBeforeStopSource();
        var clock = new Shells.ManualTimeProvider();
        await using var model = new ContainerLogsViewModel(
            (_, _) => Task.FromResult<IContainerLogSource>(source), clock);
        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);

        // The time limit of the drain ends only when the test says so. With the real clock, a busy PC had read 44 of these lines
        // when the limit passed.
        Task stopping = model.StopAsync();
        Assert.Equal(1, clock.ArmedTimers);
        source.Release.TrySetResult();
        await source.Drained.Task.WaitAsync(deadline);
        Assert.False(stopping.IsCompleted, "Stop ended before its time limit, although the stream was still open.");
        clock.Advance(TimeSpan.FromSeconds(1));
        await stopping.WaitAsync(deadline);

        Assert.Equal(ContainerLogsState.Stopped, model.State);
        Assert.Equal(
            Enumerable.Range(1, 49).Select(index => $"line {index}").Append("final"),
            model.Lines.Select(line => line.Line.Text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LifecycleStopAndDisposeDoNotDrainUnreadQueuedOutput(bool dispose)
    {
        var source = new NeverCompletingQueuedOutputSource();
        await using var model = new ContainerLogsViewModel(
            (_, _) => Task.FromResult<IContainerLogSource>(source),
            new FrozenTimeProvider());
        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);

        if (dispose) await model.DisposeAsync().AsTask().WaitAsync(deadline);
        else await model.StopForLifecycleAsync().WaitAsync(deadline);

        Assert.True(source.CancellationObserved.Task.IsCompleted,
            "Lifecycle stop waited for the drain timeout before cancelling the log source.");
        Assert.True(source.Token.IsCancellationRequested);
        Assert.Empty(model.Lines);
        Assert.Equal(ContainerLogsState.Stopped, model.State);
    }

    [Fact]
    public async Task SourceFaultDuringDrainEndsStoppedViewModelAsSourceFailed()
    {
        var source = new DrainFaultSource();
        await using var model = new ContainerLogsViewModel(_ => source);
        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);

        await model.StopAsync().WaitAsync(deadline);

        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
        Assert.True(source.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task FailedSubscriptionDoesNotNeedPollingAfterRefresh()
    {
        await using var model = new ContainerLogsViewModel(_ => new Source("line\n", fail: true));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);

        model.Refresh();

        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.False(model.NeedsPolling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NavigationAndExitCancelDisposeOnceAndRejectUseAfterExit(bool exit)
    {
        var source = new Source("old");
        var model = new ContainerLogsViewModel(_ => source);
        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);
        await model.StartAsync();
        Assert.Equal(1, source.Reads);
        if (exit) await model.DisposeAsync().AsTask().WaitAsync(deadline);
        else await model.StopAsync().WaitAsync(deadline);
        await model.Completion.WaitAsync(deadline);
        Assert.True(source.Token.IsCancellationRequested);
        Assert.Equal(1, source.Disposals);
        Assert.Equal(ContainerLogsState.Stopped, model.State);
        Assert.Equal("old", Assert.Single(model.Lines).Line.Text);
        await model.StopAsync();
        await model.DisposeAsync();
        await model.DisposeAsync();
        Assert.Equal(1, source.Disposals);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => model.StartAsync());
    }

    [Fact]
    public async Task ConcurrentLifecycleTeardownObservesTimeoutInsideSharedFiveSecondDeadline()
    {
        var source = new CancellationIgnoringSource();
        var model = new ContainerLogsViewModel(_ => source);
        Task<(TimeSpan Elapsed, Exception? Error)>[] teardownCalls = [];
        try
        {
            await model.StartAsync();
            await source.Waiting.Task.WaitAsync(deadline);
            Task<TimeSpan> reference = MeasureDelayAsync(fiveSecondTeardownReference);
            teardownCalls =
            [
                MeasureStopAsync(model.StopAsync),
                MeasureStopAsync(model.StopForLifecycleAsync),
                MeasureStopAsync(() => model.DisposeAsync().AsTask()),
                MeasureStopAsync(model.StopAsync)
            ];
            await AwaitWithinAsync(
                source.CancellationObserved.Task, deadline,
                $"The log source did not observe teardown cancellation within {deadline.TotalSeconds:0} seconds.");
            var outcomes = await AwaitWithinAsync(
                Task.WhenAll(teardownCalls), sharedTeardownBound,
                OverlappingTeardownTimeoutMessage);
            TimeSpan referenceElapsed = await reference;
            TimeSpan referenceBound = referenceElapsed + teardownReferenceTolerance;

            Assert.IsType<TimeoutException>(outcomes[0].Error);
            Assert.Null(outcomes[1].Error);
            Assert.Null(outcomes[2].Error);
            Assert.IsType<TimeoutException>(outcomes[3].Error);
            Assert.All(outcomes, outcome => Assert.True(
                outcome.Elapsed <= referenceBound,
                $"Overlapping teardown exceeded the five-second reference plus " +
                $"{teardownReferenceTolerance.TotalSeconds:0.0} seconds: " +
                $"{outcome.Elapsed.TotalSeconds:F2}s (reference {referenceElapsed.TotalSeconds:F2}s)."));
            Assert.Equal(ContainerLogsState.Failed, model.State);
            Assert.Equal(ContainerLogsFailure.StopTimedOut, model.Failure);
        }
        finally
        {
            source.Release.TrySetResult();
            await model.Completion.WaitAsync(deadline);
            await model.DisposeAsync().AsTask().WaitAsync(deadline);
            Assert.Equal(1, source.Disposals);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TeardownRemainsBoundedDuringBlockedFactoryAndCleansLateSource(bool exit)
    {
        var source = new FollowingSource();
        var restarted = new FollowingSource();
        var factoryEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int factoryCalls = 0;
        var model = new ContainerLogsViewModel(_ =>
        {
            if (Interlocked.Increment(ref factoryCalls) == 1)
            {
                factoryEntered.TrySetResult();
                releaseFactory.Task.GetAwaiter().GetResult();
                return source;
            }
            return restarted;
        });

        Task starting = Task.Run(() => model.StartAsync());
        try
        {
            await factoryEntered.Task.WaitAsync(deadline);
            Task queuedStart = model.StartAsync();
            Func<Task> teardown = exit
                ? () => model.DisposeAsync().AsTask()
                : model.StopAsync;
            Task<TimeSpan> reference = MeasureDelayAsync(fiveSecondTeardownReference);
            Task<(TimeSpan Elapsed, Exception? Error)>[] teardownCalls =
            [
                MeasureStopAsync(teardown),
                MeasureStopAsync(teardown),
                MeasureStopAsync(teardown),
                MeasureStopAsync(teardown)
            ];
            var outcomes = await AwaitWithinAsync(
                Task.WhenAll(teardownCalls), sharedTeardownBound,
                BlockedStartupTeardownTimeoutMessage);
            TimeSpan referenceElapsed = await reference;
            TimeSpan referenceBound = referenceElapsed + teardownReferenceTolerance;

            if (exit)
                Assert.All(outcomes, outcome => Assert.Null(outcome.Error));
            else
                Assert.All(outcomes, outcome => Assert.IsType<TimeoutException>(outcome.Error));
            Assert.All(outcomes, outcome => Assert.True(
                outcome.Elapsed <= referenceBound,
                $"Teardown during blocked startup exceeded the five-second reference plus " +
                $"{teardownReferenceTolerance.TotalSeconds:0.0} seconds: " +
                $"{outcome.Elapsed.TotalSeconds:F2}s (reference {referenceElapsed.TotalSeconds:F2}s)."));
            Task duringTimedOutCleanupStart = exit ? Task.CompletedTask : model.StartAsync();
            Assert.False(releaseFactory.Task.IsCompleted);
            Assert.False(starting.IsCompleted);
            Assert.True(queuedStart.IsCompleted);
            Assert.True(duringTimedOutCleanupStart.IsCompleted);
            Assert.Equal(0, source.Reads);

            releaseFactory.TrySetResult();
            await starting.WaitAsync(deadline);
            await source.Waiting.Task.WaitAsync(deadline);
            Assert.True(source.Token.IsCancellationRequested);
            Assert.Equal(1, source.Reads);
            Assert.Equal(1, source.Disposals);
            Assert.Equal(ContainerLogsFailure.StopTimedOut, model.Failure);
            Assert.Equal(1, factoryCalls);
            await duringTimedOutCleanupStart;

            if (exit)
            {
                await queuedStart;
                Assert.Equal(ContainerLogsState.Failed, model.State);
                await Assert.ThrowsAsync<ObjectDisposedException>(() => model.StartAsync());
            }
            else
            {
                await model.StartAsync();
                await restarted.Waiting.Task.WaitAsync(deadline);
                await model.StopAsync().WaitAsync(deadline);
                Assert.Equal(1, restarted.Reads);
                Assert.Equal(1, restarted.Disposals);
                Assert.Equal(ContainerLogsState.Stopped, model.State);
            }
        }
        finally
        {
            releaseFactory.TrySetResult();
            await starting.WaitAsync(deadline);
            await model.DisposeAsync().AsTask().WaitAsync(deadline);
        }
    }

    [Fact]
    public async Task RestartUsesFreshBufferAndPassesExactOptions()
    {
        var sources = new Queue<Source>([new("old"), new("fresh")]);
        var chosen = new ContainerLogOptions(true, 0, DateTimeOffset.UnixEpoch, false);
        await using var model = new ContainerLogsViewModel(options =>
        {
            Assert.Same(chosen, options);
            return sources.Dequeue();
        }) { Options = chosen };
        await model.StartAsync();
        await model.StopAsync();
        await model.StartAsync();
        Assert.Empty(model.Lines);
        await model.StopAsync();
        Assert.Equal("fresh", Assert.Single(model.Lines).Line.Text);
        Assert.Equal(1, model.Lines[0].Line.Id);
        Assert.False(model.IsBufferLimited);
        model.Search = "FRESH";
        Assert.Equal(new LogMatch(0, 5), Assert.Single(model.Lines[0].Matches));
        Assert.Equal("[stderr] fresh", model.BuildCopyText(true));
    }

    // Stop is off once a stream has ended, and the focus goes to Follow. Follow must start a new stream then, as it does after
    // Stop (hosted run of 54acb2ea: Follow after the end of a stream dispatched nothing).
    [Fact]
    public async Task FollowAfterTheStreamEndedByItselfStartsANewStreamWithAFreshBuffer()
    {
        var sources = new Queue<Source>([new("old one\nold two\n", complete: true), new("fresh\n", complete: true)]);
        await using var model = new ContainerLogsViewModel(_ => sources.Dequeue());
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(ContainerLogsState.Completed, model.State);
        Assert.False(model.NeedsPolling);
        Assert.Equal(["old one", "old two"], model.Lines.Select(line => line.Line.Text));

        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();

        Assert.Empty(sources);
        Assert.Equal(ContainerLogsState.Completed, model.State);
        Assert.Equal(["fresh"], model.Lines.Select(line => line.Line.Text));
        Assert.Equal(1, model.Lines[0].Line.Id);
    }

    // Only a stream that has ended or failed is replaced. One that still goes is followed already, and Follow starts nothing.
    [Fact]
    public async Task FollowWhileTheStreamStillGoesStartsNothingAndKeepsItsLines()
    {
        var source = new FollowingSource();
        var asked = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            asked++;
            return source;
        });
        await model.StartAsync();
        await source.Waiting.Task.WaitAsync(deadline);

        await model.StartAsync();
        model.Refresh();

        Assert.Equal(1, asked);
        Assert.Equal(1, source.Reads);
        Assert.Equal(0, source.Disposals);
        Assert.Equal(ContainerLogsState.Reading, model.State);
        Assert.True(model.NeedsPolling);
    }

    // A failure stays what it is until the person acts: nothing reads again by itself, and Stop only releases the failed stream.
    // Follow is that act (FollowAfterTheSourceFailedStartsANewStreamThroughTheFactoryWithAFreshBuffer).
    [Fact]
    public async Task OwnerLossIsStableFailureWithoutExceptionTextOrReconnect()
    {
        var source = new Source("", fail: true);
        var asked = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            asked++;
            return source;
        });
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
        Assert.Empty(model.Lines);
        model.Refresh();
        await model.StopAsync();
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(1, asked);
        Assert.Equal(1, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.DoesNotContain("private", model.Failure.ToString());
    }

    // Stop is off after a failure, and the status said "No automatic reconnect was attempted" with no way on (hosted run of
    // f15f03dd: Follow did nothing). Follow is the person's own act, so it reads again, through the factory, which checks the
    // prerequisites and the exact session again. The failed stream is released once.
    [Fact]
    public async Task FollowAfterTheSourceFailedStartsANewStreamThroughTheFactoryWithAFreshBuffer()
    {
        var failing = new Source("old\n", fail: true);
        var sources = new Queue<Source>([failing, new("fresh\n", complete: true)]);
        var asked = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            asked++;
            return sources.Dequeue();
        });
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
        Assert.False(model.NeedsPolling);
        Assert.Equal(["old"], model.Lines.Select(line => line.Line.Text));
        Assert.Equal(1, asked);

        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();

        Assert.Equal(2, asked);
        Assert.Empty(sources);
        Assert.Equal(1, failing.Reads);
        Assert.Equal(1, failing.Disposals);
        Assert.Equal(ContainerLogsState.Completed, model.State);
        Assert.Equal(ContainerLogsFailure.None, model.Failure);
        Assert.Equal(["fresh"], model.Lines.Select(line => line.Line.Text));
        Assert.Equal(1, model.Lines[0].Line.Id);
    }

    // The check can fail again: the state is Failed again, the state line goes through Following once, and the failed stream
    // is not kept. The lines of the first stream are still there to read and copy next to the failure, because the new stream
    // clears them only once it exists.
    [Fact]
    public async Task FollowAfterTheSourceFailedFailsAgainWhenTheFactoryChecksFailAgain()
    {
        var failing = new Source("old\n", fail: true);
        var asked = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            if (++asked == 1)
                return failing;
            throw new IOException("private session detail");
        });
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
        var states = new List<ContainerLogsState>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.State))
                states.Add(model.State);
        };

        await model.StartAsync();

        Assert.Equal(2, asked);
        Assert.Equal([ContainerLogsState.Reading, ContainerLogsState.Failed], states);
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
        Assert.False(model.NeedsPolling);
        Assert.Equal(["old"], model.Lines.Select(line => line.Line.Text));
        Assert.Equal(1, failing.Reads);
        Assert.Equal(1, failing.Disposals);
    }

    // While Follow checks the prerequisites again, and until the new stream exists, the lines of the old stream stay with their
    // counters, so the person can still read and copy them. A refresh of the view in between shows the old lines with the old
    // counters, and the new stream replaces all of them in one step.
    [Fact]
    public async Task FollowKeepsTheOldLinesAndTheirCountersUntilTheNewStreamExists()
    {
        var factoryEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        await using var model = new ContainerLogsViewModel(async (_, _) =>
        {
            if (++asked == 1)
                return new Source(
                    new string('x', 4096) + "x\n" + string.Concat(Enumerable.Repeat("kept\n", 2000)),
                    complete: true, stdout: true);
            factoryEntered.TrySetResult();
            await releaseFactory.Task;
            return new FollowingSource();
        });
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(2000, model.Lines.Count);
        Assert.Equal(1, model.DroppedLines);
        Assert.Equal(1, model.TruncatedLines);
        var oldText = model.BuildCopyText(true);

        var following = model.StartAsync();
        await factoryEntered.Task.WaitAsync(deadline);

        Assert.Equal(ContainerLogsState.Reading, model.State);
        Assert.Equal(2000, model.Lines.Count);
        Assert.Equal(2000, model.BufferedLineCount);
        Assert.Equal(1, model.DroppedLines);
        Assert.Equal(1, model.TruncatedLines);
        model.Refresh();
        Assert.Equal(2000, model.Lines.Count);
        Assert.Equal(2000, model.BufferedLineCount);
        Assert.Equal(1, model.DroppedLines);
        Assert.Equal(1, model.TruncatedLines);
        Assert.Equal(oldText, model.BuildCopyText(true));

        releaseFactory.TrySetResult();
        await following.WaitAsync(deadline);

        Assert.Empty(model.Lines);
        Assert.Equal(0, model.BufferedLineCount);
        Assert.Equal(0, model.DroppedLines);
        Assert.Equal(0, model.TruncatedLines);
        Assert.False(model.IsBufferLimited);
        Assert.Equal(ContainerLogsState.Reading, model.State);
    }

    // The view refreshes from inside the change of Lines while a stream is read (ContainerLogsView.RefreshOutput), and that
    // refresh runs in the lock of the change. It must not bring the old lines back from a snapshot that is not cleared yet:
    // they would stand next to the counters of the new stream.
    [Fact]
    public async Task ARefreshFromInsideTheChangeOfLinesNeverBringsTheOldLinesBack()
    {
        var sources = new Queue<IContainerLogSource>([new Source("old one\nold two\n", complete: true), new FollowingSource()]);
        await using var model = new ContainerLogsViewModel(_ => sources.Dequeue());
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(["old one", "old two"], model.Lines.Select(line => line.Line.Text));
        var refreshes = 0;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(model.Lines) || model.State != ContainerLogsState.Reading)
                return;
            refreshes++;
            model.Refresh();
        };

        await model.StartAsync();

        Assert.True(refreshes > 0, "The view's refresh from inside the change of Lines did not run.");
        Assert.Equal(ContainerLogsState.Reading, model.State);
        Assert.Empty(model.Lines);
        Assert.Equal(0, model.BufferedLineCount);
        Assert.Equal(0, model.MatchCount);
    }

    // A stop that timed out keeps its stream, and the old process may still run: the text says to close the dialog. Follow
    // starts nothing then, also once the old source has ended, until the dialog is closed.
    [Fact]
    public async Task FollowAfterAStopThatTimedOutStartsNothingEvenOnceTheOldSourceEnded()
    {
        var stuck = new CancellationIgnoringSource();
        var asked = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            asked++;
            return stuck;
        });
        await model.StartAsync();
        await stuck.Waiting.Task.WaitAsync(deadline);
        await Assert.ThrowsAsync<TimeoutException>(model.StopAsync);
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.StopTimedOut, model.Failure);

        await model.StartAsync();
        Assert.Equal(1, asked);

        stuck.Release.TrySetResult();
        await model.Completion.WaitAsync(deadline);
        await model.StartAsync();

        Assert.Equal(1, asked);
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.StopTimedOut, model.Failure);
    }

    [Fact]
    public async Task InvalidOptionsNeverReachFactoryAndFactoryFailureIsHonest()
    {
        int calls = 0;
        await using var model = new ContainerLogsViewModel(_ =>
        {
            calls++;
            throw new IOException("private factory detail");
        });
        Assert.Equal(new ContainerLogOptions(), model.Options);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.Options = new(Tail: -1));
        Assert.Throws<ArgumentNullException>(() => model.Options = null!);
        Assert.Equal(200, model.Options.Tail);
        Assert.Equal(0, calls);
        await model.StartAsync();
        Assert.Equal(ContainerLogsState.Failed, model.State);
        Assert.Equal(ContainerLogsFailure.SourceFailed, model.Failure);
    }

    [Fact]
    public async Task PlainOrdinalSearchHasExactOverlappingRangesAndPreservesStreams()
    {
        await using var model = new ContainerLogsViewModel(_ => new Source(
            "\x1b[31mAaAa [.*] I\u0131\x1b[0m\n", complete: true));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(ContainerLogsState.Completed, model.State);
        Assert.Equal("AaAa [.*] I\u0131", Assert.Single(model.Lines).Line.Text);
        Assert.Equal(LogOutput.StandardError, model.Lines[0].Line.Stream);
        model.Search = "aa";
        Assert.Equal([new LogMatch(0, 2), new(1, 2), new(2, 2)], model.Lines[0].Matches);
        Assert.Equal(3, model.MatchCount);
        model.Search = "[.*]";
        Assert.Equal(new LogMatch(5, 4), Assert.Single(model.Lines[0].Matches));
        model.Search = "i";
        Assert.Equal(new LogMatch(10, 1), Assert.Single(model.Lines[0].Matches));
        model.Search = "";
        Assert.Equal(0, model.MatchCount);
        model.Wrap = false;
        model.PauseAutoScroll = true;
        Assert.False(model.Wrap);
        Assert.True(model.PauseAutoScroll);
    }

    [Fact]
    public async Task RefreshWithUnchangedSearchReusesPresentedLinesAndTheLinesArray()
    {
        await using var model = await CompletedModel("one\ntwo\nthree\n");
        var lines = model.Lines;
        var elements = lines.ToArray();
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Lines) ? 1 : 0;

        model.Refresh();

        Assert.Equal(3, elements.Length);
        Assert.Same(lines, model.Lines);
        Assert.All(elements.Zip(model.Lines), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task RefreshReusesAThousandLinesWithoutRecomputing()
    {
        await using var model = await CompletedModel(
            string.Concat(Enumerable.Range(0, 1000).Select(index => $"line {index} needle\n")));
        model.Search = "needle";
        var elements = model.Lines.ToArray();

        model.Refresh();

        Assert.Equal(1000, elements.Length);
        Assert.All(elements.Zip(model.Lines), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(1000, model.MatchCount);
    }

    [Fact]
    public async Task SearchChangeRecomputesTheCache()
    {
        await using var model = await CompletedModel("a needle\nno match\n");
        var plain = model.Lines.ToArray();

        model.Search = "needle";
        var searched = model.Lines.ToArray();
        model.Search = "";

        Assert.All(plain.Zip(searched), pair => Assert.NotSame(pair.First, pair.Second));
        Assert.Equal(new LogMatch(2, 6), Assert.Single(searched[0].Matches));
        Assert.Empty(searched[1].Matches);
        Assert.All(searched.Zip(model.Lines), pair => Assert.NotSame(pair.First, pair.Second));
        Assert.All(plain.Zip(model.Lines), pair => Assert.NotSame(pair.First, pair.Second));
        Assert.Equal(0, model.MatchCount);
    }

    [Fact]
    public async Task RestartClearsThePresentedCache()
    {
        var sources = new Queue<Source>([new("same\n", complete: true), new("same\n", complete: true)]);
        await using var model = new ContainerLogsViewModel(_ => sources.Dequeue());
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        await model.StopAsync();
        var first = Assert.Single(model.Lines);

        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();

        Assert.Equal(first.Line, Assert.Single(model.Lines).Line);
        Assert.NotSame(first, model.Lines[0]);
    }

    [Fact]
    public async Task EmptySearchProducesNoMatches()
    {
        await using var model = await CompletedModel("text\n\n");
        model.Search = "";

        Assert.All(model.Lines, line => Assert.Empty(line.Matches));
        Assert.Equal(0, model.MatchCount);
    }

    private static async Task<ContainerLogsViewModel> CompletedModel(string text)
    {
        var model = new ContainerLogsViewModel(_ => new Source(text, complete: true));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        return model;
    }

    [Fact]
    public async Task RealBufferBoundsExportsAndReportsLossAndTruncation()
    {
        await using var model = new ContainerLogsViewModel(_ => new Source(
            new string('x', 4096) + "x\n" + string.Concat(Enumerable.Repeat("kept\n", 2000)),
            complete: true, stdout: true));
        await model.StartAsync();
        await model.Completion.WaitAsync(deadline);
        model.Refresh();
        Assert.Equal(2000, model.Lines.Count);
        Assert.Equal(1, model.DroppedLines);
        Assert.Equal(1, model.TruncatedLines);
        Assert.True(model.IsBufferLimited);
        Assert.All(model.Lines, line => Assert.Equal(LogOutput.StandardOutput, line.Line.Stream));
        Assert.Throws<InvalidOperationException>(() => model.BuildCopyText(false));
        Assert.Throws<InvalidOperationException>(() => model.BuildSaveText(false));
        string expected = string.Join(Environment.NewLine, Enumerable.Repeat("[stdout] kept", 2000));
        Assert.Equal(expected, model.BuildCopyText(true));
        Assert.Equal(expected, model.BuildSaveText(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InProcessTeardownHangGuardsKeepTheirSpecificMessages(bool overlapping)
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        var message = overlapping ? OverlappingTeardownTimeoutMessage : BlockedStartupTeardownTimeoutMessage;

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => AwaitWithinAsync(never, TimeSpan.FromMilliseconds(50), message));

        Assert.Equal(message, error.Message);
    }

    private static string OverlappingTeardownTimeoutMessage =>
        $"Overlapping teardown did not observe its shared five-second deadline within " +
        $"{sharedTeardownBound.TotalSeconds:0} seconds.";

    private static string BlockedStartupTeardownTimeoutMessage =>
        $"Teardown during blocked startup did not observe its shared five-second deadline within " +
        $"{sharedTeardownBound.TotalSeconds:0} seconds.";

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<
            (SendOrPostCallback Callback, object? State)> callbacks = [];
        public int Pending => callbacks.Count;

        public override void Post(SendOrPostCallback callback, object? state) =>
            callbacks.Enqueue((callback, state));

        public void Run(Action action)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { action(); }
            finally { SetSynchronizationContext(previous); }
        }

        public void Drain()
        {
            while (callbacks.TryDequeue(out var callback))
                Run(() => callback.Callback(callback.State));
        }
    }

    private sealed class Source(string text, bool fail = false, bool complete = false, bool stdout = false)
        : IContainerLogSource
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads, Disposals;
        public CancellationToken Token;
        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            Reads++;
            Token = token;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                for (int offset = 0; offset < bytes.Length; offset += 4096)
                    yield return new(stdout ? LogOutput.StandardOutput : LogOutput.StandardError,
                        bytes.AsMemory(offset, Math.Min(4096, bytes.Length - offset)));
                Waiting.TrySetResult();
                if (fail) throw new IOException("private runtime detail");
                if (!complete) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally { Disposals++; }
        }
    }

    private sealed class CancellationIgnoringSource : IContainerLogSource
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Disposals;

        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            try
            {
                using var registration = cancellationToken.Register(() => CancellationObserved.TrySetResult());
                yield return new(LogOutput.StandardOutput, Encoding.UTF8.GetBytes("old\n"));
                Waiting.TrySetResult();
                await Release.Task;
            }
            finally { Interlocked.Increment(ref Disposals); }
        }
    }

    private sealed class QueuedBeforeStopSource : IContainerLogSource
    {
        private readonly Channel<LogChunk> queued = Channel.CreateBounded<LogChunk>(49);
        public TaskCompletionSource Waiting { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Ends when the last chunk has been read, while the stream stays open.</summary>
        public TaskCompletionSource Drained { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public QueuedBeforeStopSource()
        {
            for (int index = 1; index <= 49; index++)
                Assert.True(queued.Writer.TryWrite(
                    new(LogOutput.StandardOutput, Encoding.UTF8.GetBytes($"line {index}\n"))));
            Assert.True(queued.Writer.TryComplete());
        }

        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (int index = 0; index < 43; index++)
                yield return await queued.Reader.ReadAsync(cancellationToken);

            Waiting.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            while (queued.Reader.TryRead(out var chunk))
                yield return chunk;
            yield return new(LogOutput.StandardOutput, Encoding.UTF8.GetBytes("final"));
            Drained.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class NeverCompletingQueuedOutputSource : IContainerLogSource
    {
        private readonly Channel<LogChunk> queued = Channel.CreateBounded<LogChunk>(1);
        public TaskCompletionSource Waiting { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }

        public NeverCompletingQueuedOutputSource()
        {
            Assert.True(queued.Writer.TryWrite(
                new(LogOutput.StandardOutput, Encoding.UTF8.GetBytes("unread-queued-output\n"))));
            Assert.True(queued.Writer.TryComplete());
        }

        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Token = cancellationToken;
            Waiting.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested)
                    CancellationObserved.TrySetResult();
            }
            yield break;
        }
    }

    private sealed class FrozenTimeProvider : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period) =>
            new FrozenTimer();

        private sealed class FrozenTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
            public void Dispose() { }
        }
    }

    private sealed class DrainFaultSource : IContainerLogSource
    {
        public TaskCompletionSource Waiting { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }

        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Token = cancellationToken;
            Waiting.TrySetResult();
            await Task.Delay(50, CancellationToken.None);
            throw new IOException("private source fault");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
    }

    private sealed class FollowingSource : IContainerLogSource
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads, Disposals;
        public CancellationToken Token;

        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            Token = cancellationToken;
            try
            {
                Waiting.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                yield break;
            }
            finally { Interlocked.Increment(ref Disposals); }
        }
    }

    private static async Task<(TimeSpan Elapsed, Exception? Error)> MeasureStopAsync(Func<Task> action)
    {
        var stopwatch = Stopwatch.StartNew();
        var error = await Record.ExceptionAsync(action);
        return (stopwatch.Elapsed, error);
    }

    private static async Task<TimeSpan> MeasureDelayAsync(TimeSpan delay)
    {
        var stopwatch = Stopwatch.StartNew();
        await Task.Delay(delay);
        return stopwatch.Elapsed;
    }

    private static async Task<T> AwaitWithinAsync<T>(Task<T> task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            return await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static async Task AwaitWithinAsync(Task task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }
}
