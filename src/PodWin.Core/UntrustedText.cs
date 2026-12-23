using System.Globalization;
using System.Text;

namespace PodWin.Core;

/// <summary>Display helpers for text that came from outside PodWin, such as a registry.</summary>
public static class UntrustedText
{
    /// <summary>
    /// Keeps readable text verbatim but shows invisible control, format (bidirectional and zero-width) and
    /// line or paragraph separator characters as visible <c>\uXXXX</c> codes, so the text cannot hide content or
    /// reorder what the person reads.
    /// </summary>
    public static string ShowHiddenCharacters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        var units = new char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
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
