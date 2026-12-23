using System.Globalization;
using System.Text;

namespace PodWin.Core;

/// <summary>Display helpers for text that came from outside PodWin, such as a registry.</summary>
public static class UntrustedText
{
    /// <summary>
    /// Whether a character is invisible or changes how text is laid out: a control, format (bidirectional and zero-width),
    /// line separator or paragraph separator character. The Unicode category decides, so no list of code points can miss
    /// one, and the letters of every script stay readable.
    /// </summary>
    public static bool IsHidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    public static bool ContainsHiddenCharacters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsHidden(rune))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Keeps readable text verbatim but shows hidden characters (see <see cref="IsHidden"/>) as visible <c>\uXXXX</c>
    /// codes, so the text cannot hide content or reorder what the person reads.
    /// </summary>
    public static string ShowHiddenCharacters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        var units = new char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsHidden(rune))
            {
                var count = rune.EncodeToUtf16(units);
                for (var i = 0; i < count; i++)
                    builder.Append("\\u").Append(((int)units[i]).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
                builder.Append(rune);
        }
        return builder.ToString();
    }
}
