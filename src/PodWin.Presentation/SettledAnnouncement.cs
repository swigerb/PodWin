namespace PodWin.Presentation;

/// <summary>
/// Decides which messages are worth announcing after the user pauses. A message is announced once, and again only
/// after it was cleared or replaced.
/// </summary>
public sealed class SettledAnnouncement
{
    private HashSet<string> known;

    public SettledAnnouncement(string alreadyKnown = "") : this(alreadyKnown.Length > 0 ? [alreadyKnown] : [])
    {
    }

    public SettledAnnouncement(IEnumerable<string> alreadyKnown) =>
        known = alreadyKnown.Where(message => message.Length > 0).ToHashSet(StringComparer.Ordinal);

    public bool IsNew(string message) => NewAmong([message]).Count > 0;

    /// <summary>The messages that weren't there at the last pause, once each and in the order given.</summary>
    public IReadOnlyList<string> NewAmong(IEnumerable<string> messages)
    {
        var current = messages.Where(message => message.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var fresh = current.Where(message => !known.Contains(message)).ToArray();
        known = current.ToHashSet(StringComparer.Ordinal);
        return fresh;
    }
}
