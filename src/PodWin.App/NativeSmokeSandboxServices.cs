using System.Collections.Immutable;
using Microsoft.UI.Dispatching;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.App;

// Test-only registry and consent fake. No SDK, listener, or native owner backs the synthetic state.
public sealed class NativeSmokeSandboxServices : ISandboxManager, ISandboxActivitySource, IAgentMcpController,
    IAgentSandboxDispatcher, IRetainedSandboxStore, ISandboxUserOperations, ISessionStorageMeter,
    IDiskCompactionSource, IVirtualDiskCompactor
{
    private readonly DispatcherQueue? dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly NativeSmokeRuntime runtime;
    private readonly AgentSandboxSession session;
    private readonly Func<ISandboxAuthorizer> authorizer;
    private readonly NativeSmokeSandboxOperationGate operations;
    private readonly Lock retainedGate = new();
    private readonly NativeSmokeSandboxSlot slot = new();
    private readonly HashSet<Guid> removedRetained = [];
    private bool moreRetained;
    private SandboxInstance? humanSandbox;
    private SandboxConfig? humanSandboxConfig;
    private int humanExecuteDispatches;
    private static readonly DateTimeOffset retainedCUsed = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedAUsed = new(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedBUsed = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedSessionUsed = new(2026, 11, 24, 8, 15, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedFUsed = new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedGUsed = new(2026, 11, 19, 14, 45, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset retainedHUsed = new(2026, 11, 17, 8, 20, 0, TimeSpan.Zero);
    private const int storageMeasurementThatWaits = 3;
    private const long compactionFreedBytes = 1610612736;
    private long sessionDiskBytes = 5368709120;
    // The listing scenario: the disk of the PodWin session of one PC that has been in use for a while, 2.4 GB.
    private const long listingSessionDiskBytes = 2576980378;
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
            // G is never acquired: it changes after its review, which is the case that a removal must refuse alone.
            if (!runtime.HasRetainedSandboxStorage ||
                confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageA &&
                    confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageB &&
                    confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageF &&
                    confirmed.SandboxId != NativeSmokeRuntime.RetainedSandboxStorageH ||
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
    // The default fake holds no session folder. The storage scenario holds a disk of 5 GB that may grow to 1 TB.
    // Its third measurement (the first Measure again, after one visit in each theme) waits until it is canceled, so that
    // the harness can see the buttons while a measurement runs and cancel it. A compaction that frees space makes the
    // next measurement smaller, as it would on disk.
    StorageItem ISessionStorageMeter.MeasureSession(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (runtime.IsListing)
            return new(StorageItemKind.Session, null, StorageItemState.Measured, RetainedSandboxStorageIssue.None,
                listingSessionDiskBytes, 1099511627776, DateTimeOffset.UtcNow.AddHours(-1), null);
        if (runtime.RecordStorageMeasure() == storageMeasurementThatWaits)
        {
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
            token.ThrowIfCancellationRequested();
        }
        long bytes;
        lock (retainedGate) bytes = sessionDiskBytes;
        return runtime.IsStorageInsights
            ? new(StorageItemKind.Session, null, StorageItemState.Measured, RetainedSandboxStorageIssue.None,
                bytes, 1099511627776, retainedSessionUsed, null)
            : StorageItem.Failed(StorageItemKind.Session, null, StorageItemState.NotPresent);
    }

    // The fake disks of the storage scenario. Nothing here opens a file or a virtual disk: the session's disk is the 5 GB
    // that the fake meter reports, and a sandbox's disk is the one that its fake entry lists.
    DiskCompactionDiskLookup IDiskCompactionSource.FindSessionDisk(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!runtime.IsStorageInsights)
            return new(DiskCompactionRefusal.NotFound, null, null);
        long bytes;
        lock (retainedGate) bytes = sessionDiskBytes;
        return new(DiskCompactionRefusal.None, new(DiskCompactionTarget.ForSession,
            @"NativeSmoke:\Sessions\PodWin\storage\storage.vhdx", 1, 100, bytes, retainedSessionUsed, "PodWin"), null);
    }

    string? IDiskCompactionSource.SandboxDiskPath(Guid sandboxId) => runtime.IsStorageInsights
        ? $@"NativeSmoke:\Sandboxes\{sandboxId:N}\storage\storage.vhdx"
        : null;

    // The first compaction starts, reports 10 and 35 percent and waits until it is canceled, as a long compaction would. The
    // second one gives back 1.5 GB of the session's disk. The third finds nothing to give back. The fourth finds that
    // another program has the disk open. Every call is traced.
    Task<VirtualDiskCompactionResult> IVirtualDiskCompactor.CompactAsync(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token) =>
        Task.Run<VirtualDiskCompactionResult>(() =>
        {
            var number = runtime.RecordDiskCompaction(disk.Target);
            var before = disk.AllocatedBytes;
            percent?.Report(number == 2 ? 20 : 10);
            Thread.Sleep(150);
            switch (number)
            {
                case 1:
                    percent?.Report(35);
                    token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                    return token.IsCancellationRequested
                        ? new(VirtualDiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, before, before, null)
                        : new(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, before, before,
                            unchecked((int)0x800705B4));
                case 2:
                    percent?.Report(60);
                    Thread.Sleep(150);
                    percent?.Report(100);
                    lock (retainedGate) sessionDiskBytes = before - compactionFreedBytes;
                    return new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, before,
                        before - compactionFreedBytes, null);
                case 3:
                    percent?.Report(100);
                    return new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, before, before, null);
                default:
                    return new(VirtualDiskCompactionOutcome.Refused, DiskCompactionRefusal.InUse, before, before, null);
            }
        }, CancellationToken.None);
    private void RuntimeAgentSandboxChanged() => Changed?.Invoke(this, EventArgs.Empty);
    private static SandboxConsentRequiredException Refused() => new("NativeSmoke refuses sandbox mutations.");

    // Called with retainedGate held. The second set is listed after the partial removal of B, so that the first journey of
    // the scenario keeps its five cards and its exact trace.
    private ImmutableArray<RetainedSandboxStorageEntry> RetainedEntries()
    {
        if (runtime.IsListing)
            return ListingRetainedEntries();
        ImmutableArray<RetainedSandboxStorageEntry> first =
        [
            RetainedEntry(retainedC, RetainedSandboxStorageState.Removable, retainedCUsed, 1073737728),
            RetainedEntry(NativeSmokeRuntime.RetainedSandboxStorageA, RetainedSandboxStorageState.Removable,
                retainedAUsed, 3221221376),
            RetainedPartial(),
            new(retainedD, RetainedSandboxStorageState.InUse, RetainedSandboxStorageIssue.None, [], null),
            new(retainedE, RetainedSandboxStorageState.Unverifiable, RetainedSandboxStorageIssue.Link, [], null)
        ];
        return moreRetained
            ?
            [
                .. first,
                RetainedEntry(NativeSmokeRuntime.RetainedSandboxStorageF, RetainedSandboxStorageState.Removable,
                    retainedFUsed, 2093056),
                RetainedEntry(NativeSmokeRuntime.RetainedSandboxStorageG, RetainedSandboxStorageState.Removable,
                    retainedGUsed, 1044480),
                RetainedEntry(NativeSmokeRuntime.RetainedSandboxStorageH, RetainedSandboxStorageState.Removable,
                    retainedHUsed, 3141632)
            ]
            : first;
    }
    private static RetainedSandboxStorageEntry RetainedEntry(
        Guid id, RetainedSandboxStorageState state, DateTimeOffset lastUsed, long diskBytes) =>
        new(id, state, RetainedSandboxStorageIssue.None,
        [
            new(@"storage\storage.vhdx", false, 1, 10, diskBytes, lastUsed),
            new("storage", true, 1, 11, 0, lastUsed),
            new("owner-v2.json", false, 1, 12, 4096, lastUsed)
        ], null);
    // The listing scenario: three sandboxes whose data an earlier launch left behind. None is in use, and none is damaged, so
    // each can be removed after a review.
    private static ImmutableArray<RetainedSandboxStorageEntry> ListingRetainedEntries()
    {
        var now = DateTimeOffset.UtcNow;
        return
        [
            RetainedEntry(Guid.Parse("3d8f6a21-9c47-4e5b-a1d0-7b92e4c58f16"),
                RetainedSandboxStorageState.Removable, now.AddDays(-2), 1181116006),
            RetainedEntry(Guid.Parse("c5a7e903-2b18-4d6f-8e34-1f60d9b7a452"),
                RetainedSandboxStorageState.Removable, now.AddDays(-5), 327155712),
            RetainedEntry(Guid.Parse("8e12b4f7-6a39-4c05-b7d8-2d94c1e0a63b"),
                RetainedSandboxStorageState.Removable, now.AddDays(-9), 88080384)
        ];
    }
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
            if (id == NativeSmokeRuntime.RetainedSandboxStorageF || id == NativeSmokeRuntime.RetainedSandboxStorageH)
            {
                lock (owner.retainedGate) owner.removedRetained.Add(id);
                return new(id, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None,
                    id == NativeSmokeRuntime.RetainedSandboxStorageF ? 2097152 : 3145728, 0, null);
            }
            // B stays partly removed however often it is tried. Its first try lists the second set.
            lock (owner.retainedGate) owner.moreRetained = true;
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
