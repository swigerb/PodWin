using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.Core;

namespace PodWin.Presentation.Logging;

/// <summary>The steps of a Run, in the order in which they happen.</summary>
public enum RunLogStage
{
    Validate,
    ListImages,
    Create,
    ReadId,
    Start,
    Observe,
    Refresh,
    Inspect
}

/// <summary>The WSLc work that PodWin does through the SDK, apart from a Run.</summary>
public enum WslcSdkWork
{
    StartSession,
    EndSession,
    PullImage,
    LoadImage
}

/// <summary>
/// What PodWin's own code writes to the local log. The parameters are numbers, enum members and exceptions. The texts are
/// the image reference and the container name of a Run, and what WSLc said about a failure, after <see cref="WslcErrorText"/>
/// took the private parts out.
/// </summary>
public sealed partial class OperationLog(ILogger<OperationLog> logger)
{
    /// <summary>A log that goes nowhere, for a composition without one.</summary>
    public static OperationLog None { get; } = new(NullLogger<OperationLog>.Instance);

    /// <summary>Stands in for the words of WSLc when it gave none.</summary>
    internal const string NoText = "(nothing)";

    private readonly ILogger logger = logger;

    public void Unhandled(DiagnosticEvent operation, Exception? exception) => LogUnhandled(exception, operation);

