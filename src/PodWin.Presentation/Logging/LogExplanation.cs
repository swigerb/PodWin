using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation.Logging;

/// <summary>
/// What an entry of the log means in plain words. It names a cause only when PodWin knows it. Otherwise it says that it
/// doesn't, and the words of WSLc and the code stand for themselves.
/// </summary>
internal static class LogExplanation
{
    internal static string Step(LogEntry entry, IUiStrings strings) => entry switch
    {
        { Stage: { } stage } => strings.GetString($"LogStep{stage}"),
        { Work: { } work } => strings.GetString($"LogStep{work}"),
        { Command: { } command } => Format(strings, "LogStepCommand", command),
        { Operation: { } operation } => Format(strings, "LogStepEvent", operation),
        { Source: LogEntrySource.Run } => strings.GetString("LogStepRun"),
        _ => strings.GetString("LogStepPodWin")
    };

    internal static string? Cause(LogEntry entry, IUiStrings strings) =>
        Keys(entry).Cause is { } key ? strings.GetString(key) : null;

    /// <summary>What the person can do next, or nothing when the cause says it already or nothing is wrong.</summary>
    internal static string? NextStep(LogEntry entry, IUiStrings strings) =>
        Keys(entry).Next is { } key ? strings.GetString(key) : null;

    internal static string? Code(LogEntry entry, IUiStrings strings) => entry switch
    {
        { HResult: { } code } => Format(strings, IsKnown(entry) ? "LogCodeKnown" : "LogCodeUnknown", CodeText(code)),
        { ExitCode: { } exitCode } => Format(strings, "LogCodeExit", exitCode.ToString(CultureInfo.InvariantCulture)),
        _ => null
    };

    private static string CodeText(int code) => code < 0
        ? string.Create(CultureInfo.InvariantCulture, $"0x{code:X8}")
        : code.ToString(CultureInfo.InvariantCulture);

    // Zero and up is no error code of Windows, so there is nothing to be unknown about it.
    private static bool IsKnown(LogEntry entry) =>
        entry.HResult >= 0 || WslcSdkFailures.Classify(entry.HResult) != WslcSdkFailure.None || Of(entry.Failure) is not null;

    private static (string? Cause, string? Next) Keys(LogEntry entry)
    {
        if (!entry.IsProblem)
            return default;
        // These messages already say what to do.
        if (WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(entry.HResult)) is { } reason)
            return (reason, null);
        if (Of(entry.Failure) is { } known)
            return known;
        return entry switch
        {
            { WslcMessage: not null } => ("LogCauseWslcRefused", "LogNextWslcWords"),
            { Template: LogTemplates.CommandCompleted } => ("LogCauseCommand", "LogNextNeighbors"),
            { Template: LogTemplates.Unhandled or LogTemplates.UnobservedTask } => ("LogCausePodWin", "LogNextReport"),
            { Source: LogEntrySource.Run, Stage: null } => ("LogCauseUnknown", "LogNextNeighbors"),
            _ => ("LogCauseUnknown", "LogNextReport")
        };
    }

    private static (string Cause, string Next)? Of(OrdinaryContainerRunFailure? failure) => failure switch
    {
        OrdinaryContainerRunFailure.SessionUnavailable => ("LogCauseSessionUnavailable", "LogNextSession"),
        OrdinaryContainerRunFailure.OwnerBusy => ("LogCauseBusy", "LogNextLater"),
        OrdinaryContainerRunFailure.StalePlan => ("LogCauseStale", "LogNextReview"),
        OrdinaryContainerRunFailure.CapabilityUnavailable => ("LogCauseCapability", "LogNextEnvironment"),
        OrdinaryContainerRunFailure.ImageMissing => ("LogCauseImageMissing", "LogNextPull"),
        OrdinaryContainerRunFailure.ImageChanged => ("LogCauseImageChanged", "LogNextReview"),
        OrdinaryContainerRunFailure.NameConflict => ("LogCauseName", "LogNextName"),
        OrdinaryContainerRunFailure.PortConflict or OrdinaryContainerRunFailure.PortRefused => ("LogCausePort", "LogNextPort"),
        OrdinaryContainerRunFailure.SessionLost => ("LogCauseSessionLost", "LogNextContainers"),
        OrdinaryContainerRunFailure.MountRefused => ("LogCauseFolder", "LogNextReview"),
        OrdinaryContainerRunFailure.PrivateFileUnavailable => ("LogCausePrivateFile", "LogNextDisk"),
        OrdinaryContainerRunFailure.SettingsRefused => ("LogCauseSettings", "LogNextReview"),
        _ => null
    };

    private static string Format(IUiStrings strings, string key, string value) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), value);
}
