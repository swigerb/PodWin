using System.Collections.Frozen;

namespace PodWin.Presentation.Logging;

/// <summary>
/// Every sentence that the local log can hold. The safe filter drops the text of any event whose template is not here, so a
/// message that somebody builds from runtime text can't reach the file or the viewer.
/// </summary>
internal static class LogTemplates
{
    internal const string DiscoveryCompleted = "Runtime discovery completed.";
    internal const string DiscoveryFailed = "Runtime discovery failed. HResult={HResult}.";
    internal const string Started = "PodWin started.";
    internal const string Stopping = "PodWin is exiting with code {ExitCode}.";
    internal const string Unhandled = "Unhandled exception: {Operation}.";
    internal const string UnobservedTask = "A background task failed and nothing observed it.";
    internal const string Mirrored = "Diagnostic event {Operation}. Code={Code}.";
    internal const string MirroredWithoutCode = "Diagnostic event {Operation}.";
    internal const string CommandCompleted = "WSLc command {Area} {Verb} finished in {ElapsedMs} ms. ExitCode={ExitCode}.";
    internal const string CommandRefused = "WSLc command {Area} {Verb} ended with ExitCode={ExitCode}. WSLc said: {WslcMessage}";
    internal const string CommandFailed = "WSLc command {Area} {Verb} failed after {ElapsedMs} ms. HResult={HResult}.";
    internal const string CommandCanceled = "WSLc command {Area} {Verb} was canceled after {ElapsedMs} ms.";
    internal const string RunRequested = "Run requested. Route={Route} Image={Image} Container={Container}.";
    internal const string RunStageCompleted = "Run stage {Stage} finished in {ElapsedMs} ms. Route={Route}.";
    internal const string RunStageFailed = "Run stage {Stage} failed. Route={Route} Failure={Failure} HResult={HResult}.";
    internal const string RunStageRefused =
        "Run stage {Stage} failed. Route={Route} Failure={Failure} HResult={HResult}. WSLc said: {WslcMessage}";
    internal const string RunFollowUpFailed = "Run stage {Stage} failed. HResult={HResult}.";
    internal const string SdkOperationCompleted = "WSLc operation {Work} finished.";
    internal const string SdkOperationFailed = "WSLc operation {Work} failed. HResult={HResult}. WSLc said: {WslcMessage}";
    internal const string RunFinished = "Run finished. Outcome={Outcome} Failure={Failure}.";
    internal const string RunFinishedWithExitCode = "Run finished. Outcome={Outcome} Failure={Failure} ExitCode={ExitCode}.";
    internal const string RunFinishedWithHResult = "Run finished. Outcome={Outcome} Failure={Failure} HResult={HResult}.";

    /// <summary>What an event of any other origin becomes: where it came from and its number, never its text.</summary>
    internal const string Unlisted = "Event {EventNumber} from {SourceContext}.";

    internal static readonly FrozenSet<string> All = new[]
    {
        DiscoveryCompleted, DiscoveryFailed, Started, Stopping, Unhandled, UnobservedTask, Mirrored, MirroredWithoutCode,
        CommandCompleted, CommandRefused, CommandFailed, CommandCanceled, RunRequested, RunStageCompleted, RunStageFailed, RunStageRefused,
        RunFollowUpFailed, SdkOperationCompleted, SdkOperationFailed, RunFinished, RunFinishedWithExitCode, RunFinishedWithHResult
    }.ToFrozenSet(StringComparer.Ordinal);
}
