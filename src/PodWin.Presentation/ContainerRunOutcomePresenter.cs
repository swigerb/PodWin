using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>Turns a container run into the operation half of a result. <see cref="OutcomeRule"/> adds the list read.</summary>
public static class ContainerRunOutcomePresenter
{
    /// <param name="trace">What the list says about the container of a Run that did not end cleanly, when it was read.</param>
    public static OperationReport Report(IUiStrings strings, OrdinaryContainerRunResult result, ContainerRunTrace? trace = null)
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
                    or OrdinaryContainerRunFailure.ImageMissing or OrdinaryContainerRunFailure.PrivateFileUnavailable),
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

        // WSLc reported an error, and yet a container with the name appeared. Neither "created" nor "not created" is proven.
        var state = trace?.State ?? ContainerRunTraceState.NotNeeded;
        // A proven refusal needs no list, except that a name can be taken by a container that the list doesn't have.
        if (nothingChanged &&
            !(result.Failure == OrdinaryContainerRunFailure.NameConflict && state == ContainerRunTraceState.NoMatch))
            state = ContainerRunTraceState.NotNeeded;
        if (result.Outcome == OrdinaryContainerRunOutcome.CreateFailed && state == ContainerRunTraceState.NewMatch)
            (outcome, titleKey, messageKey) = (OperationResult.Unknown,
                "ContainerRunOutcomeMayBeCreatedTitle", "ContainerRunOutcomeCreateReportedErrorMessage");

        var message = result.Outcome == OrdinaryContainerRunOutcome.ExitedQuickly &&
                result.ExitCode is { } exitCode
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString(messageKey), exitCode)
            : strings.GetString(messageKey);
        // A policy or an update that is needed says all that a person can do, so that refusal stays without a number.
        var refusalKey = WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(result.NativeHResult));
        if (refusalKey is { } reasonKey)
            message = string.Concat(message, " ", strings.GetString(reasonKey));
        else if (ReasonKey(result) is { } resultReasonKey)
            message = string.Concat(message, " ", strings.GetString(resultReasonKey));
        // The step and the number stay beside any other cause that PodWin can name, so that a report has all that WSLc gave.
        if (result.FailedStep is { } step)
            message = string.Concat(message, " ", string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunOutcomeFailedStep"), strings.GetString(StepKey(step))));
        if (refusalKey is null && result.NativeHResult < 0)
            message = string.Concat(message, " ", string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunOutcomeErrorCode"),
                string.Create(CultureInfo.InvariantCulture, $"0x{result.NativeHResult:X8}")));
        if (TraceKey(state) is { } traceKey)
            message = string.Concat(message, " ", strings.GetString(traceKey));
        if (!string.IsNullOrEmpty(result.ContainerId))
            message = string.Concat(message, " ", string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunOutcomeContainerId"), result.ContainerId));
        // The words of WSLc stand on their own line, whole and after what PodWin says about them.
        if (!string.IsNullOrEmpty(result.WslcMessage))
            message = string.Concat(message, Environment.NewLine, string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunOutcomeWslcSaid"), result.WslcMessage));

        return new(outcome, strings.GetString(titleKey), message, nothingChanged);
    }

    public static InventoryRefresh Refresh(ContainerRunPostRun postRun) => postRun switch
    {
        ContainerRunPostRun.Refreshed => InventoryRefresh.Succeeded,
        ContainerRunPostRun.RefreshFailed => InventoryRefresh.Failed,
        _ => InventoryRefresh.NotRun
    };

    private static string? TraceKey(ContainerRunTraceState state) => state switch
    {
        ContainerRunTraceState.NotRead => "ContainerRunOutcomeTraceNotRead",
        ContainerRunTraceState.NoMatch => "ContainerRunOutcomeTraceNone",
        ContainerRunTraceState.OlderMatch => "ContainerRunOutcomeTraceOlder",
        ContainerRunTraceState.NewMatch => "ContainerRunOutcomeTraceNew",
        _ => null
    };

    private static string? ReasonKey(OrdinaryContainerRunResult result) => (result.Outcome, result.Failure, result.ExitCode) switch
    {
        (OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.PortConflict, _) =>
            "ContainerRunOutcomeStartPortConflictReason",
        (OrdinaryContainerRunOutcome.ExitedQuickly, _, 0) => "ContainerRunOutcomeExitedQuicklyZeroReason",
        _ => null
    };

    // The names of the steps in the log viewer, so that the result and its log entry say the same.
    private static string StepKey(OrdinaryContainerRunStep step) => step switch
    {
        OrdinaryContainerRunStep.ListImages => "LogStepListImages",
        OrdinaryContainerRunStep.Create => "LogStepCreate",
        OrdinaryContainerRunStep.ReadId => "LogStepReadId",
        OrdinaryContainerRunStep.Start => "LogStepStart",
        OrdinaryContainerRunStep.Observe => "LogStepObserve",
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Unknown step of a Run.")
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
        OrdinaryContainerRunFailure.SettingsRefused => "ContainerRunOutcomeRefusedSettingsMessage",
        _ => "ContainerRunOutcomeRefusedMessage"
    };

    private static string CreateFailureMessageKey(OrdinaryContainerRunFailure failure) => failure switch
    {
        OrdinaryContainerRunFailure.NameConflict => "ContainerRunOutcomeCreateNameConflictMessage",
        OrdinaryContainerRunFailure.PortConflict => "ContainerRunOutcomeCreatePortConflictMessage",
        OrdinaryContainerRunFailure.ImageMissing => "ContainerRunOutcomeCreateImageMissingMessage",
        OrdinaryContainerRunFailure.PrivateFileUnavailable => "ContainerRunOutcomeCreatePrivateFileMessage",
        _ => "ContainerRunOutcomeCreateFailedMessage"
    };

    private static string ExitedMessageKey(int? exitCode) => exitCode.HasValue
        ? "ContainerRunOutcomeExitedQuicklyCodeMessage"
        : "ContainerRunOutcomeExitedQuicklyMessage";
}
