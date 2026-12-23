using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public enum AgentMcpState { Disabled, Serving, Unavailable }

// Wording for the agent MCP enable and per-operation consent dialogs and the listener status.
public static class AgentMcpText
{
    public static ConsentContent Enable(IUiStrings strings, bool destinations = false) => new(
        strings.GetString("AgentSandboxesEnableDialogTitle"),
        [new ConsentField(strings.GetString("AgentSandboxFieldScope"), strings.GetString("AgentSandboxValueThisLaunch"))],
        Format(strings, "AgentSandboxesEnableDialogContent", Capability(strings, destinations)),
        strings.GetString("AgentSandboxesEnableDialogPrimary"),
        strings.GetString("AgentSandboxConsentCancel"));

    // With destinations a sandbox can reach the hosts that the person allowed, so the sentence that says that networking is
    // disabled would be false. The other claims in it stay.
    private static string Capability(IUiStrings strings, bool destinations) =>
        strings.GetString(destinations ? "AgentSandboxesCapabilityDestinations" : "AgentSandboxesCapability");

    // With destinations, a Create dialog lists the requested hosts before every other detail, marks each as allowed by the
    // person or not, and keeps its primary button off until the list was seen to its end. Every other dialog and every
    // Create dialog without destinations keeps the 1.6.0 layout.
    public static ConsentContent Operation(IUiStrings strings, SandboxOperation operation, SandboxConfig config,
        Guid id, string? containerId, ImmutableArray<string> argv, RuntimeChannel channel, bool destinations = false)
    {
        if (channel is not (RuntimeChannel.Direct or RuntimeChannel.Store))
            throw new ArgumentOutOfRangeException(nameof(channel));
        var hostsFirst = destinations && operation is SandboxOperation.Create;
        var capability = Capability(strings, destinations);
        var note = operation switch
        {
            SandboxOperation.Create => Format(strings,
                hostsFirst ? "AgentSandboxAuthorizeCreateNoteDestinations" : "AgentSandboxAuthorizeCreateNote", capability),
            SandboxOperation.Destroy => Format(strings, channel == RuntimeChannel.Direct
                ? "AgentSandboxAuthorizeDestroyNote"
                : "AgentSandboxAuthorizeDestroyNoteStore", capability),
            _ => capability
        };
        if (operation is SandboxOperation.Create && !config.NetworkPolicy.AllowedHosts.IsDefaultOrEmpty)
        {
            var networkNote = strings.GetString(
                hostsFirst ? "AgentSandboxAuthorizeCreateNetworkNoteDestinations" : "AgentSandboxAuthorizeCreateNetworkNote");
            note = $"{note} {networkNote}";
        }
        var fields = ImmutableArray.CreateBuilder<ConsentField>();
        if (operation is SandboxOperation.Create or SandboxOperation.Execute or SandboxOperation.Destroy)
            fields.Add(new(strings.GetString("AgentSandboxFieldRequester"), strings.GetString("AgentSandboxValueRequester")));
        fields.Add(new(strings.GetString("AgentSandboxFieldId"), id.ToString("D"), true));
        fields.Add(containerId is null
            ? new(strings.GetString("AgentSandboxFieldContainer"), strings.GetString("AgentSandboxContainerNotCreated"))
            : new(strings.GetString("AgentSandboxFieldContainer"), containerId, true));
        fields.Add(new(strings.GetString("AgentSandboxFieldImage"), config.Image, true));
        fields.Add(new(
            strings.GetString("AgentSandboxFieldResources"),
            Format(
                strings,
                "AgentSandboxValueResources",
                config.CpuCount.ToString(CultureInfo.CurrentCulture),
                strings.GetString("ConsentFieldCpus"),
                Format(strings, "ConsentValueMemory", config.MemorySizeInMB))));
        if (!hostsFirst)
            fields.Add(new(strings.GetString("AgentSandboxFieldAllowedHosts"),
                AllowedHostsText(strings, config.NetworkPolicy.AllowedHosts)));
        fields.Add(new(
            strings.GetString("AgentSandboxFieldTimeouts"),
            Format(
                strings,
                "AgentSandboxValueTimeouts",
                Format(strings, "ConsentValueSeconds", config.Limits.RuntimeTtlSeconds),
                Format(strings, "ConsentValueSeconds", config.Limits.CommandTimeoutSeconds))));
        fields.Add(new(
            strings.GetString("AgentSandboxFieldOutput"),
            Format(
                strings,
                "AgentSandboxValueOutput",
                Format(strings, "AgentSandboxValueBytes", config.Limits.OutputLimitBytes),
                BinarySizeFormatter.Format(
                    config.Limits.CumulativeOutputBudgetBytes, CultureInfo.CurrentCulture))));
        fields.Add(new(strings.GetString("AgentSandboxFieldTokenBudget"),
            config.Limits.TokenBudget?.ToString(CultureInfo.CurrentCulture) ??
                strings.GetString("AgentSandboxTokenBudgetDisabled")));
        if (!argv.IsDefaultOrEmpty)
            fields.Add(new(strings.GetString("AgentSandboxFieldCommand"), DisplayJson(argv), true));
        var hostList = hostsFirst ? HostListFor(strings, config) : null;
        var primary = strings.GetString(PrimaryKey(operation));
        var gated = hostList is { Hosts.IsDefaultOrEmpty: false };
        return new(
            strings.GetString(TitleKey(operation)), fields.ToImmutable(),
            Format(strings, "AgentSandboxAuthorizeExplanation", note),
            primary,
            strings.GetString("AgentSandboxConsentCancel"),
            operation is SandboxOperation.Kill or SandboxOperation.Destroy or SandboxOperation.Reclaim
                ? ConsentTone.Caution
                : ConsentTone.Informational,
            operation switch
            {
                SandboxOperation.Kill => strings.GetString("AgentSandboxKillTag"),
                SandboxOperation.Destroy => strings.GetString("AgentSandboxDestroyTag"),
                _ => ""
            },
            hostList,
            gated ? Format(strings, "ConsentReadToEndHint", primary) : "",
            gated ? Format(strings, "ConsentReadToEndDone", primary) : "");
    }

