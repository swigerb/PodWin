using System.Globalization;
using System.Runtime.InteropServices;
using PodWin.Core;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

public sealed record EnvironmentDiagnosticsInput(
    string? PodWinVersion,
    RuntimeChannel Channel,
    Version WindowsVersion,
    Architecture OsArchitecture,
    Architecture ProcessArchitecture,
    PodWin.Core.RuntimeEnvironment? Environment,
    IReadOnlyList<PrerequisiteFailure> PrerequisiteFailures,
    bool DiscoveryFailed,
    RuntimeSession? ConnectedSession,
    Inventory? Inventory,
    ContainerInventoryState InventoryState,
    IReadOnlyList<EnvironmentCapabilitySummary> Capabilities,
    PolicyDiagnostics? Policy = null);

/// <summary>
/// The state of each WSL policy and nothing else. The type holds no registry name and no count, so a diagnostic text cannot
/// carry one.
/// </summary>
public sealed record PolicyDiagnostics(
    WslPolicyState Containers, WslPolicyState PrivilegedContainers, RegistryAllowlistState Registries)
{
    public static PolicyDiagnostics From(WslPolicySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new(snapshot.Containers.State, snapshot.PrivilegedContainers.State, snapshot.Registries.State);
    }
}

public static class EnvironmentDiagnosticsText
{
    public static string Build(IUiStrings strings, EnvironmentDiagnosticsInput input)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(input);

