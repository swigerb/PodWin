using PodWin.Core;

namespace PodWin.Presentation;

public enum EnvironmentCapabilityAction
{
    DiscoveryInventory,
    Logs,
    OwnedImagePull,
    OrdinaryContainerActions,
    AgentSandboxCreation
}

public enum EnvironmentCapabilityStatus
{
    Supported,
    NeedsConfirmedRunningOwner,
    NotQualified,
    NotChecked
}

public enum EnvironmentCapabilityReason
{
    Reviewed,
    RuntimeNotObserved,
    VersionNotQualified,
    HostNotQualified,
    ChannelNotSupported,
    RunningOwnerRequired
}

public sealed record EnvironmentCapabilitySummary(
    EnvironmentCapabilityAction Action,
    EnvironmentCapabilityStatus Status,
    EnvironmentCapabilityReason Reason);

public sealed record EnvironmentCapabilityRow(
    EnvironmentCapabilitySummary Summary,
    string ActionText,
    string StatusText,
    string ReasonText,
    string Glyph,
    string AutomationId,
    string AutomationName);

internal static class EnvironmentCapabilities
{
    public static IReadOnlyList<EnvironmentCapabilityRow> Project(
        IUiStrings strings,
        RuntimeCapabilityContext context,
        bool channelSupportsImagePull,
        bool channelSupportsAgentSandboxes,
        bool hasConfirmedRunningOwner,
        RuntimeCapabilityContext? agentSandboxContext = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(context);

        EnvironmentCapabilitySummary[] summaries =
        [
            Evaluate(
                context, EnvironmentCapabilityAction.DiscoveryInventory,
                RuntimeOperation.Inventory, sandboxRoute: false, channelSupported: true,
                requireRunningOwner: false, hasConfirmedRunningOwner),
            Evaluate(
                context, EnvironmentCapabilityAction.Logs,
                RuntimeOperation.Logs, sandboxRoute: false, channelSupported: true,
                requireRunningOwner: false, hasConfirmedRunningOwner),
            Evaluate(
                context, EnvironmentCapabilityAction.OwnedImagePull,
                RuntimeOperation.PullImage, sandboxRoute: false, channelSupportsImagePull,
                requireRunningOwner: true, hasConfirmedRunningOwner),
            Evaluate(
                context, EnvironmentCapabilityAction.OrdinaryContainerActions,
                RuntimeOperation.ContainerCreateStartStopDelete, sandboxRoute: false,
                channelSupported: true, requireRunningOwner: false, hasConfirmedRunningOwner),
            Evaluate(
                agentSandboxContext ?? context, EnvironmentCapabilityAction.AgentSandboxCreation,
                RuntimeOperation.CreateStartEnvironment, sandboxRoute: true,
                channelSupportsAgentSandboxes, requireRunningOwner: false, hasConfirmedRunningOwner)
        ];
        return Array.AsReadOnly(summaries.Select(summary => Display(strings, summary)).ToArray());
    }

    internal static EnvironmentCapabilitySummary EvaluateAgentSandbox(
        RuntimeCapabilityContext context, bool channelSupported) =>
        Evaluate(
            context, EnvironmentCapabilityAction.AgentSandboxCreation,
            RuntimeOperation.CreateStartEnvironment, sandboxRoute: true, channelSupported,
            requireRunningOwner: false, hasConfirmedRunningOwner: false);

    private static EnvironmentCapabilitySummary Evaluate(
        RuntimeCapabilityContext context,
        EnvironmentCapabilityAction action,
        RuntimeOperation operation,
        bool sandboxRoute,
        bool channelSupported,
        bool requireRunningOwner,
        bool hasConfirmedRunningOwner)
    {
        var capability = sandboxRoute
            ? RuntimeCapabilities.EvaluateSandbox(context, operation)
            : RuntimeCapabilities.Evaluate(context, operation);
        var clientQualified = action switch
        {
            EnvironmentCapabilityAction.OrdinaryContainerActions =>
                RuntimeCapabilities.IsReviewedClientVersion(context.ClientVersion),
            EnvironmentCapabilityAction.OwnedImagePull =>
                RuntimeCapabilities.IsReviewedImagePullClientVersion(context.ClientVersion),
            EnvironmentCapabilityAction.AgentSandboxCreation =>
                RuntimeCapabilities.IsReviewedSandboxClientVersion(context.ClientVersion),
            _ => true
        };
        var reason = EvaluateReason(context, capability, clientQualified, channelSupported);
        var status = reason switch
        {
            EnvironmentCapabilityReason.RuntimeNotObserved => EnvironmentCapabilityStatus.NotChecked,
            EnvironmentCapabilityReason.Reviewed => requireRunningOwner && !hasConfirmedRunningOwner
                ? EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner
                : EnvironmentCapabilityStatus.Supported,
            _ => EnvironmentCapabilityStatus.NotQualified
        };
        return new(
            action,
            status,
            status == EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner
                ? EnvironmentCapabilityReason.RunningOwnerRequired
                : reason);
    }

