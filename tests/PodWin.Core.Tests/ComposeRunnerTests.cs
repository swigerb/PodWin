using PodWin.Compose;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ComposeRunnerTests
{
    private static readonly RuntimeSession session = new(7, "exact existing session");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly TimeSpan stepTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan waitTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan pollInterval = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task DefaultGateDeniesBeforeAnyPortCall()
    {
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Denied, report.Outcome);
        Assert.Equal(ComposeRunCode.GateDenied, report.Code);
        Assert.All(report.Services, result => Assert.Equal(ComposeServiceOutcome.NotAttempted, result.Outcome));
        Assert.Empty(inspector.Calls);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task CancellationBeforeFirstStepDoesNotCallPorts()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started));
        var gate = new FakeGate();
        var inspector = new FakeInspector();
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector, gate).RunAsync(plan, session, cancellation.Token);

        Assert.Equal(ComposeRunOutcome.Cancelled, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, Assert.Single(report.Services).Outcome);
        Assert.Empty(gate.Calls);
        Assert.Empty(inspector.Calls);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task MidStepCancellationIsPassedToExecutorAndDoesNotTriggerCleanup()
    {
        using var cancellation = new CancellationTokenSource();
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started),
            ("later", "later", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        var executor = new FakeExecutor(async (_, _, _, token) =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        });

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, cancellation.Token);

        Assert.Equal(ComposeRunOutcome.Cancelled, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.Cancelled, report.Services[0].Outcome);
        Assert.True(report.Services[0].MutationMayHaveOccurred);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, report.Services[1].Outcome);
        Assert.True(Assert.Single(executor.Calls).Token.IsCancellationRequested);
        Assert.Equal(["app"], executor.Calls.Select(call => call.Service));
        Assert.Equal(["app"], inspector.Calls);
        Assert.DoesNotContain(executor.Calls, call => call.Action.ToString() is "Stop" or "Remove");
    }

    [Fact]
    public async Task CancellationDuringDependencyWaitPreservesStartedState()
    {
        using var cancellation = new CancellationTokenSource();
        var plan = MakePlan(("db", "db", null, ComposeDependencyCondition.Started),
            ("web", "web", "db", ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        inspector.Enqueue("db", Missing(), Existing(plan.Steps[0], ComposeContainerState.Starting));
        var executor = new FakeExecutor();
        var delay = new FakeDelay(new TestTimeProvider(), cancellation);

        var report = await Runner(plan, executor, inspector, new FakeGate(), delay: delay)
            .RunAsync(plan, session, cancellation.Token);

        Assert.Equal(ComposeRunOutcome.Cancelled, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.Cancelled, report.Services[0].Outcome);
        Assert.True(report.Services[0].StartSucceeded);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, report.Services[1].Outcome);
        Assert.Equal(["db"], executor.Calls.Select(call => call.Service));
    }

    [Fact]
    public async Task StepTimeoutIsDistinctFromUserCancellation()
    {
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        var executor = new FakeExecutor(async (_, _, _, token) =>
            await Task.Delay(Timeout.InfiniteTimeSpan, token));
        var time = new TestTimeProvider();
        var delay = new FakeDelay(time);

        var report = await Runner(plan, executor, inspector, new FakeGate(), delay: delay, time: time)
            .RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.TimedOut, report.Outcome);
        Assert.Equal(ComposeRunCode.StepTimedOut, report.Code);
        Assert.Equal(ComposeServiceOutcome.TimedOut, Assert.Single(report.Services).Outcome);
        Assert.True(report.Services[0].MutationMayHaveOccurred);
        Assert.True(Assert.Single(executor.Calls).Token.IsCancellationRequested);
    }

    [Fact]
    public async Task WaitTimeoutFailsFastAndMarksLaterServicesNotAttempted()
    {
        var plan = MakePlan(("db", "db", null, ComposeDependencyCondition.Started),
            ("web", "web", "db", ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        inspector.Enqueue("db", Missing(), Existing(plan.Steps[0], ComposeContainerState.Starting));
        var executor = new FakeExecutor();
        var time = new TestTimeProvider();

        var report = await Runner(plan, executor, inspector, new FakeGate(),
            delay: new FakeDelay(time), time: time).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.TimedOut, report.Outcome);
        Assert.Equal(ComposeRunCode.WaitTimedOut, report.Code);
        Assert.Equal(ComposeServiceOutcome.TimedOut, report.Services[0].Outcome);
        Assert.True(report.Services[0].StartSucceeded);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, report.Services[1].Outcome);
        Assert.Equal(["db"], executor.Calls.Select(call => call.Service));
    }

    [Fact]
    public async Task MidPlanFailureReportsPriorFailureAndLaterServicesWithoutCleanup()
    {
        var plan = MakePlan(("first", "first", null, ComposeDependencyCondition.Started),
            ("failed", "failed", null, ComposeDependencyCondition.Started),
            ("later", "later", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        var executor = new FakeExecutor((_, step, _, _) =>
            step.Service == "failed"
                ? Task.FromException(new InvalidOperationException("backend failure"))
                : Task.CompletedTask);

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Failed, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.Started, report.Services[0].Outcome);
        Assert.Equal(ComposeServiceOutcome.Failed, report.Services[1].Outcome);
        Assert.Equal(ComposeRunCode.ExecutionFailed, report.Services[1].Code);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, report.Services[2].Outcome);
        Assert.Equal(["first", "failed"], executor.Calls.Select(call => call.Service));
        Assert.Equal(["first", "failed"], inspector.Calls);
        Assert.DoesNotContain(executor.Calls, call => call.Action.ToString() is "Stop" or "Remove");
    }

    [Fact]
    public async Task RepeatRunSkipsRunningStartsStoppedAndWarnsOnDrift()
    {
        var plan = MakePlan(("running", "running", null, ComposeDependencyCondition.Started),
            ("stopped", "stopped", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        inspector.Enqueue("running", Existing(plan.Steps[0], ComposeContainerState.Running, fingerprint: "different"));
        inspector.Enqueue("stopped", Existing(plan.Steps[1], ComposeContainerState.Stopped));
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Succeeded, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.SkippedAlreadyRunning, report.Services[0].Outcome);
        Assert.Equal(ComposeServiceOutcome.StartedFromStopped, report.Services[1].Outcome);
        Assert.Equal(new ComposeRunWarning("running", ComposeRunWarningCode.ConfigurationDrift),
            Assert.Single(report.Warnings));
        Assert.Equal([( "stopped", ComposeExecutionAction.Start )],
            executor.Calls.Select(call => (call.Service, call.Action)));
    }

    [Theory]
    [InlineData(ComposeDependencyCondition.Healthy, ComposeContainerState.Running, ComposeContainerHealth.Healthy)]
    [InlineData(ComposeDependencyCondition.CompletedSuccessfully, ComposeContainerState.CompletedSuccessfully, ComposeContainerHealth.NotConfigured)]
    public async Task DependencyConditionsWaitForHealthOrSuccessfulCompletion(
        ComposeDependencyCondition condition, ComposeContainerState state, ComposeContainerHealth health)
    {
        var plan = MakePlan(("db", "db", null, ComposeDependencyCondition.Started),
            ("web", "web", "db", condition));
        var inspector = new FakeInspector();
        inspector.Enqueue("db", Missing(), Existing(plan.Steps[0], state, health));
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Succeeded, report.Outcome);
        Assert.Equal(["db", "web"], executor.Calls.Select(call => call.Service));
        Assert.Equal(ComposeServiceOutcome.Started, report.Services[0].Outcome);
        Assert.Equal(ComposeServiceOutcome.Started, report.Services[1].Outcome);
    }

    [Fact]
    public async Task FailedHealthConditionStopsBeforeDependentStarts()
    {
        var plan = MakePlan(("db", "db", null, ComposeDependencyCondition.Started),
            ("web", "web", "db", ComposeDependencyCondition.Healthy));
        var inspector = new FakeInspector();
        inspector.Enqueue("db", Missing(), Existing(plan.Steps[0], ComposeContainerState.Running,
            ComposeContainerHealth.Unhealthy));
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Failed, report.Outcome);
        Assert.Equal(ComposeServiceOutcome.Failed, report.Services[0].Outcome);
        Assert.Equal(ComposeRunCode.DependencyUnhealthy, report.Services[0].Code);
        Assert.True(report.Services[0].StartSucceeded);
        Assert.Equal(ComposeServiceOutcome.NotAttempted, report.Services[1].Outcome);
        Assert.Equal(["db"], executor.Calls.Select(call => call.Service));
    }

    [Fact]
    public async Task GateMustApproveSamePlanAndExactSessionBeforeMutation()
    {
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started));
        var gate = new FakeGate();
        var inspector = new FakeInspector();
        var executor = new FakeExecutor();

        await Runner(plan, executor, inspector, gate).RunAsync(plan, session, default);

        Assert.Equal(2, gate.Calls.Count);
        Assert.All(gate.Calls, call =>
        {
            Assert.Same(plan, call.Plan);
            Assert.Same(session, call.Session);
        });
    }

    [Fact]
    public async Task ExecutesThePlannerProducedOrder()
    {
        var plan = await PlanFromYaml("""
            services:
              web:
                image: alpine
                container_name: web
                network_mode: none
                depends_on: [db]
              db:
                image: alpine
                container_name: db
                network_mode: none
            """);
        var executor = new FakeExecutor();
        var inspector = new FakeInspector();
        inspector.Enqueue("db", Missing(), Existing(plan.Steps[0], ComposeContainerState.Running));

        var report = await Runner(plan, executor, inspector, new FakeGate())
            .RunAsync(plan, session, default);

        Assert.Equal(["db", "web"], plan.Steps.Select(step => step.Service));
        Assert.Equal(["db", "web"], executor.Calls.Select(call => call.Service));
        Assert.Equal(ComposeRunOutcome.Succeeded, report.Outcome);
    }

    [Fact]
    public async Task UnknownInspectionFailsClosedWithoutStartingService()
    {
        var plan = MakePlan(("app", "app", null, ComposeDependencyCondition.Started));
        var inspector = new FakeInspector();
        inspector.Enqueue("app", new ComposeContainerInspection(
            ComposeContainerState.Unknown, ComposeContainerHealth.Unknown, null));
        var executor = new FakeExecutor();

        var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);

        Assert.Equal(ComposeRunOutcome.Failed, report.Outcome);
        Assert.Equal(ComposeRunCode.UnknownState, report.Code);
        Assert.Equal(ComposeServiceOutcome.Failed, Assert.Single(report.Services).Outcome);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task SecretInPlanOrPortExceptionNeverAppearsInReportOrEscapedException()
    {
        const string secret = "test-only-secret-8392";
        var plan = await PlanWithEnvironmentSecret(secret);
        var inspector = new FakeInspector();
        var executor = new FakeExecutor((_, _, _, _) =>
            Task.FromException(new InvalidOperationException($"private backend detail: {secret}")));
        Exception? escaped = await Record.ExceptionAsync(async () =>
        {
            var report = await Runner(plan, executor, inspector, new FakeGate()).RunAsync(plan, session, default);
            string serialized = System.Text.Json.JsonSerializer.Serialize(report);
            Assert.False(serialized.Contains(secret, StringComparison.Ordinal));
            Assert.False(report.ToString()!.Contains(secret, StringComparison.Ordinal));
        });

        Assert.True(escaped is null, "Runner must convert backend errors to fixed report codes.");
        Assert.False(escaped?.ToString()?.Contains(secret, StringComparison.Ordinal) ?? false);
    }

    private static ComposeRunner Runner(ComposePlan plan, FakeExecutor executor, FakeInspector inspector,
        IComposeExecutionGate? gate = null, IComposeDelay? delay = null, TimeProvider? time = null) =>
        new(executor, inspector, new ComposeRunTimeouts(stepTimeout, waitTimeout, pollInterval),
            gate, time ?? TimeProvider.System, delay ?? new FakeDelay(time as TestTimeProvider ?? new TestTimeProvider()));

    private static ComposePlan MakePlan(params (string Service, string Container, string? Dependency,
        ComposeDependencyCondition Condition)[] definitions)
    {
        var steps = definitions.Select(item => new ComposePlanStep(item.Service, item.Container,
            Array.AsReadOnly(new[] { "--session", session.Name, "container", "run", "--name", item.Container, "alpine" }),
            Array.AsReadOnly(item.Dependency is null
                ? Array.Empty<ComposePlanDependency>()
                : [new ComposePlanDependency(item.Dependency, item.Condition)]))).ToArray();
        return new(session, Array.AsReadOnly(steps.Select(step => step.Service).ToArray()),
            Array.AsReadOnly(steps), Array.Empty<ComposePlanDiagnostic>());
    }

    private static ComposeContainerInspection Missing() =>
        new(ComposeContainerState.Missing, ComposeContainerHealth.NotConfigured, null);

    private static ComposeContainerInspection Existing(ComposePlanStep step,
        ComposeContainerState state, ComposeContainerHealth health = ComposeContainerHealth.NotConfigured,
        string? fingerprint = null) =>
        new(state, health, fingerprint ?? step.ConfigurationFingerprint);

    private static async Task<ComposePlan> PlanWithEnvironmentSecret(string secret)
    {
        const string yaml = """
            services:
              app:
                image: alpine
                container_name: app
                network_mode: none
                environment: {TOKEN: 'secret-placeholder'}
            """;
        return await PlanFromYaml(yaml.Replace("secret-placeholder", secret, StringComparison.Ordinal));
    }

    private static async Task<ComposePlan> PlanFromYaml(string yaml)
    {
        var parsed = await ComposeParser.ParseProjectAsync(yaml,
            new(Path.GetPathRoot(AppContext.BaseDirectory)!, new EmptyFiles()));
        Assert.Null(parsed.Error);
        return ComposePlanner.BuildPreview(Assert.IsType<ComposeDocument>(parsed.Document), session, capabilities);
    }

    private sealed class EmptyFiles : IComposeFileAccess
    {
        public Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
            int characterLimit, CancellationToken cancellationToken) =>
            Task.FromResult(new ComposeFileReadResult(""));
    }

    private sealed class FakeGate(bool approved = true) : IComposeExecutionGate
    {
        public List<(ComposePlan Plan, RuntimeSession Session)> Calls { get; } = [];

        public ValueTask<bool> IsApprovedAsync(
            ComposePlan plan, RuntimeSession target, CancellationToken cancellationToken)
        {
            Calls.Add((plan, target));
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(approved);
        }
    }

    private sealed class FakeExecutor(
        Func<RuntimeSession, ComposePlanStep, ComposeExecutionAction, CancellationToken, Task>? execute = null)
        : IComposeServiceExecutor
    {
        public List<(string Service, ComposeExecutionAction Action, CancellationToken Token)> Calls { get; } = [];

        public async Task ExecuteAsync(RuntimeSession target, ComposePlanStep step,
            ComposeExecutionAction action, CancellationToken cancellationToken)
        {
            Calls.Add((step.Service, action, cancellationToken));
            await (execute?.Invoke(target, step, action, cancellationToken) ?? Task.CompletedTask);
        }
    }

    private sealed class FakeInspector : IComposeServiceInspector
    {
        private readonly Dictionary<string, Queue<ComposeContainerInspection>> responses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ComposeContainerInspection> last = new(StringComparer.Ordinal);
        public List<string> Calls { get; } = [];

        public void Enqueue(string container, params ComposeContainerInspection[] inspections) =>
            responses[container] = new Queue<ComposeContainerInspection>(inspections);

        public Task<ComposeContainerInspection> InspectAsync(
            RuntimeSession target, string containerName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(containerName);
            if (responses.TryGetValue(containerName, out var queue) && queue.TryDequeue(out var next))
                last[containerName] = next;
            else if (!last.TryGetValue(containerName, out next))
                next = Missing();
            return Task.FromResult(next);
        }
    }

    private sealed class FakeDelay(TestTimeProvider time, CancellationTokenSource? cancel = null) : IComposeDelay
    {
        public Task DelayAsync(TimeSpan delay, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            if (cancel is not null)
            {
                cancel.Cancel();
                return Task.FromCanceled(cancellationToken);
            }
            time.Advance(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref timestamp);
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + TimeSpan.FromTicks(GetTimestamp());
        public void Advance(TimeSpan duration) => Interlocked.Add(ref timestamp, duration.Ticks);
    }
}
