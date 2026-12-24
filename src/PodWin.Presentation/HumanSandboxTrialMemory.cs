using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

/// <summary>The sandbox that a trial created, as the trials of the same launch remember it.</summary>
public sealed record HumanSandboxTrialSandbox(Guid Id, SandboxConfig Config);

/// <summary>
/// What the sandbox trials of one launch remember, in memory only while PodWin runs. Nothing is saved, so a new launch starts
/// with the first probe again and with no sandbox. The probe is the one that the person chose last: every choice in a review
/// counts, also when the review is canceled afterwards. The sandbox is the one that the last trial created. The one sandbox slot
/// belongs to it until a trial lets it go, after the person agreed in a review that named it, or until PodWin closes. Only a
/// sandbox that a trial created is a trial's to name.
/// </summary>
public sealed class HumanSandboxTrialMemory
{
    private volatile SandboxTrialProbe? last;
    private volatile HumanSandboxTrialSandbox? sandbox;

    /// <summary>The probe that the review offers first: the last one that the person chose, or the default probe.</summary>
    public SandboxTrialProbe Selected => last ?? SandboxTrialProbes.Default;

    public void Remember(SandboxTrialProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        last = probe;
    }

    /// <summary>The sandbox that the last trial of this launch created, or null before the first one.</summary>
    public HumanSandboxTrialSandbox? Sandbox => sandbox;

    public void RememberSandbox(Guid id, SandboxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        sandbox = new(id, config);
    }

    /// <summary>
    /// Forgets the sandbox once it was released, and only that one: a trial that has since created another sandbox keeps it. The
    /// trials of a launch run one at a time, so reading and clearing need no lock.
    /// </summary>
    public void ForgetSandbox(Guid id)
    {
        if (sandbox is { } current && current.Id == id)
            sandbox = null;
    }
}
