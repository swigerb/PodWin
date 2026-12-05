using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

// Wording for the update and start-at-sign-in confirmations: a channel badge, a one-sentence impact summary,
// then the full disclosure.
public static class DistributionConsentText
{
    public static ConsentContent DirectDownload(IUiStrings strings, string version) => Build(
        strings,
        Format(strings, "ShellUpdateDownloadTitle", version),
        strings.GetString("ShellUpdateDownloadBadge"),
        strings.GetString("ShellUpdateDownloadSourceEffect"),
        strings.GetString("ShellUpdateDownloadSummary"),
        strings.GetString("ShellUpdateDownloadMessage"),
        strings.GetString("ShellUpdateDownloadConfirm"),
        strings.GetString("ShellDialogCancel"));

    public static ConsentContent DirectRestart(IUiStrings strings, string version, RuntimeSession? owned) => Build(
        strings,
        Format(strings, "ShellUpdateRestartTitle", version),
        strings.GetString("ShellUpdateRestartBadge"),
        strings.GetString("ShellUpdateRestartSourceEffect"),
        owned is null
            ? strings.GetString("ShellUpdateRestartSummary")
            : Format(strings, "ShellUpdateRestartSummaryOwned", owned.Name),
        (owned is null
            ? strings.GetString("ShellUpdateRestartNoOwned")
            : Format(strings, "ShellUpdateRestartOwned", owned.Name, owned.Id)) +
            "\n\n" + strings.GetString("ShellUpdateRestartMessage"),
        strings.GetString("ShellUpdateRestartConfirm"),
        strings.GetString("ShellDialogCancel"));

    public static ConsentContent DirectStartup(IUiStrings strings, string command) => Build(
        strings,
        strings.GetString("DirectStartupConsentTitle"),
        strings.GetString("DirectStartupConsentBadge"),
        strings.GetString("DirectStartupConsentSourceEffect"),
        strings.GetString("DirectStartupConsentSummary"),
        strings.GetString("DirectStartupConsentMessage"),
        strings.GetString("LaunchAtSignInConsentPrimary"),
        strings.GetString("LaunchAtSignInConsentClose"),
        new ConsentField(strings.GetString("DirectStartupConsentCommandLabel"), command, Monospace: true));

    public static ConsentContent StoreStartup(IUiStrings strings) => Build(
        strings,
        strings.GetString("LaunchAtSignInConsentTitle"),
        strings.GetString("LaunchAtSignInConsentBadge"),
        strings.GetString("LaunchAtSignInConsentSourceEffect"),
        strings.GetString("LaunchAtSignInConsentSummary"),
        strings.GetString("LaunchAtSignInConsentMessage"),
        strings.GetString("LaunchAtSignInConsentPrimary"),
        strings.GetString("LaunchAtSignInConsentClose"));

    private static ConsentContent Build(
        IUiStrings strings, string title, string channel, string sourceEffect, string summary,
        string details, string primary, string close, ConsentField? additional = null) => new(
        title,
        [
            new ConsentField(strings.GetString("DistributionConsentChannelLabel"), channel),
            new ConsentField(strings.GetString("DistributionConsentSourceEffectLabel"), sourceEffect),
            new ConsentField(strings.GetString("DistributionConsentImpactLabel"), summary),
            .. (additional is { } value ? new[] { value } : Array.Empty<ConsentField>())
        ],
        details, primary, close);

    private static string Format(IUiStrings strings, string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), args);
}
