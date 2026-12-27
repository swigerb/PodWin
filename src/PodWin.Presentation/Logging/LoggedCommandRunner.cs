using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PodWin.Core;

namespace PodWin.Presentation.Logging;

/// <summary>The groups of WSLc commands that PodWin knows. Any other word is <see cref="Other"/>.</summary>
public enum WslcCommandArea { Other, Container, Image, Volume, Network, System, Info }

/// <summary>The WSLc commands that PodWin knows. Any other word is <see cref="Other"/>.</summary>
public enum WslcCommandVerb
{
    Other, List, Inspect, Create, Run, Start, Stop, Kill, Restart, Remove, Prune, Logs, Stats, Exec, Cp, Connect, Disconnect, Events
}

/// <summary>
/// Logs which kind of WSLc command ran, how long it took and its exit code. When WSLc refuses a command, its error text goes
/// to the log through <see cref="WslcErrorText"/>. What it prints as a result is not looked at.
/// </summary>
public sealed class LoggedCommandRunner(ICommandRunner inner, OperationLog log) : ICommandRunner
{
    public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var (area, verb) = Classify(arguments);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await inner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
            var elapsed = Elapsed(started);
            log.CommandCompleted(result.ExitCode == 0 ? LogLevel.Debug : LogLevel.Warning, area, verb, elapsed, result.ExitCode);
            if (result.ExitCode != 0 && HasOwnErrorText(area, verb) &&
                WslcErrorText.ForArguments(arguments).Clean(result.StandardError) is { } text)
                log.CommandRefused(area, verb, result.ExitCode, text);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var elapsed = Elapsed(started);
            log.CommandCanceled(area, verb, elapsed);
            throw;
        }
        catch (Exception exception)
        {
            var elapsed = Elapsed(started);
            log.CommandFailed(exception, area, verb, elapsed, exception.HResult);
            throw;
        }
    }

    // The error output of these commands can be the output of the container. A Run logs its own error, because only the Run knows
    // the environment values that have to be taken out. The words of a command that PodWin doesn't know here stay out too.
    private static bool HasOwnErrorText(WslcCommandArea area, WslcCommandVerb verb) => verb switch
    {
        WslcCommandVerb.Logs or WslcCommandVerb.Exec or WslcCommandVerb.Run => false,
        WslcCommandVerb.Create => area != WslcCommandArea.Container,
        WslcCommandVerb.Other => area == WslcCommandArea.Info,
        _ => true
    };

    internal static (WslcCommandArea Area, WslcCommandVerb Verb) Classify(IReadOnlyList<string> arguments)
    {
        // "--session <name>" comes first when there is one. The name is stepped over, never read.
        var index = arguments.Count > 0 && arguments[0] == "--session" ? 2 : 0;
        var area = Word<WslcCommandArea>(arguments, index);
        return area is WslcCommandArea.Other or WslcCommandArea.Info
            ? (area, WslcCommandVerb.Other)
            : (area, Word<WslcCommandVerb>(arguments, index + 1));
    }

    private static T Word<T>(IReadOnlyList<string> arguments, int index) where T : struct, Enum
    {
        if (index >= arguments.Count)
            return default;
        foreach (var member in Enum.GetValues<T>())
            if (string.Equals(member.ToString(), arguments[index], StringComparison.OrdinalIgnoreCase))
                return member;
        return default;
    }

    private static long Elapsed(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