    private static EnvironmentCapabilityReason EvaluateReason(
        RuntimeCapabilityContext context,
        RuntimeCapability capability,
        bool clientQualified,
        bool channelSupported)
    {
        if (!channelSupported)
            return EnvironmentCapabilityReason.ChannelNotSupported;
        if (RuntimeCapabilities.HostUnavailableReasonCodes(context, capability.Route).Count != 0)
            return EnvironmentCapabilityReason.HostNotQualified;
        if (!RuntimeCapabilities.IsVersionObserved(context.ClientVersion) ||
            capability.Route == RuntimeRoute.SdkOwner &&
                (!RuntimeCapabilities.IsVersionObserved(context.SdkPackageVersion) ||
                 !RuntimeCapabilities.IsVersionObserved(context.InstalledRuntimeVersion)))
            return EnvironmentCapabilityReason.RuntimeNotObserved;
        if (!capability.IsAvailable || !clientQualified)
            return EnvironmentCapabilityReason.VersionNotQualified;
        return EnvironmentCapabilityReason.Reviewed;
    }

    private static EnvironmentCapabilityRow Display(
        IUiStrings strings, EnvironmentCapabilitySummary summary)
    {
        var actionKey = summary.Action switch
        {
            EnvironmentCapabilityAction.DiscoveryInventory => "EnvironmentCapabilityActionDiscovery",
            EnvironmentCapabilityAction.Logs => "EnvironmentCapabilityActionLogs",
            EnvironmentCapabilityAction.OwnedImagePull => "EnvironmentCapabilityActionImagePull",
            EnvironmentCapabilityAction.OrdinaryContainerActions => "EnvironmentCapabilityActionContainers",
            EnvironmentCapabilityAction.AgentSandboxCreation => "EnvironmentCapabilityActionAgentSandbox",
            _ => throw new ArgumentOutOfRangeException(nameof(summary))
        };
        var statusKey = summary.Status switch
        {
            EnvironmentCapabilityStatus.Supported => "EnvironmentCapabilityStatusSupported",
            EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner =>
                "EnvironmentCapabilityStatusNeedsOwner",
            EnvironmentCapabilityStatus.NotQualified => "EnvironmentCapabilityStatusNotQualified",
            EnvironmentCapabilityStatus.NotChecked => "EnvironmentCapabilityStatusNotChecked",
            _ => throw new ArgumentOutOfRangeException(nameof(summary))
        };
        var reasonKey = summary.Reason switch
        {
            EnvironmentCapabilityReason.Reviewed => "EnvironmentCapabilityReasonReviewed",
            EnvironmentCapabilityReason.RuntimeNotObserved => "EnvironmentCapabilityReasonNotObserved",
            EnvironmentCapabilityReason.VersionNotQualified => "EnvironmentCapabilityReasonVersion",
            EnvironmentCapabilityReason.HostNotQualified => "EnvironmentCapabilityReasonHost",
            EnvironmentCapabilityReason.ChannelNotSupported => "EnvironmentCapabilityReasonChannel",
            EnvironmentCapabilityReason.RunningOwnerRequired => "EnvironmentCapabilityReasonOwner",
            _ => throw new ArgumentOutOfRangeException(nameof(summary))
        };
        var actionText = strings.GetString(actionKey);
        var statusText = strings.GetString(statusKey);
        var reasonText = strings.GetString(reasonKey);
        var glyph = summary.Status switch
        {
            EnvironmentCapabilityStatus.Supported => "\uE73E",
            EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner => "\uE7BA",
            EnvironmentCapabilityStatus.NotQualified => "\uE711",
            EnvironmentCapabilityStatus.NotChecked => "\uE9CE",
            _ => throw new ArgumentOutOfRangeException(nameof(summary))
        };
        var automationId = $"EnvironmentCapability_{summary.Action}";
        return new(summary, actionText, statusText, reasonText, glyph, automationId,
            $"{actionText}. {statusText}. {reasonText}");
    }
}
