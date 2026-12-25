using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OwnedRuntimeTelemetryTests
{
    private static readonly TimeSpan startupBound = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BindsReviewedArgumentsAndTypedFixturesOnlyWhenEnumerated(bool events)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(events))})");
        var source = harness.Telemetry.CreateEventSource(harness.Target);
        Assert.False(File.Exists(harness.Marker));
        Assert.Empty(harness.Prerequisites.Calls);
        if (events)
        {
            var rows = await Collect(source.SubscribeAsync(default)).WaitAsync(timeout);
            Assert.Equal(5, rows.Count);
            Assert.Equal("synthetic-a", rows[0].Actor.ID);
            Assert.Equal(1762214400000000001, rows[0].TimeNano);
            Assert.Equal("future-kind", rows[^1].Type);
        }
        else
        {
            var rows = await harness.Telemetry.ReadStatsSnapshotAsync(harness.Target, default).WaitAsync(timeout);
            Assert.Equal(["synthetic-a", "synthetic-b"], rows.Select(row => row.ID));
            Assert.Equal("12.50%", rows[0].CPUPerc);
        }
        var command = events ? new[] { "system", "events" } : ["container", "stats", "--no-trunc"];
        Assert.Equal(new[] { "--session", harness.Target.Name }.Concat(command).Concat(["--format", "json"]),
            JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(harness.Arguments)));
        Assert.Equal([events ? RuntimeOperation.JsonEvents : RuntimeOperation.JsonStats], harness.Prerequisites.Calls);
        Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("unknown")]
    [InlineData("stopped")]
    [InlineData("canceled")]
    public async Task BothEntryPointsRefuseUnconsentedOrUnreadyOwnersWithoutDispatch(string failure)
    {
        await using var harness = await Harness.CreateAsync(running: failure != "unknown");
        harness.Script("");
        if (failure == "stopped")
            harness.Native.Terminate();
        var confirmed = failure switch
        {
            "missing" => null,
            "id" => harness.Target with { Id = harness.Target.Id + 1 },
            "name" => harness.Target with { Name = "other" },
            _ => harness.Target
        };
        using var canceled = new CancellationTokenSource();
        if (failure == "canceled")
            canceled.Cancel();
        foreach (var events in new[] { false, true })
        {
            if (failure == "canceled")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Read(events, confirmed, canceled.Token));
            else
                await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Read(events, confirmed, default));
        }
        Assert.False(File.Exists(harness.Marker));
        Assert.Empty(harness.Prerequisites.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadinessFailureBeforeDispatchInvalidatesRunning(bool events)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("");
        harness.Prerequisites.Report = new([new(PrerequisiteFailure.Configuration)]);
        await Assert.ThrowsAsync<RuntimePrerequisiteException>(() => harness.Read(events, harness.Target, default));
        Assert.Equal([events ? RuntimeOperation.JsonEvents : RuntimeOperation.JsonStats], harness.Prerequisites.Calls);
        Assert.False(File.Exists(harness.Marker));
        Assert.Equal(SessionState.Unknown, harness.Owner.Lifecycle!.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnerTerminationDuringReadinessCannotStartAProcess(bool events)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("");
        var probe = new CallbackPrerequisites(harness.Native.Terminate);
        var telemetry = harness.CreateTelemetry(probe);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            if (events)
                await Collect(telemetry.CreateEventSource(harness.Target).SubscribeAsync(default));
            else
                await telemetry.ReadStatsSnapshotAsync(harness.Target, default);
        });
        Assert.False(File.Exists(harness.Marker));
        Assert.Equal(SessionState.Stopped, harness.Owner.Lifecycle!.State);
    }

    [Fact]
    public async Task InFlightTerminationCallbackAfterDisposalDoesNotUseDisposedCancellationSource()
    {
        await using var harness = await Harness.CreateAsync();
        var callback = harness.Native.PendingTermination;
        Assert.NotNull(callback);
        await harness.Owner.DisposeAsync();
        callback();
        Assert.Equal(SessionState.Stopped, harness.Owner.Lifecycle!.State);
    }

    [Theory]
    [InlineData(false, "malformed")]
    [InlineData(true, "malformed")]
    [InlineData(false, "truncated")]
    [InlineData(true, "truncated")]
    [InlineData(false, "exit")]
    [InlineData(true, "exit")]
    [InlineData(false, "limit")]
    [InlineData(true, "limit")]
    public async Task PartialMalformedTruncatedAndFailedOutputNeverSucceeds(bool events, string failure)
    {
        await using var harness = await Harness.CreateAsync();
        var output = failure == "limit" ? new string('x', 65_537) :
            Fixture(events) + (failure == "malformed" ? "sensitive-invalid\n" : failure == "truncated" ? "{\"secret\":" : "");
        harness.Script(
            $"[IO.File]::WriteAllText({Quote(harness.OutputStarted)}, 'started'); " +
            $"[Console]::Write({Quote(output)}); exit {(failure == "exit" ? 7 : 0)}");
        var reading = harness.ReadUnbounded(events, harness.Target, default);
        if (failure is "malformed" or "truncated")
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(
                () => AwaitReadAfterOutputStartsAsync(
                    reading, harness.OutputStarted, startupBound, timeout,
                    $"The telemetry child did not start writing output within {startupBound.TotalSeconds:0} seconds.",
                    $"The malformed or truncated telemetry read did not fail within {timeout.TotalSeconds:0} seconds " +
                    "after the child started writing output."));
            Assert.DoesNotContain("sensitive", error.ToString());
            Assert.DoesNotContain("secret", error.ToString());
        }
        else
        {
            var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(
                () => AwaitReadAfterOutputStartsAsync(
                    reading, harness.OutputStarted, startupBound, timeout,
                    $"The telemetry child did not start writing output within {startupBound.TotalSeconds:0} seconds.",
                    $"The failed telemetry read did not complete within {timeout.TotalSeconds:0} seconds " +
                    "after the child started writing output."));
            Assert.Equal(failure == "exit" ? WslcJsonLineStreamFailureKind.ProcessFailed :
                WslcJsonLineStreamFailureKind.LineTooLong, error.Kind);
            if (failure == "exit")
                Assert.Equal(7, error.ExitCode);
        }
        Assert.Equal(SessionState.Unknown, harness.Owner.Lifecycle!.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadFailureBeforeTheOutputMarkerSurfacesTheProcessCause(bool events)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("exit 7");

        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(
            () => AwaitReadAfterOutputStartsAsync(
                harness.ReadUnbounded(events, harness.Target, default),
                harness.OutputStarted, startupBound, timeout,
                $"The telemetry child did not start writing output within {startupBound.TotalSeconds:0} seconds.",
                $"The failed telemetry read did not complete within {timeout.TotalSeconds:0} seconds " +
                "after the child started writing output."));

        Assert.Equal(WslcJsonLineStreamFailureKind.ProcessFailed, error.Kind);
        Assert.Equal(7, error.ExitCode);
        Assert.False(File.Exists(harness.OutputStarted));
    }

    [Fact]
    public async Task ReadHangAfterTheOutputMarkerKeepsItsSpecificCompletionMessage()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script(
            $"[IO.File]::WriteAllText({Quote(harness.OutputStarted)}, 'started'); Start-Sleep -Seconds 60");
        using var cancellation = new CancellationTokenSource();
        var reading = harness.ReadUnbounded(false, harness.Target, cancellation.Token);
        var bound = TimeSpan.FromSeconds(1);
        var message =
            $"The injected telemetry read did not fail within {bound.TotalSeconds:0} seconds " +
            "after the child started writing output.";
        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(
                () => AwaitReadAfterOutputStartsAsync(
                    reading, harness.OutputStarted, startupBound, bound,
                    $"The telemetry child did not start writing output within {startupBound.TotalSeconds:0} seconds.",
                    message));
            Assert.Equal(message, error.Message);
        }
        finally
        {
            cancellation.Cancel();
            await Record.ExceptionAsync(() => reading);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationOrEarlyDisposalStopsChildAndReleasesHelper(bool cancel)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(true))}); Start-Sleep -Seconds 60");
        using var cancellation = new CancellationTokenSource();
        var reader = harness.Telemetry.CreateEventSource(harness.Target).SubscribeAsync(cancellation.Token).GetAsyncEnumerator();
        var pending = reader.MoveNextAsync().AsTask();
        var bodyFailed = false;
        try
        {
            Assert.True(await pending.WaitAsync(timeout));
            using var child = Process.GetProcessById(int.Parse(await ReadMarkerWithRetryAsync(harness.Marker), CultureInfo.InvariantCulture));
            if (cancel)
            {
                cancellation.Cancel();
                pending = reader.MoveNextAsync().AsTask();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(timeout));
            }
            await reader.DisposeAsync().AsTask().WaitAsync(timeout);
            await child.WaitForExitAsync().WaitAsync(timeout);
            Assert.True(child.HasExited);
            // Stopping the watch says nothing about the session. It used to count as a failed read, and then Networks, resource
            // usage and copying were off until the person checked the state of the session.
            Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
            await using (var helper = await harness.Owner.AcquireHelperLeaseAsync(harness.Target, default).WaitAsync(timeout))
                Assert.Empty((await helper.ReadInventoryAsync(default).WaitAsync(timeout)).Containers);
            await harness.Owner.DisposeAsync().AsTask().WaitAsync(timeout);
            Assert.True(harness.Native.Disposed);
        }
        catch
        {
            bodyFailed = true;
            throw;
        }
        finally
        {
            await CancelDrainAndDisposeIteratorAsync(reader, cancellation, pending, timeout, bodyFailed);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdleEventReadDoesNotBlockRefreshAndOwnerLossStopsChildWithoutReconnect(bool terminated)
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("Start-Sleep -Seconds 60");
        using var cancellation = new CancellationTokenSource();
        var reader = harness.Telemetry.CreateEventSource(harness.Target).SubscribeAsync(cancellation.Token).GetAsyncEnumerator();
        var pending = reader.MoveNextAsync().AsTask();
        var bodyFailed = false;
        try
        {
            await WaitForFile(harness.Marker);
            using var child = Process.GetProcessById(int.Parse(await ReadMarkerWithRetryAsync(harness.Marker), CultureInfo.InvariantCulture));
            await using (var helper = await harness.Owner.AcquireHelperLeaseAsync(harness.Target, default).WaitAsync(timeout))
                Assert.Empty((await helper.ReadInventoryAsync(default).WaitAsync(timeout)).Containers);
            if (terminated)
                harness.Native.Terminate();
            else
                Assert.Equal(SessionState.Unknown, await harness.Owner.Lifecycle!.ObserveAsync(default).WaitAsync(timeout));
            await Assert.ThrowsAsync<InvalidOperationException>(() => pending.WaitAsync(timeout));
            await child.WaitForExitAsync().WaitAsync(timeout);
            Assert.True(child.HasExited);
            var checks = harness.Prerequisites.Calls.Count;
            await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Read(true, harness.Target, default));
            Assert.Equal(checks, harness.Prerequisites.Calls.Count);
            Assert.Equal(terminated ? SessionState.Stopped : SessionState.Unknown, harness.Owner.Lifecycle!.State);
        }
        catch
        {
            bodyFailed = true;
            throw;
        }
        finally
        {
            await CancelDrainAndDisposeIteratorAsync(reader, cancellation, pending, timeout,
                bodyFailed);
        }
    }

    [Fact]
    public async Task OwnerDisposalCancelsIdleEventsAndDrainsHelperBeforeReleasingOwner()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("Start-Sleep -Seconds 60");
        using var cancellation = new CancellationTokenSource();
        var reader = harness.Telemetry.CreateEventSource(harness.Target).SubscribeAsync(cancellation.Token).GetAsyncEnumerator();
        var pending = reader.MoveNextAsync().AsTask();
        var bodyFailed = false;
        try
        {
            await WaitForFile(harness.Marker);
            using var child = Process.GetProcessById(int.Parse(await ReadMarkerWithRetryAsync(harness.Marker), CultureInfo.InvariantCulture));

            var disposal = harness.Owner.DisposeAsync().AsTask();
            await Assert.ThrowsAsync<InvalidOperationException>(() => pending.WaitAsync(timeout));
            await disposal.WaitAsync(timeout);
            await child.WaitForExitAsync().WaitAsync(timeout);

            Assert.True(child.HasExited);
            Assert.True(harness.Native.Disposed);
            Assert.Equal(SessionState.Unknown, harness.Owner.Lifecycle!.State);
            await harness.Owner.DisposeAsync().AsTask().WaitAsync(timeout);
        }
        catch
        {
            bodyFailed = true;
            throw;
        }
        finally
        {
            await CancelDrainAndDisposeIteratorAsync(reader, cancellation, pending, timeout, bodyFailed);
        }
    }

    [Fact]
    public async Task CanceledStatsSnapshotStopsChildWithoutReturningPartialSamples()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(false))}); Start-Sleep -Seconds 60");
        using var cancellation = new CancellationTokenSource();
        var pending = harness.Telemetry.ReadStatsSnapshotAsync(harness.Target, cancellation.Token);
        await WaitForFile(harness.Marker);
        using var child = Process.GetProcessById(int.Parse(await ReadMarkerWithRetryAsync(harness.Marker), CultureInfo.InvariantCulture));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(timeout));
        await child.WaitForExitAsync().WaitAsync(timeout);
        Assert.True(child.HasExited);
        // Turning live usage off in the middle of a reading is no failure of the session.
        Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
    }

    [Fact]
    public async Task AStatsSnapshotThatRunsPastItsLimitStopsTheChildAndFailsWithTheTimeoutMessage()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(false))}); Start-Sleep -Seconds 60");
        var clock = new LiveClock(DateTimeOffset.UnixEpoch);
        var pending = harness.CreateTelemetry(harness.Prerequisites, clock)
            .ReadStatsSnapshotAsync(harness.Target, default);
        await WaitForFile(harness.Marker);
        using var child = Process.GetProcessById(int.Parse(await ReadMarkerWithRetryAsync(harness.Marker), CultureInfo.InvariantCulture));

        clock.Advance(OwnedRuntimeTelemetry.StatsReadLimit - TimeSpan.FromSeconds(1));
        Assert.False(pending.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var error = await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(timeout));
        Assert.Equal("WSLc did not finish within 30 seconds.", error.Message);
        await child.WaitForExitAsync().WaitAsync(timeout);
        Assert.True(child.HasExited);
        Assert.Equal(SessionState.Unknown, harness.Owner.Lifecycle!.State);
        Assert.Equal(0, clock.PendingTimers);
    }

    [Fact]
    public async Task AStatsSnapshotThatFinishesInTimeLeavesNoTimerAndIgnoresALaterClock()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(false))})");
        var clock = new LiveClock(DateTimeOffset.UnixEpoch);

        var rows = await harness.CreateTelemetry(harness.Prerequisites, clock)
            .ReadStatsSnapshotAsync(harness.Target, default).WaitAsync(timeout);
        clock.Advance(OwnedRuntimeTelemetry.StatsReadLimit * 2);

        Assert.Equal(["synthetic-a", "synthetic-b"], rows.Select(row => row.ID));
        Assert.Equal(0, clock.PendingTimers);
        Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
    }

    [Fact]
    public async Task AFailedLiveReadingEndsTheRunWithItsOwnReasonBecauseTheRealCoreNoLongerConfirmsTheSession()
    {
        await using var harness = await Harness.CreateAsync();
        // The first reading works. The second one fails, as a WSLc does that stops answering. Each run is counted.
        harness.Script(
            $"$runs = @(if (Test-Path -LiteralPath {Quote(harness.OutputStarted)}) {{ Get-Content -LiteralPath {Quote(harness.OutputStarted)} }}).Count\n" +
            $"Add-Content -LiteralPath {Quote(harness.OutputStarted)} -Value 'run'\n" +
            "if ($runs -ge 1) { exit 7 }\n" +
            $"[Console]::Write({Quote(Fixture(false))})");
        var english = LocalizationTests.English;
        var clock = new LiveClock(DateTimeOffset.UnixEpoch);
        var model = new PodWin.Presentation.ContainerResourceUsageViewModel(
            english, (session, token) => harness.Telemetry.ReadStatsSnapshotAsync(session, token), clock);
        // As the window does after a failed reading, and whenever the person acts: it looks at the owner again.
        void Look()
        {
            var lifecycle = harness.Owner.Lifecycle!;
            model.UpdateContext(new(harness.Target, lifecycle.Target, lifecycle.State, true));
        }
        var lookedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.RefreshContext = () =>
        {
            Look();
            lookedAgain.TrySetResult();
        };
        Look();
        Assert.True(model.CanRead);
        var firstReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PodWin.Presentation.ContainerResourceUsageViewModel.HasLiveRows) && model.HasLiveRows)
                firstReading.TrySetResult();
        };

        Assert.True(await Task.Run(() => model.StartLive(harness.Target)));
        await firstReading.Task.WaitAsync(startupBound);
        await clock.WhenPendingAsync(1);
        // The end is awaited from here on: the switch also notifies, while it is still off, as the run begins.
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PodWin.Presentation.ContainerResourceUsageViewModel.IsLive) && !model.IsLive)
                ended.TrySetResult();
        };
        clock.Advance(TimeSpan.FromSeconds(2));
        await ended.Task.WaitAsync(startupBound);
        // The run ends first, so that it can say why. Then the window looks at the owner again.
        await lookedAgain.Task.WaitAsync(startupBound);

        // Core dropped its proof for the failed reading that got in, as the fakes of the other tests do.
        Assert.Equal(SessionState.Unknown, harness.Owner.Lifecycle!.State);
        // The run says why it ended, and the reason is the failed reading, not the session that Core lost with it.
        Assert.False(model.IsLive);
        Assert.Equal(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
        Assert.False(model.CanRead);
        Assert.True(model.IsLiveValuesOld);
        Assert.Equal(["synthetic-a", "synthetic-b"], model.Rows.Select(row => row.Id));
        // Nothing tries again.
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, File.ReadAllLines(harness.OutputStarted).Length);
        Assert.Equal(0, clock.PendingTimers);
    }

    // The review found it with a reading stuck in `wsl --version`: it holds the owner gate, and a close first waits for that
    // gate. Here the owner, its helper lease and the telemetry are the real ones. Only the readiness check hangs, and the
    // clock is moved by hand. The order is the window's: the dialog closes, then PodWin is asked to close.
    [Fact]
    public async Task AReadingStuckInItsReadinessCheckIsCanceledTwoSecondsAfterTheCloseRequestAndTheCloseWaitsNoLonger()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("");
        var check = new HangingPrerequisites();
        var telemetry = harness.CreateTelemetry(check, new LiveClock(DateTimeOffset.UnixEpoch));
        var english = LocalizationTests.English;
        var clock = new LiveClock(DateTimeOffset.UnixEpoch);
        var model = new PodWin.Presentation.ContainerResourceUsageViewModel(
            english, (session, token) => telemetry.ReadStatsSnapshotAsync(session, token), clock);
        void Look()
        {
            var lifecycle = harness.Owner.Lifecycle!;
            model.UpdateContext(new(harness.Target, lifecycle.Target, lifecycle.State, true));
        }
        model.RefreshContext = Look;
        Look();
        try
        {
            Assert.True(await Task.Run(() => model.StartLive(harness.Target)));
            await check.Entered.WaitAsync(startupBound);

            // Another reading, while this one holds the owner gate, is refused as busy and reaches no check and no process.
            await Assert.ThrowsAsync<SessionOperationBusyException>(
                () => telemetry.ReadStatsSnapshotAsync(harness.Target, default));
            Assert.Equal(1, check.Calls);
            Assert.False(File.Exists(harness.Marker));

            // What a close does first: it waits for the owner gate.
            var closeWaits = harness.Owner.GetUnconfirmedOwnerRequestAsync(default);
            Assert.False(closeWaits.IsCompleted);

            model.DialogClosed(steppedAside: false);
            Assert.False(closeWaits.IsCompleted);
            model.StopLive(PodWin.Presentation.LiveStopReason.DialogClosed, PodWin.Presentation.ReadingCancellation.AfterGrace);
            clock.Advance(PodWin.Presentation.LiveStatsSession.ReadingGrace - TimeSpan.FromMilliseconds(1));
            Assert.False(closeWaits.IsCompleted);
            clock.Advance(TimeSpan.FromMilliseconds(1));

            // The reading is canceled, the gate is free, and the close goes on to ask the person.
            Assert.Null(await closeWaits.WaitAsync(timeout));
            // The cancellation says nothing about the session, so a person who declines to close finds everything as it was.
            Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
            Look();
            Assert.True(model.CanRead);
            Assert.Equal(0, clock.PendingTimers);
        }
        finally
        {
            // A reading that was never canceled must not keep the owner gate, or disposing the owner would wait for it.
            check.Release();
        }
    }

    [Fact]
    public async Task AReadingThatEndsWithinItsGraceKeepsTheProofThatTheRealOwnerRuns()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::Write({Quote(Fixture(false))})");
        var check = new HangingPrerequisites();
        var telemetry = harness.CreateTelemetry(check, new LiveClock(DateTimeOffset.UnixEpoch));
        var clock = new LiveClock(DateTimeOffset.UnixEpoch);
        var model = new PodWin.Presentation.ContainerResourceUsageViewModel(
            LocalizationTests.English, (session, token) => telemetry.ReadStatsSnapshotAsync(session, token), clock);
        void Look()
        {
            var lifecycle = harness.Owner.Lifecycle!;
            model.UpdateContext(new(harness.Target, lifecycle.Target, lifecycle.State, true));
        }
        Look();
        try
        {
            Assert.True(await Task.Run(() => model.StartLive(harness.Target)));
            await check.Entered.WaitAsync(startupBound);
            var closeWaits = harness.Owner.GetUnconfirmedOwnerRequestAsync(default);

            model.DialogClosed(steppedAside: false);
            model.StopLive(PodWin.Presentation.LiveStopReason.DialogClosed, PodWin.Presentation.ReadingCancellation.AfterGrace);
            clock.Advance(TimeSpan.FromMilliseconds(1_500));
            Assert.False(closeWaits.IsCompleted);
            // The check answers at last, the child process runs and the reading ends by itself, inside its two seconds.
            check.Release();
            await closeWaits.WaitAsync(timeout);

            // Nothing was canceled, so Core still has its proof and the person who declines the close has lost nothing.
            Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
            Look();
            Assert.True(model.CanRead);
            await clock.WhenPendingAsync(0);
        }
        finally
        {
            check.Release();
        }
    }

    [Fact]
    public async Task SuccessfulStatsSnapshotCanBeEmpty()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script("exit 0");

        var samples = await harness.Telemetry.ReadStatsSnapshotAsync(
            harness.Target, default).WaitAsync(timeout);

        Assert.Empty(samples);
        Assert.Equal([RuntimeOperation.JsonStats], harness.Prerequisites.Calls);
        Assert.Equal(SessionState.Running, harness.Owner.Lifecycle!.State);
    }

    [Fact]
    public async Task ProductionSourceDrivesSubscriptionRefreshAndFailureState()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Script($"[Console]::WriteLine({Quote(Fixture(true).Split('\n')[0])}); " +
            $"while (!(Test-Path {Quote(harness.Release)})) {{ Start-Sleep -Milliseconds 10 }}; exit 7");
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshes = 0;
        await using var subscription = new RuntimeEventSubscription(
            harness.Telemetry.CreateEventSource(harness.Target), async token =>
            {
                await using var helper = await harness.Owner.AcquireHelperLeaseAsync(harness.Target, token);
                await helper.ReadInventoryAsync(token);
                Interlocked.Increment(ref refreshes);
                await File.WriteAllTextAsync(harness.Release, "release", token);
            }, TimeSpan.Zero, new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)));
        subscription.StateChanged += (_, failure) =>
        {
            if (failure == RuntimeEventStreamFailure.StreamFailed)
                failed.TrySetResult();
        };
        Assert.False(File.Exists(harness.Marker));
        subscription.Start();
        await failed.Task.WaitAsync(timeout);
        Assert.Equal(1, refreshes);
        Assert.Equal(RuntimeEventStreamState.Stale, subscription.State);
        Assert.Equal(RuntimeEventStreamFailure.StreamFailed, subscription.Failure);
        await subscription.StopAsync().WaitAsync(timeout);
    }

    private static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> stream)
    {
        List<T> rows = [];
        await foreach (var row in stream)
            rows.Add(row);
        return rows;
    }

    private static async Task CancelDrainAndDisposeIteratorAsync(
        IAsyncDisposable reader, CancellationTokenSource cancellation, Task pending,
        TimeSpan timeout, bool bodyFailed)
    {
        cancellation.Cancel();
        try
        {
            await pending.WaitAsync(timeout);
        }
        catch (Exception)
        {
        }

        try
        {
            await reader.DisposeAsync().AsTask().WaitAsync(timeout);
        }
        catch (Exception)
        {
            if (!bodyFailed)
                throw;
        }
    }

    private static async Task WaitForFile(string path)
        => await WaitForFile(
            path, timeout,
            $"The child did not create its startup marker within {timeout.TotalSeconds:0} seconds.");

    private static async Task<string> ReadMarkerWithRetryAsync(string path)
    {
        using var deadline = new CancellationTokenSource(timeout);
        while (true)
        {
            try
            {
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync(deadline.Token);
            }
            catch (IOException) when (!deadline.IsCancellationRequested)
            {
                await Task.Delay(10, deadline.Token);
            }
        }
    }

    private static async Task WaitForFile(
        string path, TimeSpan bound, string timeoutMessage, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(bound);
        try
        {
            while (true)
            {
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 0)
                        return;
                }
                catch (IOException)
                {
                }
                await Task.Delay(10, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static async Task AwaitReadAfterOutputStartsAsync(
        Task reading,
        string markerPath,
        TimeSpan startupBound,
        TimeSpan completionBound,
        string startupTimeoutMessage,
        string completionTimeoutMessage)
    {
        using var markerCancellation = new CancellationTokenSource();
        var marker = WaitForFile(
            markerPath, startupBound, startupTimeoutMessage, markerCancellation.Token);
        try
        {
            var winner = await Task.WhenAny(marker, reading);
            if (ReferenceEquals(reading, winner))
            {
                await reading;
                return;
            }

            await marker;
            await AwaitWithinAsync(reading, completionBound, completionTimeoutMessage);
        }
        finally
        {
            markerCancellation.Cancel();
            try
            {
                await marker;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
            }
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

    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
    private static string Fixture(bool events) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", events ? "events.json" : "stats-samples.json"));

    private sealed class Harness : IAsyncDisposable
    {
        private readonly string script = Path.Combine(Path.GetTempPath(), $"PodWin-telemetry-{Guid.NewGuid():N}.ps1");
        public string Marker => script + ".pid";
        public string Arguments => script + ".args";
        public string Release => script + ".release";
        public string OutputStarted => script + ".output-started";
        public NativeOwner Native { get; } = new();
        public FakeRuntimePrerequisites Prerequisites { get; } = new();
        public OwnedSessionService Owner { get; }
        public OwnedRuntimeTelemetry Telemetry { get; }
        public RuntimeSession Target => Owner.Lifecycle!.Target;

        private Harness()
        {
            Owner = new(new Storage(), Native, new(new Discovery(Native)));
            Telemetry = CreateTelemetry(Prerequisites);
        }

        public OwnedRuntimeTelemetry CreateTelemetry(IRuntimePrerequisites prerequisites, TimeProvider? timeProvider = null) =>
            new(Owner, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe"), prerequisites,
                ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script],
                timeProvider: timeProvider);

        public static async Task<Harness> CreateAsync(bool running = true)
        {
            var result = new Harness();
            var request = new SessionCreationRequest("synthetic & exact", 1, 1024);
            await result.Owner.CreateAsync(request, request, default);
            Assert.Equal(SessionState.Unknown, result.Owner.Lifecycle!.State);
            if (running)
                Assert.Equal(SessionState.Running,
                    await new SessionLaunchCoordinator(result.Owner).ObserveAsync(result.Target, default));
            return result;
        }

        public void Script(string body) => File.WriteAllText(script,
            $"[IO.File]::WriteAllText({Quote(Marker)}, [string]$PID)\n" +
            $"[IO.File]::WriteAllText({Quote(Arguments)}, (ConvertTo-Json -Compress -InputObject @($args)))\n" + body);

        public Task Read(bool events, RuntimeSession? confirmed, CancellationToken token) =>
            ReadUnbounded(events, confirmed, token).WaitAsync(timeout, CancellationToken.None);

        public async Task ReadUnbounded(bool events, RuntimeSession? confirmed, CancellationToken token)
        {
            if (events)
                await Collect(Telemetry.CreateEventSource(confirmed).SubscribeAsync(token));
            else
                await Telemetry.ReadStatsSnapshotAsync(confirmed, token);
        }

        public async ValueTask DisposeAsync()
        {
            await Owner.DisposeAsync();
            foreach (var path in new[] { script, Marker, Arguments, Release, OutputStarted })
                File.Delete(path);
        }
    }

    private sealed class NativeOwner : ISessionOwner, ISessionOwnerFactory
    {
        public bool Started { get; private set; }
        public bool Disposed { get; private set; }
        public event Action? Terminated;
        public Action? PendingTermination => Terminated;
        public void Start() => Started = true;
        public void Terminate() => Terminated?.Invoke();
        public void Dispose() => Disposed = true;
        public ISessionOwner Create(SessionCreationRequest request, string storagePath) => this;
    }

    private sealed class CallbackPrerequisites(Action callback) : IRuntimePrerequisites
    {
        public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            callback();
            return Task.FromResult(new RuntimePrerequisiteReport([]));
        }
    }

    // A readiness check that does not answer, like a `wsl --version` that hangs. Only its token, or the test, ends it.
    private sealed class HangingPrerequisites : IRuntimePrerequisites
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;

        public Task Entered => entered.Task;
        public int Calls => Volatile.Read(ref calls);
        public void Release() => released.TrySetResult();

        public async Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await released.Task.WaitAsync(cancellationToken);
            return new RuntimePrerequisiteReport([]);
        }
    }

    private sealed class Storage : ISessionStorage, ISessionStorageLease
    {
        public string StoragePath => "synthetic";
        public RuntimeSession? ExpectedSession => null;
        public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();
        public void MarkReady(RuntimeSession session) { }
        public void Rebind(RuntimeSession session) { }
        public void Dispose() { }
    }

    private sealed class Discovery(NativeOwner owner) : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var sessions = owner.Started ? """[{"ID":7,"Name":"synthetic & exact"}]""" : "[]";
            return Task.FromResult(new CommandResult(0, arguments[0] == "info" ?
                "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.4\",\"Sessions\":" + sessions + "}}" : "", ""));
        }
    }
}
