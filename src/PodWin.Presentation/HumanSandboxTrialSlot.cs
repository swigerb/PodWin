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
    /// The sandbox of the last trial of this launch, and it is stopping or stopped. Nothing ends that by itself, but a person can
    /// agree to let go of it first: the next review names it, and a confirmed review releases it.
    /// </summary>
    TrialStopped,

    /// <summary>
    /// The sandbox of the last trial of this launch in any other state, such as unknown. PodWin can't tell that it stopped, so it
    /// does not let go of it. The slot stays held until PodWin closes, and waiting does not help.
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
            : listed.All(item => item.State is SandboxState.Stopping or SandboxState.Stopped)
                ? HumanSandboxTrialSlotHolder.TrialStopped
                : HumanSandboxTrialSlotHolder.TrialEnded;
    }
}
