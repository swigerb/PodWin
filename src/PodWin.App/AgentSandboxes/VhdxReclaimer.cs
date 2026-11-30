using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.App.AgentSandboxes;

// The App-level VHDX reclaimer. The pinned SDK 3.0.3 cannot prove exclusive,
// verified owned-disk compaction safety, so it returns an explicit
// CapabilityUnavailable, never fake bytes.
internal sealed class VhdxReclaimer : ISandboxReclaimer
{
    public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new ReclamationOutcome(false, null, ReclamationOutcome.CapabilityUnavailable));
    }
}
