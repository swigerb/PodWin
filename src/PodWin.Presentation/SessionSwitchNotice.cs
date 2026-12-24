using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public enum SessionSwitchNoticeTone
{
    Informational,
    Warning
}

/// <summary>
/// What the shell tells the person after a switch. <see cref="OffersConnect"/> adds the one action that connects to the
/// PodWin session again, which is only right when the old connection already closed.
/// </summary>
public sealed record SessionSwitchNotice(
    SessionSwitchNoticeTone Tone, string Title, string Message, bool OffersConnect);

/// <summary>
/// Maps the result of a switch to its notice. A switch that completed has its own connected notice, and Cancel changed
/// nothing, so neither says more. Everything else says what happened to the connection and what to do next, and it
/// names the connection that really exists now rather than the one that existed when the switch began.
/// </summary>
public static class SessionSwitchNotices
{
    public static SessionSwitchNotice? For(
        SessionSwitchResult result, RuntimeSession? connectedNow, IUiStrings strings,
        Func<Exception, string> describeOtherFailure)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(describeOtherFailure);
        switch (result.Outcome)
        {
            case SessionSwitchOutcome.NotOffered:
                return new(SessionSwitchNoticeTone.Informational,
                    strings.GetString("SessionSwitchStoppedTitle"),
                    strings.GetString("SessionSwitchNotOfferedMessage"), false);
            case SessionSwitchOutcome.Changed:
                return new(SessionSwitchNoticeTone.Informational,
                    strings.GetString("SessionSwitchStoppedTitle"),
                    strings.GetString("SessionSwitchChangedMessage"), false);
            case SessionSwitchOutcome.FailedBeforeClose:
                return new(SessionSwitchNoticeTone.Warning,
                    strings.GetString("SessionSwitchFailedTitle"),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString(StillConnectedKey(result, connectedNow)),
                        Detail(result.Failure, strings, describeOtherFailure), connectedNow?.Name),
                    false);
            case SessionSwitchOutcome.FailedAfterClose:
                return new(SessionSwitchNoticeTone.Warning,
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionSwitchClosedTitle"),
                        result.Connection!.Name),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionSwitchClosedMessage"),
                        result.Connection.Name, Detail(result.Failure, strings, describeOtherFailure)),
                    true);
            default:
                return null;
        }
    }

    private static string StillConnectedKey(SessionSwitchResult result, RuntimeSession? connectedNow) =>
        connectedNow is null
            ? "SessionSwitchFailedBeforeNoneMessage"
            : connectedNow == result.Connection
                ? "SessionSwitchFailedBeforeMessage"
                : "SessionSwitchFailedBeforeOtherMessage";

    private static string Detail(
        Exception? failure, IUiStrings strings, Func<Exception, string> describeOtherFailure) => failure switch
    {
        SessionSwitchPrepareException prepare => prepare.Detail,
        SessionSwitchConnectionChangedException => strings.GetString("SessionSwitchConnectionChanged"),
        null => strings.GetString("OwnedSessionUnavailable"),
        _ => describeOtherFailure(failure)
    };
}
