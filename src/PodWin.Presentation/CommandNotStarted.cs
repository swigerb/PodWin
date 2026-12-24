namespace PodWin.Presentation;

/// <summary>Why a change stopped before its command ran. In every case nothing was changed.</summary>
public enum CommandNotStartedReason
{
    /// <summary>The window isn't connected to the exact session any more.</summary>
    Connection,

    /// <summary>The runtime no longer lists the session, or its identity changed.</summary>
    Session,

    /// <summary>This PC or WSLc no longer meets a requirement of the command.</summary>
    Requirements,

    /// <summary>PodWin couldn't ask the runtime, so it couldn't tell whether the session is still the same.</summary>
    Unchecked
}

/// <summary>
/// A check before the command stopped it. No command ran, so the result says that, and why, and never "unknown",
/// which is for a command whose answer was lost.
/// </summary>
public sealed class CommandNotStartedException(CommandNotStartedReason reason, Exception cause)
    : Exception($"PodWin ran no command: {reason}.", cause)
{
    public CommandNotStartedReason Reason { get; } = reason;
}

/// <summary>The sentence that tells a person why a command didn't run. It always says that nothing was changed.</summary>
public static class CommandNotStartedText
{
    public static string For(IUiStrings strings, CommandNotStartedReason reason)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return strings.GetString(reason switch
        {
            CommandNotStartedReason.Connection => "OutcomeNotStartedConnection",
            CommandNotStartedReason.Session => "OutcomeNotStartedSession",
            CommandNotStartedReason.Requirements => "OutcomeNotStartedRequirements",
            _ => "OutcomeNotStartedUnchecked"
        });
    }
}
