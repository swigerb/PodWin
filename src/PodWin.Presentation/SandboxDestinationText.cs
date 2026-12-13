using System.Globalization;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public static class SandboxDestinationText
{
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
