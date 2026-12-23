namespace PodWin.Core.RegistryLookup;

/// <summary>Checks what the person typed before it goes into a request. A message never repeats the text.</summary>
internal static class RegistryQuery
{
    public const int MaximumQueryLength = 100;
    public const int MaximumPage = 1000;

    public static string Normalize(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var text = query.Trim();
        if (text.Length is 0 or > MaximumQueryLength || text.Any(char.IsControl))
            throw new ArgumentException("The search text must have 1 to 100 characters and no control characters.", nameof(query));
        return text;
    }

    public static void ValidatePage(int page)
    {
        if (page is < 1 or > MaximumPage)
            throw new ArgumentOutOfRangeException(nameof(page));
    }

    public static string Repository(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return RegistryGrammar.IsRepository(repository)
            ? repository
            : throw new ArgumentException("The repository name is not valid.", nameof(repository));
    }

    public static string Tag(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return RegistryGrammar.IsTag(tag)
            ? tag
            : throw new ArgumentException("The tag name is not valid.", nameof(tag));
    }

    /// <summary>The first runes of a text, so a surrogate pair is never cut in two.</summary>
    public static string Truncate(string text, int maximumRunes)
    {
        var length = 0;
        var runes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (runes++ == maximumRunes)
                break;
            length += rune.Utf16SequenceLength;
        }
        return length >= text.Length ? text : text[..length];
    }
}
