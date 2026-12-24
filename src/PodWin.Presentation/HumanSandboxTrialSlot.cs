using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

/// <summary>Who holds the one sandbox slot, as far as a sandbox trial needs to tell.</summary>
public enum HumanSandboxTrialSlotHolder
{
    /// <summary>No sandbox is listed, so the slot is free.</summary>
    Nobody,

    /// <summary>The sandbox of the last trial of this launch, and it runs. A person can stop it.</summary>
    TrialRunning,

    /// <summary>
    /// The sandbox of the last trial of this launch in any other state: stopping, stopped or unknown. Nothing ends that by
    /// itself. The slot stays held until PodWin lets the sandbox go, and waiting does not help.
    /// </summary>
    TrialEnded,

    /// <summary>
    /// Anything else, such as the sandbox of an agent. That is a holder that can really end, so the person can try again later.
    /// </summary>
    Other
}

public static class HumanSandboxTrialSlot
{
    /// <summary>
    /// Tells who holds the slot from what the registry lists and from the sandbox that the last trial created. Only the sandbox
    /// of a trial is named as one: the registry does not say who made a sandbox, and a list that holds anything else is not
    /// the trial's.
    /// </summary>
    public static HumanSandboxTrialSlotHolder HolderOf(ImmutableArray<SandboxInstance> listed, Guid? trialSandbox)
    {
        if (listed.IsDefaultOrEmpty)
            return HumanSandboxTrialSlotHolder.Nobody;
        if (trialSandbox is not { } id || listed.Any(item => item.Id != id))
            return HumanSandboxTrialSlotHolder.Other;
        return listed.Any(item => item.State == SandboxState.Running)
            ? HumanSandboxTrialSlotHolder.TrialRunning
            : HumanSandboxTrialSlotHolder.TrialEnded;
    }
}
