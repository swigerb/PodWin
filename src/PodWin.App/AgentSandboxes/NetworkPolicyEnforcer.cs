using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.App.AgentSandboxes;

internal sealed class NetworkPolicyEnforcer : ISandboxNetworkEnforcer
{
    private readonly Func<bool> isAvailable;
    private readonly Func<NetworkPolicy, ISandboxNetworkEnforcementLease> acquireLease;

    public NetworkPolicyEnforcer()
        : this(static () => false)
    {
    }

    public NetworkPolicyEnforcer(
        Func<bool> isAvailable,
        Func<NetworkPolicy, ISandboxNetworkEnforcementLease>? acquireLease = null)
    {
        ArgumentNullException.ThrowIfNull(isAvailable);
        this.isAvailable = isAvailable;
        this.acquireLease = acquireLease ?? MissingLeaseFactory;
    }

    public bool CanEnforce(NetworkPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.AllowedHosts.IsEmpty || isAvailable();
    }

    public Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(policy);
        token.ThrowIfCancellationRequested();
        if (policy.AllowedHosts.IsEmpty)
            return Task.FromResult<ISandboxNetworkEnforcementLease?>(new DenyAllLease());
        if (!isAvailable())
            throw new SandboxCapabilityUnavailableException(
                "Network allowlisting beyond deny-all is not available in the pinned SDK.");
        return Task.FromResult<ISandboxNetworkEnforcementLease?>(acquireLease(policy));
    }

    private static ISandboxNetworkEnforcementLease MissingLeaseFactory(NetworkPolicy policy) =>
        throw new InvalidOperationException(
            "A network lease factory is required when allowlisting is available.");

    private sealed class DenyAllLease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
