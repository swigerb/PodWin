using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PodWin.Core.Contracts;

namespace PodWin.Core;

/// <summary>
/// The hosts that an agent asked for in a create request, kept beside the exact <see cref="SandboxConfig"/> that was
/// built from the request. The config holds only the hosts that the person allowed. The approval dialog needs the
/// requested hosts as well, so that it can show each one that is not allowed instead of hiding it.
/// The entry is weak, keyed by the config object, and is written only by the MCP tools after the request was validated.
/// </summary>
public static class SandboxRequestedDestinations
{
    private static readonly ConditionalWeakTable<SandboxConfig, RequestedHosts> requested = new();

    public static void Record(SandboxConfig config, ImmutableArray<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(config);
        requested.AddOrUpdate(config, new RequestedHosts(hosts.IsDefault ? [] : hosts));
    }

    /// <summary>
    /// What the request named. A config that was not built from an agent request asked for exactly the hosts that it has.
    /// </summary>
    public static ImmutableArray<string> For(SandboxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return requested.TryGetValue(config, out var recorded)
            ? recorded.Hosts
            : config.NetworkPolicy.AllowedHosts.IsDefault ? [] : config.NetworkPolicy.AllowedHosts;
    }

    private sealed record RequestedHosts(ImmutableArray<string> Hosts);
}
