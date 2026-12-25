using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using System.Text;
using PodWin.Core.Contracts;

namespace PodWin.Core;

/// <summary>
/// Owns the App-held sandbox registry with retained, exact owner lifetimes and a real scheduled
/// TTL. One active sandbox is enforced; normal per-sandbox work is serialized; Kill is a separate
/// control lane that bypasses the work gate; disposal closes global admission first and releases in
/// order without faking success. Native outputs never imply Running or Destroyed without an
/// observation; agent input is not consent; network policy is enforced before workload dispatch.
/// List reads the cached registry only and never starts a VM. A person's trial can let go of its own
/// stopped sandbox (<see cref="ISandboxUserOperations.ReleaseAsync"/>), which frees the slot and deletes nothing.
/// </summary>
public sealed class WslcSandboxManager(
    ISandboxOwnerScopeFactory scopeFactory, SandboxRuntimeServices services, TimeProvider timeProvider,
    ISandboxFailureReporter? failureReporter = null)
    : ISandboxManager, ISandboxUserOperations, ISandboxActivitySource
{
    private const int maxCommandArguments = 128;
    private const int maxCommandUtf8Bytes = 32768;

    private readonly object registryLock = new();
    private readonly SemaphoreSlim globalGate = new(1, 1);
    private readonly SemaphoreSlim disposalGate = new(1, 1);
    private readonly CancellationTokenSource shutdown = new();
    private readonly Dictionary<Guid, SandboxRecord> registry = new();
    private readonly List<SandboxResources> pendingCleanup = [];
    private TaskCompletionSource? callsDrained;
    private int activeCalls;
    private bool globalAdmissionClosed;

    public event EventHandler? Changed;

    public bool IsExecuting(Guid id)
    {
        lock (registryLock)
            return registry.TryGetValue(id, out var record) && record.Execution is not null;
    }

    public SandboxConfig? GetConfiguration(Guid id)
    {
        lock (registryLock)
            return registry.TryGetValue(id, out var record) ? record.Config : null;
    }

    public long? GetOutputBytesUsed(Guid id)
    {
        lock (registryLock)
            return registry.TryGetValue(id, out var record) ? record.OutputBytesUsed : null;
    }

    public SandboxNetworkStatus? GetNetworkStatus(Guid id)
    {
        lock (registryLock)
            return registry.TryGetValue(id, out var record) ? record.NetworkStatus : null;
    }

    public async Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token)
        => await CreateCoreAsync(
            config,
            (operation, exactConfig, id, argv, admissionToken) => services.Authorizer.AuthorizeAsync(
                operation, exactConfig, id, argv, admissionToken),
            true,
            token).ConfigureAwait(false);

    async Task<SandboxInstance> ISandboxUserOperations.CreateAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return await CreateCoreAsync(
            approval.Config,
            (operation, exactConfig, id, argv, admissionToken) =>
                AdmitApprovedAsync(approval, operation, exactConfig, id, argv, admissionToken),
            false,
            token).ConfigureAwait(false);
    }

    private async Task<SandboxInstance> CreateCoreAsync(
        SandboxConfig config, SandboxAdmission admission, bool agentInitiated, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(config);
        EnterCall();
        var admittedAt = timeProvider.GetUtcNow();
        var expiresAt = admittedAt.AddSeconds(config.Limits.RuntimeTtlSeconds);
        using var ttl = new CancellationTokenSource(expiresAt - admittedAt, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token, ttl.Token);
        try
        {
            await globalGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
            try
            {
                lock (registryLock)
                {
                    ValidateCreate(expiresAt, cancellation.Token);
                    if (registry.Count != 0 || pendingCleanup.Count != 0)
                        throw new SandboxBusyException("An active sandbox or pending cleanup already exists.");
                }

                if (!services.NetworkEnforcer.CanEnforce(config.NetworkPolicy))
                    throw new SandboxCapabilityUnavailableException("The requested network policy cannot be enforced.");

                var id = Guid.NewGuid();
                var resources = new SandboxResources();
                SandboxRecord record;
                try
                {
                    var authorization = await admission(
                        SandboxOperation.Create, config, id, [], cancellation.Token).ConfigureAwait(false)
                        ?? throw new SandboxConsentRequiredException("Consent was not granted.");
                    resources.Authorizations.Add(authorization);
                    ValidateCreate(expiresAt, cancellation.Token);
                    resources.Network = await services.NetworkEnforcer.EnforceAsync(
                        config.NetworkPolicy, cancellation.Token).ConfigureAwait(false)
                        ?? throw new SandboxCapabilityUnavailableException("Network enforcement was not granted.");
                    ValidateCreate(expiresAt, cancellation.Token);

                    long? usage = null;
                    if (config.Limits.TokenBudget is { } budget)
                    {
                        usage = await services.TokenMeter.MeasureAsync(id, cancellation.Token).ConfigureAwait(false);
                        ValidateCreate(expiresAt, cancellation.Token);
                        ValidateUsage(usage, null, budget);
                    }

                    OwnedSessionService scope;
                    lock (registryLock)
                    {
                        ValidateCreate(expiresAt, cancellation.Token);
                        scope = resources.Scope = scopeFactory.CreateScope(id);
                    }
                    var request = new SessionCreationRequest(id.ToString("N"), config.CpuCount, config.MemorySizeInMB);
                    ValidateCreate(expiresAt, cancellation.Token);
                    var lifecycle = await scope.CreateAsync(request, request, cancellation.Token).ConfigureAwait(false);
                    ValidateCreate(expiresAt, cancellation.Token);
                    var lease = resources.Lease = await scope.AcquireSandboxOwnerLeaseAsync(
                        lifecycle.Target, cancellation.Token).ConfigureAwait(false);
                    Task<string> creation;
                    lock (registryLock)
                    {
                        ValidateCreate(expiresAt, cancellation.Token);
                        if (resources.Network is SandboxEgressLease egress)
                        {
                            if (lease.Owner is not ISandboxEgressOwner egressOwner)
                                throw new SandboxCapabilityUnavailableException(
                                    "Network destinations are not supported by this owner.");
                            creation = egressOwner.CreateContainerAsync(config, egress, cancellation.Token);
                        }
                        else
                        {
                            creation = lease.Owner.CreateContainerAsync(config, cancellation.Token);
                        }
                    }
                    var containerId = await creation.ConfigureAwait(false);
                    ValidateCreate(expiresAt, cancellation.Token);
                    var observed = await lifecycle.ObserveAsync(cancellation.Token).ConfigureAwait(false);
                    record = new SandboxRecord
                    {
                        Id = id, Config = config, ContainerId = containerId, State = MapState(observed),
                        CreatedAt = admittedAt, ExpiresAt = expiresAt, TokensUsed = usage, Resources = resources,
                        NetworkStatus = (resources.Network as SandboxEgressLease)?.Status,
                        HumanOwned = !agentInitiated,
                    };
                    if (resources.Network is SandboxEgressLease egressLease)
                    {
                        Action changed = () =>
                        {
                            lock (registryLock)
                            {
                                if (record.Disposed)
                                    return;
                                record.NetworkStatus = egressLease.Status;
                            }
                            PublishChanged();
                        };
                        resources.ObserveNetwork(changed);
                        record.NetworkStatus = egressLease.Status;
                    }
                    lock (registryLock)
                    {
                        ValidateCreate(expiresAt, cancellation.Token);
                        registry.Add(id, record);
                        record.LifetimeTask = WatchLifetimeAsync(record);
                    }
                }
                catch (Exception original)
                {
                    try { await resources.ReleaseAsync().ConfigureAwait(false); }
                    catch (Exception cleanupFailure)
                    {
                        lock (registryLock)
                            pendingCleanup.Add(resources);
                        var aggregate = new AggregateException(
                            "Sandbox creation and cleanup failed.", original, cleanupFailure);
                        ReportAgentCreateFailure(agentInitiated, aggregate);
                        throw aggregate;
                    }
                    ReportAgentCreateFailure(agentInitiated, original);
                    throw;
                }
                PublishChanged();
                lock (registryLock)
                    return ToInstance(record);
            }
            finally { globalGate.Release(); }
        }
        finally { ExitCall(); }
    }

    public async Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token)
        => await ExecuteCoreAsync(
            id,
            command,
            (operation, config, target, argv, admissionToken) => services.Authorizer.AuthorizeAsync(
                operation, config, target, argv, admissionToken),
            token).ConfigureAwait(false);

    async Task<ExecResult> ISandboxUserOperations.ExecuteAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Id is not { } id)
            throw new SandboxConsentRequiredException("The human sandbox approval does not target a sandbox.");
        return await ExecuteCoreAsync(
            id,
            approval.Argv,
            (operation, config, target, argv, admissionToken) =>
                AdmitApprovedAsync(approval, operation, config, target, argv, admissionToken),
            token).ConfigureAwait(false);
    }

    private async Task<ExecResult> ExecuteCoreAsync(
        Guid id, ImmutableArray<string> command, SandboxAdmission admission, CancellationToken token)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A nonempty sandbox identifier is required.", nameof(id));
        ValidateCommand(command);
        EnterCall();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        try
        {
            var record = GetRecord(id);
            await record.ExecGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
            try
            {
                RevalidateForDispatch(record, cancellation.Token);
                lock (registryLock)
                {
                    if (record.OutputBytesUsed >= record.Config.Limits.CumulativeOutputBudgetBytes)
                        throw new SandboxOutputBudgetExhaustedException(
                            record.Config.Limits.CumulativeOutputBudgetBytes, record.OutputBytesUsed);
                }
                if (record.Config.Limits.TokenBudget is { } budget)
                {
                    var usage = await services.TokenMeter.MeasureAsync(id, cancellation.Token).ConfigureAwait(false);
                    RevalidateForDispatch(record, cancellation.Token);
                    if (usage >= budget)
                    {
                        await StopAsync(record, cancellation.Token).ConfigureAwait(false);
                        throw new SandboxTokenBudgetException("The sandbox token budget is reached or exceeded.");
                    }
                    ValidateUsage(usage, record.TokensUsed, budget);
                    lock (registryLock)
                        record.TokensUsed = usage;
                }

                var authorization = await admission(
                    SandboxOperation.Execute, record.Config, id, command, cancellation.Token).ConfigureAwait(false)
                    ?? throw new SandboxConsentRequiredException("Consent was not granted.");
                try
                {
                    using var execution = new SandboxExecution(cancellation.Token);
                    Task<ExecResult> native;
                    var allowance = 0;
                    try
                    {
                        lock (registryLock)
                        {
                            RevalidateForDispatch(record, cancellation.Token);
                            var remaining = record.ExpiresAt - timeProvider.GetUtcNow();
                            if (remaining <= TimeSpan.Zero)
                                throw new SandboxTtlExpiredException("The sandbox runtime TTL has expired.");
                            var timeout = TimeSpan.FromSeconds(record.Config.Limits.CommandTimeoutSeconds);
                            execution.DeadlineAt = timeProvider.GetUtcNow() + (timeout < remaining ? timeout : remaining);
                            var limits = record.Config.Limits;
                            var left = limits.CumulativeOutputBudgetBytes - record.OutputBytesUsed;
                            if (left <= 0)
                                throw new SandboxOutputBudgetExhaustedException(
                                    limits.CumulativeOutputBudgetBytes, record.OutputBytesUsed);
                            allowance = (int)Math.Min(limits.OutputLimitBytes, left);
                            if (allowance != limits.OutputLimitBytes)
                                limits = new SandboxLimits(limits.RuntimeTtlSeconds, limits.CommandTimeoutSeconds,
                                    allowance, limits.TokenBudget, limits.CumulativeOutputBudgetBytes);
                            record.Execution = execution;
                            execution.DeadlineTask = CancelAtDeadlineAsync(
                                record, execution, timeout < remaining ? timeout : remaining);
                            // Reservation and dispatch share the stop lock. Kill can never miss an
                            // operation that is about to cross the retained owner's boundary.
                            native = record.Owner.ExecuteAsync(record.ContainerId, command, limits, execution.Cancellation.Token);
                        }
                        PublishChanged();
                        var result = await native.ConfigureAwait(false);
                        // Drain the actual owner before reporting cancellation; an uncooperative
                        // operation returning normally must not turn a deadline into success.
                        token.ThrowIfCancellationRequested();
                        cancellation.Token.ThrowIfCancellationRequested();
                        if (execution.DeadlineElapsed || timeProvider.GetUtcNow() >= execution.DeadlineAt)
                            throw new TimeoutException("Sandbox execution did not complete before its deadline.");
                        var enforced = EnforceOutputBudget(result, allowance);
                        var delivered = (long)Encoding.UTF8.GetByteCount(enforced.StandardOutput)
                            + Encoding.UTF8.GetByteCount(enforced.StandardError);
                        lock (registryLock)
                        {
                            var cap = record.Config.Limits.CumulativeOutputBudgetBytes;
                            record.OutputBytesUsed = Math.Min(cap, record.OutputBytesUsed + delivered);
                            return enforced with { OutputBudget = new ExecOutputBudget(cap, record.OutputBytesUsed) };
                        }
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested &&
                        !cancellation.IsCancellationRequested &&
                        (execution.DeadlineElapsed || timeProvider.GetUtcNow() >= execution.DeadlineAt))
                    {
                        throw new TimeoutException("Sandbox execution did not complete before its deadline.");
                    }
                    finally
                    {
                        await execution.DeadlineStop.CancelAsync().ConfigureAwait(false);
                        await execution.DeadlineTask.ConfigureAwait(false);
                        Task canceled;
                        lock (registryLock)
                        {
                            canceled = execution.CancellationTask ?? Task.CompletedTask;
                            if (ReferenceEquals(record.Execution, execution))
                                record.Execution = null;
                        }
                        await ReportCancellationFailureAsync(canceled).ConfigureAwait(false);
                        execution.Completed.TrySetResult();
                        PublishChanged();
                    }
                }
                finally { await ReleaseAuthorizationAsync(authorization).ConfigureAwait(false); }
            }
            finally { record.ExecGate.Release(); }
        }
        finally { ExitCall(); }
    }

    public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // List is the App-owned cached registry and observed state only; no VM-starting inventory.
        lock (registryLock)
            return Task.FromResult(registry.Values.Where(r => !r.Disposed).Select(ToInstance).ToImmutableArray());
    }

    public async Task KillAsync(Guid id, CancellationToken token)
    {
        EnterCall();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        try
        {
            var record = GetRecord(id);
            var authorization = await services.Authorizer.AuthorizeAsync(
                SandboxOperation.Kill, record.Config, id, [], cancellation.Token).ConfigureAwait(false)
                ?? throw new SandboxConsentRequiredException("Consent was not granted.");
            try { await StopAsync(record, cancellation.Token).ConfigureAwait(false); }
            finally { await ReleaseAuthorizationAsync(authorization).ConfigureAwait(false); }
        }
        finally { ExitCall(); }
    }

    public async Task DestroyAsync(Guid id, CancellationToken token)
        => await DestroyCoreAsync(
            id,
            (operation, config, target, argv, admissionToken) => services.Authorizer.AuthorizeAsync(
                operation, config, target, argv, admissionToken),
            token).ConfigureAwait(false);

    async Task ISandboxUserOperations.DestroyAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Id is not { } id)
            throw new SandboxConsentRequiredException("The human sandbox approval does not target a sandbox.");
        await DestroyCoreAsync(
            id,
            (operation, config, target, argv, admissionToken) =>
                AdmitApprovedAsync(approval, operation, config, target, argv, admissionToken),
            token).ConfigureAwait(false);
    }

    // Lets go of the stopped sandbox that a person's trial created: what DisposeAsync does for every record when PodWin closes,
    // for this one. The container is not deleted and nothing on the disk is touched. A sandbox that an agent made, that was not
    // stopped, that runs a command, or that is being deleted is refused. A failure leaves the record where it is, with its
    // admission closed, and a later release or DisposeAsync finishes it, as for a failed destroy: the slot is never reported free
    // while PodWin still holds the sandbox.
    async Task ISandboxUserOperations.ReleaseAsync(
        SandboxUserApproval approval, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Id is not { } id)
            throw new SandboxConsentRequiredException("The human sandbox approval does not target a sandbox.");
        EnterCall();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        try
        {
            var record = GetRecord(id);
            if (!await record.ExecGate.WaitAsync(0, cancellation.Token).ConfigureAwait(false))
                throw new SandboxBusyException("An operation is in progress; release is refused.");
            try
            {
                await record.ControlGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
                try
                {
                    lock (registryLock)
                    {
                        RevalidateRecord(record, cancellation.Token);
                        if (!record.HumanOwned || !record.StopSignaled || record.CleanupPending || record.NativeDeleteProven)
                            throw new SandboxBusyException(
                                "Only a stopped sandbox of a human trial that nothing uses can be released.");
                        approval.Consume(SandboxOperation.Release, record.Config, id, [], cancellation.Token);
                        record.AdmissionClosed = true;
                    }
                    // Stop the retained lifetime before releasing its owner; no callback can register new work after this drain.
                    // A watcher that waits for this gate stops with its token, so holding the gate here cannot deadlock the drain.
                    await CancelLifetimeAsync(record).ConfigureAwait(false);
                    await record.Resources.ReleaseAsync().ConfigureAwait(false);
                    lock (registryLock)
                    {
                        record.Disposed = true;
                        registry.Remove(id);
                    }
                }
                finally { record.ControlGate.Release(); }
                PublishChanged();
            }
            finally { record.ExecGate.Release(); }
        }
        finally { ExitCall(); }
    }

    private async Task DestroyCoreAsync(
        Guid id, SandboxAdmission admission, CancellationToken token)
    {
        EnterCall();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        try
        {
            var record = GetRecord(id);
            if (!await record.ExecGate.WaitAsync(0, cancellation.Token).ConfigureAwait(false))
                throw new SandboxBusyException("An operation is in progress; destroy is refused.");
            try
            {
                ISandboxAuthorizationLease? authorization = await admission(
                    SandboxOperation.Destroy, record.Config, id, [], cancellation.Token).ConfigureAwait(false)
                    ?? throw new SandboxConsentRequiredException("Consent was not granted.");
                try
                {
                    await record.ControlGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
                    try
                    {
                        Task? deletion = null;
                        lock (registryLock)
                        {
                            RevalidateRecord(record, cancellation.Token);
                            if (record.State == SandboxState.Unknown)
                                throw new SandboxBusyException("The sandbox identity is unproven; destroy is refused.");
                            record.Resources.Authorizations.Add(authorization);
                            authorization = null;
                            record.AdmissionClosed = true;
                            if (!record.NativeDeleteProven)
                                deletion = record.Owner.DestroyAsync(record.ContainerId, cancellation.Token);
                        }
                        if (deletion is not null)
                            await deletion.ConfigureAwait(false);
                        lock (registryLock)
                        {
                            record.NativeDeleteProven = true;
                            record.State = SandboxState.Destroyed;
                            record.CleanupPending = true;
                        }
                    }
                    finally { record.ControlGate.Release(); }
                    PublishChanged();
                    // Stop the retained lifetime before releasing its owner; no callback can
                    // register new work after this drain.
                    await CancelLifetimeAsync(record).ConfigureAwait(false);
                    await record.Resources.ReleaseAsync().ConfigureAwait(false);
                    lock (registryLock)
                    {
                        record.Disposed = true;
                        record.CleanupPending = false;
                        registry.Remove(id);
                    }
                    PublishChanged();
                }
                finally
                {
                    if (authorization is not null)
                        await ReleaseAuthorizationAsync(authorization).ConfigureAwait(false);
                }
            }
            finally { record.ExecGate.Release(); }
        }
        finally { ExitCall(); }
    }

    public async ValueTask DisposeAsync()
    {
        Task drain;
        SandboxRecord[] records;
        lock (registryLock)
        {
            globalAdmissionClosed = true;
            records = [.. registry.Values];
            foreach (var record in records)
            {
                record.AdmissionClosed = true;
                RequestCancellation(record.Execution);
            }
            drain = activeCalls == 0 ? Task.CompletedTask : callsDrained!.Task;
        }
        await disposalGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ReportCancellationFailureAsync(shutdown.CancelAsync()).ConfigureAwait(false);
            foreach (var record in records)
                await CancelLifetimeAsync(record).ConfigureAwait(false);
            await drain.ConfigureAwait(false);
            // Calls that were already awaiting consent/setup may have retained partial cleanup.
            foreach (var record in records)
                if (!record.Disposed)
                {
                    await record.Resources.ReleaseAsync().ConfigureAwait(false);
                    lock (registryLock)
                    {
                        record.Disposed = true;
                        registry.Remove(record.Id);
                    }
                }
            while (pendingCleanup.Count > 0)
            {
                await pendingCleanup[0].ReleaseAsync().ConfigureAwait(false);
                pendingCleanup.RemoveAt(0);
            }
        }
        finally { disposalGate.Release(); }
    }

    private SandboxRecord GetRecord(Guid id)
    {
        lock (registryLock)
        {
            RevalidateGlobal();
            if (!registry.TryGetValue(id, out var record))
                throw new SandboxNotFoundException(id);
            return record;
        }
    }

    // Revalidate the manager-level invariants after an await, before dispatch.
    private void RevalidateGlobal()
    {
        lock (registryLock)
            ObjectDisposedException.ThrowIf(globalAdmissionClosed, this);
    }

    private void ValidateCreate(DateTimeOffset expiresAt, CancellationToken token)
    {
        RevalidateGlobal();
        if (timeProvider.GetUtcNow() >= expiresAt)
            throw new SandboxTtlExpiredException("The sandbox runtime TTL has expired.");
        token.ThrowIfCancellationRequested();
    }

    private void RevalidateRecord(SandboxRecord record, CancellationToken token)
    {
        RevalidateGlobal();
        token.ThrowIfCancellationRequested();
        if (record.Disposed || !registry.TryGetValue(record.Id, out var current) || !ReferenceEquals(current, record))
            throw new SandboxNotFoundException(record.Id);
    }

    private void RevalidateForDispatch(SandboxRecord record, CancellationToken token)
    {
        lock (registryLock)
        {
            RevalidateRecord(record, token);
            if (record.AdmissionClosed || record.State != SandboxState.Running)
                throw new SandboxBusyException("The sandbox is not accepting commands in a confirmed running state.");
            if (timeProvider.GetUtcNow() >= record.ExpiresAt)
                throw new SandboxTtlExpiredException("The sandbox runtime TTL has expired.");
        }
    }

    private static void ValidateUsage(long? usage, long? previous, int budget)
    {
        if (usage is null || usage < 0 || usage < previous)
            throw new SandboxTokenBudgetException("Token usage is unavailable, negative, or regressing.");
        if (usage >= budget)
            throw new SandboxTokenBudgetException("The sandbox token budget is reached or exceeded.");
    }

    private void EnterCall()
    {
        lock (registryLock)
        {
            RevalidateGlobal();
            if (activeCalls++ == 0)
                callsDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void ExitCall()
    {
        lock (registryLock)
            if (--activeCalls == 0)
                callsDrained!.TrySetResult();
    }

    private async Task ReleaseAuthorizationAsync(ISandboxAuthorizationLease authorization)
    {
        var resources = new SandboxResources();
        resources.Authorizations.Add(authorization);
        try { await resources.ReleaseAsync().ConfigureAwait(false); }
        catch
        {
            lock (registryLock)
                pendingCleanup.Add(resources);
            throw;
        }
    }

    private static Task<ISandboxAuthorizationLease?> AdmitApprovedAsync(
        SandboxUserApproval approval, SandboxOperation operation, SandboxConfig config,
        Guid id, ImmutableArray<string> argv, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<ISandboxAuthorizationLease?>(
            approval.Consume(operation, config, id, argv, token));
    }

    // Validate the command before any authorization or native exec: nonempty Guid is checked by the
    // caller, argv is 1..128 with a nonblank executable, no null or NUL item, no unpaired surrogates,
    // and combined UTF-8 bytes within the limit. The exact argv is preserved; the runner may add
    // in-container lifecycle shells but never interpolates user values into shell code.
    private static void ValidateCommand(ImmutableArray<string> command)
    {
        if (command.IsDefaultOrEmpty || command.Length > maxCommandArguments)
            throw new ArgumentException($"A command requires 1 to {maxCommandArguments} arguments.");
        if (string.IsNullOrWhiteSpace(command[0]))
            throw new ArgumentException("The executable argument must not be blank.");
        var totalBytes = 0;
        foreach (var item in command)
        {
            if (item is null)
                throw new ArgumentException("Command arguments must not be null.");
            if (item.Contains('\0'))
                throw new ArgumentException("Command arguments must not contain NUL characters.");
            for (var i = 0; i < item.Length; i++)
            {
                var c = item[i];
                int bytes;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= item.Length || !char.IsLowSurrogate(item[i + 1]))
                        throw new ArgumentException("Command arguments contain an unpaired high surrogate.");
                    i++;
                    bytes = 4;
                }
                else if (char.IsLowSurrogate(c))
                {
                    throw new ArgumentException("Command arguments contain an unpaired low surrogate.");
                }
                else
                    bytes = c <= 0x7f ? 1 : c <= 0x7ff ? 2 : 3;
                if (bytes > maxCommandUtf8Bytes - totalBytes)
                    throw new ArgumentException($"Command arguments exceed the {maxCommandUtf8Bytes}-byte UTF-8 limit.");
                totalBytes += bytes;
            }
        }
    }

    // Enforce the output budget. Owner accounting is accepted only when it is consistent with the
    // returned text and the allowance; otherwise it is discarded and recomputed from the text with the
    // shared composer (stderr reserve, head/tail, marker), so forged counts never reach callers.
    private static ExecResult EnforceOutputBudget(ExecResult result, int allowanceBytes)
    {
        var outAcc = result.StandardOutputAccounting;
        var errAcc = result.StandardErrorAccounting;
        if (outAcc is not null && errAcc is not null
            && outAcc.DeliveredBytes == Encoding.UTF8.GetByteCount(result.StandardOutput)
            && errAcc.DeliveredBytes == Encoding.UTF8.GetByteCount(result.StandardError)
            && (long)outAcc.DeliveredBytes + errAcc.DeliveredBytes <= allowanceBytes
            && result.OutputTruncated == (outAcc.Truncated || errAcc.Truncated))
            return result;
        return SandboxOutputComposer.Compose(
            result.ExitCode, result.StandardOutput, result.StandardError, allowanceBytes);
    }

    private async Task WatchLifetimeAsync(SandboxRecord record)
    {
        // The task is retained under the registry lock before it can dispatch or be drained.
        await Task.Yield();
        try
        {
            var remaining = record.ExpiresAt - timeProvider.GetUtcNow();
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining, timeProvider, record.LifetimeStop.Token).ConfigureAwait(false);
            record.LifetimeStop.Token.ThrowIfCancellationRequested();
            await StopAsync(record, record.LifetimeStop.Token).ConfigureAwait(false);
            Task? execution;
            lock (registryLock)
                execution = record.Execution?.Completed.Task;
            if (execution is not null)
                await execution.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (record.LifetimeStop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (IsAdmissionClosed()) { }
        catch (Exception ex)
        {
            lock (registryLock)
                record.AdmissionClosed = true;
            Report(SandboxFailureOperation.Expiry, ex.HResult);
        }
    }

    private bool IsAdmissionClosed()
    {
        lock (registryLock)
            return globalAdmissionClosed;
    }

    private Task CancelLifetimeAsync(SandboxRecord record)
    {
        lock (registryLock)
            return record.LifetimeDrain ??= DrainLifetimeAsync(record);
    }

    private static async Task DrainLifetimeAsync(SandboxRecord record)
    {
        await record.LifetimeStop.CancelAsync().ConfigureAwait(false);
        await record.LifetimeTask.ConfigureAwait(false);
        record.LifetimeStop.Dispose();
    }

    private async Task StopAsync(SandboxRecord record, CancellationToken token)
    {
        await record.ControlGate.WaitAsync(token).ConfigureAwait(false);
        Exception? stopFailure = null;
        try
        {
            Task? signal = null;
            Task canceled;
            lock (registryLock)
            {
                RevalidateRecord(record, token);
                if (record.CleanupPending || record.NativeDeleteProven)
                    return;
                record.AdmissionClosed = true;
                if (record.State != SandboxState.Stopped)
                    record.State = SandboxState.Stopping;
                canceled = RequestCancellation(record.Execution);
                if (!record.StopSignaled)
                    signal = record.Owner.KillAsync(record.ContainerId, token);
            }
            // Signal before draining cancellation callbacks or an uncooperative execution.
            PublishChanged();
            if (signal is not null)
            {
                await signal.ConfigureAwait(false);
                lock (registryLock)
                    record.StopSignaled = true;
            }
            await ReportCancellationFailureAsync(canceled).ConfigureAwait(false);
            // The owner returns from a kill only after WSLc said that the container ended; without that proof it throws, and the
            // sandbox stays Stopping. The empty session around the container stays until the sandbox is released, and WSLc
            // reports no end for it, so the session is not asked.
            lock (registryLock)
                record.State = SandboxState.Stopped;
            PublishChanged();
        }
        catch (Exception exception)
        {
            stopFailure = exception;
        }
        Exception? networkFailure = null;
        try { await record.Resources.ReleaseNetworkAsync().ConfigureAwait(false); }
        catch (Exception exception) { networkFailure = exception; }
        finally { record.ControlGate.Release(); }
        ThrowCombined(stopFailure, networkFailure);
    }

    private static void ThrowCombined(Exception? primary, Exception? secondary)
    {
        if (primary is not null && secondary is not null)
            throw new AggregateException(primary, secondary);
        if (primary is not null)
            ExceptionDispatchInfo.Capture(primary).Throw();
        else if (secondary is not null)
            ExceptionDispatchInfo.Capture(secondary).Throw();
    }

    // Called only under registryLock, while the execution source is still retained.
    private static Task RequestCancellation(SandboxExecution? execution)
    {
        if (execution is null)
            return Task.CompletedTask;
        return execution.CancellationTask ??= execution.Cancellation.CancelAsync();
    }

    private async Task CancelAtDeadlineAsync(SandboxRecord record, SandboxExecution execution, TimeSpan deadline)
    {
        try
        {
            await Task.Delay(deadline, timeProvider, execution.DeadlineStop.Token).ConfigureAwait(false);
            var canceled = Task.CompletedTask;
            lock (registryLock)
            {
                if (ReferenceEquals(record.Execution, execution))
                {
                    execution.DeadlineElapsed = true;
                    canceled = RequestCancellation(execution);
                }
            }
            await ReportCancellationFailureAsync(canceled).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (execution.DeadlineStop.IsCancellationRequested) { }
    }

    private async Task ReportCancellationFailureAsync(Task cancellation)
    {
        try { await cancellation.ConfigureAwait(false); }
        catch (Exception ex) { Report(SandboxFailureOperation.Execution, ex.HResult); }
    }

    private static SandboxState MapState(SessionState observed) => observed switch
    {
        SessionState.Running => SandboxState.Running,
        SessionState.Stopped => SandboxState.Stopped,
        _ => SandboxState.Unknown,
    };

    private static SandboxInstance ToInstance(SandboxRecord record) =>
        new(record.Id, record.ContainerId, record.State, record.CreatedAt, record.ExpiresAt, record.TokensUsed);

    private void PublishChanged()
    {
        if (Changed is not { } changed)
            return;
        foreach (EventHandler observer in changed.GetInvocationList())
        {
            try { observer(this, EventArgs.Empty); }
            catch (Exception ex) { Report(SandboxFailureOperation.Notification, ex.HResult); }
        }
    }

    private void ReportAgentCreateFailure(bool agentInitiated, Exception failure)
    {
        if (!agentInitiated || failure is
            SandboxConsentRequiredException or
            SandboxCapabilityUnavailableException or
            SandboxNotFoundException or
            SandboxBusyException or
            SandboxTtlExpiredException or
            SandboxTokenBudgetException or
            SandboxOutputBudgetExhaustedException or
            TimeoutException or
            OperationCanceledException or
            // Covers all disposed-state failures, including the shutdown override.
            ObjectDisposedException)
            return;
        Report(SandboxFailureOperation.AgentCreate, failure.HResult, WslcSdkFailures.Classify(failure));
    }

    private void Report(SandboxFailureOperation operation, int errorCode, WslcSdkFailure cause = WslcSdkFailure.None)
    {
        try
        {
            if (failureReporter is null)
                System.Diagnostics.Trace.TraceError("Sandbox{0} HResult={1}", operation, errorCode);
            else if (operation == SandboxFailureOperation.AgentCreate)
                failureReporter.ReportAgentCreate(errorCode, cause);
            else
                failureReporter.Report(operation, errorCode);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("SandboxDiagnosticFailure HResult={0}", ex.HResult);
        }
    }

    private sealed class SandboxRecord
    {
        public Guid Id { get; init; }
        public SandboxConfig Config { get; init; } = default!;
        public string ContainerId { get; init; } = "";
        public SandboxState State { get; set; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset ExpiresAt { get; init; }
        public long? TokensUsed { get; set; }
        public SandboxNetworkStatus? NetworkStatus { get; set; }
        // Cumulative delivered output bytes; a count only, guarded by registryLock.
        public long OutputBytesUsed { get; set; }
        public required SandboxResources Resources { get; init; }
        public ISandboxSessionOwner Owner => Resources.Lease?.Owner
            ?? throw new ObjectDisposedException(nameof(OwnedSandboxOwnerLease));
        public SemaphoreSlim ExecGate { get; } = new(1, 1);
        public SemaphoreSlim ControlGate { get; } = new(1, 1);
        public SandboxExecution? Execution { get; set; }
        public bool AdmissionClosed { get; set; }
        public bool Disposed { get; set; }
        public bool CleanupPending { get; set; }
        public bool NativeDeleteProven { get; set; }
        public bool StopSignaled { get; set; }
        // A person's trial created this sandbox, so a person can let go of it after it stopped. An agent's sandbox never is.
        public bool HumanOwned { get; init; }
        public CancellationTokenSource LifetimeStop { get; } = new();
        public Task LifetimeTask { get; set; } = Task.CompletedTask;
        public Task? LifetimeDrain { get; set; }
    }

    private delegate Task<ISandboxAuthorizationLease?> SandboxAdmission(
        SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv,
        CancellationToken token);

    private sealed class SandboxExecution(CancellationToken token) : IDisposable
    {
        // A fired timer stays expired even if Windows adjusts the wall clock.
        public volatile bool DeadlineElapsed;
        public DateTimeOffset DeadlineAt { get; set; }
        public CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(token);
        public CancellationTokenSource DeadlineStop { get; } = new();
        public Task DeadlineTask { get; set; } = Task.CompletedTask;
        public Task? CancellationTask { get; set; }
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Dispose()
        {
            Cancellation.Dispose();
            DeadlineStop.Dispose();
        }
    }

    private sealed class SandboxResources
    {
        private readonly object networkLock = new();
        public OwnedSandboxOwnerLease? Lease { get; set; }
        public OwnedSessionService? Scope { get; set; }
        public ISandboxNetworkEnforcementLease? Network { get; set; }
        public Action? NetworkChanged { get; set; }
        public List<ISandboxAuthorizationLease> Authorizations { get; } = [];
        private Task? networkReleaseTask;

        public void ObserveNetwork(Action changed)
        {
            if (Network is not SandboxEgressLease egress)
                return;
            NetworkChanged = changed;
            egress.Changed += changed;
        }

        public Task ReleaseNetworkAsync()
        {
            lock (networkLock)
            {
                if (networkReleaseTask is not null)
                    return networkReleaseTask;
                if (Network is not { } network)
                    return Task.CompletedTask;
                var completion = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                networkReleaseTask = completion.Task;
                _ = ReleaseNetworkCoreAsync(network, completion);
                return completion.Task;
            }
        }

        private async Task ReleaseNetworkCoreAsync(
            ISandboxNetworkEnforcementLease network,
            TaskCompletionSource completion)
        {
            try
            {
                await network.DisposeAsync().ConfigureAwait(false);
                lock (networkLock)
                {
                    if (network is SandboxEgressLease egress && NetworkChanged is { } changed)
                    {
                        egress.Changed -= changed;
                        NetworkChanged = null;
                    }
                    if (ReferenceEquals(Network, network))
                        Network = null;
                }
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
            finally
            {
                lock (networkLock)
                    networkReleaseTask = null;
            }
        }

        public async Task ReleaseAsync()
        {
            Exception? resourceFailure = null;
            try
            {
                if (Lease is not null)
                {
                    await Lease.DisposeAsync().ConfigureAwait(false);
                    Lease = null;
                }
                if (Scope is not null)
                {
                    await Scope.DisposeAsync().ConfigureAwait(false);
                    Scope = null;
                }
            }
            catch (Exception exception)
            {
                resourceFailure = exception;
            }
            Exception? networkFailure = null;
            try { await ReleaseNetworkAsync().ConfigureAwait(false); }
            catch (Exception exception) { networkFailure = exception; }
            ThrowCombined(resourceFailure, networkFailure);
            while (Authorizations.Count > 0)
            {
                await Authorizations[0].DisposeAsync().ConfigureAwait(false);
                Authorizations.RemoveAt(0);
            }
        }
    }
}