    /// <summary>Does the work and logs how it ended. The result and the exception go on unchanged.</summary>
    public void Watch(WslcSdkWork work, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            action();
            LogSdkOperationCompleted(work);
        }
        catch (Exception exception)
        {
            SdkOperationFailed(work, exception);
            throw;
        }
    }

    /// <summary>Starts work that <see cref="WatchAsync"/> follows, and logs a failure to start it. The exception goes on unchanged.</summary>
    public T Begin<T>(WslcSdkWork work, Func<T> start)
    {
        ArgumentNullException.ThrowIfNull(start);
        try
        {
            return start();
        }
        catch (Exception exception)
        {
            SdkOperationFailed(work, exception);
            throw;
        }
    }

    /// <inheritdoc cref="Watch(WslcSdkWork, Action)"/>
    public async Task WatchAsync(WslcSdkWork work, Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        try
        {
            await task.ConfigureAwait(false);
            LogSdkOperationCompleted(work);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            SdkOperationFailed(work, exception);
            throw;
        }
    }

    private void SdkOperationFailed(WslcSdkWork work, Exception exception)
    {
        var text = WslcErrorText.General.Clean(exception.Message) ?? NoText;
        LogSdkOperationFailed(exception, work, exception.HResult, text);
    }

    public void RunFinished(OrdinaryContainerRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var level = result.Outcome is OrdinaryContainerRunOutcome.Running or OrdinaryContainerRunOutcome.ExitedQuickly or
            OrdinaryContainerRunOutcome.NotStarted ? LogLevel.Information : LogLevel.Warning;
        if (result.NativeHResult is { } hresult)
            LogRunFinishedWithHResult(level, result.Outcome, result.Failure, hresult);
        else if (result.ExitCode is { } exitCode)
            LogRunFinishedWithExitCode(level, result.Outcome, result.Failure, exitCode);
        else
            LogRunFinished(level, result.Outcome, result.Failure);
    }

    internal void Mirror(DiagnosticEvent operation, int? code)
    {
        var level = LevelOf(operation);
        if (code is { } number)
            LogMirrored(level, operation, number);
        else
            LogMirroredWithoutCode(level, operation);
    }

    private static LogLevel LevelOf(DiagnosticEvent operation) => operation switch
    {
        DiagnosticEvent.UiCrash or DiagnosticEvent.ProcessCrash or DiagnosticEvent.StartupCrash => LogLevel.Critical,
        DiagnosticEvent.DiscoveryFailed or DiagnosticEvent.ShutdownFailed or DiagnosticEvent.ShutdownServicesTimedOut or
            DiagnosticEvent.SandboxNotificationFailed or DiagnosticEvent.SandboxExpiryFailed or
            DiagnosticEvent.SandboxExecutionFailed or DiagnosticEvent.PlacementSaveFailed or
            DiagnosticEvent.SettingsMigrationFailed or DiagnosticEvent.SandboxStorageInventoryFailed or
            DiagnosticEvent.SandboxStorageRemovalIncomplete or DiagnosticEvent.SandboxStorageRemovalFailed or
            DiagnosticEvent.SessionCreateRefused or DiagnosticEvent.SessionVmUnavailable or
            DiagnosticEvent.AgentSandboxCreateFailed or DiagnosticEvent.AgentSandboxNetworkPolicyRejected or
            DiagnosticEvent.ShellNotFound or DiagnosticEvent.ShellStartFailed or DiagnosticEvent.ShellConnectionLost or
            DiagnosticEvent.ShellNoBroker or DiagnosticEvent.ShellTerminalNotStarted or DiagnosticEvent.ShellRefused or
            DiagnosticEvent.ShellUnavailable or DiagnosticEvent.ContainerCopyFromRefused or
            DiagnosticEvent.ContainerCopyFromFailed or DiagnosticEvent.ContainerCopyToRefused or
            DiagnosticEvent.ContainerCopyToFailed or DiagnosticEvent.ContainerRunRefused or
            DiagnosticEvent.ContainerRunImageCheckFailed or DiagnosticEvent.ContainerRunSettingsRefused or
            DiagnosticEvent.ContainerRunCreateFailed or DiagnosticEvent.ContainerRunCreateUnknown or
            DiagnosticEvent.ContainerRunStartFailed or DiagnosticEvent.ContainerRunStateUnknown => LogLevel.Warning,
        _ => LogLevel.Information
    };

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = LogTemplates.Started)]
    public partial void Started();

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = LogTemplates.Stopping)]
    public partial void Stopping(int exitCode);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Critical, Message = LogTemplates.Unhandled)]
    private partial void LogUnhandled(Exception? exception, DiagnosticEvent operation);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Error, Message = LogTemplates.UnobservedTask)]
    public partial void UnobservedTask(Exception exception);

    [LoggerMessage(EventId = 2005, Message = LogTemplates.Mirrored)]
    private partial void LogMirrored(LogLevel level, DiagnosticEvent operation, int code);

    [LoggerMessage(EventId = 2006, Message = LogTemplates.MirroredWithoutCode)]
    private partial void LogMirroredWithoutCode(LogLevel level, DiagnosticEvent operation);

    [LoggerMessage(EventId = 2101, Message = LogTemplates.CommandCompleted)]
    internal partial void CommandCompleted(LogLevel level, WslcCommandArea area, WslcCommandVerb verb, long elapsedMs, int exitCode);

    [LoggerMessage(EventId = 2104, Level = LogLevel.Error, Message = LogTemplates.CommandRefused)]
    internal partial void CommandRefused(WslcCommandArea area, WslcCommandVerb verb, int exitCode, string wslcMessage);

    [LoggerMessage(EventId = 2105, Level = LogLevel.Information, Message = LogTemplates.SdkOperationCompleted)]
    private partial void LogSdkOperationCompleted(WslcSdkWork work);

    [LoggerMessage(EventId = 2106, Level = LogLevel.Error, Message = LogTemplates.SdkOperationFailed)]
    private partial void LogSdkOperationFailed(Exception exception, WslcSdkWork work, int hresult, string wslcMessage);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Error, Message = LogTemplates.CommandFailed)]
    internal partial void CommandFailed(Exception exception, WslcCommandArea area, WslcCommandVerb verb, long elapsedMs, int hresult);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Debug, Message = LogTemplates.CommandCanceled)]
    internal partial void CommandCanceled(WslcCommandArea area, WslcCommandVerb verb, long elapsedMs);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Information, Message = LogTemplates.RunRequested)]
    internal partial void RunRequested(OrdinaryRunRoute route, string image, string container);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Debug, Message = LogTemplates.RunStageCompleted)]
    internal partial void RunStageCompleted(RunLogStage stage, long elapsedMs, OrdinaryRunRoute route);

    [LoggerMessage(EventId = 2203, Level = LogLevel.Error, Message = LogTemplates.RunStageFailed)]
    internal partial void RunStageFailed(
        Exception exception, RunLogStage stage, OrdinaryRunRoute route, OrdinaryContainerRunFailure failure, int hresult);

    [LoggerMessage(EventId = 2208, Level = LogLevel.Error, Message = LogTemplates.RunStageRefused)]
    internal partial void RunStageRefused(Exception exception, RunLogStage stage, OrdinaryRunRoute route,
        OrdinaryContainerRunFailure failure, int hresult, string wslcMessage);

    [LoggerMessage(EventId = 2204, Level = LogLevel.Warning, Message = LogTemplates.RunFollowUpFailed)]
    internal partial void RunFollowUpFailed(Exception exception, RunLogStage stage, int hresult);

    [LoggerMessage(EventId = 2205, Message = LogTemplates.RunFinished)]
    private partial void LogRunFinished(LogLevel level, OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure);

    [LoggerMessage(EventId = 2206, Message = LogTemplates.RunFinishedWithExitCode)]
    private partial void LogRunFinishedWithExitCode(
        LogLevel level, OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure, int exitCode);

    [LoggerMessage(EventId = 2207, Message = LogTemplates.RunFinishedWithHResult)]
    private partial void LogRunFinishedWithHResult(
        LogLevel level, OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure, int hresult);
}
