using System.Reflection;
using PodWin.Core;
using PodWin.Presentation;
namespace PodWin.Core.Tests;
public sealed class ContainerRunFlowTests
{
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    internal static readonly RuntimeSession target = new(7, "owned");
    internal static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    [Fact]
    public async Task ReviewShowsOnlyThePlanSnapshot()
    {
        var model = CreateModel(port: true);
        var ports = new RecordingPorts();
        ConsentContent? received = null;
        ports.Confirm = (content, _) =>
        {
            received = content;
            model.Name = "edited";
            return Task.FromResult(true);
        };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(ContainerRunFlowStatus.Completed, flow.Status);
        Assert.Equal(OrdinaryContainerRunFailure.StalePlan, flow.Result!.Failure);
        var expected = ContainerRunConsentText.Review(LocalizationTests.English, CreateModel(port: true).Plan!);
        Assert.Equal(expected, received);
        var arguments = Assert.Single(received!.Fields, field => field.Label == "Arguments");
        Assert.Equal("a b", arguments.Value);
        Assert.DoesNotContain(received.Fields.Select(field => field.Value),
            value => value.Contains("--", StringComparison.Ordinal) ||
                value == "run" || value.Contains("--publish", StringComparison.Ordinal) ||
                value == "-p" || value.Contains("--name", StringComparison.Ordinal));
    }
    [Fact]
    public async Task RunUsesTheConfirmedPlanCapturedAtPrimary()
    {
        var model = CreateModel(port: true); var ports = new RecordingPorts();
        OrdinaryContainerRunPlan? atConfirm = null; ports.ReadInventory = (_, _) => { model.ArgumentsText = "changed"; return Task.FromResult(ports.Inventory); };
        ports.Confirm = (_, _) =>
        {
            Assert.True(model.ConfirmReview());
            atConfirm = model.ConfirmedPlan;
            return Task.FromResult(true);
        };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, flow.Result!.Outcome);
        Assert.Same(atConfirm, ports.RunPlan);
        Assert.Same(atConfirm, ports.RunConfirmedPlan);
        Assert.Equal(model.Target, ports.RunTarget);
        Assert.True(flow.Dispatched);
    }
    // View logs of the result opens the entry of the last Run, so it has to know that this one never got there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedRunSaysWhetherItReachedWslc(bool sessionEnds)
    {
        var model = CreateModel();
        var ports = new RecordingPorts { Result = new(OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.Unclassified, null, null, null) };
        if (sessionEnds)
            ports.ReadInventory = (_, _) => { ports.OwnerReady = false; return Task.FromResult(ports.Inventory); };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.NotEqual(OrdinaryContainerRunOutcome.Running, flow.Result!.Outcome);
        Assert.Equal(sessionEnds ? 0 : 1, ports.RunCalls);
        Assert.Equal(!sessionEnds, flow.Dispatched);
    }
    [Theory]
    [InlineData("review")]
    [InlineData("arguments")]
    [InlineData("port")]
    public async Task EditsDuringReviewOrBeforeDispatchCannotChangeWhatRuns(string edit)
    {
        var model = CreateModel(port: true);
        var ports = new RecordingPorts();
        var original = model.Plan!;
        if (edit == "review")
            ports.Confirm = (_, _) => { model.Name = "edited"; return Task.FromResult(true); };
        else
            ports.ReadInventory = (_, _) =>
            {
                if (edit == "arguments") model.ArgumentsText = "changed";
                else model.HostPort = 9090;
                return Task.FromResult(ports.Inventory);
            };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        if (edit == "review")
        {
            Assert.Equal(OrdinaryContainerRunFailure.StalePlan, flow.Result!.Failure);
            Assert.Equal(0, ports.ReadCalls);
            Assert.Equal(0, ports.RunCalls);
        }
        else
        {
            Assert.Equal(1, ports.RunCalls);
            Assert.Same(original, ports.RunPlan);
            Assert.Same(original, ports.RunConfirmedPlan);
            Assert.Equal("web", ports.RunPlan!.Name);
            Assert.Equal("a b", Assert.Single(ports.RunPlan.Command));
            Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8080, 80), ports.RunPlan.Port);
        }
    }
    [Fact]
    public void FlowNeverReadsPreviewOrConfiguration()
    {
        var source = SourceTree.Read(@"src\PodWin.Presentation\ContainerRunFlow.cs");
        Assert.DoesNotContain("ContainerRunCommandBuilder", source);
        Assert.DoesNotContain("BuildPreview", source);
        Assert.DoesNotContain("ContainerRunConfiguration", source);
        Assert.DoesNotContain("CliArguments", source);
        Assert.DoesNotContain("ArgumentsText", source);
    }
    [Theory]
    [InlineData("close")]
    [InlineData("busy")]
    [InlineData("no-root")]
    public async Task AnythingOtherThanPrimaryIsConsentCanceledWithNoEffects(string _)
    {
        var model = CreateModel();
        var ports = new RecordingPorts { Confirm = (_, _) => Task.FromResult(false) };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(ContainerRunFlowStatus.ConsentCanceled, flow.Status);
        Assert.Null(flow.Result);
        Assert.Null(model.ConfirmedPlan);
        Assert.Equal([1, 0, 0, 0, 0, 0],
            new[] { ports.ConfirmCalls, ports.ReadCalls, ports.RunCalls, ports.RefreshCalls, ports.InspectCalls, ports.CaptureCalls });
    }
    [Theory]
    [InlineData("cancel-before-true")]
    [InlineData("cancel-entry")]
    [InlineData("cancel-during-read")]
    [InlineData("throw-during-read")]
    public async Task CancellationAfterConsentDispatchesNothing(string cancellation)
    {
        using var source = new CancellationTokenSource();
        await using var owned = await OwnedFixture.CreateAsync();
        var model = CreateModel();
        var ports = new RecordingPorts { Run = owned.Service.RunContainerAsync };
        ports.Confirm = cancellation switch
        {
            "cancel-before-true" => (_, _) => { source.Cancel(); return Task.FromResult(true); },
            "cancel-entry" => (_, token) =>
            {
                source.Cancel();
                return Task.FromException<bool>(new OperationCanceledException(token));
            },
            _ => (_, _) => Task.FromResult(true)
        };
        ports.ReadInventory = cancellation switch
        {
            "cancel-during-read" => (_, token) =>
            {
                source.Cancel();
                return Task.FromResult(ports.Inventory);
            },
            "throw-during-read" => (_, token) =>
                Task.FromException<Inventory>(new OperationCanceledException(token)),
            _ => ports.ReadInventory
        };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), source.Token);
        Assert.Equal(ContainerRunFlowStatus.Completed, flow.Status);
        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, flow.Result!.Outcome);
        Assert.Equal(cancellation == "cancel-during-read" ? 1 : 0, ports.RunCalls);
        Assert.Equal(0, owned.RunCalls);
        Assert.Equal(cancellation == "cancel-during-read" ? 1 : 0, ports.CaptureCalls);
    }
    [Theory]
    [InlineData("after-confirm")]
    [InlineData("during-read")]
    [InlineData("target-changed")]
    public async Task OwnerReadinessIsRecheckedAfterConsentAndBeforeDispatch(string flip)
    {
        await using var owned = await OwnedFixture.CreateAsync();
        var model = CreateModel();
        var ports = new RecordingPorts { Run = owned.Service.RunContainerAsync };
        if (flip == "after-confirm")
            ports.Confirm = (_, _) => { ports.OwnerReady = false; return Task.FromResult(true); };
        else
            ports.ReadInventory = (_, _) =>
            {
                if (flip == "target-changed") owned.ChangeLifecycleTarget();
                else ports.OwnerReady = false;
                return Task.FromResult(ports.Inventory);
            };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(flip == "target-changed"
            ? OrdinaryContainerRunFailure.StalePlan
            : OrdinaryContainerRunFailure.SessionUnavailable, flow.Result!.Failure);
        Assert.Equal(flip == "after-confirm" ? 0 : 1, ports.ReadCalls);
        Assert.Equal(flip == "target-changed" ? 1 : 0, ports.RunCalls);
        Assert.Equal(0, owned.RunCalls);
    }
    [Theory]
    [InlineData("missing", false)]
    [InlineData("tag-changed", false)]
    [InlineData("id-changed", false)]
    [InlineData("id-case", false)]
    [InlineData("exact", true)]
    public async Task FreshExactImageRevalidationPrecedesDispatch(string current, bool dispatches)
    {
        var model = CreateModel();
        var ports = new RecordingPorts();
        var currentImage = current switch
        {
            "missing" => image with { Id = image.Id, Repository = "other" },
            "tag-changed" => image with { Tag = "other" },
            "id-changed" => image with { Id = image.Id[..^1] + "b" },
            "id-case" => image with { Id = image.Id.ToUpperInvariant() },
            _ => image
        };
        ports.Inventory = new([], current == "missing" ? [] : [currentImage], DateTimeOffset.UtcNow);
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(target, ports.ReadTarget);
        Assert.Equal("confirm", ports.Log[0]); Assert.Equal("read", ports.Log[1]);
        if (dispatches) Assert.Equal("run", ports.Log[2]); else Assert.DoesNotContain("run", ports.Log);
        Assert.Equal(1, ports.ReadCalls);
        Assert.Equal(dispatches ? 1 : 0, ports.RunCalls);
        Assert.Equal(dispatches ? OrdinaryContainerRunOutcome.Running : OrdinaryContainerRunOutcome.ImageChanged,
            flow.Result!.Outcome);
        Assert.Equal(dispatches ? OrdinaryContainerRunFailure.None : OrdinaryContainerRunFailure.ImageChanged,
            flow.Result.Failure);
    }
    [Theory]
    [InlineData("owner")]
    [InlineData("model")]
    public async Task PreCheckFailureShowsNoDialog(string failure)
    {
        var model = CreateModel(available: failure != "model");
        var ports = new RecordingPorts { OwnerReady = failure != "owner" };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(OrdinaryContainerRunFailure.SessionUnavailable, flow.Result!.Failure);
        Assert.Equal(0, ports.ConfirmCalls);
        Assert.Equal(0, ports.ReadCalls);
        Assert.Equal(0, ports.RunCalls);
    }
    [Fact]
    public async Task ConcurrentRunIsRefusedWithoutSideEffectsAndGuardRecovers()
    {
        var model = CreateModel();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ports = new RecordingPorts();
        ports.Confirm = (_, _) => { entered.TrySetResult(); return release.Task; };
        var flow = new ContainerRunFlow();
        var first = flow.RunAsync(model, ports.AsRecord(), default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var before = ports.CallCount;
        var second = await flow.RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(ContainerRunFlowStatus.Busy, second.Status);
        Assert.Equal(before, ports.CallCount);
        release.TrySetResult(true);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, (await first).Result!.Outcome);
        Assert.Equal(OrdinaryContainerRunOutcome.Running,
            (await flow.RunAsync(model, ports.AsRecord(), default)).Result!.Outcome);
        ports.ReadInventory = (_, _) => throw new InvalidOperationException("read failed");
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => flow.RunAsync(model, ports.AsRecord(), default));
        ports.ReadInventory = (_, _) => Task.FromResult(ports.Inventory);
        Assert.Equal(OrdinaryContainerRunOutcome.Running,
            (await flow.RunAsync(model, ports.AsRecord(), default)).Result!.Outcome);
    }
    [Fact]
    public async Task OwnerResultIsCapturedBeforeAnyPostRunStep()
    {
        var model = CreateModel(port: true);
        var ownerResult = RunningResult();
        var ports = new RecordingPorts { Result = ownerResult, InspectResult = Inspect("127.0.0.1") };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Equal(["run", "capture", "refresh", "inspect"], ports.Log.TakeLast(4));
        Assert.Equal(1, ports.CaptureCalls);
        Assert.Same(ownerResult, ports.Captured);
        Assert.Same(ownerResult, flow.Result);
        Assert.Equal(ContainerRunOutcomePresenter.Report(LocalizationTests.English, ownerResult),
            ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result!));
    }
    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.Running, "refresh")]
    [InlineData(OrdinaryContainerRunOutcome.Running, "refresh-oc")]
    [InlineData(OrdinaryContainerRunOutcome.Running, "inspect")]
    [InlineData(OrdinaryContainerRunOutcome.Running, "inspect-null")]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, "refresh")]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, "refresh-oc")]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, "inspect")]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, "inspect-null")]
    public async Task RefreshOrInspectFailureNeverReplacesTheResult(
        OrdinaryContainerRunOutcome outcome, string failure)
    {
        var model = CreateModel(port: true);
        var ownerResult = new OrdinaryContainerRunResult(outcome, OrdinaryContainerRunFailure.None, "c1", null, null);
        var ports = new RecordingPorts { Result = ownerResult };
        if (failure.StartsWith("refresh", StringComparison.Ordinal))
            ports.Refresh = _ => Task.FromException<Inventory>(
                failure == "refresh-oc" ? new OperationCanceledException() : new InvalidOperationException());
        else if (failure == "inspect")
            ports.Inspect = (_, _) => throw new InvalidOperationException();
        else
            ports.InspectResult = null;
        var expected = ContainerRunOutcomePresenter.Report(LocalizationTests.English, ownerResult);
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        Assert.Same(ownerResult, flow.Result);
        Assert.Equal(expected, ContainerRunOutcomePresenter.Report(LocalizationTests.English, flow.Result!));
        Assert.NotNull(flow.Result!.ContainerId);
        Assert.Null(flow.Link);
        Assert.Equal(failure.StartsWith("refresh", StringComparison.Ordinal)
            ? ContainerRunPostRun.RefreshFailed
            : ContainerRunPostRun.Refreshed, flow.PostRun);
        Assert.Equal(ContainerRunFlowStatus.Completed, flow.Status);
    }
    [Theory]
    [InlineData("loopback", true, true, OrdinaryContainerRunOutcome.Running, "127.0.0.1")]
    [InlineData("no-port", false, true, OrdinaryContainerRunOutcome.Running, "127.0.0.1")]
    [InlineData("no-id", true, false, OrdinaryContainerRunOutcome.Running, "127.0.0.1")]
    [InlineData("exited", true, true, OrdinaryContainerRunOutcome.ExitedQuickly, "127.0.0.1")]
    [InlineData("start-failed", true, true, OrdinaryContainerRunOutcome.CreatedStartFailed, "127.0.0.1")]
    [InlineData("unknown", true, true, OrdinaryContainerRunOutcome.Unknown, "127.0.0.1")]
    [InlineData("not-qualified", true, true, OrdinaryContainerRunOutcome.NotQualified, "127.0.0.1")]
    [InlineData("wildcard", true, true, OrdinaryContainerRunOutcome.Running, "0.0.0.0")]
    public async Task LinkIsBuiltOnlyForObservedExplicitLoopbackOfARunningResult(
        string _, bool port, bool id, OrdinaryContainerRunOutcome outcome, string hostIp)
    {
        var model = CreateModel(port: port);
        var ports = new RecordingPorts
        {
            Result = new(outcome, OrdinaryContainerRunFailure.None, id ? "c1" : null, null, null),
            InspectResult = Inspect(hostIp)
        };
        var flow = await new ContainerRunFlow().RunAsync(model, ports.AsRecord(), default);
        if (_ == "loopback")
        {
            Assert.NotNull(flow.Link);
            Assert.Equal("http://127.0.0.1:8080/", flow.Link!.Url!.AbsoluteUri);
            Assert.Equal("c1", ports.InspectId);
            Assert.Equal(1, ports.InspectCalls);
        }
        else
        {
            Assert.Null(flow.Link);
            // An exited result without a code is inspected for the code, never for a link.
            Assert.Equal(_ is "wildcard" or "exited" ? 1 : 0, ports.InspectCalls);
        }
    }
    [Fact]
    public async Task TeardownAfterDispatchKeepsTheResultAndSkipsPostRun()
    {
        using var cancellation = new CancellationTokenSource();
        var ownerResult = RunningResult();
        var ports = new RecordingPorts { Result = ownerResult };
        ports.Run = (plan, confirmed, target, token) =>
        {
            cancellation.Cancel();
            return Task.FromResult(ownerResult);
        };
        var flow = await new ContainerRunFlow().RunAsync(CreateModel(port: true), ports.AsRecord(), cancellation.Token);
        Assert.Same(ownerResult, ports.Captured);
        Assert.Same(ownerResult, flow.Result);
        Assert.Equal(ContainerRunPostRun.Skipped, flow.PostRun);
        Assert.Equal(0, ports.RefreshCalls);
        Assert.Equal(0, ports.InspectCalls);
    }
    [Fact]
    public void NoDeleteOrRetryAffordanceExists()
    {
        Assert.Equal(
            ["Message", "OffersRefresh", "Severity", "Title"],
            PublicProperties(typeof(OutcomePresentation)));
        Assert.Equal(
            ["CompareLater", "Dispatched", "Link", "PostRun", "Result", "Status", "Trace"],
            PublicProperties(typeof(ContainerRunFlowResult)));
    }
    internal static ContainerRunViewModel CreateModel(bool available = true, bool port = false)
    {
        var model = new ContainerRunViewModel(LocalizationTests.English, image, target, capabilities, available)
        {
            Name = "web",
            ArgumentsText = "a b",
            PublishPort = port,
            HostPort = port ? 8080 : null,
            ContainerPort = port ? 80 : null
        };
        return model;
    }
    internal static OrdinaryContainerRunResult RunningResult() =>
        new(OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, "c1", null, null);
    private static string[] PublicProperties(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
    internal static ContainerInspect Inspect(string hostIp, string status = "running", int exitCode = 0) => new()
    {
        Id = "c1", Name = "web", Created = "", Image = "synthetic/run:latest",
        State = new() { Status = status, Running = status == "running", ExitCode = exitCode, StartedAt = "", FinishedAt = "" },
        HostConfig = new() { NetworkMode = "bridge", Memory = 0, NanoCpus = 0, Ulimits = [] },
        Config = new() { Image = "synthetic/run:latest", User = "", WorkingDir = "", Labels = [] },
        Ports = new() { ["80/tcp"] = [new() { HostIp = hostIp, HostPort = "8080" }] },
        Mounts = [], Labels = [],
        NetworkSettings = new() { Networks = [] }
    };
    internal sealed class OwnedFixture : ISessionStorage, ISessionStorageLease, ISessionOwnerFactory,
        ISessionOwner, IContainerRunOwner, ICommandRunner, IOwnedSessionRuntime, IAsyncDisposable
    {
        private bool started;
        public RuntimeSession Target { get; private set; } = target;
        public string StoragePath => "private";
        public RuntimeSession? ExpectedSession { get; private set; }
        public OwnedSessionService Service { get; private set; } = null!;
        public int RunCalls { get; private set; }
        public OrdinaryContainerRunPlan? LastPlan { get; private set; }
        public event Action? Terminated;
        public static async Task<OwnedFixture> CreateAsync()
        {
            var fixture = new OwnedFixture();
            fixture.Service = new(fixture, fixture, new(fixture));
            await fixture.Service.CreateAsync(new(target.Name, 1, 1024), new(target.Name, 1, 1024), default);
            await fixture.Service.Lifecycle!.ObserveAsync(default);
            return fixture;
        }
        public void ChangeLifecycleTarget()
        {
            Target = target with { Id = 99 };
            typeof(OwnedSessionService).GetProperty(nameof(Service.Lifecycle))!.SetValue(Service, new SessionLifecycle(this));
        }
        public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public ISessionOwner Create(SessionCreationRequest request, string storagePath) => this;
        public void Start() => started = true;
        public SessionState ObserveState() => started ? SessionState.Running : SessionState.Unknown;
        public void Terminate() => Terminated?.Invoke();
        public Task<OrdinaryContainerRunResult> RunContainerAsync(OrdinaryContainerRunPlan plan, CancellationToken token)
        {
            RunCalls++;
            LastPlan = plan;
            return Task.FromResult(RunningResult());
        }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            var sessions = started ? $"[{{\"ID\":{target.Id},\"Name\":\"{target.Name}\"}}]" : "[]";
            return Task.FromResult(new CommandResult(0,
                $"{{\"Client\":{{\"Version\":\"3.0.4\"}},\"Server\":{{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":{sessions}}}}}", ""));
        }
        public Task<SessionState> ObserveAsync(CancellationToken token) => Task.FromResult(SessionState.Running);
        public Task<SessionState> StartAsync(CancellationToken token) => Task.FromResult(SessionState.Running);
        public Task<SessionState> TerminateAsync(CancellationToken token) => Task.FromResult(SessionState.Stopped);
        public void Dispose() { }
        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }
    private sealed class RecordingPorts
    {
        public bool OwnerReady { get; set; } = true;
        public Inventory Inventory { get; set; } = new([], [image], DateTimeOffset.UtcNow);
        public OrdinaryContainerRunResult Result { get; set; } = RunningResult();
        public ContainerInspect? InspectResult { get; set; }
        public Func<ConsentContent, CancellationToken, Task<bool>> Confirm { get; set; } =
            (_, _) => Task.FromResult(true);
        public Func<RuntimeSession, CancellationToken, Task<Inventory>> ReadInventory { get; set; }
        public Func<OrdinaryContainerRunPlan, OrdinaryContainerRunPlan?, RuntimeSession?,
            CancellationToken, Task<OrdinaryContainerRunResult>> Run { get; set; }
        public Func<CancellationToken, Task<Inventory>> Refresh { get; set; }
        public Func<string, CancellationToken, Task<ContainerInspect?>> Inspect { get; set; }
        public int ConfirmCalls { get; private set; } public int ReadCalls { get; private set; }
        public int RunCalls { get; private set; } public int RefreshCalls { get; private set; }
        public int InspectCalls { get; private set; } public int CaptureCalls { get; private set; }
        public int OwnerDispatchCalls { get; private set; }
        public int CallCount => ConfirmCalls + ReadCalls + RunCalls + RefreshCalls + InspectCalls + CaptureCalls;
        public RuntimeSession? ReadTarget { get; private set; } public OrdinaryContainerRunPlan? RunPlan { get; private set; }
        public OrdinaryContainerRunPlan? RunConfirmedPlan { get; private set; } public RuntimeSession? RunTarget { get; private set; }
        public OrdinaryContainerRunResult? Captured { get; private set; } public string? InspectId { get; private set; }
        public List<string> Log { get; } = [];
        public RecordingPorts()
        {
            ReadInventory = (session, _) => { ReadTarget = session; return Task.FromResult(Inventory); };
            Run = (_, _, _, _) => { OwnerDispatchCalls++; return Task.FromResult(Result); };
            Refresh = _ => Task.FromResult(Inventory);
            Inspect = (_, _) => Task.FromResult(InspectResult);
        }
        public ContainerRunFlowPorts AsRecord() => new(
            () => OwnerReady,
            (content, token) => { ConfirmCalls++; Log.Add("confirm"); return Confirm(content, token); },
            (session, token) =>
            {
                ReadCalls++; Log.Add("read");
                return ReadInventory(session, token);
            },
            (plan, confirmed, target, token) =>
            {
                RunCalls++; Log.Add("run"); RunPlan = plan; RunConfirmedPlan = confirmed; RunTarget = target;
                return Run(plan, confirmed, target, token);
            },
            result => { CaptureCalls++; Log.Add("capture"); Captured = result; },
            token => { RefreshCalls++; Log.Add("refresh"); return Refresh(token); },
            (id, token) =>
            {
                InspectCalls++; Log.Add("inspect"); InspectId = id;
                return Inspect(id, token);
            });
    }
}
