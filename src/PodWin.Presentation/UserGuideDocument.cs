using System.Text.RegularExpressions;

namespace PodWin.Presentation;

public enum UserGuideBlockKind
{
    Paragraph,
    ListItem,
    Subheading,
    Warning,
    Literal
}

public enum UserGuideInlineKind
{
    Text,
    Literal,
    Strong,
    Hyperlink
}

public sealed record UserGuideInline(UserGuideInlineKind Kind, string Text, string? Target = null);

public sealed record UserGuideBlock(
    UserGuideBlockKind Kind,
    string Text,
    IReadOnlyList<UserGuideInline> Inlines)
{
    public UserGuideBlock(UserGuideBlockKind Kind, string Text)
        : this(Kind, Text, [new(UserGuideInlineKind.Text, Text)])
    {
    }
}

public sealed record UserGuideSection(string Title, string Text, IReadOnlyList<UserGuideBlock> Blocks)
{
    public UserGuideSection(string Title, string Text)
        : this(Title, Text, [new(UserGuideBlockKind.Paragraph, Text)])
    {
    }
}

/// <summary>
/// Turns the packaged reStructuredText guide into structured sections. Images and directives are omitted;
/// only absolute HTTPS links are retained as launch targets.
/// </summary>
public static partial class UserGuideDocument
{
    // The packaged guide may open only these exact HTTPS hosts. Normalize one trailing dot and
    // otherwise reject lookalikes, userinfo, non-default ports, IP literals, and localhost.
    private static readonly string[] externalLinkHosts =
        ["podwin.app", "apps.microsoft.com", "learn.microsoft.com"];

    private static readonly string paragraphSeparator = Environment.NewLine + Environment.NewLine;
    private static readonly string[] inlineGroups = ["literal", "strong", "emphasis", "plain"];

    public static IReadOnlyList<UserGuideSection> Parse(string source, string defaultTitle, string warningLabel)
    {
        ArgumentNullException.ThrowIfNull(source);
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var sections = new List<UserGuideSection>();
        var title = defaultTitle;
        var introduction = true;
        var blocks = new List<UserGuideBlock>();
        List<UserGuideBlock>? list = null;

        void FlushList()
        {
            if (list is { Count: > 0 })
                blocks.AddRange(list);
            list = null;
        }

        void FlushSection()
        {
            FlushList();
            var text = JoinBlockText(blocks).Trim();
            if (text.Length > 0 && !string.Equals(title, "Screenshots", StringComparison.Ordinal))
                sections.Add(new(title, text, blocks.ToArray()));
            blocks.Clear();
            introduction = false;
        }

        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }
            if (IsHeading(lines, i))
            {
                var heading = InlineText(line.Trim());
                var kind = lines[i + 1].Trim()[0];
                i += 2;
                if (kind == '~')
                {
                    FlushList();
                    blocks.Add(new(UserGuideBlockKind.Subheading, heading));
                }
                else if (kind == '=' && introduction && blocks.Count == 0 && list is null)
                    title = heading;
                else
                {
                    FlushSection();
                    title = heading;
                }
                continue;
            }
            if (line.StartsWith("..", StringComparison.Ordinal))
            {
                var isWarning = line.StartsWith(".. warning::", StringComparison.Ordinal);
                var body = new List<string>();
                i++;
                while (i < lines.Length && (string.IsNullOrWhiteSpace(lines[i]) || char.IsWhiteSpace(lines[i][0])))
                    body.Add(lines[i++]);
                if (isWarning)
                {
                    FlushList();
                    var text = string.Join(" ", body.Select(l => l.Trim()).Where(l => l.Length > 0));
                    blocks.Add(CreateBlock(
                        UserGuideBlockKind.Warning, $"{warningLabel}: {text}"));
                }
                continue;
            }
            var item = ListItemRegex().Match(line);
            if (item.Success)
            {
                var parts = new List<string> { item.Groups["text"].Value.Trim() };
                i++;
                while (i < lines.Length && lines[i].Length > 0 && char.IsWhiteSpace(lines[i][0])
                    && !string.IsNullOrWhiteSpace(lines[i]))
                    parts.Add(lines[i++].Trim());
                var marker = char.IsDigit(item.Groups["marker"].Value[0]) ? item.Groups["marker"].Value : "\u2022";
                (list ??= []).Add(CreateBlock(
                    UserGuideBlockKind.ListItem, $"{marker} {string.Join(" ", parts)}"));
                continue;
            }

