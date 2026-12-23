using System.Globalization;

namespace PodWin.Presentation;

/// <summary>
/// Says each announcement once. The same text with the same serial is silent, however often the screen updates. A new
/// serial makes the same text news again, for a person who pressed a button again and expects an answer. Empty text
/// clears the gate, so the next text is news again.
/// </summary>
public sealed class AnnouncementGate
{
    private string key = string.Empty;

    /// <summary>True when the text is to be announced now.</summary>
    public bool ShouldAnnounce(string text, int serial)
    {
        ArgumentNullException.ThrowIfNull(text);
        var next = text.Length == 0
            ? string.Empty
            : string.Concat(serial.ToString(CultureInfo.InvariantCulture), "|", text);
        if (string.Equals(next, key, StringComparison.Ordinal))
            return false;
        key = next;
        return next.Length != 0;
    }
}
