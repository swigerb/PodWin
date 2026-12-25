using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// One readable line from the description of a repository. A registry can answer with the README as it is, which may start with
/// HTML, badges and headings. Only its words stay. The text is untrusted: nothing in it is followed, loaded or run, and a hidden
/// character that is left is shown as its code (see <see cref="UntrustedText"/>).
/// </summary>
internal static partial class RegistryDescription
{
    // Enough for the title and the first sentence behind a header of badges.
    private const int maximumInputRunes = 8_000;

    // What a README holds besides its words, and what stays of it. The order counts: a badge is a picture inside a link.
    private static readonly ImmutableArray<(Regex Mark, string Stays)> marks =
        [(HtmlTag(), " "), (Picture(), " "), (Link(), "$1"), (LineMark(), ""), (Emphasis(), ""), (Escape(), "$1")];

    public static string? ToLine(string? text, int maximumRunes)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var words = RegistryQuery.Truncate(text, maximumInputRunes);
        foreach (var (mark, stays) in marks)
            words = mark.Replace(words, stays);
        words = string.Join(' ', WebUtility.HtmlDecode(words).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length == 0)
            return null;
        var line = RegistryQuery.Truncate(words, maximumRunes);
        if (line.Length < words.Length)
            line = RegistryQuery.Truncate(words, maximumRunes - 1).TrimEnd() + "…";
        return UntrustedText.ShowHiddenCharacters(line);
    }

    // A comment, a tag, and what is left of one where the text was cut.
    [GeneratedRegex("<!--.*?-->|</?[a-z][^<>]*>|<[!/a-z][^<>]*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlTag();

    // ![text](address) and ![text][name]
    [GeneratedRegex(@"!\[[^\[\]]*\](?:\([^()]*\)|\[[^\[\]]*\])", RegexOptions.CultureInvariant)]
    private static partial Regex Picture();

    // [text](address) and [text][name]
    [GeneratedRegex(@"\[([^\[\]]*)\](?:\([^()]*\)|\[[^\[\]]*\])", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    // The marks of a heading, a quote or a list at the start of a line, and a line that is only a rule.
    [GeneratedRegex(@"^[ \t]*(?:(?:\#{1,6}|>|[-*+])[ \t]+|[-=*_]{3,}[ \t]*\r?$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex LineMark();

    [GeneratedRegex(@"\*\*|`", RegexOptions.CultureInvariant)]
    private static partial Regex Emphasis();

    // \* and the like: the mark is meant as it stands.
    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();
}
