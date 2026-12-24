using System.Collections.Immutable;

namespace PodWin.Presentation;

/// <summary>
/// What a review of the sandbox trial shows and offers: the proposals that it can confirm, and the one that it shows now. The
/// review confirms the proposal that it shows when the person accepts, and nothing else, so what is on screen is what runs.
/// </summary>
public sealed class HumanSandboxTrialReviewChoice
{
    public HumanSandboxTrialReviewChoice(HumanSandboxTrialProposal initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        Options = initial.Choices;
        Current = initial;
    }

    /// <summary>The proposals in the order of the probes, the first one that the review showed included.</summary>
    public ImmutableArray<HumanSandboxTrialProposal> Options { get; }

    public HumanSandboxTrialProposal Current { get; private set; }

    /// <summary>The position of the proposal that is shown now.</summary>
    public int CurrentIndex
    {
        get
        {
            for (var index = 0; index < Options.Length; index++)
                if (ReferenceEquals(Options[index], Current))
                    return index;
            throw new InvalidOperationException("The proposal that is shown is not one of the options.");
        }
    }

    /// <summary>
    /// Shows the proposal at this position and tells the trial which probe the person chose. A position that is not an option,
    /// such as the -1 of a list that was cleared, leaves what is shown as it was and returns false.
    /// </summary>
    public bool TrySelect(int index)
    {
        if (index < 0 || index >= Options.Length)
            return false;
        Current = Options[index];
        if (Current.Probe is { } probe)
            Current.OnProbeChosen?.Invoke(probe);
        return true;
    }
}
