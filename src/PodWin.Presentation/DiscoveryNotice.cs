using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record DiscoveryNotice(string Title, string Message, bool IsError, string ActionLabel)
{
    private static readonly string[] allowedDocumentationHosts = ["learn.microsoft.com", "github.com", "apps.microsoft.com"];

    public static Uri SetupUri { get; } = new("https://learn.microsoft.com/windows/wsl/wsl-container");
    public static Uri WslInstallUri { get; } = new("https://learn.microsoft.com/windows/wsl/install");
    public static Uri WslTroubleshootingUri { get; } = new("https://learn.microsoft.com/windows/wsl/troubleshooting");
    public static Uri WslCommandsUri { get; } = new("https://learn.microsoft.com/windows/wsl/basic-commands");
    public static Uri StoreUri { get; } = new("https://apps.microsoft.com/detail/9P48Q1CXZ8KH");

    public Uri? HelpUri { get; private init; }
    public string? HelpLabel { get; private init; }
    public bool HasHelpLink => HelpUri is not null;
    public bool CanRetryPrerequisites { get; private init; } = true;

    /// <summary>
    /// WSLc itself refused because the organization turned off WSL containers (0x8004060C). It is WSLc's answer, not
    /// PodWin's reading of the policy.
    /// </summary>
    public bool ContainersRefused { get; init; }
    public IReadOnlyList<PrerequisiteChecklistItem> Checklist { get; private init; } = [];
    public bool HasChecklist => Checklist.Count > 0;
    public RuntimeAvailability RuntimeAvailability => Checklist switch
    {
        { Count: 0 } => RuntimeAvailability.Available,
        _ when Checklist.Any(item => item.Failure == PrerequisiteFailure.UnsupportedArchitecture) =>
            RuntimeAvailability.UnavailableOnThisPc,
        _ => RuntimeAvailability.PrerequisitesBlocked
    };

    public bool Equals(DiscoveryNotice? other) =>
        other is not null && Title == other.Title && Message == other.Message && IsError == other.IsError &&
        ActionLabel == other.ActionLabel && CanRetryPrerequisites == other.CanRetryPrerequisites &&
        ContainersRefused == other.ContainersRefused &&
        Equals(HelpUri, other.HelpUri) && HelpLabel == other.HelpLabel &&
        Checklist.SequenceEqual(other.Checklist);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Title);
        hash.Add(Message);
        hash.Add(IsError);
        hash.Add(ActionLabel);
        hash.Add(CanRetryPrerequisites);
        hash.Add(ContainersRefused);
        hash.Add(HelpUri);
        hash.Add(HelpLabel);
        foreach (var item in Checklist)
            hash.Add(item);
        return hash.ToHashCode();
    }

    private DiscoveryNotice(string title, string message, bool isError, string actionLabel,
        Uri? helpUri, string? helpLabel) : this(title, message, isError, actionLabel)
    {
        HelpUri = helpUri is null ? null : ValidateDocumentationUri(helpUri);
        HelpLabel = helpLabel;
    }

    internal static Uri ValidateDocumentationUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) ||
            !allowedDocumentationHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Help links must use HTTPS and an approved documentation host.", nameof(uri));
        return uri;
    }

    public static DiscoveryNotice Initial(IUiStrings strings) =>
        Notice(strings, "DiscoveryNoticeInitialTitle", "DiscoveryNoticeInitialMessage");

    public static DiscoveryNotice Checking(IUiStrings strings) =>
        Notice(strings, "DiscoveryNoticeCheckingTitle", "DiscoveryNoticeCheckingMessage");

    public static DiscoveryNotice Canceled(IUiStrings strings) =>
        Notice(strings, "DiscoveryNoticeCanceledTitle", "DiscoveryNoticeCanceledMessage", retry: true);

    public static DiscoveryNotice FromEnvironment(IUiStrings strings, RuntimeEnvironment environment) =>
        !environment.MeetsBaseline
            ? Notice(strings, "DiscoveryNoticeUnreviewedTitle", "DiscoveryNoticeUnreviewedMessage", retry: true)
            : environment.Sessions.Count == 0
                ? Notice(strings, "DiscoveryNoticeNoSessionsTitle", "DiscoveryNoticeNoSessionsMessage", retry: true)
                : Notice(strings, "DiscoveryNoticeChooseSessionTitle", "DiscoveryNoticeChooseSessionMessage", retry: true);

    public static DiscoveryNotice FromFailure(IUiStrings strings, Exception error)
    {
        if (error is RuntimePrerequisiteException prerequisite)
            return FromPrerequisites(strings, prerequisite.Report);
        // A policy that turns off WSL containers stops the WSLc client itself, so this is where users meet it first.
        var classified = WslcSdkFailures.Classify(error);
        if (classified == WslcSdkFailure.ContainersBlockedByPolicy &&
            WslcSdkFailureText.MessageKey(classified) is { } reasonKey)
            return Notice(strings, "DiscoveryNoticeContainersBlockedTitle", reasonKey, isError: true, retry: true)
                with { ContainersRefused = true };
        var (title, message) = error switch
        {
            FileNotFoundException or DirectoryNotFoundException or Win32Exception { NativeErrorCode: 2 or 3 } =>
                ("DiscoveryNoticeNotFoundTitle", "DiscoveryNoticeNotFoundMessage"),
            UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } =>
                ("DiscoveryNoticeAccessDeniedTitle", "DiscoveryNoticeAccessDeniedMessage"),
            TimeoutException => ("DiscoveryNoticeTimeoutTitle", "DiscoveryNoticeTimeoutMessage"),
            JsonException or FormatException or InvalidDataException =>
                ("DiscoveryNoticeUnreadableTitle", "DiscoveryNoticeUnreadableMessage"),
            WslcCommandException => ("DiscoveryNoticeRuntimeFailedTitle", "DiscoveryNoticeRuntimeFailedMessage"),
            _ => ("DiscoveryNoticeUnknownTitle", "DiscoveryNoticeUnknownMessage")
        };
        return Notice(strings, title, message, isError: true, retry: true);
    }

    private static DiscoveryNotice Notice(IUiStrings strings, string titleKey, string messageKey,
        bool isError = false, bool retry = false) =>
        new(strings.GetString(titleKey), strings.GetString(messageKey), isError,
            strings.GetString(retry ? "DiscoveryNoticeRetry" : "DiscoveryNoticeDiscover"));

    public static DiscoveryNotice FromPrerequisites(IUiStrings strings, RuntimePrerequisiteReport report)
    {
        var orderedIssues = report.Issues
            .OrderBy(issue => FailurePriority(issue.Failure))
            .ThenBy(issue => (int)issue.Failure)
            .ThenBy(issue => issue.Detail, StringComparer.Ordinal)
            .ThenBy(issue => issue.HResult)
            .ToArray();
        if (orderedIssues.Length == 0)
            throw new ArgumentException("A prerequisite notice requires at least one reported failure.", nameof(report));

        var primary = GuidanceFor(strings, orderedIssues[0]);
        var occurrences = new Dictionary<PrerequisiteFailure, int>();
        var checklist = orderedIssues.Select(issue =>
        {
            var guidance = GuidanceFor(strings, issue);
            var detail = issue.Failure == PrerequisiteFailure.Configuration && issue.Detail is { } configuration
                ? Format(strings, "DiscoveryNoticeConfigurationDetail", configuration)
                : guidance.Message;
            if (issue.HResult is { } code)
            {
                if (WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(code)) is { } known)
                    detail = string.Concat(strings.GetString(known), " ", detail);
                detail = Format(strings, "DiscoveryNoticeWithHResult", detail, code);
            }
            var reportedMissing = !IsNotVerified(issue.Failure);
            occurrences[issue.Failure] = occurrences.GetValueOrDefault(issue.Failure) + 1;
            var statusKey = issue.Failure == PrerequisiteFailure.UnsupportedArchitecture
                ? "PrerequisiteStatusUnavailable"
                : reportedMissing ? "PrerequisiteStatusNeedsAttention" : "PrerequisiteStatusNotVerified";
            return new PrerequisiteChecklistItem(issue.Failure, guidance.Title,
                strings.GetString(statusKey),
                detail, guidance.HelpUri, guidance.HelpLabel, reportedMissing, occurrences[issue.Failure]);
        }).ToArray();

        var canRetry = orderedIssues.All(issue => issue.Failure != PrerequisiteFailure.UnsupportedArchitecture);
        var unavailableOnThisPc = orderedIssues.All(issue =>
            issue.Failure == PrerequisiteFailure.UnsupportedArchitecture);
        var summary = unavailableOnThisPc
            ? strings.GetString("DiscoveryRuntimeUnavailableSummary")
            : checklist.Length == 1
                ? strings.GetString("DiscoveryPrerequisiteChecklistSummaryOne")
                : Format(strings, "DiscoveryPrerequisiteChecklistSummaryMany", checklist.Length);
        return new(strings.GetString(unavailableOnThisPc
                ? "DiscoveryRuntimeUnavailableTitle"
                : "DiscoveryPrerequisiteChecklistTitle"), summary,
            !unavailableOnThisPc, strings.GetString(canRetry ? "DiscoveryNoticeRetry" : "DiscoveryNoticeDiscover"),
            primary.HelpUri, primary.HelpLabel)
        {
            Checklist = checklist,
            CanRetryPrerequisites = canRetry,
            ContainersRefused = orderedIssues.Any(issue =>
                WslcSdkFailures.Classify(issue.HResult) == WslcSdkFailure.ContainersBlockedByPolicy)
        };
    }

    private static bool IsNotVerified(PrerequisiteFailure failure) => failure is
        PrerequisiteFailure.WslVersionUnknown or PrerequisiteFailure.UnknownComponent or
        PrerequisiteFailure.HostProbe or PrerequisiteFailure.WslProbe or PrerequisiteFailure.SdkProbe;

    private static int FailurePriority(PrerequisiteFailure failure) => failure switch
    {
        PrerequisiteFailure.UnsupportedArchitecture => 0,
        PrerequisiteFailure.WslcMissing => 0,
        PrerequisiteFailure.WslMissing => 1,
        PrerequisiteFailure.WslPackageMissing => 2,
        PrerequisiteFailure.PlatformMissing => 3,
        PrerequisiteFailure.WslTooOld => 4,
        PrerequisiteFailure.SdkNeedsUpdate => 5,
        PrerequisiteFailure.Configuration => 6,
        PrerequisiteFailure.WslVersionUnknown => 7,
        PrerequisiteFailure.UnknownComponent => 8,
        PrerequisiteFailure.HostProbe => 9,
        PrerequisiteFailure.WslProbe => 10,
        PrerequisiteFailure.SdkProbe => 11,
        _ => int.MaxValue
    };

    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);

    private static PrerequisiteGuidance GuidanceFor(IUiStrings strings, RuntimePrerequisiteIssue issue)
    {
        var (title, message, uri, help) = issue.Failure switch
        {
            PrerequisiteFailure.UnsupportedArchitecture =>
                ("DiscoveryPrerequisiteUnsupportedArchitectureTitle",
                    "DiscoveryPrerequisiteUnsupportedArchitectureMessage", null, null),
            PrerequisiteFailure.Configuration => ("DiscoveryPrerequisiteConfigurationTitle",
                "DiscoveryPrerequisiteConfigurationMessage", SetupUri, "DiscoveryHelpWslcSetup"),
            PrerequisiteFailure.WslcMissing => ("DiscoveryPrerequisiteWslcMissingTitle",
                "DiscoveryPrerequisiteWslcMissingMessage", SetupUri, "DiscoveryHelpWslcSetup"),
            PrerequisiteFailure.WslMissing => ("DiscoveryPrerequisiteWslMissingTitle",
                "DiscoveryPrerequisiteWslMissingMessage", WslInstallUri, "DiscoveryHelpWslSetup"),
            PrerequisiteFailure.WslVersionUnknown => ("DiscoveryPrerequisiteWslVersionUnknownTitle",
                "DiscoveryPrerequisiteWslVersionUnknownMessage", WslTroubleshootingUri, "DiscoveryHelpWslTroubleshooting"),
            PrerequisiteFailure.WslTooOld => ("DiscoveryPrerequisiteWslTooOldTitle",
                "DiscoveryPrerequisiteWslTooOldMessage", WslCommandsUri, "DiscoveryHelpWslCommands"),
            PrerequisiteFailure.PlatformMissing => ("DiscoveryPrerequisitePlatformMissingTitle",
                "DiscoveryPrerequisitePlatformMissingMessage", WslInstallUri, "DiscoveryHelpWslSetup"),
            PrerequisiteFailure.WslPackageMissing => ("DiscoveryPrerequisiteWslPackageMissingTitle",
                "DiscoveryPrerequisiteWslPackageMissingMessage", WslInstallUri, "DiscoveryHelpWslSetup"),
            PrerequisiteFailure.SdkNeedsUpdate => ("DiscoveryPrerequisiteSdkNeedsUpdateTitle",
                "DiscoveryPrerequisiteSdkNeedsUpdateMessage", StoreUri, "DiscoveryHelpStore"),
            PrerequisiteFailure.UnknownComponent => ("DiscoveryPrerequisiteUnknownComponentTitle",
                "DiscoveryPrerequisiteUnknownComponentMessage", SetupUri, "DiscoveryHelpWslcSetup"),
            PrerequisiteFailure.HostProbe => ("DiscoveryPrerequisiteHostProbeTitle",
                "DiscoveryPrerequisiteHostProbeMessage", WslTroubleshootingUri, "DiscoveryHelpWslTroubleshooting"),
            PrerequisiteFailure.WslProbe => ("DiscoveryPrerequisiteWslProbeTitle",
                "DiscoveryPrerequisiteWslProbeMessage", WslTroubleshootingUri, "DiscoveryHelpWslTroubleshooting"),
            PrerequisiteFailure.SdkProbe => ("DiscoveryPrerequisiteSdkProbeTitle",
                "DiscoveryPrerequisiteSdkProbeMessage", SetupUri, "DiscoveryHelpWslcSetup"),
            _ => ("DiscoveryPrerequisiteFallbackTitle",
                "DiscoveryPrerequisiteFallbackMessage", WslTroubleshootingUri, "DiscoveryHelpWslTroubleshooting")
        };
        return new(strings.GetString(title), strings.GetString(message), uri,
            help is null ? null : strings.GetString(help));
    }

    private sealed record PrerequisiteGuidance(string Title, string Message, Uri? HelpUri, string? HelpLabel);
}
