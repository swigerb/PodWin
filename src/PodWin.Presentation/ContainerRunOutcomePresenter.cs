using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>Turns a container run into the operation half of a result. <see cref="OutcomeRule"/> adds the list read.</summary>
public static class ContainerRunOutcomePresenter
{
    public static OperationReport Report(IUiStrings strings, OrdinaryContainerRunResult result)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(result);

        var (outcome, titleKey, messageKey, nothingChanged) = result.Outcome switch
        {
            OrdinaryContainerRunOutcome.NotStarted => (OperationResult.NotStarted,
                "ContainerRunOutcomeNotStartedTitle", "ContainerRunOutcomeNotStartedMessage", true),
            OrdinaryContainerRunOutcome.Refused => (OperationResult.NotStarted,
                "ContainerRunOutcomeRefusedTitle", RefusedMessageKey(result.Failure), true),
            OrdinaryContainerRunOutcome.NotQualified => (OperationResult.NotStarted,
                "ContainerRunOutcomeNotQualifiedTitle", "ContainerRunOutcomeNotQualifiedMessage", true),
            OrdinaryContainerRunOutcome.ImageChanged => (OperationResult.NeedsAttention,
                "ContainerRunOutcomeImageChangedTitle", "ContainerRunOutcomeImageChangedMessage", true),
            OrdinaryContainerRunOutcome.CreateFailed => (OperationResult.Failed,
                "ContainerRunOutcomeCreateFailedTitle", CreateFailureMessageKey(result.Failure),
                result.Failure is OrdinaryContainerRunFailure.NameConflict or OrdinaryContainerRunFailure.PortConflict
                    or OrdinaryContainerRunFailure.PrivateFileUnavailable),
            OrdinaryContainerRunOutcome.CreatedStartFailed => (OperationResult.Failed,
                "ContainerRunOutcomeCreatedStartFailedTitle", "ContainerRunOutcomeCreatedStartFailedMessage", false),
            OrdinaryContainerRunOutcome.Running => (OperationResult.Succeeded,
                "ContainerRunOutcomeRunningTitle", "ContainerRunOutcomeRunningMessage", false),
            OrdinaryContainerRunOutcome.ExitedQuickly => (OperationResult.NeedsAttention,
                "ContainerRunOutcomeExitedQuicklyTitle", ExitedMessageKey(result.ExitCode), false),
            OrdinaryContainerRunOutcome.Unknown => (OperationResult.Unknown,
                "ContainerRunOutcomeUnknownTitle", "ContainerRunOutcomeUnknownMessage", false),
            _ => throw new ArgumentOutOfRangeException(
                nameof(result), result.Outcome, "Unknown ordinary Run outcome.")
        };

        var message = result.Outcome == OrdinaryContainerRunOutcome.ExitedQuickly &&
                result.ExitCode is { } exitCode
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString(messageKey), exitCode)
            : strings.GetString(messageKey);
        if (WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(result.NativeHResult)) is { } reasonKey)
            message = string.Concat(message, " ", strings.GetString(reasonKey));
        if (!string.IsNullOrEmpty(result.ContainerId))
            message = string.Concat(message, " ", string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunOutcomeContainerId"), result.ContainerId));

        return new(outcome, strings.GetString(titleKey), message, nothingChanged);
    }

    public static InventoryRefresh Refresh(ContainerRunPostRun postRun) => postRun switch
    {
        ContainerRunPostRun.Refreshed => InventoryRefresh.Succeeded,
        ContainerRunPostRun.RefreshFailed => InventoryRefresh.Failed,
        _ => InventoryRefresh.NotRun
    };

    private static string RefusedMessageKey(OrdinaryContainerRunFailure failure) => failure switch
    {
        OrdinaryContainerRunFailure.OwnerBusy => "ContainerRunOutcomeRefusedOwnerBusyMessage",
        OrdinaryContainerRunFailure.StalePlan => "ContainerRunOutcomeRefusedStalePlanMessage",
        OrdinaryContainerRunFailure.MountRefused => "ContainerRunOutcomeRefusedMountMessage",
        OrdinaryContainerRunFailure.PortRefused => "ContainerRunOutcomeRefusedPortMessage",
        OrdinaryContainerRunFailure.SessionUnavailable => "ContainerRunOutcomeRefusedSessionUnavailableMessage",
        OrdinaryContainerRunFailure.CapabilityUnavailable => "ContainerRunOutcomeRefusedCapabilityUnavailableMessage",
        OrdinaryContainerRunFailure.Unclassified => "ContainerRunOutcomeRefusedUnclassifiedMessage",
        _ => "ContainerRunOutcomeRefusedMessage"
    };

    private static string CreateFailureMessageKey(OrdinaryContainerRunFailure failure) => failure switch
    {
        OrdinaryContainerRunFailure.NameConflict => "ContainerRunOutcomeCreateNameConflictMessage",
        OrdinaryContainerRunFailure.PortConflict => "ContainerRunOutcomeCreatePortConflictMessage",
        OrdinaryContainerRunFailure.PrivateFileUnavailable => "ContainerRunOutcomeCreatePrivateFileMessage",
        _ => "ContainerRunOutcomeCreateFailedMessage"
    };

    private static string ExitedMessageKey(int? exitCode) => exitCode.HasValue
        ? "ContainerRunOutcomeExitedQuicklyCodeMessage"
        : "ContainerRunOutcomeExitedQuicklyMessage";
}
