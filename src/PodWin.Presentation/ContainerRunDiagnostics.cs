using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The diagnostics event of a Run that did not end with a running container. The event names the step that failed and the log adds
/// the numeric error, so no container or image name, ID, path, argument, value or runtime text can reach the log.
/// </summary>
public static class ContainerRunDiagnostics
{
    /// <summary>The event of a result, or null when there is nothing to diagnose: it runs, or it was never asked for.</summary>
    public static DiagnosticEvent? EventFor(OrdinaryContainerRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Outcome switch
        {
            OrdinaryContainerRunOutcome.NotStarted or OrdinaryContainerRunOutcome.Running => null,
            OrdinaryContainerRunOutcome.Refused => result.Failure switch
            {
                OrdinaryContainerRunFailure.Unclassified => DiagnosticEvent.ContainerRunImageCheckFailed,
                OrdinaryContainerRunFailure.SettingsRefused => DiagnosticEvent.ContainerRunSettingsRefused,
                _ => DiagnosticEvent.ContainerRunRefused
            },
            OrdinaryContainerRunOutcome.NotQualified or OrdinaryContainerRunOutcome.ImageChanged =>
                DiagnosticEvent.ContainerRunRefused,
            OrdinaryContainerRunOutcome.CreateFailed => DiagnosticEvent.ContainerRunCreateFailed,
            OrdinaryContainerRunOutcome.CreatedStartFailed => DiagnosticEvent.ContainerRunStartFailed,
            OrdinaryContainerRunOutcome.ExitedQuickly => DiagnosticEvent.ContainerRunExitedQuickly,
            // With an ID the container exists and its start or its state is unknown. Without one, so is its creation.
            OrdinaryContainerRunOutcome.Unknown => result.ContainerId is null
                ? DiagnosticEvent.ContainerRunCreateUnknown
                : DiagnosticEvent.ContainerRunStateUnknown,
            _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, "Unknown ordinary Run outcome.")
        };
    }
}
