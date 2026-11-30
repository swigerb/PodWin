using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.App.AgentSandboxes;

// Deny-all is enforced by the owner creating the container with networking
// disabled (NativeSandboxOwner refuses non-empty allowlists and always requests
// a network-disabled container); this lease only admits that policy.
internal sealed class NetworkPolicyEnforcer : ISandboxNetworkEnforcer
{
    public bool CanEnforce(NetworkPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.AllowedHosts.IsEmpty;
    }

    public Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(policy);
        token.ThrowIfCancellationRequested();
        if (policy.AllowedHosts.IsEmpty)
            return Task.FromResult<ISandboxNetworkEnforcementLease?>(new DenyAllLease());
        throw new SandboxCapabilityUnavailableException("Network allowlisting beyond deny-all is not available in the pinned SDK.");
    }

    private sealed class DenyAllLease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
