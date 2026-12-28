using PodWin.Core;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>Which event this is: when it happened, in which PodWin process, and its number in that process.</summary>
public sealed record LogEntryKey(DateTimeOffset Timestamp, int ProcessId, long Sequence);

/// <summary>The part of the work that an entry is from.</summary>
public enum LogEntrySource { PodWin, Run, Wslc }

/// <summary>
/// One line of the local log, read back. Every text in it went through <see cref="WslcErrorText"/> again, because the file can
/// come from an older PodWin, or somebody can have changed it.
/// </summary>
public sealed record LogEntry(LogEntryKey Key, LogEventLevel Level, string Template, string Message)
{
    public LogEntrySource Source { get; init; }

    /// <summary>The step of the Run or of the WSLc work, by the name of its enum member, or nothing.</summary>
    public RunLogStage? Stage { get; init; }
    public WslcSdkWork? Work { get; init; }

    /// <summary>The kind of WSLc command, such as "container list", or nothing.</summary>
    public string? Command { get; init; }

    /// <summary>The name of the event in diagnostics.log, or nothing.</summary>
    public string? Operation { get; init; }
    public OrdinaryContainerRunFailure? Failure { get; init; }
    public int? HResult { get; init; }
    public int? ExitCode { get; init; }

    /// <summary>What WSLc said about the failure, or nothing.</summary>
    public string? WslcMessage { get; init; }

    /// <summary>The exception on several lines: type, code, message and the methods it went through, or nothing.</summary>
    public string? Exception { get; init; }

    public bool IsProblem => Level >= LogEventLevel.Warning;
}
