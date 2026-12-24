namespace PodWin.Core;

public enum NetworkMutationBlockCode
{
    CapabilityUnavailable, UnknownTarget, AmbiguousTarget, BuiltIn, NotRemovable,
    Attached, AttachmentUnknown
}

public sealed record NetworkMutationBlock(NetworkMutationBlockCode Code, string Message);

public sealed record NetworkMutationInventoryItem(
    NetworkInspect Network, int? AttachedContainerCount);

public sealed record NetworkMutationInventory(
    RuntimeSession Session, IReadOnlyList<NetworkMutationInventoryItem> Items,
    IReadOnlyList<NetworkContainerFact>? Containers = null);

public enum NetworkMutationStatus { Succeeded, Failed, Unknown, NotAttempted }

public enum NetworkMutationPortStatus { Succeeded, Failed, Unknown }

public sealed record NetworkMutationExecutionResult(
    NetworkMutationStatus Status, bool WasCanceled, string Message);

public sealed class NetworkMutationConsent
{
    public NetworkMutationConsent(RuntimeSession session, string exactTarget)
    {
        ArgumentNullException.ThrowIfNull(session);
        NetworkMutationCommandBuilder.ValidateSession(session);
        NetworkMutationCommandBuilder.ValidateTarget(exactTarget);
        Session = session;
        Target = exactTarget;
    }

    public RuntimeSession Session { get; }
    public string Target { get; }
}

public interface INetworkMutationPort
{
    Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken);

    Task<NetworkMutationPortStatus> RemoveNetworkAsync(
        RuntimeSession session, string exactFullNetworkId, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);

    /// <summary>Runs one <c>network create</c> and reports what its output proves. Nothing runs twice.</summary>
    Task<ResourceCreatePortStatus> CreateNetworkAsync(
        RuntimeSession session, NetworkCreateRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);

    /// <summary>Runs one <c>network connect</c>. The command prints nothing, so only its exit code and an empty output prove success.</summary>
    Task<NetworkMutationPortStatus> ConnectNetworkAsync(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);

    /// <summary>Runs one <c>network disconnect</c>, judged like <see cref="ConnectNetworkAsync"/>.</summary>
    Task<NetworkMutationPortStatus> DisconnectNetworkAsync(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);
}

public sealed class NetworkMutationConsentRequiredException()
    : InvalidOperationException("Consent must name the exact session and network target.");

public sealed class NetworkMutationPlan
{
    internal NetworkMutationPlan(
        RuntimeSession session, string target, string? networkName, string? fullNetworkId,
        int? attachedContainerCount, IReadOnlyList<NetworkMutationBlock> blockedReasons)
    {
        Session = session;
        Target = target;
        NetworkName = networkName;
        FullNetworkId = fullNetworkId;
        AttachedContainerCount = attachedContainerCount;
        BlockedReasons = Array.AsReadOnly(blockedReasons.ToArray());
    }

    public RuntimeSession Session { get; }
    public string Target { get; }
    public string? NetworkName { get; }
    public string? FullNetworkId { get; }
    public int? AttachedContainerCount { get; }
    public IReadOnlyList<NetworkMutationBlock> BlockedReasons { get; }
    public bool IsExecutable => BlockedReasons.Count == 0 && FullNetworkId is not null;
}
