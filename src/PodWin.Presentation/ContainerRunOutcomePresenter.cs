using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerRunOutcomeSeverity
{
    Informational,
    Success,
    Warning,
    Error
}

public sealed record ContainerRunOutcomePresentation(
    string Title,
    string Message,
    ContainerRunOutcomeSeverity Severity,
    string? ContainerId)
{
    public bool CanCopyContainerId => !string.IsNullOrEmpty(ContainerId);
}

public static class ContainerRunOutcomePresenter
{
    // Bound by the post-run list refresh UI; not an outcome of Run itself.
    public const string PostRunRefreshFailedKey = "ContainerRunPostRunRefreshFailed";

    public static ContainerRunOutcomePresentation Present(
        IUiStrings strings,
        OrdinaryContainerRunResult result)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(result);

        var (titleKey, messageKey, severity) = result.Outcome switch
        {
            OrdinaryContainerRunOutcome.NotStarted =>
                ("ContainerRunOutcomeNotStartedTitle", "ContainerRunOutcomeNotStartedMessage",
                    ContainerRunOutcomeSeverity.Informational),
            OrdinaryContainerRunOutcome.Refused =>
                ("ContainerRunOutcomeRefusedTitle", RefusedMessageKey(result.Failure),
                    ContainerRunOutcomeSeverity.Informational),
            OrdinaryContainerRunOutcome.NotQualified =>
                ("ContainerRunOutcomeNotQualifiedTitle", "ContainerRunOutcomeNotQualifiedMessage",
                    ContainerRunOutcomeSeverity.Informational),
            OrdinaryContainerRunOutcome.ImageChanged =>
                ("ContainerRunOutcomeImageChangedTitle", "ContainerRunOutcomeImageChangedMessage",
                    ContainerRunOutcomeSeverity.Warning),
            OrdinaryContainerRunOutcome.CreateFailed =>
                ("ContainerRunOutcomeCreateFailedTitle", CreateFailureMessageKey(result.Failure),
                    ContainerRunOutcomeSeverity.Error),
            OrdinaryContainerRunOutcome.CreatedStartFailed =>
                ("ContainerRunOutcomeCreatedStartFailedTitle", "ContainerRunOutcomeCreatedStartFailedMessage",
                    ContainerRunOutcomeSeverity.Error),
            OrdinaryContainerRunOutcome.Running =>
                ("ContainerRunOutcomeRunningTitle", "ContainerRunOutcomeRunningMessage",
                    ContainerRunOutcomeSeverity.Success),
            OrdinaryContainerRunOutcome.ExitedQuickly =>
                ("ContainerRunOutcomeExitedQuicklyTitle", ExitedMessageKey(result.ExitCode),
                    ContainerRunOutcomeSeverity.Warning),
            OrdinaryContainerRunOutcome.Unknown =>
                ("ContainerRunOutcomeUnknownTitle", "ContainerRunOutcomeUnknownMessage",
                    ContainerRunOutcomeSeverity.Warning),
            _ => throw new ArgumentOutOfRangeException(
                nameof(result), result.Outcome, "Unknown ordinary Run outcome.")
        };

        var message = result.Outcome == OrdinaryContainerRunOutcome.ExitedQuickly &&
                result.ExitCode is { } exitCode
            ? string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString(messageKey),
                exitCode)
            : strings.GetString(messageKey);
        if (WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(result.NativeHResult)) is { } reasonKey)
            message = string.Concat(message, " ", strings.GetString(reasonKey));
        if (!string.IsNullOrEmpty(result.ContainerId))
            message = string.Concat(
                message,
                " ",
                string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString("ContainerRunOutcomeContainerId"),
                    result.ContainerId));

        return new(
            strings.GetString(titleKey),
            message,
            severity,
            result.ContainerId);
    }

    private static string RefusedMessageKey(OrdinaryContainerRunFailure failure) => failure switch
    {
        OrdinaryContainerRunFailure.OwnerBusy => "ContainerRunOutcomeRefusedOwnerBusyMessage",
        OrdinaryContainerRunFailure.StalePlan => "ContainerRunOutcomeRefusedStalePlanMessage",
        OrdinaryContainerRunFailure.SessionUnavailable => "ContainerRunOutcomeRefusedSessionUnavailableMessage",
        OrdinaryContainerRunFailure.CapabilityUnavailable => "ContainerRunOutcomeRefusedCapabilityUnavailableMessage",
        OrdinaryContainerRunFailure.Unclassified => "ContainerRunOutcomeRefusedUnclassifiedMessage",
        _ => "ContainerRunOutcomeRefusedMessage"
    };

    private static string CreateFailureMessageKey(OrdinaryContainerRunFailure failure) => failure switch
    {
        OrdinaryContainerRunFailure.NameConflict => "ContainerRunOutcomeCreateNameConflictMessage",
        OrdinaryContainerRunFailure.PortConflict => "ContainerRunOutcomeCreatePortConflictMessage",
        _ => "ContainerRunOutcomeCreateFailedMessage"
    };

    private static string ExitedMessageKey(int? exitCode) => exitCode.HasValue
        ? "ContainerRunOutcomeExitedQuicklyCodeMessage"
        : "ContainerRunOutcomeExitedQuicklyMessage";
}