    // The hosts that the agent asked for, each marked with words and an icon, in the order of the request. A host that the
    // person did not allow never reaches the sandbox, so the list says that the sandbox starts without it.
    private static ConsentHostList HostListFor(IUiStrings strings, SandboxConfig config)
    {
        var requested = SandboxRequestedDestinations.For(config);
        var allowedMark = strings.GetString("AgentSandboxHostAllowed");
        var notAllowedMark = strings.GetString("AgentSandboxHostNotAllowed");
        var hosts = requested.Select(host => config.NetworkPolicy.Covers(host)
            ? new ConsentHost(host, ConsentHostMark.Allowed, allowedMark,
                Format(strings, "AgentSandboxHostRowName", host, allowedMark))
            : new ConsentHost(host, ConsentHostMark.NotAllowed, notAllowedMark,
                Format(strings, "AgentSandboxHostRowName", host, notAllowedMark))).ToImmutableArray();
        return new(
            strings.GetString("AgentSandboxHostsHeading"), hosts, strings.GetString("AgentSandboxHostsNone"),
            hosts.Any(host => host.Mark == ConsentHostMark.NotAllowed)
                ? strings.GetString("AgentSandboxHostsNotAllowedNote") : "");
    }

    private static readonly JsonSerializerOptions displayOptions =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Display-only JSON: keeps readable text verbatim but escapes invisible control, format (bidi,
    // zero-width) and line/paragraph separator characters so the consent text cannot hide content.
    private static string DisplayJson(ImmutableArray<string> argv) =>
        DisplayText(JsonSerializer.Serialize(argv, displayOptions));

    private static string AllowedHostsText(IUiStrings strings, ImmutableArray<string> allowedHosts)
    {
        if (allowedHosts.IsDefaultOrEmpty)
            return strings.GetString("AgentSandboxValueNoAllowedHosts");

        var separator = strings.GetString("AgentSandboxAllowedHostsSeparator");
        return string.Join(
            separator,
            allowedHosts.Select(host => Format(strings, "AgentSandboxValueAllowedHost", host)));
    }

    internal static string DisplayText(string text) => UntrustedText.ShowHiddenCharacters(text);

    public static AgentMcpState State(bool enabled, string? failureCode) =>
        failureCode is not null ? AgentMcpState.Unavailable : enabled ? AgentMcpState.Serving : AgentMcpState.Disabled;

    public static string StateTitle(IUiStrings strings, AgentMcpState state) => strings.GetString(state switch
    {
        AgentMcpState.Serving => "AgentSandboxesMcpStateServing",
        AgentMcpState.Unavailable => "AgentSandboxesMcpStateUnavailable",
        _ => "AgentSandboxesMcpStateDisabled"
    });

    // A failure code is a technical identifier and is shown as reported.
    public static string ListenerStatus(IUiStrings strings, bool enabled, string? failureCode) =>
        failureCode ?? strings.GetString(enabled ? "AgentSandboxesListenerServing" : "AgentSandboxesListenerDisabled");

    private static string TitleKey(SandboxOperation operation) => operation switch
    {
        SandboxOperation.Create => "AgentSandboxAuthorizeCreateTitle",
        SandboxOperation.Execute => "AgentSandboxAuthorizeExecuteTitle",
        SandboxOperation.Kill => "AgentSandboxAuthorizeKillTitle",
        SandboxOperation.Destroy => "AgentSandboxAuthorizeDestroyTitle",
        SandboxOperation.Reclaim => "AgentSandboxAuthorizeReclaimTitle",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static string PrimaryKey(SandboxOperation operation) => operation switch
    {
        SandboxOperation.Create => "AgentSandboxAuthorizeCreatePrimary",
        SandboxOperation.Execute => "AgentSandboxAuthorizeExecutePrimary",
        SandboxOperation.Kill => "AgentSandboxAuthorizeKillPrimary",
        SandboxOperation.Destroy => "AgentSandboxAuthorizeDestroyPrimary",
        SandboxOperation.Reclaim => "AgentSandboxAuthorizeReclaimPrimary",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static string Format(IUiStrings strings, string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}