            FlushList();
            var paragraph = new List<string> { line.Trim() };
            i++;
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !IsHeading(lines, i))
                paragraph.Add(lines[i++].Trim());
            var joined = string.Join(" ", paragraph);
            if (!joined.EndsWith("::", StringComparison.Ordinal))
            {
                blocks.Add(CreateBlock(UserGuideBlockKind.Paragraph, joined));
                continue;
            }
            joined = joined.Length == 2 ? "" : joined[..^1];
            if (joined.Length > 0)
                blocks.Add(CreateBlock(UserGuideBlockKind.Paragraph, joined));
            while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i]))
                i++;
            var literal = new List<string>();
            while (i < lines.Length && (string.IsNullOrWhiteSpace(lines[i]) || char.IsWhiteSpace(lines[i][0])))
                literal.Add(lines[i++]);
            while (literal.Count > 0 && string.IsNullOrWhiteSpace(literal[^1]))
                literal.RemoveAt(literal.Count - 1);
            if (literal.Count == 0)
                continue;
            var indent = literal.Where(l => !string.IsNullOrWhiteSpace(l))
                .Min(l => l.Length - l.TrimStart().Length);
            blocks.Add(new(UserGuideBlockKind.Literal, string.Join(Environment.NewLine,
                literal.Select(l => string.IsNullOrWhiteSpace(l) ? "" : l[indent..].TrimEnd()))));
        }
        FlushSection();
        return sections;
    }

    private static string JoinBlockText(List<UserGuideBlock> blocks)
    {
        var text = new System.Text.StringBuilder();
        for (var index = 0; index < blocks.Count; index++)
        {
            if (index > 0)
                text.Append(index > 0 &&
                    blocks[index - 1].Kind == UserGuideBlockKind.ListItem &&
                    blocks[index].Kind == UserGuideBlockKind.ListItem
                        ? Environment.NewLine
                        : paragraphSeparator);
            text.Append(blocks[index].Text);
        }
        return text.ToString();
    }

    private static bool IsHeading(string[] lines, int index)
    {
        var line = lines[index];
        if (index + 1 >= lines.Length || char.IsWhiteSpace(line[0])
            || line.StartsWith("..", StringComparison.Ordinal))
            return false;
        return UnderlineRegex().IsMatch(lines[index + 1]);
    }

    private static UserGuideBlock CreateBlock(UserGuideBlockKind kind, string text)
    {
        var inlines = ParseInlines(text);
        return new(kind, string.Concat(inlines.Select(inline => inline.Text)), inlines);
    }

    private static string InlineText(string text) =>
        string.Concat(ParseInlines(text).Select(inline => inline.Text));

    public static IReadOnlyList<UserGuideInline> ParseInlines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var inlines = new List<UserGuideInline>();
        var index = 0;
        foreach (Match match in InlineRegex().Matches(text))
        {
            if (match.Index > index)
                inlines.Add(new(UserGuideInlineKind.Text, text[index..match.Index]));

            var label = InlineText(match.Groups["linktext"].Value.Trim());
            if (match.Groups["linktext"].Success)
            {
                var target = match.Groups["target"].Value;
                inlines.Add(TryCreateSafeHttpsUri(target, out _)
                    ? new(UserGuideInlineKind.Hyperlink, label, target)
                    : new(UserGuideInlineKind.Text, label));
            }
            else if (match.Groups["literal"].Success)
                inlines.Add(new(UserGuideInlineKind.Literal, match.Groups["literal"].Value));
            else if (match.Groups["strong"].Success)
            {
                var unmatchedStrongMarker = CountStrongMarkers(text.AsSpan(0, match.Index)) % 2 != 0;
                inlines.Add(unmatchedStrongMarker
                    ? new(UserGuideInlineKind.Text, match.Value)
                    : new(UserGuideInlineKind.Strong, InlineText(match.Groups["strong"].Value)));
            }
            else
            {
                foreach (var name in inlineGroups[2..])
                    if (match.Groups[name].Success)
                    {
                        var inlineText = name == "emphasis"
                            ? InlineText(match.Groups[name].Value)
                            : match.Groups[name].Value;
                        inlines.Add(new(UserGuideInlineKind.Text, inlineText));
                        break;
                    }
            }
            index = match.Index + match.Length;
        }
        if (index < text.Length)
            inlines.Add(new(UserGuideInlineKind.Text, text[index..]));
        if (inlines.Count == 0)
            inlines.Add(new(UserGuideInlineKind.Text, text));
        return inlines;
    }

    private static int CountStrongMarkers(ReadOnlySpan<char> value)
    {
        var count = 0;
        for (var index = 0; index + 1 < value.Length; index++)
            if (value[index] == '*' && value[index + 1] == '*')
            {
                count++;
                index++;
            }
        return count;
    }

    public static bool TryCreateSafeHttpsUri(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrEmpty(value) ||
            value.Any(char.IsWhiteSpace) ||
            value.Contains('\\', StringComparison.Ordinal) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var candidate) ||
            !string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !candidate.UserInfo.Equals("", StringComparison.Ordinal) ||
            candidate.HostNameType != UriHostNameType.Dns ||
            !TryGetAllowedHost(value, candidate, out var normalizedHost))
            return false;

        uri = new UriBuilder(candidate) { Host = normalizedHost }.Uri;
        return true;
    }

    private static bool TryGetAllowedHost(string value, Uri candidate, out string normalizedHost)
    {
        normalizedHost = "";
        var schemeEnd = value.IndexOf(':');
        if (schemeEnd < 0 || value.Length < schemeEnd + 3 ||
            value[schemeEnd + 1] != '/' || value[schemeEnd + 2] != '/')
            return false;

        var authorityStart = schemeEnd + 3;
        var authorityEnd = value.IndexOfAny(['/', '?', '#'], authorityStart);
        var authority = value[authorityStart..(authorityEnd < 0 ? value.Length : authorityEnd)];
        if (authority.Length == 0 || authority.Contains('@', StringComparison.Ordinal))
            return false;

        var host = authority;
        var colon = authority.IndexOf(':');
        if (colon >= 0)
        {
            if (colon == 0 || colon != authority.LastIndexOf(':') ||
                !ushort.TryParse(authority[(colon + 1)..], out var port) ||
                port != 443 ||
                candidate.IsDefaultPort == false && candidate.Port != 443)
                return false;
            host = authority[..colon];
        }
        if (!candidate.IsDefaultPort && candidate.Port != 443)
            return false;
        if (host.EndsWith('.', StringComparison.Ordinal))
            host = host[..^1];
        if (host.Length == 0 ||
            !string.Equals(host, candidate.Host.TrimEnd('.'), StringComparison.OrdinalIgnoreCase) ||
            host.Any(character => character > '\x7F'))
            return false;

        var labels = host.Split('.');
        if (!labels.All(label =>
            label.Length is > 0 and <= 63 &&
            char.IsAsciiLetterOrDigit(label[0]) &&
            char.IsAsciiLetterOrDigit(label[^1]) &&
            !label.StartsWith("xn--", StringComparison.OrdinalIgnoreCase) &&
            label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')))
            return false;
        if (!externalLinkHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
            return false;
        normalizedHost = host;
        return true;
    }

    [GeneratedRegex(@"^(?<marker>[*-]|\d+\.) +(?<text>\S.*)$")]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^(?:={3,}|-{3,}|~{3,})\s*$")]
    private static partial Regex UnderlineRegex();

    // One left-to-right pass so unwrapped literal text is never rescanned for emphasis.
    [GeneratedRegex(
        @"`(?<linktext>[^`<]+?)\s*<(?<target>[^`>]+)>`__?"
        + @"|``(?<literal>.+?)``"
        + @"|\*\*(?!\s)(?<strong>[^*]+?)(?<!\s)\*\*"
        + @"|(?<![\w*])\*(?!\s)(?<emphasis>[^*]+?)(?<!\s)\*(?![\w*])"
        + @"|`(?<plain>[^`]+)`_{0,2}")]
    private static partial Regex InlineRegex();
}
