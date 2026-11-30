using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Core.Contracts;

// Architect-authorized Task 2 extension of the reviewed session owner for
// agent-owned sandboxes. The owner retains the exact SDK container and enforces
// the sandbox's network policy, token budget, and TTL before workload dispatch.
// It never exposes native SDK handles through Core.
public interface ISandboxSessionOwner : ISessionOwner
{
    /// <summary>Create and start the exact container for this config; returns the observed container ID.</summary>
    Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token);

    /// <summary>Run one bounded command in the exact container; argv maps to the SDK command line.</summary>
    Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command, SandboxLimits limits, CancellationToken token);

    /// <summary>Signal the exact retained workload; observe termination without deleting disk.</summary>
    Task KillAsync(string exactContainerId, CancellationToken token);

    /// <summary>Delete the exact container after observed deletion; never force-delete unknown ownership.</summary>
    Task DestroyAsync(string exactContainerId, CancellationToken token);
}
