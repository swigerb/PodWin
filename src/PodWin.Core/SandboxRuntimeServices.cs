using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

// Cached activity only; querying this seam must never read native inventory.
public interface ISandboxActivitySource
{
    bool IsExecuting(Guid id);
    SandboxConfig? GetConfiguration(Guid id);
    long? GetOutputBytesUsed(Guid id) => null;
    SandboxNetworkStatus? GetNetworkStatus(Guid id) => null;
}

// The exact sandbox operation an authorization lease is bound to. Release is a person's own action on the sandbox of a trial:
// PodWin lets go of a stopped sandbox, as closing PodWin does. It deletes nothing, and no agent can ask for it.
public enum SandboxOperation { Create, Execute, Kill, Destroy, Reclaim, Release }

// A retained authorization lease for one exact sandbox operation. The lease is
// held through the operation's completion; disposing it releases the consent.
public interface ISandboxAuthorizationLease : IAsyncDisposable { }

// The authorization seam. Acquires a lease for the exact operation, immutable
// config, ID, and argv. Production defaults refuse until the Task 4 UI supplies
// fresh, specific consent; an agent request is not consent.
public interface ISandboxAuthorizer
{
    Task<ISandboxAuthorizationLease?> AuthorizeAsync(
        SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv, CancellationToken token);
}

// A retained network enforcement lease. The enforcement is applied before any
// workload dispatch and held until the sandbox is released.
public interface ISandboxNetworkEnforcementLease : IAsyncDisposable
{
}

// The network enforcement seam. Returns a retained enforcement lease for the
// exact policy. The pinned SDK cannot qualify allowlisting, so the production
// default refuses explicitly rather than faking success.
public interface ISandboxNetworkEnforcer
{
    // Side-effect-free capability query checked before consent so users are never
    // prompted for a policy that can never be enforced. It never grants or allocates.
    bool CanEnforce(NetworkPolicy policy) => true;

    Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token);
}

public interface ISandboxEgressOwner
{
    Task<string> CreateContainerAsync(
        SandboxConfig config,
        SandboxEgressLease egress,
        CancellationToken token);

    Task AttachEgressAsync(
        string exactContainerId,
        SandboxEgressLease egress,
        CancellationToken token);
}

public interface ISandboxEgressControl
{
    Task<DestinationRequestResult> RequestDestinationAsync(
        Guid id,
        string entry,
        string? reason,
        CancellationToken token);
}

public sealed record DestinationRequestResult(
    Guid SandboxId,
    string Entry,
    bool AlreadyAllowed,
    SandboxNetworkStatus Network);

public enum DestinationConsentResult
{
    Allowed,
    Declined,
    Unavailable
}

public interface ISandboxDestinationAuthorizer
{
    Task<ISandboxAuthorizationLease?> AuthorizeDestinationAsync(
        SandboxConfig config,
        Guid id,
        string entry,
        string? reason,
        SandboxNetworkStatus current,
        CancellationToken token);
}

public sealed class RefusingSandboxDestinationAuthorizer : ISandboxDestinationAuthorizer
{
    public Task<ISandboxAuthorizationLease?> AuthorizeDestinationAsync(
        SandboxConfig config,
        Guid id,
        string entry,
        string? reason,
        SandboxNetworkStatus current,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        throw new SandboxConsentRequiredException(
            "Fresh, specific consent for the destination request is required.");
    }
}

// The trusted token meter seam. Returns observed usage; null means usage is
// unavailable, never zero. The production default is absent (returns null).
public interface ISandboxTokenMeter
{
    Task<long?> MeasureAsync(Guid id, CancellationToken token);
}

public enum SandboxFailureOperation { Notification, Expiry, Execution, AgentCreate }

// Diagnostics accept only a fixed operation and numeric code, never runtime payloads.
public interface ISandboxFailureReporter
{
    void Report(SandboxFailureOperation operation, int errorCode);

    /// <summary>
    /// An agent's create failed. <paramref name="cause"/> names a cause the user can fix, or is None. A reporter
    /// that does not tell the user anything more than the code can keep this default.
    /// </summary>
    void ReportAgentCreate(int errorCode, WslcSdkFailure cause) =>
        Report(SandboxFailureOperation.AgentCreate, errorCode);
}

// The reclaimer seam. Returns a typed outcome with nullable observed bytes.
// The production default returns CapabilityUnavailable until exclusive, verified
// owned-disk compaction safety is qualified.
public interface ISandboxReclaimer
{
    Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token);
}

// Immutable reclamation outcome. Failure codes are fixed; a success never
// invents reclaimed bytes (BytesReclaimed is null unless observed).
public sealed record ReclamationOutcome(bool Succeeded, long? BytesReclaimed, string? FailureCode)
{
    public const string CapabilityUnavailable = "CapabilityUnavailable";
    public const string ConsentRequired = "ConsentRequired";
    public const string Busy = "Busy";
    public const string UnknownOwnership = "UnknownOwnership";
    public const string Failed = "Failed";
}

