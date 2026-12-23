using Microsoft.Extensions.Logging.Abstractions;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NativeRuntimeObservationTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(15);
    // Real-time bound, well under the observer's real 15 s timeout, so a real-clock timeout or a second hung read cannot pass.
    private static readonly TimeSpan bound = TimeSpan.FromSeconds(5);
    private static readonly RuntimeEnvironment env = new("3.0.3", "3.0.3", []);
    private static readonly NativeRuntimeHostFacts qualified = new(26300, RuntimeArchitecture.X64, WslcSdk.PackageVersion);

    private static NativeRuntimeObserver Observer(FakeProbe probe, ManualTime time, NativeRuntimeHostFacts? facts = null) =>
        new(probe, PodWinChannelCapabilities.Direct, facts ?? qualified, time, timeout);

    [Fact]
    public async Task ObservedVersionIsTimestampedByTheInjectedClockAndRetained()
    {
        var time = new ManualTime();
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        var outcome = await Observer(new FakeProbe(() => Task.FromResult(new SdkPrerequisiteSnapshot("3.0.4", []))), time)
            .ObserveAsync(env, state.Generation, default);
        state.Accept(outcome);

        Assert.Equal(NativeRuntimeObservationStatus.Observed, outcome.Status);
        Assert.Equal(time.GetUtcNow(), state.Current!.ObservedAt);
        Assert.Equal("3.0.4", state.VersionFor(env, RuntimeChannel.Direct));
        Assert.Null(state.VersionFor(env, RuntimeChannel.Store));
        Assert.Null(state.VersionFor(env with { ClientVersion = "3.0.4" }, RuntimeChannel.Direct));
    }

    [Fact]
    public void AppliedMutationsNotifySynchronouslyAfterTheStateChanges()
    {
        var state = new NativeRuntimeObservationState();
        var events = new List<(NativeRuntimeObservationStatus Status, NativeRuntimeObservation? Current, long Generation, int Thread)>();
        var thread = Environment.CurrentManagedThreadId;
        state.Changed += (_, _) =>
            events.Add((state.Status, state.Current, state.Generation, Environment.CurrentManagedThreadId));
        var observed = new NativeRuntimeObservation("3.0.5", DateTimeOffset.UnixEpoch,
            RuntimeChannel.Direct, 0, env.ClientVersion);

        state.AdvanceNativeObservationGeneration();
        Assert.Single(events);
        Assert.Equal((NativeRuntimeObservationStatus.NotAttempted, null, 1, thread), events[^1]);
        state.Accept(new(NativeRuntimeObservationStatus.Observed, 1, observed with { Generation = 1 }));
        Assert.Equal(2, events.Count);
        Assert.Equal((NativeRuntimeObservationStatus.Observed, events[^1].Current, 1, thread), events[^1]);
        Assert.NotNull(events[^1].Current);
        state.Accept(new(NativeRuntimeObservationStatus.Failed, 1));
        Assert.Equal(3, events.Count);
        Assert.Equal((NativeRuntimeObservationStatus.Failed, null, 1, thread), events[^1]);
        state.Invalidate();
        Assert.Equal(4, events.Count);
        Assert.Equal((NativeRuntimeObservationStatus.NotAttempted, null, 1, thread), events[^1]);
        state.Accept(new(NativeRuntimeObservationStatus.Observed, 0, observed));
        Assert.Equal(4, events.Count);
        Assert.Equal(NativeRuntimeObservationStatus.NotAttempted, state.Status);
    }

    [Theory]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, "3.0.6")]
    [InlineData("3.0.3", 26300, RuntimeArchitecture.Unknown, "3.0.3")]
    [InlineData("3.0.3", 19045, RuntimeArchitecture.X64, "3.0.3")]
    [InlineData("3.0.3", 26300, RuntimeArchitecture.X64, "3.0.6")]
    public async Task UnqualifiedHostFactsNeverReachTheProbe(string client, int build, RuntimeArchitecture arch, string sdk)
    {
        var probe = new FakeProbe(() => Task.FromResult(new SdkPrerequisiteSnapshot("3.0.3", [])));
        var outcome = await Observer(probe, new(), new(build, arch, sdk))
            .ObserveAsync(env with { ClientVersion = client }, 1, default);

        Assert.Equal(NativeRuntimeObservationStatus.NotAttempted, outcome.Status);
        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task ProbeFailuresAreExplicitAndNeverExposeTheRawMessage()
    {
        var thrown = await Observer(new FakeProbe(() => throw new IOException("secret-token")), new())
            .ObserveAsync(env, 1, default);
        var faulted = await Observer(new FakeProbe(() => Task.FromException<SdkPrerequisiteSnapshot>(
            new InvalidOperationException("secret-token"))), new()).ObserveAsync(env, 1, default);
        var missing = await Observer(new FakeProbe(() => Task.FromResult(
            new SdkPrerequisiteSnapshot("3.0.3", [RuntimeComponent.WslPackage]))), new()).ObserveAsync(env, 1, default);
        var empty = await Observer(new FakeProbe(() => Task.FromResult(new SdkPrerequisiteSnapshot("", []))), new())
            .ObserveAsync(env, 1, default);

        Assert.Equal(NativeRuntimeObservationStatus.Failed, thrown.Status);
        Assert.Equal(NativeRuntimeObservationStatus.Failed, faulted.Status);
        Assert.Equal(NativeRuntimeObservationStatus.Incomplete, missing.Status);
        Assert.Equal(NativeRuntimeObservationStatus.Incomplete, empty.Status);
        Assert.DoesNotContain("secret-token", thrown.ToString() + faulted);
        Assert.All(new[] { thrown, faulted, missing, empty }, o => Assert.Null(o.Observation));
    }

    [Fact]
    public async Task CancellationPropagatesAndTheAbandonedReadStaysSingle()
    {
        var pending = new TaskCompletionSource<SdkPrerequisiteSnapshot>();
        using var release = new Releaser(pending);
        var probe = new FakeProbe(() => pending.Task);
        var observer = Observer(probe, new());
        using var cts = new CancellationTokenSource();
        var running = observer.ObserveAsync(env, 1, cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(NativeRuntimeObservationStatus.ReadInProgress, (await observer.ObserveAsync(env, 2, default).WaitAsync(bound)).Status);
        Assert.Equal(1, probe.Calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observer.ObserveAsync(env, 3, new(true)));
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task TimeoutUsesTheInjectedClockAndASettledReadMayBeRepeated()
    {
        var time = new ManualTime();
        var pending = new TaskCompletionSource<SdkPrerequisiteSnapshot>();
        using var release = new Releaser(pending);
        var probe = new FakeProbe(() => pending.Task);
        var observer = Observer(probe, time);
        var running = observer.ObserveAsync(env, 1, default);

        time.Advance(timeout - TimeSpan.FromMilliseconds(1));
        Assert.False(running.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(NativeRuntimeObservationStatus.TimedOut,         (await running.WaitAsync(bound)).Status);

        for (var attempt = 0; attempt < 3; attempt++)
                    Assert.Equal(NativeRuntimeObservationStatus.ReadInProgress, (await observer.ObserveAsync(env, 2, default).WaitAsync(bound)).Status);
        Assert.Equal(1, probe.Calls);

        pending.SetResult(new("3.0.3", []));
        var next = await observer.ObserveAsync(env, 3, default);
        Assert.Equal(2, probe.Calls);
        Assert.Equal(NativeRuntimeObservationStatus.Observed, next.Status);
    }

    [Fact]
    public async Task LateOutcomesFromAnOlderGenerationNeverEraseANewerResult()
    {
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        var oldGeneration = state.Generation;
        state.AdvanceNativeObservationGeneration();
        var current = await Observer(
            new FakeProbe(() => Task.FromResult(new SdkPrerequisiteSnapshot("3.0.3", []))), new())
            .ObserveAsync(env, state.Generation, default);
        state.Accept(current);

        state.Accept(new(NativeRuntimeObservationStatus.Failed, oldGeneration));
        state.Accept(new(NativeRuntimeObservationStatus.TimedOut, oldGeneration));
        state.Accept(new(NativeRuntimeObservationStatus.Observed, oldGeneration,
            new("3.0.4", DateTimeOffset.UnixEpoch, RuntimeChannel.Direct, oldGeneration, "3.0.3")));
        Assert.Equal("3.0.3", state.VersionFor(env, RuntimeChannel.Direct));

        state.Accept(new(NativeRuntimeObservationStatus.Failed, state.Generation));
        Assert.Null(state.VersionFor(env, RuntimeChannel.Direct));

        state.Accept(current);
        Assert.Equal("3.0.3", state.VersionFor(env, RuntimeChannel.Direct));
        state.Accept(new(NativeRuntimeObservationStatus.TimedOut, state.Generation));
        Assert.Null(state.VersionFor(env, RuntimeChannel.Direct));

        state.Accept(current);
        Assert.Equal("3.0.3", state.VersionFor(env, RuntimeChannel.Direct));
        state.Accept(new(NativeRuntimeObservationStatus.Incomplete, state.Generation));
        Assert.Null(state.VersionFor(env, RuntimeChannel.Direct));
    }

    [Fact]
    public async Task AdvancingOrInvalidatingClearsTheObservation()
    {
        var state = new NativeRuntimeObservationState();
        var outcome = await Observer(
            new FakeProbe(() => Task.FromResult(new SdkPrerequisiteSnapshot("3.0.3", []))), new())
            .ObserveAsync(env, state.Generation, default);
        state.Accept(outcome);
        state.Invalidate();
        Assert.Null(state.Current);

        state.Accept(outcome);
        state.AdvanceNativeObservationGeneration();
        Assert.Null(state.Current);
        state.Accept(outcome);
        Assert.Null(state.VersionFor(env, RuntimeChannel.Direct));
    }

    [Fact]
    public async Task OnlyTheExplicitObserveStepReadsAndAProbeFailureLeavesDiscoveryIntact()
    {
        var probe = new FakeProbe(() => throw new IOException("secret-token"));
        var model = new MainViewModel(new(new ThrowingRunner()), NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites(), null, Observer(probe, new()))
        { Environment = env };

        for (var i = 0; i < 100; i++)
            _ = model.NativeRuntime.VersionFor(model.Environment, RuntimeChannel.Direct);
        Assert.Equal(0, probe.Calls);

        var outcome = await model.ObserveNativeRuntimeAsync(default);
        Assert.Equal(NativeRuntimeObservationStatus.Failed, outcome.Status);
        Assert.Equal(1, probe.Calls);
        Assert.Same(env, model.Environment);
    }

    private sealed class Releaser(TaskCompletionSource<SdkPrerequisiteSnapshot> pending) : IDisposable
    {
        public void Dispose() => pending.TrySetCanceled();
    }

    private sealed class ThrowingRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
    }

    private sealed class FakeProbe(Func<Task<SdkPrerequisiteSnapshot>> read) : ISdkPrerequisiteProbe
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);

        public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            return read();
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private readonly List<ManualTimer> timers = [];
        private DateTimeOffset now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, now + dueTime);
            timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan duration)
        {
            now += duration;
            foreach (var timer in timers.ToArray())
                timer.FireIfDue(now);
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset due) : ITimer
        {
            private bool fired, disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => disposed = true;
            public ValueTask DisposeAsync() { disposed = true; return ValueTask.CompletedTask; }

            public void FireIfDue(DateTimeOffset now)
            {
                if (fired || disposed || now < due)
                    return;
                fired = true;
                callback(state);
            }
        }
    }
}
