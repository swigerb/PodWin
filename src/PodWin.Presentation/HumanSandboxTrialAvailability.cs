using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// Advisory, I/O-free qualification state for the human sandbox trial entry point. A null result means
/// the state is unknown, which is treated as unavailable. The runtime Preflight stays authoritative.
/// </summary>
public interface IHumanSandboxTrialAvailability
{
    EnvironmentCapabilitySummary? Evaluate();
}

/// <summary>
/// Evaluates the cached discovery result with the installed native runtime version explicitly unobserved.
/// No native runtime version is observed anywhere in the app today, and the CLI client version is not a
/// substitute, so this provider reports the trial as unavailable on every real host.
/// </summary>
public sealed class DiscoveredHumanSandboxTrialAvailability(
    Func<RuntimeEnvironment?> environment, string sdkPackageVersion, int? windowsBuild,
    RuntimeArchitecture architecture, RuntimeChannel channel, bool channelSupportsAgentSandboxes)
    : IHumanSandboxTrialAvailability
{
    public EnvironmentCapabilitySummary? Evaluate()
    {
        if (environment() is not { } discovered)
            return null;
        var context = new RuntimeCapabilityContext(
            discovered.ClientVersion, InstalledRuntimeVersion: null, sdkPackageVersion,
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