// Bundles the four fakeable Core seams. Construction performs no native
// registration or start; the production defaults refuse explicitly.
public sealed class SandboxRuntimeServices(
    ISandboxAuthorizer authorizer,
    ISandboxNetworkEnforcer networkEnforcer,
    ISandboxTokenMeter tokenMeter,
    ISandboxReclaimer reclaimer,
    ISandboxDestinationAuthorizer? destinationAuthorizer = null)
{
    public ISandboxAuthorizer Authorizer { get; } = authorizer;
    public ISandboxNetworkEnforcer NetworkEnforcer { get; } = networkEnforcer;
    public ISandboxTokenMeter TokenMeter { get; } = tokenMeter;
    public ISandboxReclaimer Reclaimer { get; } = reclaimer;
    public ISandboxDestinationAuthorizer DestinationAuthorizer { get; } = destinationAuthorizer ??
        new RefusingSandboxDestinationAuthorizer();
}

// Thrown when a sandbox operation is refused because fresh, specific consent is
// not available. This is an explicit refusal, not a capability or I/O failure.
public sealed class SandboxConsentRequiredException(string message) : InvalidOperationException(message);

public sealed class SandboxDestinationDeclinedException() : InvalidOperationException("The destination was not allowed.");
public sealed class SandboxDestinationRequestLimitedException(TimeSpan? retryAfter) : InvalidOperationException(
    "Destination requests are limited for this sandbox.") { public TimeSpan? RetryAfter { get; }=retryAfter; }
public sealed class SandboxEgressUnavailableException(SandboxEgressFailure failure) : IOException(
    "The sandbox network relay is unavailable.") { public SandboxEgressFailure Failure { get; }=failure; }

// Thrown when a required sandbox capability is unavailable in the pinned SDK.
// This is an explicit refusal, never a fake success.
public sealed class SandboxCapabilityUnavailableException(string message) : NotSupportedException(message)
{
    // Set only by a producer that raises strictly before storage.CreateNew.
    public bool IsPreStorageRefusal { get; init; }
    public IReadOnlyList<string> UnavailableReasons { get; init; } = [];
}

// Thrown when a sandbox's runtime TTL has expired. The sandbox is stopped; the
// operation is refused because the retained lifetime has ended.
public sealed class SandboxTtlExpiredException(string message) : InvalidOperationException(message);

// Thrown when a sandbox's token budget is exceeded or cannot be measured.
public sealed class SandboxTokenBudgetException(string message) : InvalidOperationException(message);

// Thrown before consent and dispatch when a sandbox's cumulative output budget is used up.
// The sandbox keeps running; only further commands are refused.
public sealed class SandboxOutputBudgetExhaustedException(long limitBytes, long usedBytes)
    : InvalidOperationException("The sandbox output budget is exhausted.")
{
    public long LimitBytes { get; } = limitBytes;
    public long UsedBytes { get; } = usedBytes;
    public long RemainingBytes => LimitBytes - UsedBytes;
}

// Thrown when a sandbox operation is refused because an uncoordinated operation
// is in progress or the sandbox identity is unproven.
public sealed class SandboxBusyException(string message) : InvalidOperationException(message);

// Thrown when a sandbox is not present in the App-owned registry.
public sealed class SandboxNotFoundException(Guid id) : KeyNotFoundException(
    $"Sandbox {id} is not present in the App-owned registry.");

// Creates a scoped OwnedSessionService for one agent-owned sandbox under the
// separate channel sandbox root. The App implements this with the existing private
// storage and SDK owner factory; Core never touches the disk path.
public interface ISandboxOwnerScopeFactory
{
    OwnedSessionService CreateScope(Guid sandboxId);
}

// Production default authorizer: refuses every operation until the Task 4 UI
// supplies fresh, specific consent. No native registration or start occurs.
public sealed class RefusingSandboxAuthorizer : ISandboxAuthorizer
{
    public Task<ISandboxAuthorizationLease?> AuthorizeAsync(
        SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        throw new SandboxConsentRequiredException(
            $"Fresh, specific consent for the {operation} operation is required before any sandbox work.");
    }
}

// Production default network enforcer: the SDK alone cannot qualify
// network allowlisting, so enforcement is refused explicitly before native work.
public sealed class RefusingSandboxNetworkEnforcer : ISandboxNetworkEnforcer
{
    public Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        throw new SandboxCapabilityUnavailableException(
            "Network allowlisting is not qualified by the pinned SDK; sandbox networking cannot be enforced.");
    }
}

// Production default token meter: absent. Returns null (usage unavailable),
// which the manager treats as unknown, never zero.
public sealed class AbsentSandboxTokenMeter : ISandboxTokenMeter
{
    public Task<long?> MeasureAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<long?>(null);
    }
}

// Production default reclaimer: compaction and owned-file deletion cannot be
// proven safe, so it returns an explicit CapabilityUnavailable, never fake bytes.
public sealed class RefusingSandboxReclaimer : ISandboxReclaimer
{
    public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new ReclamationOutcome(false, null, ReclamationOutcome.CapabilityUnavailable));
    }
}
