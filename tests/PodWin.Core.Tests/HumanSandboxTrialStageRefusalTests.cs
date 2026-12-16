using System.Collections.Immutable;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The producer-raised pre-storage signal, not the call stack's exception type, controls this distinction.
public sealed class HumanSandboxTrialStageRefusalTests
{
    private static readonly IUiStrings strings = LocalizationTests.English;

    private static string CapabilityText => strings.GetString("HumanSandboxTrialCapabilityUnavailable");
    private static string StorageText => strings.GetString("HumanSandboxTrialStorageRetained");

    [Fact]
    public async Task ScopePreflightRefusalIsPreStorageAndOmitsTheStorageText()
    {
        var scopes = new Scopes
        {
            ScopeError = new SandboxCapabilityUnavailableException("Runtime prerequisites are not met.")
            {
                IsPreStorageRefusal = true,
                UnavailableReasons = ["Installed runtime is not reviewed."]
            }
        };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Equal(CapabilityText + " Installed runtime is not reviewed.", trial.Status);
        Assert.DoesNotContain(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
        Assert.Equal(0, scopes.FactoryCalls);
        Assert.Equal(0, scopes.StartCalls);
        Assert.Null(trial.Sandbox);
    }

    [Fact]
    public async Task PreStorageRefusalShowsEveryReasonInEvaluatorOrder()
    {
        var scopes = new Scopes { ScopeError = PreStorage("B reason.", "A reason.") };

        var trial = await RunAsync(scopes);

        Assert.Equal(CapabilityText + " B reason. A reason.", trial.Status);
        Assert.Equal(0, scopes.StorageCalls);
    }

    [Fact]
    public async Task PreStorageRefusalDropsBlankAndDuplicateReasons()
    {
        var scopes = new Scopes { ScopeError = PreStorage("  First.  ", "", "   ", "First.", "Second.") };

        var trial = await RunAsync(scopes);

        Assert.Equal(CapabilityText + " First. Second.", trial.Status);
    }

    [Fact]
    public async Task PreStorageRefusalWithoutReasonsShowsOnlyTheCapabilityText()
    {
        var scopes = new Scopes { ScopeError = PreStorage() };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Equal(CapabilityText, trial.Status);
        Assert.DoesNotContain("must not render", trial.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(StorageText, trial.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnflaggedRefusalWithReasonsKeepsStorageTextAndIsNotTreatedAsPreStorage()
    {
        var scopes = new Scopes
        {
            ContainerError = new SandboxCapabilityUnavailableException("container capability")
            {
                UnavailableReasons = ["Synthetic reason."]
            }
        };

        var (trial, manager) = await RunAsyncWithManager(scopes);

        Assert.Contains(CapabilityText, trial.Status, StringComparison.Ordinal);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic reason.", trial.Status, StringComparison.Ordinal);
        Assert.Equal(1, scopes.StorageCalls);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task UnrelatedScopeFailuresKeepTheirIdentityTypeAndHResult()
    {
        Exception[] failures =
        [
            new InvalidOperationException("programming failure"),
            new ArgumentException("validation failure"),
            new IOException("disk failure", unchecked((int)0x80070070)),
            ExactException(
                typeof(System.Runtime.InteropServices.COMException),
                "transient RPC failure", unchecked((int)0x800706BA)),
            ExactException(typeof(NullReferenceException), "programming failure")
        ];

        foreach (var failure in failures)
        {
            var scopes = new Scopes { ScopeError = failure };
            await using var manager = Manager(scopes);

            var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
                ((ISandboxUserOperations)manager).CreateAsync(
                    SandboxUserApproval.ForCreate(Config()), CancellationToken.None));

            Assert.Same(failure, thrown);
            Assert.Equal(failure.GetType(), thrown.GetType());
            Assert.Equal(failure.HResult, thrown.HResult);
            Assert.Equal(0, scopes.StorageCalls);
        }
    }

    [Fact]
    public async Task ScopeCancellationKeepsItsIdentityAndUsesTheCancellationStatus()
    {
        var cancellation = new OperationCanceledException("scope canceled");
        var scopes = new Scopes { ScopeError = cancellation };
        await using var manager = Manager(scopes);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ((ISandboxUserOperations)manager).CreateAsync(
                SandboxUserApproval.ForCreate(Config()), CancellationToken.None));

        Assert.Same(cancellation, thrown);
        Assert.Equal(0, scopes.StorageCalls);

        var trialManager = Manager(scopes);
        var trial = Trial(trialManager);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => trial.RunAsync(CancellationToken.None));
        await trialManager.DisposeAsync();

        Assert.Contains("canceled", trial.Status, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(CapabilityText, trial.Status, StringComparison.Ordinal);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
    }

    [Fact]
    public async Task OrdinaryScopeFailureUsesUnexpectedStatusWithRetainedStorage()
    {
        var scopes = new Scopes { ScopeError = new InvalidOperationException("programming failure") };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Contains("unexpected visible failure", trial.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(CapabilityText, trial.Status, StringComparison.Ordinal);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
    }

    [Fact]
    public async Task UnreviewedClientRefusalIsPreStorageAndOmitsTheStorageText()
    {
        var scopes = new Scopes { ClientVersion = "3.0.2" };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Equal(
            CapabilityText + " The installed runtime client is not reviewed for sandboxes.", trial.Status);
        Assert.DoesNotContain(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
        Assert.Equal(0, scopes.FactoryCalls);
        Assert.Equal(0, scopes.StartCalls);
        Assert.Null(trial.Sandbox);
    }

    // Throws the same type and message the scope stage threw above, but after storage exists.
    [Fact]
    public async Task SameRefusalAfterStorageCreationKeepsTheStorageText()
    {
        var scopes = new Scopes
        {
            FactoryError = new SandboxCapabilityUnavailableException("Runtime prerequisites are not met.")
        };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.NotEqual(CapabilityText, trial.Status);
        Assert.Equal(1, scopes.StorageCalls);
        Assert.Equal(0, scopes.StartCalls);
        Assert.True(scopes.LeaseDisposed);
    }

    [Fact]
    public async Task OwnerStartFailureKeepsTheStorageText()
    {
        var scopes = new Scopes { StartError = new IOException("start failed") };

        var trial = await RunAsync(scopes);

        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(1, scopes.StorageCalls);
        Assert.Equal(1, scopes.StartCalls);
    }

    [Fact]
    public async Task CapabilityFailureDuringContainerCreationKeepsTheStorageText()
    {
        var scopes = new Scopes
        {
            ContainerError = new SandboxCapabilityUnavailableException("container capability")
        };

        var (trial, manager) = await RunAsyncWithManager(scopes);

        Assert.True(trial.HasError);
        Assert.Contains(CapabilityText, trial.Status, StringComparison.Ordinal);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(1, scopes.StorageCalls);
        Assert.Equal(1, scopes.StartCalls);
        Assert.Null(trial.Sandbox);
        Assert.Empty(await manager.ListAsync(CancellationToken.None));
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task CapabilityFailureDuringExecutionKeepsTheStorageAndLiveSandbox()
    {
        var scopes = new Scopes
        {
            ExecuteError = new SandboxCapabilityUnavailableException("execution capability")
        };

        var (trial, manager) = await RunAsyncWithManager(scopes);

        Assert.True(trial.HasError);
        Assert.Contains(CapabilityText, trial.Status, StringComparison.Ordinal);
        Assert.Contains(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(1, scopes.StorageCalls);
        Assert.Equal(1, scopes.ExecuteCalls);
        Assert.NotNull(trial.Sandbox);
        Assert.True(trial.CanStop);
        Assert.Single(await manager.ListAsync(CancellationToken.None));
        await manager.DisposeAsync();
    }

    [Theory]
    [InlineData("pre-storage", "CapabilityUnavailable")]
    [InlineData("invalid", "SandboxOperationFailed")]
    [InlineData("io", "SandboxOperationFailed")]
    [InlineData("cancel", "Canceled")]
    public async Task McpMappingPreservesQualificationAndOperationalClassification(
        string failure, string expectedCode)
    {
        Exception error = failure switch
        {
            "pre-storage" => new SandboxCapabilityUnavailableException("SECRET")
            {
                IsPreStorageRefusal = true,
                UnavailableReasons = ["SECRET qualification reason"]
            },
            "cancel" => new OperationCanceledException("SECRET"),
            "io" => new IOException("SECRET"),
            _ => new InvalidOperationException("SECRET")
        };
        var tools = new SandboxMcpTools(new ThrowingManager(error));

        var result = await tools.CallAsync(
            "create_sandbox", JsonSerializer.SerializeToElement(new { image = "registry.example/pod:latest" }),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(expectedCode, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.DoesNotContain("SECRET", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text,
            StringComparison.Ordinal);
    }

    private static async Task<HumanSandboxTrialViewModel> RunAsync(Scopes scopes)
    {
        var manager = Manager(scopes);
        var trial = Trial(manager);

        await trial.RunAsync(CancellationToken.None);
        await manager.DisposeAsync();
        return trial;
    }

    private static async Task<(HumanSandboxTrialViewModel Trial, WslcSandboxManager Manager)> RunAsyncWithManager(
        Scopes scopes)
    {
        var manager = Manager(scopes);
        var trial = Trial(manager);
        await trial.RunAsync(CancellationToken.None);
        return (trial, manager);
    }

    private static HumanSandboxTrialViewModel Trial(WslcSandboxManager manager)
    {
        var consent = new AgentSandboxConsent(new AgentSandboxSession(), new RefusingDialogs(), new InlineDispatcher());
        return new HumanSandboxTrialViewModel(
            manager, consent, strings, PodWinChannelCapabilities.Direct, new Confirmation(),
            FakeQualifiedHumanSandboxTrialAvailability.Instance)
        {
            SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
        };
    }

    private static SandboxCapabilityUnavailableException PreStorage(params string[] reasons) =>
        new("must not render") { IsPreStorageRefusal = true, UnavailableReasons = reasons };

    private static Exception ExactException(Type type, params object?[] arguments) =>
        (Exception)Activator.CreateInstance(type, arguments)!;

    private static WslcSandboxManager Manager(Scopes scopes)
    {
        var services = new SandboxRuntimeServices(new Authorizer(), new Network(), new Meter(), new Reclaimer());
        return new WslcSandboxManager(scopes, services, TimeProvider.System);
    }

    private static SandboxConfig Config() => new(
        "sha256:" + new string('a', 64), new NetworkPolicy([]), new SandboxLimits(
            runtimeTtlSeconds: 600, commandTimeoutSeconds: 60, outputLimitBytes: 16384,
            cumulativeOutputBudgetBytes: 16384));

    private sealed class Scopes : ISandboxOwnerScopeFactory, ISessionOwnerFactory, ISessionStorage,
        ISessionStorageLease, ICommandRunner, ISandboxSessionOwner
    {
        private string name = "";
        private bool started;
        public Exception? ScopeError { get; init; }
        public Exception? FactoryError { get; init; }
        public Exception? StartError { get; init; }
        public Exception? ContainerError { get; init; }
        public Exception? ExecuteError { get; init; }
        public string ClientVersion { get; init; } = "3.0.4";
        public int StorageCalls { get; private set; }
        public int FactoryCalls { get; private set; }
        public int StartCalls { get; private set; }
        public int ExecuteCalls { get; private set; }
        public bool LeaseDisposed { get; private set; }
        public string StoragePath => "in-memory-test-storage";
        public RuntimeSession? ExpectedSession { get; private set; }

        public OwnedSessionService CreateScope(Guid sandboxId) => ScopeError is { } error
            ? throw error
            : new(this, this, new WslcClient(this), requireReviewedClient: true);
        public ISessionOwner Create(SessionCreationRequest request, string storagePath)
        {
            FactoryCalls++;
            name = request.Name;
            return FactoryError is { } error ? throw error : this;
        }
        public ISessionStorageLease CreateNew(SessionCreationRequest request) { StorageCalls++; return this; }
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        void IDisposable.Dispose() { LeaseDisposed = true; }
        public event Action? Terminated { add { } remove { } }
        public void Start()
        {
            StartCalls++;
            if (StartError is { } error)
                throw error;
            started = true;
        }
        public SessionState ObserveState() => SessionState.Running;
        public void Terminate() { }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            var sessions = started ? $$"""[{"ID":1,"Name":"{{name}}"}]""" : "[]";
            return Task.FromResult(new CommandResult(0,
                "{\"Client\":{\"Version\":\"" + ClientVersion +
                "\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}", ""));
        }
        public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token)
        {
            if (ContainerError is not null)
                throw ContainerError;
            return Task.FromResult("exact-owned-container");
        }
        public Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command,
            SandboxLimits limits, CancellationToken token)
        {
            ExecuteCalls++;
            if (ExecuteError is not null)
                throw ExecuteError;
            return Task.FromResult(new ExecResult(0, "", "", false));
        }
        public Task KillAsync(string exactContainerId, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(string exactContainerId, CancellationToken token) => Task.CompletedTask;
    }

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(proposal);
    }

    private sealed class ThrowingManager(Exception error) : ISandboxManager
    {
        public event EventHandler? Changed { add { } remove { } }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            Task.FromException<SandboxInstance>(error);
        public Task<ExecResult> ExecuteAsync(
            Guid id, ImmutableArray<string> command, CancellationToken token) =>
            Task.FromException<ExecResult>(error);
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromException<ImmutableArray<SandboxInstance>>(error);
        public Task KillAsync(Guid id, CancellationToken token) => Task.FromException(error);
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.FromException(error);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Authorizer : ISandboxAuthorizer
    {
        public Task<ISandboxAuthorizationLease?> AuthorizeAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class NetworkLease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Network : ISandboxNetworkEnforcer
    {
        public bool CanEnforce(NetworkPolicy policy) => true;
        public Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token) =>
            Task.FromResult<ISandboxNetworkEnforcementLease?>(new NetworkLease());
    }

    private sealed class Meter : ISandboxTokenMeter
    {
        public Task<long?> MeasureAsync(Guid id, CancellationToken token) => Task.FromResult<long?>(null);
    }

    private sealed class Reclaimer : ISandboxReclaimer
    {
        public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new ReclamationOutcome(false, null, ReclamationOutcome.CapabilityUnavailable));
    }

    private sealed class RefusingDialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class InlineDispatcher : IAgentSandboxDispatcher
    { public bool TryEnqueue(Action action) { action(); return true; } }
}
