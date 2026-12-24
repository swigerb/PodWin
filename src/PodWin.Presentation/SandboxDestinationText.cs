using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public static class SandboxDestinationText
{
    internal const string CustomKey = SandboxDestinationPresets.CustomName;

    internal static string PresetNameKey(string name) => name switch
    {
        SandboxDestinationPresets.DenyAllName => "SandboxPresetNameDenyAll",
        SandboxDestinationPresets.PackageRegistriesName => "SandboxPresetNamePackageRegistries",
        SandboxDestinationPresets.GitHubDocsName => "SandboxPresetNameGitHubDocs",
        _ => "SandboxPresetNameCustom"
    };

    internal static string PresetName(IUiStrings strings, string name) => strings.GetString(PresetNameKey(name));

    // A list that the person typed and that is saved but not in force says so on the Custom row: the number is how many.
    internal static string PresetDescription(IUiStrings strings, SandboxDestinationPreset? preset, int keptCount = 0) =>
        preset?.Name switch
        {
            SandboxDestinationPresets.DenyAllName => strings.GetString("SandboxPresetDescriptionDenyAll"),
            SandboxDestinationPresets.PackageRegistriesName =>
                Format(strings, "SandboxPresetDescriptionPackageRegistries", preset.Hosts.Length),
            SandboxDestinationPresets.GitHubDocsName =>
                Format(strings, "SandboxPresetDescriptionGitHubDocs", preset.Hosts.Length),
            _ => keptCount > 0
                ? Format(strings, "SandboxPresetDescriptionCustomKept", keptCount)
                : strings.GetString("SandboxPresetDescriptionCustom")
        };

    /// <summary>
    /// The one confirmation for a preset: the whole list first, then what it replaces, then what the person agrees to.
    /// For a preset whose list changed with an update, it shows what is new and what is gone and says that the saved hosts
    /// stay in force until the person agrees. The primary button stays off until the list has been seen to its end.
    /// </summary>
    internal static ConsentContent PresetConsent(IUiStrings strings, SandboxDestinationPreset preset,
        SandboxDestinationChoice current, ImmutableArray<string> savedHosts)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(current);
        var saved = savedHosts.IsDefault ? [] : savedHosts;
        var name = PresetName(strings, preset.Name);
        var update = current.Kind == SandboxDestinationChoiceKind.PresetChanged && current.Preset?.Name == preset.Name;
        var added = update ? current.Added : [];
        var markNew = strings.GetString("SandboxPresetMarkNew");
        var hosts = preset.Hosts.Select(host => update && added.Contains(host, StringComparer.Ordinal)
            ? new ConsentHost(host, ConsentHostMark.New, markNew, Format(strings, "AgentSandboxHostRowName", host, markNew))
            : new ConsentHost(host, ConsentHostMark.None, "")).ToImmutableArray();

        var fields = ImmutableArray.CreateBuilder<ConsentField>();
        fields.Add(new(strings.GetString("SandboxPresetFieldPreset"), name));
        if (update)
        {
            fields.Add(new(strings.GetString("SandboxPresetFieldSaved"),
                Format(strings, "SandboxPresetValueSaved", saved.Length)));
            if (!current.Removed.IsEmpty)
                fields.Add(new(strings.GetString("SandboxPresetFieldRemoved"),
                    string.Join('\n', current.Removed), Monospace: true));
        }
        else if (!saved.IsEmpty)
            fields.Add(new(strings.GetString("SandboxPresetFieldReplaces"),
                Format(strings, "SandboxPresetValueReplaces", saved.Length)));
        fields.Add(new(strings.GetString("SandboxDestinationFieldProtocol"),
            strings.GetString("SandboxDestinationValueProtocol")));
        fields.Add(new(strings.GetString("SandboxDestinationFieldAppliesTo"),
            strings.GetString("SandboxDestinationValueNewSandboxes")));

        var primary = strings.GetString(update ? "SandboxPresetUpdatePrimary" : "SandboxPresetConsentPrimary");
        return new ConsentContent(
            Format(strings, update ? "SandboxPresetUpdateTitle" : "SandboxPresetConsentTitle", name),
            fields.ToImmutable(),
            strings.GetString("SandboxPresetExplanation"),
            primary,
            strings.GetString("AgentSandboxConsentCancel"),
            HostList: new(Format(strings, "SandboxPresetHostsHeading", preset.Hosts.Length), hosts, "", ""),
            ReadToEndHint: Format(strings, "ConsentReadToEndHint", primary),
            ReadToEndDone: Format(strings, "ConsentReadToEndDone", primary));
    }

    /// <summary>
    /// The one confirmation for a list that the person typed earlier and that is saved but not in force: the whole list first,
    /// then what it replaces, then what the person agrees to. The primary button stays off until the list has been seen to its
    /// end, as for a preset. A list with wildcards says what a wildcard allows.
    /// </summary>
    internal static ConsentContent KeptListConsent(
        IUiStrings strings, ImmutableArray<string> kept, ImmutableArray<string> inForce)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var list = kept.IsDefault ? [] : kept;
        var replaced = inForce.IsDefault ? [] : inForce;
        var hosts = list.Select(host => new ConsentHost(host, ConsentHostMark.None, "")).ToImmutableArray();

        var fields = ImmutableArray.CreateBuilder<ConsentField>();
        fields.Add(new(strings.GetString("SandboxPresetFieldPreset"), PresetName(strings, CustomKey)));
        if (!replaced.IsEmpty)
            fields.Add(new(strings.GetString("SandboxPresetFieldReplaces"),
                Format(strings, "SandboxPresetValueReplaces", replaced.Length)));
        fields.Add(new(strings.GetString("SandboxDestinationFieldProtocol"),
            strings.GetString("SandboxDestinationValueProtocol")));
        fields.Add(new(strings.GetString("SandboxDestinationFieldAppliesTo"),
            strings.GetString("SandboxDestinationValueNewSandboxes")));

        var explanation = strings.GetString("SandboxPresetExplanation");
        if (list.Any(NetworkPolicy.IsWildcard))
            explanation += "\n\n" + strings.GetString("SandboxCustomWildcardNote");
        var primary = strings.GetString("SandboxPresetConsentPrimary");
        return new ConsentContent(
            strings.GetString("SandboxCustomConsentTitle"),
            fields.ToImmutable(),
            explanation,
            primary,
            strings.GetString("AgentSandboxConsentCancel"),
            HostList: new(Format(strings, "SandboxPresetHostsHeading", list.Length), hosts, "", ""),
            ReadToEndHint: Format(strings, "ConsentReadToEndHint", primary),
            ReadToEndDone: Format(strings, "ConsentReadToEndDone", primary));
    }

    internal static ConsentContent AddConsent(IUiStrings strings, string entry)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry);
        var wildcard = NetworkPolicy.IsWildcard(entry);
        var domain = wildcard ? entry[NetworkPolicy.WildcardPrefix.Length..] : entry;
        var titleKey = wildcard ? "SandboxDestinationAddWildcardTitle" : "SandboxDestinationAddTitle";
        var explanation = strings.GetString("SandboxDestinationAddExplanation");
        if (wildcard)
            explanation += "\n\n" + Format(strings, "SandboxDestinationWildcardWarning", domain);
        return new ConsentContent(
            Format(strings, titleKey, wildcard ? domain : entry),
            [
                new(strings.GetString("SandboxDestinationFieldDestination"), entry, Monospace: true),
                new(strings.GetString("SandboxDestinationFieldMatches"),
                    wildcard ? Format(strings, "SandboxDestinationValueWildcard", domain)
                        : strings.GetString("SandboxDestinationValueExact")),
                new(strings.GetString("SandboxDestinationFieldProtocol"),
                    strings.GetString("SandboxDestinationValueProtocol")),
                new(strings.GetString("SandboxDestinationFieldAppliesTo"),
                    strings.GetString("SandboxDestinationValueNewSandboxes")),
            ],
            explanation,
            strings.GetString(wildcard
                ? "SandboxDestinationAddWildcardPrimary" : "SandboxDestinationAddPrimary"),
            strings.GetString("AgentSandboxConsentCancel"));
    }

    internal static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}
