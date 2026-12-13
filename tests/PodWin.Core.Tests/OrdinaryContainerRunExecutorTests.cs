using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OrdinaryContainerRunExecutorTests
{
    private const string digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string imageReference = "synthetic/run:latest";
    private static readonly OrdinaryContainerRunPlan plan =
        new(new(7, "owned"), imageReference, "sha256:" + digest, "run-264",
            ImmutableArray.Create("sh", "-c", "echo literal"), new("127.0.0.1", 8080, 80));

    [Fact]
    public async Task ReleaseLockRefusesProductionBeforeNativeFactory()
    {
        var factories = 0;
        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.NotQualified,
            () => { factories++; throw new InvalidOperationException(); },
            new AdvancingTimeProvider(), default);

        Assert.Equal(OrdinaryContainerRunOutcome.NotQualified, result.Outcome);
        Assert.Equal(OrdinaryRunQualification.NotQualified, OrdinaryRunRelease.Production);
        Assert.Equal(0, factories);
    }

    [Theory]
    [InlineData("missing", OrdinaryContainerRunFailure.ImageMissing)]
    [InlineData("digest", OrdinaryContainerRunFailure.ImageChanged)]
    [InlineData("duplicate", OrdinaryContainerRunFailure.ImageChanged)]
    public async Task ImageMustMatchExactlyWithoutMutationOrFallback(
        string scenario, OrdinaryContainerRunFailure failure)
    {
        var native = new FakeSession(scenario switch
        {
            "missing" => [new("other/run:latest", digest)],
            "digest" => [new(imageReference, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")],
            _ => [new(imageReference, digest), new(imageReference, digest)]
        });

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.ImageChanged, result.Outcome);
        Assert.Equal(failure, result.Failure);
        Assert.Equal(["capability", "list"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task UnavailableCapabilityReturnsRefusedWithoutMutation()
    {
        var native = new FakeSession([new(imageReference, digest)]) { Capability = false };

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.CapabilityUnavailable,
                null, null, null),
            result);
        Assert.Equal(["capability"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task PreCanceledTokenNeverInvokesNative()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var factories = 0;

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => { factories++; throw new InvalidOperationException(); },
            new AdvancingTimeProvider(), cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, result.Outcome);
        Assert.Equal(0, factories);
    }

    [Fact]
    public async Task CancellationAtLastPreDispatchCheckPreventsCreate()
    {
        using var cancellation = new CancellationTokenSource();
        var native = new FakeSession([new(imageReference, digest)])
        {
            OnList = cancellation.Cancel
        };

        var result = await RunAsync(native, cancellationToken: cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, result.Outcome);
        Assert.Equal(["capability", "list"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task CancellationAfterCreateStillStartsObservesAndReturnsResult()
    {
        using var cancellation = new CancellationTokenSource();
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = elapsed => elapsed >= TimeSpan.FromSeconds(1)
                ? new(OrdinaryNativeState.Exited, 0)
                : new(OrdinaryNativeState.Running, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container)
        {
            OnCreate = cancellation.Cancel
        };

        var result = await RunAsync(native, cancellationToken: cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.ExitedQuickly, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["capability", "list", "create", "start", "observe", "observe", "observe", "observe"],
            native.Calls);
        Assert.Equal(1, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task StartPortConflictReportsPartialOutcomeWithoutDelete()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            StartError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.PortConflict, unchecked((int)0x80070020))
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.CreatedStartFailed, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.PortConflict, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(unchecked((int)0x80070020), result.NativeHResult);
        Assert.Equal(["capability", "list", "create", "start"], native.Calls);
        Assert.DoesNotContain("delete", native.Calls);
        Assert.DoesNotContain("stop", native.Calls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task UnclassifiedCreateExceptionIsUnknownNotCreateFailed()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            CreateError = new IOException("private native message")
        };

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, result.Failure);
        Assert.Equal(native.CreateError.HResult, result.NativeHResult);
        Assert.Null(result.ContainerId);
        Assert.DoesNotContain("private native message", result.ToString(), StringComparison.Ordinal);
        Assert.Equal(["capability", "list", "create"], native.Calls);
    }

    [Fact]
    public async Task SessionLostDuringStartIsUnknownWithCreatedId()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            StartError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.SessionLost, unchecked((int)0x800706BA))
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionLost, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(1, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
        Assert.DoesNotContain("delete", native.Calls);
    }

    [Fact]
    public async Task ClassifiedCreateFailureReportsHResultWithoutNativeMessage()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            CreateError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.NameConflict, unchecked((int)0x800700B7))
        };

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.NameConflict, result.Failure);
        Assert.Equal(unchecked((int)0x800700B7), result.NativeHResult);
        Assert.DoesNotContain("native", native.CreateError.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OrdinaryNativeState.Running, OrdinaryContainerRunOutcome.Running, 1)]
    [InlineData(OrdinaryNativeState.Created, OrdinaryContainerRunOutcome.Unknown, 1)]
    [InlineData(OrdinaryNativeState.Deleted, OrdinaryContainerRunOutcome.Unknown, 1)]
    [InlineData(OrdinaryNativeState.Unknown, OrdinaryContainerRunOutcome.Unknown, 1)]
    public async Task ObservationAtBoundedDeadlineReportsFinalState(
        OrdinaryNativeState state, OrdinaryContainerRunOutcome outcome, int expectedCreates)
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = _ => new(state, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(TimeSpan.FromSeconds(2), native.Clock.Elapsed);
        Assert.Equal(8, container.ObserveCalls);
        Assert.Equal(expectedCreates, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task ExitAtOneSecondReturnsExitCode()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = elapsed => elapsed >= TimeSpan.FromSeconds(1)
                ? new(OrdinaryNativeState.Exited, 3)
                : new(OrdinaryNativeState.Running, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.ExitedQuickly,
                OrdinaryContainerRunFailure.None,
                container.Id, 3, null),
            result);
        Assert.Equal(TimeSpan.FromSeconds(1), native.Clock.Elapsed);
    }

    [Fact]
    public async Task ObservationFailureIsUnknownAndDisposesHandle()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            ObserveError = new InvalidOperationException("private observation text")
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(1, container.DisposeCalls);
    }

    private static Task<OrdinaryContainerRunResult> RunAsync(
        FakeSession native,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default) =>
        OrdinaryContainerRunExecutor.RunAsync(
            plan,
            OrdinaryRunQualification.Qualified,
            () => native,
            timeProvider ?? native.Clock,
            cancellationToken);

    private sealed class FakeSession(
        IReadOnlyList<OrdinaryNativeImage> images,
        FakeContainer? container = null) : IOrdinaryRunNativeSession
    {
        public AdvancingTimeProvider Clock { get; } = new();
        public FakeContainer Container { get; } = container ?? new(new AdvancingTimeProvider());
        public bool Capability { get; set; } = true;
        public int CreateCalls { get; private set; }
        public Exception? CreateError { get; set; }
        public Action? OnList { get; set; }
        public Action? OnCreate { get; set; }
        public List<string> Calls { get; } = [];

        public bool IsCapabilityAvailable()
        {
            Calls.Add("capability");
            return Capability;
        }

        public IReadOnlyList<OrdinaryNativeImage> ListImages()
        {
            Calls.Add("list");
            OnList?.Invoke();
            return images;
        }

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
        {
            Calls.Add("create");
            CreateCalls++;
            Assert.Equal(plan.ImageReference, spec.ImageName);
            Assert.Equal(plan.Name, spec.Name);
            Assert.Equal(plan.Command, spec.Command);
            Assert.Equal(plan.Port, spec.Port);
            OnCreate?.Invoke();
            if (CreateError is not null)
                throw CreateError;
            Container.Attach(Calls);
            Container.Attach(Clock);
            return Container;
        }
    }

    private sealed class FakeContainer(AdvancingTimeProvider clock) : IOrdinaryRunNativeContainer
    {
        private List<string>? calls;
        private AdvancingTimeProvider clock = clock;
        private TimeSpan? startedAt;
        public string Id => "created-264";
        public int StartCalls { get; private set; }
        public int ObserveCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public Exception? StartError { get; set; }
        public Exception? ObserveError { get; set; }
        public Func<TimeSpan, OrdinaryNativeObservation>? OnObserve { get; set; }

        public void Attach(List<string> value) => calls = value;
        public void Attach(AdvancingTimeProvider value) => clock = value;

        public void Start()
        {
            calls?.Add("start");
            StartCalls++;
            startedAt = clock.Elapsed;
            if (StartError is not null)
                throw StartError;
        }

        public OrdinaryNativeObservation Observe()
        {
            calls?.Add("observe");
            ObserveCalls++;
            if (ObserveError is not null)
                throw ObserveError;
            return OnObserve?.Invoke(clock.Elapsed - (startedAt ?? TimeSpan.Zero))
                ?? new(OrdinaryNativeState.Running, null);
        }

        public void Dispose() => DisposeCalls++;
    }

    private sealed class AdvancingTimeProvider : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref timestamp);
        public override DateTimeOffset GetUtcNow() =>
            DateTimeOffset.UnixEpoch + TimeSpan.FromTicks(GetTimestamp());
        public TimeSpan Elapsed => TimeSpan.FromTicks(GetTimestamp());

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new AdvancingTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        private void Advance(TimeSpan duration) =>
            Interlocked.Add(ref timestamp, duration.Ticks);

        private sealed class AdvancingTimer(
            AdvancingTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            private int disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                if (dueTime == Timeout.InfiniteTimeSpan)
                    return true;
                owner.Advance(dueTime);
                ThreadPool.QueueUserWorkItem(_ => callback(state));
                return true;
            }

            public void Dispose() => Interlocked.Exchange(ref disposed, 1);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
