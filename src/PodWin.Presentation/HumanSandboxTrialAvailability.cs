using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// Advisory, I/O-free qualification state for the human sandbox trial entry point. A null result means
/// the state is unknown, which is treated as unavailable. The runtime Preflight stays authoritative.
/// </summary>
public interface IHumanSandboxTrialAvailability
{
    /// <summary>Fixed providers never raise this event; changing providers raise after their state changes.</summary>
    event EventHandler? Changed { add { } remove { } }

    EnvironmentCapabilitySummary? Evaluate();
}

/// <summary>
/// Evaluates the cached discovery result with the retained observed native runtime version. The CLI client
/// version is not a substitute: without a current observation for this discovery and channel the trial is
/// unavailable. Evaluation reads cached state only and never triggers an observation.
/// </summary>
public sealed class DiscoveredHumanSandboxTrialAvailability(
    Func<RuntimeEnvironment?> environment, NativeRuntimeObservationState observation, string sdkPackageVersion,
    int? windowsBuild, RuntimeArchitecture architecture, RuntimeChannel channel, bool channelSupportsAgentSandboxes)
    : IHumanSandboxTrialAvailability
{
    public event EventHandler? Changed
    {
        add => observation.Changed += value;
        remove => observation.Changed -= value;
    }

    public EnvironmentCapabilitySummary? Evaluate()
    {
        if (environment() is not { } discovered)
            return null;
        // The trial stays x64-only and limited to its qualified builds. An unsupported channel is reported first.
        if (channelSupportsAgentSandboxes &&
            (architecture != RuntimeArchitecture.X64 || !RuntimeCapabilities.IsHumanSandboxTrialWindowsBuild(windowsBuild)))
            return new(EnvironmentCapabilityAction.AgentSandboxCreation,
                EnvironmentCapabilityStatus.NotQualified, EnvironmentCapabilityReason.HostNotQualified);
        var context = new RuntimeCapabilityContext(
            discovered.ClientVersion, observation.VersionFor(discovered, channel), sdkPackageVersion,
            windowsBuild, architecture, channel);
        return EnvironmentCapabilities.EvaluateAgentSandbox(context, channelSupportsAgentSandboxes);
    }
}

public static class HumanSandboxTrialQualification
{
    public static bool IsQualified(IHumanSandboxTrialAvailability? availability) =>
        availability?.Evaluate() is { Status: EnvironmentCapabilityStatus.Supported };

    /// <summary>Returns the accessible unavailable reason, or null when the trial is qualified.</summary>
    public static string? UnavailableText(IUiStrings strings, IHumanSandboxTrialAvailability? availability)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var summary = availability?.Evaluate();
        if (summary is { Status: EnvironmentCapabilityStatus.Supported })
            return null;
        var reason = summary?.Reason ?? EnvironmentCapabilityReason.RuntimeNotObserved;
        return strings.GetString("HumanSandboxTrialCapabilityUnavailable") + " " +
            EnvironmentDiagnosticsText.CapabilityReason(strings, reason);
    }
}
