using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RuntimeEventSubscriptionTests
{
    [Fact]
    public void BackoffDoublesToCapAndResetsAfterAnEvent()
    {
        var backoff = new RuntimeEventBackoff(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(25));

        Assert.Equal(TimeSpan.FromMilliseconds(10), backoff.NextDelay());
        Assert.Equal(TimeSpan.FromMilliseconds(20), backoff.NextDelay());
        Assert.Equal(TimeSpan.FromMilliseconds(25), backoff.NextDelay());
        Assert.Equal(TimeSpan.FromMilliseconds(25), backoff.NextDelay());
        backoff.Reset();
        Assert.Equal(TimeSpan.FromMilliseconds(10), backoff.NextDelay());
    }

    [Fact]
    public async Task ConcurrentStateChangesPublishAtomicStatusAndOrderedNotificationsOutsideTheLock()
    {
        await using var subscription = new RuntimeEventSubscription(
            new FakeEventSource(), _ => Task.CompletedTask, TimeSpan.Zero,
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)));
        using var releaseFirstNotification = new ManualResetEventSlim();
        var firstNotificationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = new ConcurrentQueue<(RuntimeEventStreamState State, RuntimeEventStreamFailure Failure)>();
        var activeNotifications = 0;
        var overlappingNotifications = 0;
        subscription.StateChanged += (state, failure) =>
        {
            if (Interlocked.Increment(ref activeNotifications) > 1)
                Interlocked.Exchange(ref overlappingNotifications, 1);
            try
            {
                notifications.Enqueue((state, failure));
                if (failure == RuntimeEventStreamFailure.StreamEnded)
                {
                    firstNotificationEntered.TrySetResult();
                    releaseFirstNotification.Wait();
                }
            }
            finally { Interlocked.Decrement(ref activeNotifications); }
        };

        var firstChange = Task.Run(() =>
            subscription.SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamEnded));
        try
        {
            await firstNotificationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Run(() =>
                subscription.SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.RefreshFailed))
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(
                (RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.RefreshFailed),
                subscription.CurrentStatus);
            Assert.Equal(
                [(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamEnded)],
                notifications.ToArray());
            Assert.Equal(0, Volatile.Read(ref overlappingNotifications));
        }
        finally { releaseFirstNotification.Set(); }

        await firstChange.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(
            [
                (RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamEnded),
                (RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.RefreshFailed)
            ],
            notifications.ToArray());
    }

    [Fact]
    public async Task ReentrantStateChangeIsPublishedAfterTheCurrentNotification()
    {
        await using var subscription = new RuntimeEventSubscription(
            new FakeEventSource(), _ => Task.CompletedTask, TimeSpan.Zero,
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)));
        var notifications = new List<string>();
        subscription.StateChanged += (state, failure) =>
        {
            notifications.Add($"start:{state}:{failure}");
            if (failure == RuntimeEventStreamFailure.StreamEnded)
                subscription.SetState(RuntimeEventStreamState.Live, RuntimeEventStreamFailure.None);
            notifications.Add($"end:{state}:{failure}");
        };

        subscription.SetState(RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamEnded);

        Assert.Equal(
            [
                "start:Stale:StreamEnded",
                "end:Stale:StreamEnded",
                "start:Live:None",
                "end:Live:None"
            ],
            notifications);
        Assert.Equal(
            (RuntimeEventStreamState.Live, RuntimeEventStreamFailure.None),
            subscription.CurrentStatus);
    }

    [Fact]
    public async Task EventBurstCoalescesRefreshManualRefreshWorksAndStreamExitMarksDataStale()
    {
        var source = new FakeEventSource();
        var delay = new ControlledDelay(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10));
        var refreshes = 0;
        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var subscription = new RuntimeEventSubscription(
            source,
            _ =>
            {
                if (Interlocked.Increment(ref refreshes) == 1)
                    refreshed.SetResult();
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(1),
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)),
            delay.DelayAsync);
        subscription.StateChanged += (state, failure) =>
        {
            if (state == RuntimeEventStreamState.Stale && failure == RuntimeEventStreamFailure.StreamEnded)
                streamEnded.TrySetResult();
        };

        subscription.Start();
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Publish(Event("start"));
        await delay.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Publish(Event("stop"));
        source.Publish(Event("die"));
        await source.WaitForConsumedAsync(3);
        delay.Release();
        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, refreshes);
        Assert.Equal(1, delay.RefreshWindowCalls);
        Assert.Equal(RuntimeEventStreamState.Live, subscription.State);
        Assert.Equal(RuntimeEventStreamFailure.None, subscription.Failure);
        await subscription.RefreshNowAsync();
        Assert.Equal(2, refreshes);

        source.End();
        await Task.WhenAll(
            streamEnded.Task.WaitAsync(TimeSpan.FromSeconds(5)),
            delay.BackoffEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(RuntimeEventStreamState.Stale, subscription.State);
        Assert.Equal(RuntimeEventStreamFailure.StreamEnded, subscription.Failure);
        await subscription.StopAsync();
        Assert.True(delay.Canceled);
    }

    [Fact]
    public async Task EventsAfterTheDrainRequestExactlyOneTrailingRefresh()
    {
        var source = new FakeEventSource();
        var delay = new ControlledDelay(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10));
        var firstRefreshEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trailingRefreshCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshes = 0;
        await using var subscription = new RuntimeEventSubscription(
            source,
            _ =>
            {
                var call = Interlocked.Increment(ref refreshes);
                if (call == 1)
                {
                    firstRefreshEntered.TrySetResult();
                    return releaseFirstRefresh.Task;
                }
                trailingRefreshCompleted.TrySetResult();
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(1),
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)),
            delay.DelayAsync);

        subscription.Start();
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Publish(Event("start"));
        await delay.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        delay.Release();
        await firstRefreshEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        source.Publish(Event("stop"));
        source.Publish(Event("die"));
        await source.WaitForConsumedAsync(3);
        releaseFirstRefresh.SetResult();
        await Task.WhenAll(
            delay.SecondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)),
            trailingRefreshCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(2, refreshes);
        Assert.Equal(2, delay.RefreshWindowCalls);
        await subscription.StopAsync();
    }

    [Fact]
    public async Task SourceFailureMarksStaleWithoutExposingExceptionText()
    {
        var source = new FakeEventSource(new InvalidDataException("secret-payload"));
        var delay = new ControlledDelay(TimeSpan.Zero, TimeSpan.FromMilliseconds(10));
        await using var subscription = new RuntimeEventSubscription(
            source, _ => Task.CompletedTask, TimeSpan.Zero,
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)), delay.DelayAsync);

        subscription.Start();
        await delay.BackoffEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RuntimeEventStreamState.Stale, subscription.State);
        Assert.Equal(RuntimeEventStreamFailure.StreamFailed, subscription.Failure);
        Assert.DoesNotContain("secret-payload", subscription.Failure.ToString());
        await subscription.StopAsync();
    }

    [Fact]
    public async Task SubscriptionBackoffGrowsHoldsCapAndResetsAfterAnEvent()
    {
        var source = new ScriptedEventSource(
            new(),
            new(),
            new(),
            new(),
            new(),
            new(Event("reset")),
            new(),
            new(),
            new());
        var refreshWindow = TimeSpan.FromTicks(1);
        var delay = new StepDelay(refreshWindow);
        await using var subscription = new RuntimeEventSubscription(
            source, _ => Task.CompletedTask, refreshWindow,
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40)), delay.DelayAsync);

        subscription.Start();
        var expectedDelays = new[]
        {
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(40),
            TimeSpan.FromMilliseconds(40),
            TimeSpan.FromMilliseconds(40)
        };
        for (var index = 0; index < expectedDelays.Length; index++)
        {
            var subscriptionCount = index + 1;
            await source.WaitForSubscribeCountAsync(subscriptionCount);
            var request = await delay.NextAsync();
            Assert.Equal(expectedDelays[index], request.Duration);
            request.Release();
            await source.WaitForSubscribeCountAsync(subscriptionCount + 1);
        }

        await source.WaitForConsumedAsync(1);
        var resetRequest = await delay.NextAsync();
        Assert.Equal(TimeSpan.FromMilliseconds(10), resetRequest.Duration);
        Assert.Equal(6, source.SubscribeCount);
        resetRequest.Release();
        await source.WaitForSubscribeCountAsync(7);

        var nextRequest = await delay.NextAsync();
        Assert.Equal(TimeSpan.FromMilliseconds(20), nextRequest.Duration);
        Assert.Equal(7, source.SubscribeCount);
        nextRequest.Release();
        await source.WaitForSubscribeCountAsync(8);
        await subscription.StopAsync();
    }

    [Fact]
    public async Task BackgroundRefreshFailureMarksStaleWithoutExposingExceptionText()
    {
        var source = new ScriptedEventSource(new StreamAttempt(Event("refresh"), WaitAfterEvent: true));
        var delay = new StepDelay(TimeSpan.Zero);
        var stale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var subscription = new RuntimeEventSubscription(
            source,
            _ => throw new InvalidOperationException("secret-refresh-payload"),
            TimeSpan.Zero,
            new(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40)),
            delay.DelayAsync);
        subscription.StateChanged += (state, failure) =>
        {
            if (state == RuntimeEventStreamState.Stale && failure == RuntimeEventStreamFailure.RefreshFailed)
                stale.TrySetResult();
        };

        subscription.Start();
        await source.WaitForConsumedAsync(1);
        await stale.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RuntimeEventStreamState.Stale, subscription.State);
        Assert.Equal(RuntimeEventStreamFailure.RefreshFailed, subscription.Failure);
        Assert.DoesNotContain("secret-refresh-payload", subscription.Failure.ToString());
        await subscription.StopAsync();
    }

    [Fact]
    public async Task ManualRefreshRejectsInvalidLifetimeAndPreservesCallerCancellationAndFailures()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var subscription = new RuntimeEventSubscription(new FakeEventSource(), async token =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            throw new InvalidOperationException("refresh failed");
        }, TimeSpan.Zero, new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => subscription.RefreshNowAsync());
        subscription.Start();
        using var caller = new CancellationTokenSource();
        var refresh = subscription.RefreshNowAsync(caller.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => subscription.RefreshNowAsync());
        Assert.Equal("refresh failed", failure.Message);
        await subscription.DisposeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => subscription.RefreshNowAsync());
    }

    [Fact]
    public async Task StopCancelsAndAwaitsManualRefreshAndIsConcurrentSafe()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackCalls = 0;
        await using var subscription = new RuntimeEventSubscription(new FakeEventSource(), async token =>
        {
            if (Interlocked.Increment(ref callbackCalls) != 1)
                return;
            entered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException)
            {
                canceled.TrySetResult();
                await finish.Task;
                throw;
            }
        }, TimeSpan.Zero, new(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1)));

        subscription.Start();
        var refresh = subscription.RefreshNowAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stop = subscription.StopAsync();
        Assert.Same(stop, subscription.StopAsync());
        var dispose = subscription.DisposeAsync().AsTask();
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(stop.IsCompleted);
        Assert.False(dispose.IsCompleted);
        var refreshRejection = await Record.ExceptionAsync(() => subscription.RefreshNowAsync());
        var callbackCountAfterRejection = Volatile.Read(ref callbackCalls);
        finish.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        await Task.WhenAll(stop, dispose).WaitAsync(TimeSpan.FromSeconds(5));
        var notRunning = Assert.IsType<InvalidOperationException>(refreshRejection);
        Assert.Equal("The event subscription is not running.", notRunning.Message);
        Assert.Equal(1, callbackCountAfterRejection);
    }

    [Fact]
    public async Task FiniteWatchConsumesTypedEventOnceAndDoesNotReconnect()
    {
        var source = new ScriptedEventSource(new(Event("start")), new(Event("late")));
        RuntimeEvent? accepted = null;
        await using var subscription = new RuntimeEventSubscription(
            source, _ => Task.CompletedTask, TimeSpan.Zero,
            new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)),
            eventReceivedAsync: (runtimeEvent, _) =>
            {
                accepted = runtimeEvent;
                return ValueTask.CompletedTask;
            },
            reconnect: false);

        subscription.Start();
        await source.WaitForConsumedAsync(1);
        await Task.Delay(50);

        Assert.Equal("start", accepted?.Action);
        Assert.Equal(1, source.SubscribeCount);
        Assert.Equal(RuntimeEventStreamFailure.StreamEnded, subscription.Failure);
    }

    [Fact]
    public async Task SessionTimelineRequiresExactConsentAndBoundsBurst()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());

        Assert.False(await view.StartAsync(null));
        Assert.False(await view.StartAsync(new(45, "PodWin")));
        Assert.Equal(0, source.ActiveReaders);
        await view.StartAsync(new(44, "PodWin"));
        Assert.False(view.IsStreamWarningVisible);
        for (var index = 0; index <= SessionEventsViewModel.EventCapacity; index++)
            source.Publish(Event($"event-{index}", $"id-{index}"));
        await source.WaitForConsumedAsync(SessionEventsViewModel.EventCapacity + 1);
        await WaitUntil(() => view.DiscardedOlderEvents);

        Assert.Equal(SessionEventsViewModel.EventCapacity, view.Events.Count);
        Assert.Equal("id-1", view.Events[0].Identifier);
        Assert.True(view.DiscardedOlderEvents);
        await view.StopAsync();
    }

    [Fact]
    public async Task CopyEventsCopiesShownRowsPrivatelyWithoutReadingAgain()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());

        Assert.False(view.CanCopyEvents);
        await view.StartAsync(new(44, "PodWin"));
        source.Publish(Event("start", "id-a"));
        source.Publish(Event("die", "id-b"));
        await source.WaitForConsumedAsync(2);
        await WaitUntil(() => view.Events.Count == 2);

        Assert.True(view.CanCopyEvents);
        var activeReaders = source.ActiveReaders;
        var clipboard = new RecordingClipboard();

        Assert.True(view.CopyEvents(clipboard));
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
        Assert.Equal(string.Join(Environment.NewLine,
            string.Join("\t", view.Events[0].UtcTimestamp, view.Events[0].ResourceType,
                view.Events[0].Action, "id-a"),
            string.Join("\t", view.Events[1].UtcTimestamp, view.Events[1].ResourceType,
                view.Events[1].Action, "id-b")),
            clipboard.Text);
        Assert.Equal(activeReaders, source.ActiveReaders);
        await view.StopAsync();
    }

    [Fact]
    public void SessionTimelineFormatsLocalAndUtcTimestampsAcrossMidnight()
    {
        var utc = new DateTimeOffset(2026, 12, 6, 4, 16, 20, 123, TimeSpan.Zero);
        var milliseconds = utc.ToUnixTimeMilliseconds();
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("fr-FR").Clone();
        culture.DateTimeFormat.TimeSeparator = "-";

        var plusFiveThirty = TimeZoneInfo.CreateCustomTimeZone(
            "podwin-events-plus-0530", TimeSpan.FromHours(5.5), "+05:30", "+05:30");
        var localPlus = SessionEventRow.FormatTimestamp(
            utc.ToUnixTimeSeconds(), checked(milliseconds * 1_000_000), plusFiveThirty, culture);
        Assert.Equal("09:46:20.123", localPlus.LocalTime);
        Assert.Equal("2026-12-06T04:16:20.123Z", localPlus.UtcTimestamp);

        var minusEight = TimeZoneInfo.CreateCustomTimeZone(
            "podwin-events-minus-0800", TimeSpan.FromHours(-8), "-08:00", "-08:00");
        var localMinus = SessionEventRow.FormatTimestamp(
            utc.ToUnixTimeSeconds(), checked(milliseconds * 1_000_000), minusEight, culture);
        Assert.Equal("20:16:20.123", localMinus.LocalTime);
        Assert.Equal(localPlus.UtcTimestamp, localMinus.UtcTimestamp);
    }

    [Fact]
    public async Task SessionTimelineMapsInjectedTimeZoneToLocalAndUtcRowFields()
    {
        var utc = new DateTimeOffset(2026, 12, 6, 4, 16, 20, 123, TimeSpan.Zero);
        var plusFiveThirty = TimeZoneInfo.CreateCustomTimeZone(
            "podwin-events-row-plus-0530", TimeSpan.FromHours(5.5), "+05:30", "+05:30");
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action(),
            static () => new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)),
            localTimeZone: plusFiveThirty,
            displayCulture: CultureInfo.GetCultureInfo("fr-FR"));
        await view.StartAsync(new(44, "PodWin"));
        source.Publish(new()
        {
            Type = "container",
            Action = "start",
            Actor = new RuntimeEventActor { ID = "podwin", Attributes = [] },
            Scope = "local",
            Time = utc.ToUnixTimeSeconds(),
            TimeNano = checked(utc.ToUnixTimeMilliseconds() * 1_000_000)
        });
        await source.WaitForConsumedAsync(1);
        await WaitUntil(() => view.Events.Count == 1);

        var row = Assert.Single(view.Events);
        Assert.Equal("09:46:20.123", row.LocalTime);
        Assert.Equal("2026-12-06T04:16:20.123Z", row.UtcTimestamp);
    }

    [Fact]
    public async Task SessionTimelineClearsDisconnectWarningWhenAWatchRestarts()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());
        await view.StartAsync(new(44, "PodWin"));
        await view.TargetChangedAsync();

        Assert.True(view.IsStreamWarningVisible);
        await view.StartAsync(new(44, "PodWin"));

        Assert.True(view.IsRunning);
        Assert.False(view.IsStreamWarningVisible);
    }

    [Fact]
    public async Task SessionTimelineClearsWarningWhenTheStreamReachesLive()
    {
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), new FakeEventSource(), new KeyStrings(), action => action());
        var applyStatus = typeof(SessionEventsViewModel).GetMethod(
            "ApplyStatus", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic)!;
        applyStatus.Invoke(view, [RuntimeEventStreamState.Stale, RuntimeEventStreamFailure.StreamFailed]);
        Assert.True(view.IsStreamWarningVisible);

        applyStatus.Invoke(view, [RuntimeEventStreamState.Live, RuntimeEventStreamFailure.None]);

        Assert.True(view.IsRunning);
        Assert.False(view.IsStreamWarningVisible);
        Assert.Equal("SessionEventsWatchingStatus", view.Status);
    }

    [Fact]
    public async Task SessionTimelineTeardownFailureReportClearsWarning()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());
        await view.StartAsync(new(44, "PodWin"));
        await view.TargetChangedAsync();

        view.ReportStoppedAfterTeardownFailure();

        Assert.False(view.IsRunning);
        Assert.False(view.IsStreamWarningVisible);
    }

    [Fact]
    public async Task SessionTimelineShowsMidStreamFailureAsDisconnectedNotEmpty()
    {
        var source = new FakeEventSource(new InvalidDataException("secret"));
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());
        var changes = new List<string?>();
        view.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        Assert.False(view.IsStreamWarningVisible);
        await view.StartAsync(new(44, "PodWin"));
        await WaitUntil(() => view.Status == "Disconnected");

        Assert.False(view.IsRunning);
        Assert.True(view.IsStreamWarningVisible);
        Assert.Contains(nameof(view.IsStreamWarningVisible), changes);
        Assert.Contains("Disconnected", view.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(view.Events);
        await view.StopAsync();
        Assert.False(view.IsStreamWarningVisible);
    }

    [Fact]
    public async Task SessionTimelineShowsEofAsIncompleteRatherThanNoEvents()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());
        await view.StartAsync(new(44, "PodWin"));
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        source.End();
        await WaitUntil(() => view.Status == "SessionEventsEndedStatus");

        Assert.False(view.IsRunning);
        Assert.NotEqual("SessionEventsStoppedEmpty", view.Status);
        Assert.Empty(view.Events);
    }

    [Fact]
    public async Task SessionTimelineRapidStopNavigationAndTargetSwitchDrainReadersAndRejectLateRows()
    {
        foreach (var teardown in new[] { "stop", "navigation", "target" })
        {
            var queued = new List<Action>();
            var queueDispatches = false;
            var source = new FakeEventSource();
            await using var view = new SessionEventsViewModel(
                new(44, "PodWin"), source, new KeyStrings(), action =>
                {
                    if (queueDispatches)
                        queued.Add(action);
                    else
                        action();
                });
            await view.StartAsync(new(44, "PodWin"));
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            queueDispatches = true;
            source.Publish(Event("accepted"));
            await source.WaitForConsumedAsync(1);
            var rowsBeforeTeardown = view.Events.Count;
            queueDispatches = false;
            if (teardown == "stop")
                await view.StopAsync();
            else if (teardown == "navigation")
                await view.DisposeAsync();
            else
                await view.TargetChangedAsync();
            source.Publish(Event("late"));
            foreach (var action in queued.ToArray())
                action();

            await WaitUntil(() => source.ActiveReaders == 0);
            Assert.Equal(0, source.ActiveReaders);
            Assert.Equal(rowsBeforeTeardown, view.Events.Count);
            Assert.DoesNotContain(view.Events, row => row.Action == "late");
        }
    }

    [Fact]
    public async Task SessionTimelinePublishesContendedStartAndTargetChangeOnUiThread()
    {
        using var dispatcher = new ThreadAffinityDispatcher();
        var source = new SlowStopEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), dispatcher.Enqueue);
        view.PropertyChanged += (_, args) =>
            Assert.True(dispatcher.IsCurrentThread, $"'{args.PropertyName}' changed off the UI thread.");
        view.Events.CollectionChanged += (_, _) =>
            Assert.True(dispatcher.IsCurrentThread, "The event collection changed off the UI thread.");

        Assert.True(await dispatcher.RunAsync(() => view.StartAsync(new(44, "PodWin"))));
        source.Publish(Event("ui-thread"));
        await WaitUntil(() => view.Events.Count == 1);
        var stop = dispatcher.RunAsync(() => view.StopAsync());
        await source.Stopping.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var start = view.StartAsync(new(44, "PodWin"));
        source.ReleaseStop.TrySetResult();
        await stop;
        Assert.True(await start);
        await dispatcher.RunAsync(() => view.TargetChangedAsync());

        Assert.Equal("SessionEventsDisconnectedStatus", view.Status);
        Assert.True(view.IsStreamWarningVisible);
        Assert.Equal(0, source.ActiveReaders);
    }

    [Fact]
    public async Task SessionTimelineDoesNotCarryBufferedRowsIntoFreshWatch()
    {
        var source = new FakeEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action());
        await view.StartAsync(new(44, "PodWin"));
        source.Publish(Event("old"));
        await source.WaitForConsumedAsync(1);
        await view.StopAsync();

        await view.StartAsync(new(44, "PodWin"));
        source.Publish(Event("new"));
        await source.WaitForConsumedAsync(2);
        await WaitUntil(() => view.Events.Any(row => row.Action == "new"));

        Assert.DoesNotContain(view.Events, row => row.Action == "old");
    }

    [Fact]
    public async Task SessionTimelineDoesNotReceiveEventsAfterItsGenerationEnds()
    {
        var source = new LateYieldEventSource();
        var flushes = 0;
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action(),
            static () => new(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)),
            (_, _) =>
            {
                Interlocked.Increment(ref flushes);
                return Task.CompletedTask;
            });
        await view.StartAsync(new(44, "PodWin"));
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var stop = view.StopAsync();
        await source.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Release.TrySetResult();
        await stop;

        Assert.Equal(0, Volatile.Read(ref flushes));
        Assert.Empty(view.Events);
    }

    [Fact]
    public async Task SessionTimelineDoesNotFlushQueuedRowsAfterItsGenerationEnds()
    {
        var queued = new List<Action>();
        var queueDispatches = false;
        Action<Action> dispatch = action =>
        {
            lock (queued)
            {
                if (queueDispatches)
                {
                    queued.Add(action);
                    return;
                }
            }
            action();
        };
        var source = new SlowStopEventSource();
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), dispatch);
        await view.StartAsync(new(44, "PodWin"));
        queueDispatches = true;
        source.Publish(Event("stale"));
        await WaitUntil(() =>
        {
            lock (queued)
                return queued.Count > 1;
        });
        queueDispatches = false;
        var stop = view.StopAsync();
        await source.Stopping.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Action[] pending;
        lock (queued)
            pending = queued.ToArray();
        foreach (var action in pending)
            action();
        source.ReleaseStop.TrySetResult();
        await stop;

        Assert.DoesNotContain(view.Events, row => row.Action == "stale");
    }

    [Fact]
    public async Task SessionTimelineNeverReconnectsAfterEof()
    {
        var source = new ScriptedEventSource(new StreamAttempt(Event("only")));
        await using var view = new SessionEventsViewModel(
            new(44, "PodWin"), source, new KeyStrings(), action => action(),
            static () => new(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)));
        await view.StartAsync(new(44, "PodWin"));
        await WaitUntil(() => view.Status == "SessionEventsEndedStatus");
        await Task.Delay(100);

        Assert.Equal(1, source.SubscribeCount);
        Assert.False(view.IsRunning);
    }

    private static RuntimeEvent Event(string action, string? identifier = null) => new()
    {
        Type = "container",
        Action = action,
        Actor = new RuntimeEventActor { ID = identifier ?? "synthetic", Attributes = [] },
        Scope = "local",
        Time = 0,
        TimeNano = 0
    };

    private sealed class FakeEventSource(Exception? failure = null) : IRuntimeEventSource
    {
        private readonly Channel<RuntimeEvent> events = Channel.CreateUnbounded<RuntimeEvent>();
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActiveReaders => Volatile.Read(ref activeReaders);
        private int activeReaders;

        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            Interlocked.Increment(ref activeReaders);
            try
            {
            if (failure is not null)
                throw failure;
            await foreach (var item in events.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
                MarkConsumed();
            }
            }
            finally { Interlocked.Decrement(ref activeReaders); }
        }

        public void Publish(RuntimeEvent value) => events.Writer.TryWrite(value);
        public void End() => events.Writer.TryComplete();

        public async Task WaitForConsumedAsync(int expected)
        {
            while (true)
            {
                Task wait;
                lock (consumedLock)
                {
                    if (consumed >= expected)
                        return;
                    wait = consumedChanged.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        private readonly object consumedLock = new();
        private TaskCompletionSource consumedChanged =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int consumed;

        private void MarkConsumed()
        {
            TaskCompletionSource changed;
            lock (consumedLock)
            {
                consumed++;
                changed = consumedChanged;
                consumedChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            changed.TrySetResult();
        }
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public string Text { get; private set; } = "";
        public ClipboardWriteOptions Options { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Text = text;
            Options = options;
            return true;
        }
    }

    private sealed class KeyStrings : IUiStrings
    {
        public string GetString(string key) => key == "SessionEventsFailedStatus"
            ? "Disconnected"
            : key;
    }

    private sealed class SlowStopEventSource : IRuntimeEventSource
    {
        private readonly Channel<RuntimeEvent> events = Channel.CreateUnbounded<RuntimeEvent>();
        public TaskCompletionSource Stopping { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseStop { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActiveReaders => Volatile.Read(ref activeReaders);
        private int activeReaders;

        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref activeReaders);
            try
            {
                await foreach (var runtimeEvent in events.Reader.ReadAllAsync(cancellationToken))
                    yield return runtimeEvent;
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    Stopping.TrySetResult();
                    await ReleaseStop.Task;
                }
                Interlocked.Decrement(ref activeReaders);
            }
        }

        public void Publish(RuntimeEvent value) => events.Writer.TryWrite(value);
    }

    private sealed class LateYieldEventSource : IRuntimeEventSource
    {
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Canceled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.Register(() => Canceled.TrySetResult());
            Started.TrySetResult();
            await Release.Task;
            yield return Event("late");
        }
    }

    private sealed class ThreadAffinityDispatcher : IDisposable
    {
        private readonly BlockingCollection<Action> actions = [];
        private readonly Thread thread;

        public ThreadAffinityDispatcher()
        {
            thread = new Thread(Run);
            thread.Start();
        }

        public bool IsCurrentThread => Thread.CurrentThread == thread;

        public void Enqueue(Action action) => actions.Add(action);

        public Task<bool> RunAsync(Func<Task<bool>> action) =>
            RunCoreAsync(async () =>
            {
                await action();
                return true;
            });

        public Task RunAsync(Func<Task> action) => RunCoreAsync(action);

        public void Dispose()
        {
            actions.CompleteAdding();
            thread.Join();
            actions.Dispose();
        }

        private Task RunCoreAsync(Func<Task> action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(async () =>
            {
                try
                {
                    await action();
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });
            return completion.Task;
        }

        private async Task<bool> RunCoreAsync(Func<Task<bool>> action)
        {
            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(async () =>
            {
                try
                {
                    completion.TrySetResult(await action());
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });
            return await completion.Task;
        }

        private void Run()
        {
            foreach (var action in actions.GetConsumingEnumerable())
                action();
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private sealed class ScriptedEventSource(params StreamAttempt[] attempts) : IRuntimeEventSource
    {
        private readonly object sync = new();
        private TaskCompletionSource subscribeChanged =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource consumedChanged =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int consumed;
        private int subscribeCount;

        public int SubscribeCount => Volatile.Read(ref subscribeCount);

        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var index = Interlocked.Increment(ref subscribeCount) - 1;
            SignalChanged(ref subscribeChanged);
            var attempt = attempts[index];
            if (attempt.Event is not null)
            {
                yield return attempt.Event;
                MarkConsumed();
            }
            if (attempt.WaitAfterEvent)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (attempt.Failure is not null)
                throw attempt.Failure;
        }

        public async Task WaitForSubscribeCountAsync(int expected)
        {
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (subscribeCount >= expected)
                        return;
                    wait = subscribeChanged.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        public async Task WaitForConsumedAsync(int expected)
        {
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (consumed >= expected)
                        return;
                    wait = consumedChanged.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        private void SignalChanged(ref TaskCompletionSource changed)
        {
            TaskCompletionSource previous;
            lock (sync)
            {
                previous = changed;
                changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            previous.TrySetResult();
        }

        private void MarkConsumed()
        {
            TaskCompletionSource previous;
            lock (sync)
            {
                consumed++;
                previous = consumedChanged;
                consumedChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            previous.TrySetResult();
        }
    }

    private sealed record StreamAttempt(
        RuntimeEvent? Event = null, Exception? Failure = null, bool WaitAfterEvent = false);

    private sealed class ControlledDelay(TimeSpan refreshWindow, TimeSpan backoffDelay)
    {
        private readonly TaskCompletionSource release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int refreshWindowCalls;

        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource BackoffEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Canceled { get; private set; }
        public int RefreshWindowCalls => Volatile.Read(ref refreshWindowCalls);

        public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            if (delay == refreshWindow)
            {
                var call = Interlocked.Increment(ref refreshWindowCalls);
                if (call == 1)
                {
                    Entered.TrySetResult();
                    await release.Task.WaitAsync(cancellationToken);
                }
                else if (call == 2)
                    SecondEntered.TrySetResult();
                return;
            }
            if (delay != backoffDelay)
                throw new InvalidOperationException($"Unexpected delay: {delay}.");

            BackoffEntered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            catch (OperationCanceledException) { Canceled = true; throw; }
        }

        public void Release() => release.TrySetResult();
    }

    private sealed class StepDelay(TimeSpan ignoredDelay)
    {
        private readonly Channel<DelayRequest> requests = Channel.CreateUnbounded<DelayRequest>();

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            if (delay == ignoredDelay)
                return Task.CompletedTask;
            var request = new DelayRequest(delay);
            requests.Writer.TryWrite(request);
            return request.WaitAsync(cancellationToken);
        }

        public async Task<DelayRequest> NextAsync() =>
            await requests.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class DelayRequest(TimeSpan duration)
    {
        private readonly TaskCompletionSource released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TimeSpan Duration { get; } = duration;
        public Task WaitAsync(CancellationToken cancellationToken) =>
            released.Task.WaitAsync(cancellationToken);
        public void Release() => released.TrySetResult();
    }
}
