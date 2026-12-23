using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// One entry of the session picker. While the PodWin session is the connection, it is the selected entry, named
/// "PodWin session" with its exact name. External sessions follow, under their own names.
/// </summary>
public sealed record SessionPickerItem(RuntimeSession Session, bool IsPodWinSession, string DisplayName)
{
    public static SessionPickerItem External(RuntimeSession session) => new(session, false, session.Name);

    public static SessionPickerItem PodWin(RuntimeSession session, IUiStrings strings) => new(
        session, true,
        string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionPickerPodWinItem"), session.Name));

    /// <summary>The entries for the picker: the PodWin session first when it is the connection, then the others.</summary>
    public static IReadOnlyList<SessionPickerItem> Build(
        IReadOnlyList<RuntimeSession> externalSessions, RuntimeSession? connectedPodWinSession, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(externalSessions);
        ArgumentNullException.ThrowIfNull(strings);
        List<SessionPickerItem> items = [];
        if (connectedPodWinSession is not null)
            items.Add(PodWin(connectedPodWinSession, strings));
        items.AddRange(externalSessions.Select(External));
        return items;
    }
}
