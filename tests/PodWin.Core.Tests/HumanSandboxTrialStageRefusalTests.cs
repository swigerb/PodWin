using System.Collections.Immutable;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The observable that separates the stages is whether ISessionStorage.CreateNew ran, not the exception type.
public sealed class HumanSandboxTrialStageRefusalTests
{
    private static readonly IUiStrings strings = LocalizationTests.English;

    private static string CapabilityText => strings.GetString("HumanSandboxTrialCapabilityUnavailable");
    private static string StorageText => strings.GetString("HumanSandboxTrialStorageRetained");

    [Fact]
    public async Task ScopePreflightRefusalIsPreStorageAndOmitsTheStorageText()
    {
        var scopes = new Scopes { ScopeError = new InvalidOperationException("Runtime prerequisites are not met.") };

        var trial = await RunAsync(scopes);

        Assert.True(trial.HasError);
        Assert.Equal(CapabilityText, trial.Status);
        Assert.DoesNotContain(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
        Assert.Equal(0, scopes.FactoryCalls);
        Assert.Equal(0, scopes.StartCalls);
        Assert.Null(trial.Sandbox);
    }

    [Fact]
    public async Task UnreviewedClientRefusalIsPreStorageAndOmitsTheStorageText()
    {
        var scopes = new Scopes { ClientVersion = "3.0.6" };

        var trial = await RunAsync(scopes);

        Assert.Equal(CapabilityText, trial.Status);
        Assert.DoesNotContain(StorageText, trial.Status, StringComparison.Ordinal);
        Assert.Equal(0, scopes.StorageCalls);
        Assert.Equal(0, scopes.FactoryCalls);
        Assert.Null(trial.Sandbox);
    }

    // Throws the same type and message the scope stage threw above, but after storage exists.
    [Fact]
    public async Task SameRefusalAfterStorageCreationKeepsTheStorageText()
    {
        var scopes = new Scopes { FactoryError = new InvalidOperationException("Runtime prerequisites are not met.") };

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

    private static async Task<HumanSandboxTrialViewModel> RunAsync(Scopes scopes)
    {
        var services = new SandboxRuntimeServices(new Authorizer(), new Network(), new Meter(), new Reclaimer());
        var manager = new WslcSandboxManager(scopes, services, TimeProvider.System);
        var consent = new AgentSandboxConsent(new AgentSandboxSession(), new RefusingDialogs(), new InlineDispatcher());
        var trial = new HumanSandboxTrialViewModel(
            manager, consent, strings, PodWinChannelCapabilities.Direct, new Confirmation(),
            FakeQualifiedHumanSandboxTrialAvailability.Instance)
        {
            SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
        };

        await trial.RunAsync(CancellationToken.None);
        await manager.DisposeAsync();
        return trial;
    }

    private sealed class Scopes : ISandboxOwnerScopeFactory, ISessionOwnerFactory, ISessionStorage,
        ISessionStorageLease, ICommandRunner, ISandboxSessionOwner
    {
        private string name = "";
        private bool started;
        public Exception? ScopeError { get; init; }
        public Exception? FactoryError { get; init; }
        public Exception? StartError { get; init; }
        public string ClientVersion { get; init; } = "3.0.4";
        public int StorageCalls { get; private set; }
        public int FactoryCalls { get; private set; }
        public int StartCalls { get; private set; }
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
        public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token) =>
            Task.FromResult("exact-owned-container");
        public Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command,
            SandboxLimits limits, CancellationToken token) => Task.FromResult(new ExecResult(0, "", "", false));
        public Task KillAsync(string exactContainerId, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(string exactContainerId, CancellationToken token) => Task.CompletedTask;
    }

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(proposal);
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
