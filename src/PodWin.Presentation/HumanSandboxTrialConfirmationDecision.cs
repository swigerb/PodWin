namespace PodWin.Presentation;

internal static class HumanSandboxTrialConfirmationDecision
{
    internal static HumanSandboxTrialProposal? Select(
        HumanSandboxTrialProposal proposal, bool hadRoot, bool accepted, bool rootUnchanged) =>
        hadRoot && accepted && rootUnchanged ? proposal : null;
}
