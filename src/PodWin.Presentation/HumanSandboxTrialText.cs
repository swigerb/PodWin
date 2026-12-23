using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public static class HumanSandboxTrialText
{
    internal static string Initial(
        IUiStrings strings, bool channelSupported, bool humanRouteAvailable, bool confirmationAvailable,
        IHumanSandboxTrialAvailability? availability) =>
        !channelSupported || !humanRouteAvailable
            ? Unavailable(strings)
            : !confirmationAvailable
                ? strings.GetString("HumanSandboxTrialConfirmationUnavailable")
            : HumanSandboxTrialQualification.UnavailableText(strings, availability)
                ?? strings.GetString("HumanSandboxTrialReady");

    internal static string Unavailable(IUiStrings strings) =>
        strings.GetString("HumanSandboxTrialUnavailable");
    internal static ConsentContent Consent(
        IUiStrings strings, SandboxConfig config, ImmutableArray<string> argv)
    {
        return new(
            strings.GetString("HumanSandboxTrialConsentTitle"),
            [
                new(strings.GetString("HumanSandboxTrialFieldReference"), config.Image, true),
                new(strings.GetString("HumanSandboxTrialFieldSession"),
                    strings.GetString("HumanSandboxTrialValueSession")),
                new(strings.GetString("HumanSandboxTrialFieldCommand"), string.Join(" ", argv), true),
                new(strings.GetString("HumanSandboxTrialFieldNetwork"),
                    strings.GetString("HumanSandboxTrialValueDenyAll")),
                new(strings.GetString("HumanSandboxTrialFieldTtl"), Format(
                    strings, "HumanSandboxTrialValueSeconds", config.Limits.RuntimeTtlSeconds)),
                new(strings.GetString("HumanSandboxTrialFieldTimeout"), Format(
                    strings, "HumanSandboxTrialValueSeconds", config.Limits.CommandTimeoutSeconds)),
                new(strings.GetString("HumanSandboxTrialFieldOutput"), Format(
                    strings, "HumanSandboxTrialValueBytes", config.Limits.OutputLimitBytes)),
                new(strings.GetString("HumanSandboxTrialFieldCumulative"), Format(
                    strings, "HumanSandboxTrialValueBytes", config.Limits.CumulativeOutputBudgetBytes)),
            ],
            strings.GetString("HumanSandboxTrialConsentExplanation"),
            strings.GetString("HumanSandboxTrialConsentPrimary"),
            strings.GetString("AgentSandboxConsentCancel"));
    }
    internal static string Result(IUiStrings strings, ExecResult result)
    {
        var status = result.ExitCode == 0
            ? strings.GetString("HumanSandboxTrialSucceeded")
            : Format(strings, "HumanSandboxTrialNonzero", result.ExitCode);
        return result.OutputTruncated
            ? status + " " + strings.GetString("HumanSandboxTrialOutputTruncated")
            : status;
    }
    internal static string Canceled(
        IUiStrings strings, bool createDispatched, bool createCommitted, bool executeDispatched)
    {
        var key = executeDispatched
            ? "HumanSandboxTrialCanceledAfterExecute" : createCommitted
                ? "HumanSandboxTrialCanceledBeforeExecute" : createDispatched
                    ? "HumanSandboxTrialCanceledDuringCreate"
                : "HumanSandboxTrialCanceledBeforeCreate";
        var status = strings.GetString(key);
        return createDispatched
            ? status + " " + strings.GetString("HumanSandboxTrialStorageRetained")
            : status;
    }
    internal static string WithRetainedStorage(IUiStrings strings, string key) =>
        strings.GetString(key) + " " + strings.GetString("HumanSandboxTrialStorageRetained");
    internal static string Unexpected(IUiStrings strings, Exception failure) =>
        WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(failure)) is { } known
            ? strings.GetString(known)
            : Format(strings, "HumanSandboxTrialUnexpected", failure.HResult);
    // Reasons are English evaluator text; only the base sentence is localized.
    internal static string CapabilityRefusal(IUiStrings strings, IReadOnlyList<string>? reasons)
    {
        var status = strings.GetString("HumanSandboxTrialCapabilityUnavailable");
        var kept = (reasons ?? [])
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Select(reason => reason.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return kept.Length == 0 ? status : status + " " + string.Join(" ", kept);
    }
    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}
