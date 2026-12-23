using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The probe that the person chose last, kept in memory only while PodWin runs. Nothing is saved, so a new launch starts with
/// the first probe again. Every choice in a review counts, also when the review is canceled afterwards.
/// </summary>
public sealed class HumanSandboxTrialChoiceMemory
{
    private volatile SandboxTrialProbe? last;

    /// <summary>The probe that the review offers first: the last one that ran, or the default probe.</summary>
    public SandboxTrialProbe Selected => last ?? SandboxTrialProbes.Default;

    public void Remember(SandboxTrialProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        last = probe;
    }
}
