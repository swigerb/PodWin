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
    public static ConsentContent Enable(IUiStrings strings) => new(
        strings.GetString("AgentSandboxesEnableDialogTitle"),
        [new ConsentField(strings.GetString("AgentSandboxFieldScope"), strings.GetString("AgentSandboxValueThisLaunch"))],
        Format(strings, "AgentSandboxesEnableDialogContent", strings.GetString("AgentSandboxesCapability")),
        strings.GetString("AgentSandboxesEnableDialogPrimary"),
        strings.GetString("AgentSandboxConsentCancel"));

    public static ConsentContent Operation(IUiStrings strings, SandboxOperation operation, SandboxConfig config,
        Guid id, string? containerId, ImmutableArray<string> argv, RuntimeChannel channel)
    {
        if (channel is not (RuntimeChannel.Direct or RuntimeChannel.Store))
            throw new ArgumentOutOfRangeException(nameof(channel));
        var capability = strings.GetString("AgentSandboxesCapability");
        var note = operation switch
        {
            SandboxOperation.Create => Format(strings, "AgentSandboxAuthorizeCreateNote", capability),
            SandboxOperation.Destroy => Format(strings, channel == RuntimeChannel.Direct
                ? "AgentSandboxAuthorizeDestroyNote"
                : "AgentSandboxAuthorizeDestroyNoteStore", capability),
            _ => capability
        };
        if (operation is SandboxOperation.Create && !config.NetworkPolicy.AllowedHosts.IsDefaultOrEmpty)
            note = $"{note} {strings.GetString("AgentSandboxAuthorizeCreateNetworkNote")}";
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
        return new(
            strings.GetString(TitleKey(operation)), fields.ToImmutable(),
            Format(strings, "AgentSandboxAuthorizeExplanation", note),
            strings.GetString(PrimaryKey(operation)),
            strings.GetString("AgentSandboxConsentCancel"),
            operation is SandboxOperation.Kill or SandboxOperation.Destroy or SandboxOperation.Reclaim
                ? ConsentTone.Caution
                : ConsentTone.Informational);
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

    internal static string DisplayText(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        var units = new char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            var category = System.Text.Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                var count = rune.EncodeToUtf16(units);
                for (var i = 0; i < count; i++)
                    sb.Append("\\u").Append(((int)units[i]).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
                sb.Append(rune);
        }
        return sb.ToString();
    }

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