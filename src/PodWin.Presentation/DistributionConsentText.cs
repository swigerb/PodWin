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
        strings.GetString("ShellUpdateDownloadSummary"),
        strings.GetString("ShellUpdateDownloadMessage"),
        strings.GetString("ShellUpdateDownloadConfirm"),
        strings.GetString("ShellDialogCancel"));

    public static ConsentContent DirectRestart(IUiStrings strings, string version, RuntimeSession? owned) => Build(
        strings,
        Format(strings, "ShellUpdateRestartTitle", version),
        strings.GetString("ShellUpdateRestartBadge"),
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
        strings.GetString("DirectStartupConsentSummary"),
        Format(strings, "DirectStartupConsentMessage", command),
        strings.GetString("LaunchAtSignInConsentPrimary"),
        strings.GetString("LaunchAtSignInConsentClose"));

    public static ConsentContent StoreStartup(IUiStrings strings) => Build(
        strings,
        strings.GetString("LaunchAtSignInConsentTitle"),
        strings.GetString("LaunchAtSignInConsentBadge"),
        strings.GetString("LaunchAtSignInConsentSummary"),
        strings.GetString("LaunchAtSignInConsentMessage"),
        strings.GetString("LaunchAtSignInConsentPrimary"),
        strings.GetString("LaunchAtSignInConsentClose"));

    private static ConsentContent Build(
        IUiStrings strings, string title, string badge, string summary, string details, string primary, string close) => new(
        title,
        [
            new ConsentField(strings.GetString("DistributionConsentChannelLabel"), badge),
            new ConsentField(strings.GetString("DistributionConsentImpactLabel"), summary)
        ],
        details, primary, close);

    private static string Format(IUiStrings strings, string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), args);
}
