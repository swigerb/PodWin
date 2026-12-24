using System.Collections.Immutable;
using Microsoft.UI.Dispatching;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.App;

// Test-only registry and consent fake. No SDK, listener, or native owner backs the synthetic state.
public sealed class NativeSmokeSandboxServices : ISandboxManager, ISandboxActivitySource, IAgentMcpController,
    IAgentSandboxDispatcher, IRetainedSandboxStore, ISandboxUserOperations
{
    private readonly DispatcherQueue? dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly NativeSmokeRuntime runtime;
    private readonly AgentSandboxSession session;
    private readonly Func<ISandboxAuthorizer> authorizer;
    private readonly NativeSmokeSandboxOperationGate operations;
    private readonly Lock retainedGate = new();
    private readonly NativeSmokeSandboxSlot slot = new();
    private readonly HashSet<Guid> removedRetained = [];
    private SandboxInstance? humanSandbox;
    private SandboxConfig? humanSandboxConfig;
    private int humanExecuteDispatches;
    private static readonly DateTimeOffset retainedCUsed = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedAUsed = new(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedBUsed = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid retainedC = Guid.Parse("9a2b3c4d-1111-4222-8333-944455556666");
    private static readonly Guid retainedD = Guid.Parse("b3d4e5f6-2222-4333-9444-a55566667777");
    private static readonly Guid retainedE = Guid.Parse("c4d5e6f7-3333-4444-a555-b66677778888");
    public NativeSmokeSandboxServices(AgentSandboxSession session, Func<ISandboxAuthorizer> authorizer)
        : this(session, authorizer, NativeSmokeRuntime.Instance) { }
    internal NativeSmokeSandboxServices(
        AgentSandboxSession session, Func<ISandboxAuthorizer> authorizer, NativeSmokeRuntime runtime)
    {
        this.session = session;
        this.authorizer = authorizer;
        this.runtime = runtime;
        operations = new NativeSmokeSandboxOperationGate(authorizer, runtime);
        runtime.AgentSandboxChanged += RuntimeAgentSandboxChanged;
    }
    public event EventHandler? Changed;
    public bool IsEnabled => runtime.AgentSandbox.IsEnabled;
    public string Status => runtime.AgentSandbox.Status;
    public string ClientConfiguration => runtime.AgentSandbox.ClientConfiguration;
    public AgentMcpState State => runtime.AgentSandbox.State;
    public bool TryEnqueue(Action action) => dispatcher?.TryEnqueue(() => action()) == true;
    public async Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
    {
        _ = defaults();
        await runtime.EnableAgentMcpAsync(token);
        session.SetEnabled(true);
    }
    public async Task DisableAsync(CancellationToken token)
    {
        await runtime.DisableAgentMcpAsync(token);
        session.SetEnabled(false);
    }
    internal Task RunOperationConsentAsync(AgentSandboxConsent consent, CancellationToken token)
    {
        if (!ReferenceEquals(authorizer(), consent))
            throw new InvalidOperationException("NativeSmoke authorization is not bound to the consent service.");
        return new NativeSmokeAgentOperationConsentScenario(session, this, runtime).RunAsync(token);
    }
    public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sandbox = humanSandbox;
        return Task.FromResult(sandbox is null
            ? runtime.AgentSandbox.SandboxList
            : runtime.AgentSandbox.SandboxList.Add(sandbox));
    }
    // Cached fake activity: every seeded sandbox is idle; counts come from the fixed fake snapshot.
    public bool IsExecuting(Guid id) => false;
    internal int HumanExecuteDispatches => Volatile.Read(ref humanExecuteDispatches);
    public SandboxConfig? GetConfiguration(Guid id) =>
        runtime.AgentSandbox.Configurations is { } configurations &&
            configurations.TryGetValue(id, out var config) ? config : null;
    public SandboxNetworkStatus? GetNetworkStatus(Guid id) =>
        runtime.AgentSandbox.NetworkStatuses is { } statuses &&
            statuses.TryGetValue(id, out var status) ? status : null;
    public long? GetOutputBytesUsed(Guid id) =>
        runtime.AgentSandbox.OutputBytesUsed is { } usage &&
            usage.TryGetValue(id, out var bytes) ? bytes : null;
    public async Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!runtime.IsAgentOperationConsent || !NativeSmokeRuntime.IsAgentOperationCreateConfig(config))
            throw Refused();
        return await operations.RunAsync(
            SandboxOperation.Create, config, NativeSmokeRuntime.AgentOperationCreateId, [],
            () =>
            {
                if (slot.RejectCrossAdmission(NativeSmokeSandboxSlotOwner.Agent) ||
                    !slot.TryClaim(NativeSmokeSandboxSlotOwner.Agent))
                    throw new SandboxBusyException("The NativeSmoke sandbox slot is occupied.");
                return new SandboxInstance(
                    NativeSmokeRuntime.AgentOperationCreateId, new string('e', 64), SandboxState.Running,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(config.Limits.RuntimeTtlSeconds), null);
            },
            token);
    }
    public async Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (slot.RejectCrossAdmission(NativeSmokeSandboxSlotOwner.Agent))
            throw new SandboxBusyException("The NativeSmoke sandbox slot is occupied.");
        if (!runtime.IsAgentOperationConsent || id != NativeSmokeRuntime.AgentOperationExistingId ||
            !command.SequenceEqual(NativeSmokeRuntime.AgentOperationArgv, StringComparer.Ordinal))
            throw Refused();
        return await operations.RunAsync(
            SandboxOperation.Execute, NativeSmokeRuntime.AgentOperationConfig, id, command,
            () => new ExecResult(0, "native-smoke-execute", "", false), token);
    }
    public async Task KillAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (humanSandbox?.Id == id)
        {
            var target = humanSandbox;
            var config = humanSandboxConfig ??
                throw new InvalidOperationException("A created human sandbox requires a configuration.");
            var authorization = await authorizer().AuthorizeAsync(
                SandboxOperation.Kill, config, id, [], token) ??
                throw new SandboxConsentRequiredException("Consent was not granted.");
            await using var lease = authorization;
            if (!ReferenceEquals(humanSandbox, target))
                throw new SandboxNotFoundException(id);
            // As on a real PC with WSLc 3.1.0: the stop is signaled, but the session never reports that it ended, so the
            // registry keeps the sandbox as Stopping and nothing here proves it stopped.
            humanSandbox = target with { State = SandboxState.Stopping };
            return;
        }
        await runtime.StopAgentSandboxAsync(id, token);
    }
    public async Task DestroyAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (slot.RejectCrossAdmission(NativeSmokeSandboxSlotOwner.Agent))
            throw new SandboxBusyException("The NativeSmoke sandbox slot is occupied.");
        if (!runtime.IsAgentOperationConsent || id != NativeSmokeRuntime.AgentOperationExistingId)
            throw Refused();
        await operations.RunAsync(
            SandboxOperation.Destroy, NativeSmokeRuntime.AgentOperationConfig, id, [],
            () => slot.Release(NativeSmokeSandboxSlotOwner.Agent), token);
    }
    async Task<SandboxInstance> ISandboxUserOperations.CreateAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        token.ThrowIfCancellationRequested();
        if (!slot.TryClaim(NativeSmokeSandboxSlotOwner.Human))
            throw new SandboxBusyException("The NativeSmoke sandbox slot is occupied.");
        var id = Guid.NewGuid();
        try
        {
            await using var lease = approval.Consume(
                SandboxOperation.Create, approval.Config, id, [], token);
            humanSandboxConfig = approval.Config;
            humanSandbox = new SandboxInstance(id, new string('f', 64), SandboxState.Running,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddSeconds(approval.Config.Limits.RuntimeTtlSeconds), null);
            return humanSandbox;
        }
        catch
        {
            slot.Release(NativeSmokeSandboxSlotOwner.Human);
            humanSandbox = null;
            humanSandboxConfig = null;
            throw;
        }
    }
    async Task<ExecResult> ISandboxUserOperations.ExecuteAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        token.ThrowIfCancellationRequested();
        var sandbox = humanSandbox;
        if (sandbox is null || !slot.IsOwnedBy(NativeSmokeSandboxSlotOwner.Human) ||
            approval.Id != sandbox.Id)
            throw Refused();
        if (sandbox.State != SandboxState.Running)
            throw new SandboxBusyException("The NativeSmoke human sandbox is not running.");
        await using var lease = approval.Consume(
            SandboxOperation.Execute, approval.Config, approval.Id!.Value, approval.Argv, token);
        // A list that is not one of the fixed ones is refused before anything counts as a dispatch.
        var probeAnswer = runtime.HumanSandboxTrialScenario == NativeSmokeHumanSandboxTrialScenario.Probes
            ? ProbeResult(approval.Argv) : null;
        Interlocked.Increment(ref humanExecuteDispatches);
        if (runtime.HumanSandboxTrialScenario == NativeSmokeHumanSandboxTrialScenario.Timeout)
            throw new TimeoutException("The NativeSmoke human sandbox command timed out.");
        return probeAnswer ?? new ExecResult(0, "NAME=NativeSmoke\n", "", false);
    }
    // One fixed answer for each fixed command. The image of this fake has no shell and no df, so the command runs directly and the
    // engine answers as WSLc 3.1.0 does: an ordinary result, never a failure, with exit code 126 and its own message. A journey
    // sees how a program that the image does not have comes back.
    private static ExecResult ProbeResult(ImmutableArray<string> argv) => SandboxTrialProbes.Find(argv)?.Id switch
    {
        SandboxTrialProbeId.LinuxRelease => new(0, "NAME=NativeSmoke\n", "", false),
        SandboxTrialProbeId.KernelAndArchitecture =>
            new(0, "Linux native-smoke 6.6.0-smoke #1 SMP x86_64 GNU/Linux\n", "", false),
        SandboxTrialProbeId.CurrentUser => new(0, "uid=0(root) gid=0(root) groups=0(root)\n", "", false),
        SandboxTrialProbeId.DiskSpace => new(SandboxTrialProbes.ProgramCouldNotStartExitCode,
            "OCI runtime exec failed: exec failed: unable to start container process: " +
            "exec: \"df\": executable file not found in $PATH: unknown\r\n", "", false),
        SandboxTrialProbeId.TopLevelFolders => new(0, "total 8\ndrwxr-xr-x 2 root root 4096 etc\n", "", false),
        _ => throw Refused()
    };
    // Like the manager: PodWin lets go of a stopped sandbox of the human trial, once, and deletes nothing. A sandbox that runs is
    // refused. The slot is free afterwards.
    async Task ISandboxUserOperations.ReleaseAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        token.ThrowIfCancellationRequested();
        var sandbox = humanSandbox;
        if (sandbox is null || !slot.IsOwnedBy(NativeSmokeSandboxSlotOwner.Human) ||
            approval.Id != sandbox.Id)
            throw Refused();
        if (sandbox.State == SandboxState.Running)
            throw new SandboxBusyException("The NativeSmoke human sandbox still runs.");
        await using var lease = approval.Consume(
            SandboxOperation.Release, approval.Config, approval.Id!.Value, [], token);
        humanSandbox = null;
        humanSandboxConfig = null;
        slot.Release(NativeSmokeSandboxSlotOwner.Human);
    }
    async Task ISandboxUserOperations.DestroyAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        token.ThrowIfCancellationRequested();
        if (!slot.IsOwnedBy(NativeSmokeSandboxSlotOwner.Human) ||
            approval.Id != humanSandbox?.Id)
            throw Refused();
        await using var lease = approval.Consume(
            SandboxOperation.Destroy, approval.Config, approval.Id!.Value, [], token);
        humanSandbox = null;
        humanSandboxConfig = null;
        slot.Release(NativeSmokeSandboxSlotOwner.Human);
    }
    bool IRetainedSandboxStore.IsAvailable => true;
    ImmutableArray<RetainedSandboxStorageEntry> IRetainedSandboxStore.Read(Guid? sandboxId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!runtime.HasRetainedSandboxStorage) return [];
        lock (retainedGate)
        {
            var entries = RetainedEntries().Where(entry => !removedRetained.Contains(entry.SandboxId));
            return sandboxId is { } id ? entries.Where(entry => entry.SandboxId == id).ToImmutableArray() :
                entries.ToImmutableArray();
        }
    }
    IRetainedSandboxRemovalLock IRetainedSandboxStore.Acquire(RetainedSandboxStorageEntry confirmed)
    {
        lock (retainedGate)
        {
            if (!runtime.HasRetainedSandboxStorage ||
                confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageA &&
                    confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageB ||
                removedRetained.Contains(confirmed.SandboxId) ||
                RetainedEntries().All(entry => entry.SandboxId != confirmed.SandboxId))
                throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.Changed);
        }
        runtime.RecordRetainedSandboxMutation("acquire", confirmed.SandboxId);
        return new RetainedRemoval(this, confirmed.SandboxId);
    }
    public ValueTask DisposeAsync()
    {
        runtime.AgentSandboxChanged -= RuntimeAgentSandboxChanged;
        session.SetEnabled(false);
        return ValueTask.CompletedTask;
    }
    private void RuntimeAgentSandboxChanged() => Changed?.Invoke(this, EventArgs.Empty);
    private static SandboxConsentRequiredException Refused() => new("NativeSmoke refuses sandbox mutations.");

    private static ImmutableArray<RetainedSandboxStorageEntry> RetainedEntries() =>
    [
        RetainedEntry(retainedC, RetainedSandboxStorageState.Removable, retainedCUsed, 1073737728),
        RetainedEntry(NativeSmokeRuntime.RetainedSandboxStorageA, RetainedSandboxStorageState.Removable,
            retainedAUsed, 3221221376),
        RetainedPartial(),
        new(retainedD, RetainedSandboxStorageState.InUse, RetainedSandboxStorageIssue.None, [], null),
        new(retainedE, RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link, [], null)
    ];
    private static RetainedSandboxStorageEntry RetainedEntry(
        Guid id, RetainedSandboxStorageState state, DateTimeOffset lastUsed, long diskBytes) =>
        new(id, state, RetainedSandboxStorageIssue.None,
        [
            new(@"storage\storage.vhdx", false, 1, 10, diskBytes, lastUsed),
            new("storage", true, 1, 11, 0, lastUsed),
            new("owner-v2.json", false, 1, 12, 4096, lastUsed)
        ], null);
    private static RetainedSandboxStorageEntry RetainedPartial() =>
        new(NativeSmokeRuntime.RetainedSandboxStorageB, RetainedSandboxStorageState.PartiallyRemoved,
            RetainedSandboxStorageIssue.None,
            [
                new(@"storage\swap.vhdx", false, 1, 20, 524288, retainedBUsed),
                new("storage", true, 1, 21, 0, retainedBUsed),
                new("owner-v2.json", false, 1, 22, 4096, retainedBUsed)
            ], null);

    private sealed class RetainedRemoval(NativeSmokeSandboxServices owner, Guid id) : IRetainedSandboxRemovalLock
    {
        public RetainedSandboxRemovalResult DeleteAndVerify()
        {
            owner.runtime.RecordRetainedSandboxMutation("delete", id);
            if (id == NativeSmokeRuntime.RetainedSandboxStorageA)
            {
                lock (owner.retainedGate) owner.removedRetained.Add(id);
                return new(id, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None,
                    3221225472, 0, null);
            }
            return new(id, RetainedSandboxRemovalOutcome.Incomplete, RetainedSandboxRemovalRefusal.None,
                524288, 4096, unchecked((int)0x80070091));
        }
        public void Dispose() { }
    }
}

// Explicit fake used only by the PODWIN_UI_SMOKE composition. It proves UI wiring, never host
// qualification, and must never be derived from the host, the discovery result or a runtime read.
public sealed class NativeSmokeHumanSandboxTrialAvailability(EnvironmentCapabilitySummary summary)
    : IHumanSandboxTrialAvailability
{
    public static NativeSmokeHumanSandboxTrialAvailability FakeQualified { get; } = new(new(
        EnvironmentCapabilityAction.AgentSandboxCreation, EnvironmentCapabilityStatus.Supported,
        EnvironmentCapabilityReason.Reviewed));

    public static NativeSmokeHumanSandboxTrialAvailability FakeUnqualified { get; } = new(new(
        EnvironmentCapabilityAction.AgentSandboxCreation, EnvironmentCapabilityStatus.NotChecked,
        EnvironmentCapabilityReason.RuntimeNotObserved));

    public EnvironmentCapabilitySummary? Evaluate() => summary;
}
