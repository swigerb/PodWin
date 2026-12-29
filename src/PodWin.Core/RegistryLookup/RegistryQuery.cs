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

    /// <summary>The text that a tag name must contain, or null for no filter. Blank text is no filter.</summary>
    public static string? TagFilter(string? filter)
    {
        var text = filter?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text.Length > RegistryGrammar.MaximumTagLength || text.Any(char.IsControl))
            throw new ArgumentException("The tag filter must have at most 128 characters and no control characters.", nameof(filter));
        return text;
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

    public static string Digest(string digest)
    {
        ArgumentNullException.ThrowIfNull(digest);
        return RegistryGrammar.IsDigest(digest)
            ? digest
            : throw new ArgumentException("The digest is not valid.", nameof(digest));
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
