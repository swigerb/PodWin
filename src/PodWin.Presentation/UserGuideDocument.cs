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

public sealed record UserGuideBlock(UserGuideBlockKind Kind, string Text);

public sealed record UserGuideSection(string Title, string Text, IReadOnlyList<UserGuideBlock> Blocks)
{
    public UserGuideSection(string Title, string Text)
        : this(Title, Text, [new(UserGuideBlockKind.Paragraph, Text)])
    {
    }
}

/// <summary>
/// Turns the packaged reStructuredText guide into plain-text sections. Images, directives, and links are
/// never rendered or launched; links are reduced to readable text.
/// </summary>
public static partial class UserGuideDocument
{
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
                var heading = Inline(line.Trim());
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
                    blocks.Add(new(UserGuideBlockKind.Warning, $"{warningLabel}: {Inline(text)}"));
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
                (list ??= []).Add(new(UserGuideBlockKind.ListItem,
                    $"{marker} {Inline(string.Join(" ", parts))}"));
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
                blocks.Add(new(UserGuideBlockKind.Paragraph, Inline(joined)));
                continue;
            }
            joined = joined.Length == 2 ? "" : joined[..^1];
            if (joined.Length > 0)
                blocks.Add(new(UserGuideBlockKind.Paragraph, Inline(joined)));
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

    private static string Inline(string text) => InlineRegex().Replace(text, match =>
    {
        if (match.Groups["linktext"].Success)
        {
            var label = match.Groups["linktext"].Value.Trim();
            var target = match.Groups["target"].Value.Trim();
            return Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                ? $"{label} ({target})"
                : label;
        }
        foreach (var name in inlineGroups)
            if (match.Groups[name].Success)
                return match.Groups[name].Value;
        return match.Value;
    });

    [GeneratedRegex(@"^(?<marker>[*-]|\d+\.) +(?<text>\S.*)$")]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^(?:={3,}|-{3,}|~{3,})\s*$")]
    private static partial Regex UnderlineRegex();

    // One left-to-right pass so unwrapped literal text is never rescanned for emphasis.
    [GeneratedRegex(
        @"`(?<linktext>[^`<]+?)\s*<(?<target>[^`>]+)>`__?"
        + @"|``(?<literal>.+?)``"
        + @"|\*\*(?<strong>[^*]+?)\*\*"
        + @"|(?<![\w*])\*(?!\s)(?<emphasis>[^*]+?)(?<!\s)\*(?![\w*])"
        + @"|`(?<plain>[^`]+)`_{0,2}")]
    private static partial Regex InlineRegex();
}
