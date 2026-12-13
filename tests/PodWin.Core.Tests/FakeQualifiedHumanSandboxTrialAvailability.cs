using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Wiring-only test provider. It says nothing about host qualification.
internal sealed class FakeQualifiedHumanSandboxTrialAvailability(
    EnvironmentCapabilityStatus status = EnvironmentCapabilityStatus.Supported,
    EnvironmentCapabilityReason reason = EnvironmentCapabilityReason.Reviewed,
    bool unknown = false) : IHumanSandboxTrialAvailability
{
    public static FakeQualifiedHumanSandboxTrialAvailability Instance { get; } = new();
    public int Evaluations { get; private set; }

    public EnvironmentCapabilitySummary? Evaluate()
    {
        Evaluations++;
        return unknown ? null : new(EnvironmentCapabilityAction.AgentSandboxCreation, status, reason);
    }
}