        var environment = input.Environment;
        var discovery = environment is not null
            ? "EnvironmentDiagnosticsDiscoverySucceeded"
            : input.DiscoveryFailed
                ? "EnvironmentDiagnosticsDiscoveryFailed"
                : "EnvironmentDiagnosticsDiscoveryNotRun";
        var lines = new List<string>
        {
            Line(strings, "EnvironmentDiagnosticsPodWinVersion", SafeVersion(strings, input.PodWinVersion)),
            Line(strings, "EnvironmentDiagnosticsChannel", Channel(strings, input.Channel)),
            Line(strings, "EnvironmentDiagnosticsWindowsVersion", input.WindowsVersion.ToString()),
            Line(strings, "EnvironmentDiagnosticsOsArchitecture", input.OsArchitecture.ToString()),
            Line(strings, "EnvironmentDiagnosticsProcessArchitecture", input.ProcessArchitecture.ToString()),
            Line(strings, "EnvironmentDiagnosticsClientVersion",
                environment is null ? strings.GetString("EnvironmentDiagnosticsNotReported")
                    : SafeVersion(strings, environment.ClientVersion)),
            Line(strings, "EnvironmentDiagnosticsManagerVersion",
                environment is null ? strings.GetString("EnvironmentDiagnosticsNotReported")
                    : SafeVersion(strings, environment.ManagerVersion)),
            Line(strings, "EnvironmentDiagnosticsWslVersionState",
                strings.GetString(environment is null ? "EnvironmentDiagnosticsNotRead"
                    : "EnvironmentDiagnosticsNotReported")),
            Line(strings, "EnvironmentDiagnosticsDiscovery", strings.GetString(discovery)),
            Line(strings, "EnvironmentDiagnosticsConnected",
                strings.GetString(input.ConnectedSession is null
                    ? "EnvironmentDiagnosticsNo"
                    : "EnvironmentDiagnosticsYes")),
            Line(strings, "EnvironmentDiagnosticsInventoryState", input.InventoryState.ToString()),
            Line(strings, "EnvironmentDiagnosticsContainerCount",
                Count(strings, input.Inventory?.Containers.Count)),
            Line(strings, "EnvironmentDiagnosticsImageCount",
                Count(strings, input.Inventory?.Images.Count))
        };
        if (input.PrerequisiteFailures.Count > 0)
            lines.Insert(9, Line(strings, "EnvironmentDiagnosticsPrerequisiteFailures",
                string.Join(", ", input.PrerequisiteFailures.Select(failure => failure.ToString()))));
        if (input.Policy is { } policy)
        {
            lines.Add(Line(strings, "EnvironmentDiagnosticsPolicyContainers", ManagedPolicyText.State(strings, policy.Containers)));
            lines.Add(Line(strings, "EnvironmentDiagnosticsPolicyPrivileged", ManagedPolicyText.State(strings, policy.PrivilegedContainers)));
            lines.Add(Line(strings, "EnvironmentDiagnosticsPolicyRegistries", ManagedPolicyText.Registries(strings, policy.Registries)));
        }
        foreach (var capability in input.Capabilities)
        {
            lines.Add(Line(
                strings,
                CapabilityLabel(capability.Action),
                $"{CapabilityStatus(strings, capability.Status)} ({CapabilityReason(strings, capability.Reason)})"));
        }
        return string.Join(Environment.NewLine, lines);
    }

    public static string Build(EnvironmentDiagnosticsInput input, IUiStrings strings) => Build(strings, input);

    private static string Line(IUiStrings strings, string key, string value) =>
        $"- {strings.GetString(key)}: {value}";

    private static string Channel(IUiStrings strings, RuntimeChannel channel) => strings.GetString(channel switch
    {
        RuntimeChannel.Direct => "EnvironmentDiagnosticsChannelDirect",
        RuntimeChannel.Store => "EnvironmentDiagnosticsChannelStore",
        _ => "EnvironmentDiagnosticsUnknown"
    });

    private static string SafeVersion(IUiStrings strings, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return strings.GetString("EnvironmentDiagnosticsNotReported");
        var candidate = version.Trim();
        var components = candidate.Split('.');
        var valid = candidate.Length is > 0 and <= 32 &&
            components.Length is >= 2 and <= 4 &&
            components.All(component => component.Length > 0 &&
                component.All(character => character is >= '0' and <= '9'));
        return valid ? candidate : strings.GetString("EnvironmentDiagnosticsNotReported");
    }

    private static string Count(IUiStrings strings, int? count) =>
        count?.ToString(CultureInfo.InvariantCulture) ?? strings.GetString("EnvironmentDiagnosticsNotReported");

    private static string CapabilityLabel(EnvironmentCapabilityAction action) => action switch
    {
        EnvironmentCapabilityAction.DiscoveryInventory => "EnvironmentCapabilityActionDiscovery",
        EnvironmentCapabilityAction.Logs => "EnvironmentCapabilityActionLogs",
        EnvironmentCapabilityAction.OwnedImagePull => "EnvironmentCapabilityActionImagePull",
        EnvironmentCapabilityAction.OrdinaryContainerActions => "EnvironmentCapabilityActionContainers",
        EnvironmentCapabilityAction.AgentSandboxCreation => "EnvironmentCapabilityActionAgentSandbox",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown capability action.")
    };

    private static string CapabilityStatus(IUiStrings strings, EnvironmentCapabilityStatus status) =>
        strings.GetString(status switch
        {
            EnvironmentCapabilityStatus.Supported => "EnvironmentCapabilityStatusSupported",
            EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner => "EnvironmentCapabilityStatusNeedsOwner",
            EnvironmentCapabilityStatus.NotQualified => "EnvironmentCapabilityStatusNotQualified",
            EnvironmentCapabilityStatus.NotChecked => "EnvironmentCapabilityStatusNotChecked",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown capability status.")
        });

    internal static string CapabilityReason(IUiStrings strings, EnvironmentCapabilityReason reason) =>
        strings.GetString(reason switch
        {
            EnvironmentCapabilityReason.Reviewed => "EnvironmentCapabilityReasonReviewed",
            EnvironmentCapabilityReason.RuntimeNotObserved => "EnvironmentCapabilityReasonNotObserved",
            EnvironmentCapabilityReason.VersionNotQualified => "EnvironmentCapabilityReasonVersion",
            EnvironmentCapabilityReason.HostNotQualified => "EnvironmentCapabilityReasonHost",
            EnvironmentCapabilityReason.ChannelNotSupported => "EnvironmentCapabilityReasonChannel",
            EnvironmentCapabilityReason.RunningOwnerRequired => "EnvironmentCapabilityReasonOwner",
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown capability reason.")
        });
}
