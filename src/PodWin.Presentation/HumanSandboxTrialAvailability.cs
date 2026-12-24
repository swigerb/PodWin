using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The type of processor and the build of Windows of the PC that an availability answer is for.</summary>
public sealed record HumanSandboxTrialPc(RuntimeArchitecture Architecture, int? WindowsBuild);

/// <summary>
/// Advisory, I/O-free qualification state for the human sandbox trial entry point. A null result means
/// the state is unknown, which is treated as unavailable. The runtime Preflight stays authoritative.
/// </summary>
public interface IHumanSandboxTrialAvailability
{
    /// <summary>Fixed providers never raise this event; changing providers raise after their state changes.</summary>
    event EventHandler? Changed { add { } remove { } }

    EnvironmentCapabilitySummary? Evaluate();

    /// <summary>The PC that the answer is for, so that a reason can name it. Null when the provider has no PC of its own.</summary>
    HumanSandboxTrialPc? Pc => null;
}

/// <summary>
/// Evaluates the cached discovery result with the retained observed native runtime version. The CLI client
/// version is not a substitute: without a current observation for this discovery and channel the trial is
/// unavailable. Evaluation reads cached state only and never triggers an observation.
/// </summary>
public sealed class DiscoveredHumanSandboxTrialAvailability(
    Func<RuntimeEnvironment?> environment, NativeRuntimeObservationState observation, string sdkPackageVersion,
    int? windowsBuild, RuntimeArchitecture architecture, RuntimeChannel channel, bool channelSupportsAgentSandboxes,
    IReadOnlyList<QualifiedPc>? qualifiedPcs = null)
    : IHumanSandboxTrialAvailability
{
    private readonly IReadOnlyList<QualifiedPc> pcs = qualifiedPcs ?? RuntimeCapabilities.HumanSandboxTrialPcs;

    public event EventHandler? Changed
    {
        add => observation.Changed += value;
        remove => observation.Changed -= value;
    }

    public HumanSandboxTrialPc? Pc => new(architecture, windowsBuild);

    public EnvironmentCapabilitySummary? Evaluate()
    {
        if (environment() is not { } discovered)
            return null;
        // The trial is on only for a PC that a real host result covers. An unsupported channel is reported first.
        if (channelSupportsAgentSandboxes && !QualifiedPcTable.Includes(pcs, architecture, windowsBuild))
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
        // A PC that no real host result covers is named, so that the text says what PodWin has not checked.
        if (reason == EnvironmentCapabilityReason.HostNotQualified && HostNotChecked(strings, availability?.Pc) is { } named)
            return named;
        return strings.GetString("HumanSandboxTrialCapabilityUnavailable") + " " +
            EnvironmentDiagnosticsText.CapabilityReason(strings, reason);
    }

    // The names of the processors are the same in every language.
    private static string? HostNotChecked(IUiStrings strings, HumanSandboxTrialPc? pc) =>
        pc is { Architecture: RuntimeArchitecture.X64 or RuntimeArchitecture.Arm64, WindowsBuild: { } build }
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("HumanSandboxTrialHostNotChecked"),
                pc.Architecture == RuntimeArchitecture.Arm64 ? "ARM64" : "x64", build)
            : null;
}
