using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace PodWin.Compose;

public static partial class ComposeParser
{
    private static readonly HashSet<string> supportedRootKeys = new(["services"], StringComparer.Ordinal);
    private static readonly HashSet<string> supportedServiceKeys = new(
        ["image", "container_name", "working_dir", "user", "hostname", "domainname",
            "restart", "command", "entrypoint", "environment", "env_file"],
        StringComparer.Ordinal);

    public static ComposeParseResult Parse(string yaml) => ParseCore(yaml, null);

    public static ComposeParseResult Parse(string yaml, IReadOnlyDictionary<string, string?> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        return ParseCore(yaml, new Dictionary<string, string?>(variables, StringComparer.Ordinal));
    }

    private static ComposeParseResult ParseCore(string yaml, IReadOnlyDictionary<string, string?>? variables)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        try
        {
            if (yaml.Length > 1_048_576)
                throw new ParseFailure("InputTooLarge", Mark.Empty);
            ValidateCharacters(yaml);
            // An initial document end violates YamlDotNet's implicit-document
            // invariant when more tokens follow. Reject it before event parsing.
            var scanner = new Scanner(new StringReader(yaml));
            scanner.MoveNext(); // Stream start.
            scanner.MoveNext();
            if (scanner.Current is YamlDotNet.Core.Tokens.DocumentEnd end)
                throw new ParseFailure("InvalidYaml", end.Start);
            scanner = new Scanner(new StringReader(yaml));
            var parser = new Parser(scanner);
            var collections = new Stack<(bool Mapping, int Nodes)>();
            while (MoveNext(parser, scanner))
            {
                var current = parser.Current!;
                if (current is NodeEvent node && !node.Tag.IsEmpty)
                    throw new ParseFailure("UnsupportedYamlTag", current.Start);
                if ((current is NodeEvent or AnchorAlias) && collections.TryPop(out var parent))
                    collections.Push((parent.Mapping, parent.Nodes + 1));
                if (current is MappingStart or SequenceStart)
                {
                    if (collections.Count >= 64)
                        throw new ParseFailure("NestingTooDeep", current.Start);
                    collections.Push((current is MappingStart, 0));
                }
                if (current is MappingEnd or SequenceEnd)
                {
                    var collection = collections.Pop();
                    if (collection.Mapping && collection.Nodes % 2 != 0)
                        throw new ParseFailure("InvalidYaml", current.Start);
                }
            }

            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count != 1)
                throw new ParseFailure("ExpectedSingleDocument",
                    stream.Documents.Count > 1 ? stream.Documents[1].RootNode.Start : Mark.Empty);
            ExpandMerges(stream.Documents[0].RootNode,
                new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance), 0);
            if (variables is not null)
            {
                var remaining = 1_048_576;
                InterpolateValues(stream.Documents[0].RootNode, variables, ref remaining,
                    new(ReferenceEqualityComparer.Instance));
            }
            var root = Mapping(stream.Documents[0].RootNode);
            if (!root.Remove("services", out var servicesNode))
                throw new ParseFailure("MissingServices", stream.Documents[0].RootNode.Start);
            var diagnostics = new List<ComposeDiagnostic>();
            AddUnsupportedKeyDiagnostics(stream.Documents[0].RootNode, supportedRootKeys, diagnostics);
            var services = new Dictionary<string, ComposeService>(StringComparer.Ordinal);
            foreach (var (name, value) in Mapping(servicesNode))
            {
                AddUnsupportedKeyDiagnostics(value, supportedServiceKeys, diagnostics);
                var fields = Mapping(value);
                services.Add(name, new ComposeService(
                    TakeText(fields, "image"), TakeText(fields, "container_name"),
                    TakeText(fields, "working_dir"), fields.AsReadOnly())
                {
                    User = TakeText(fields, "user"),
                    Hostname = TakeText(fields, "hostname"),
                    DomainName = TakeText(fields, "domainname"),
                    RestartPolicy = TakeText(fields, "restart"),
                    Command = TakeStringOrList(fields, "command"),
                    Entrypoint = TakeStringOrList(fields, "entrypoint")
                });
            }
            return new(new ComposeDocument(services.AsReadOnly(), root.AsReadOnly())
            {
                Diagnostics = diagnostics.OrderBy(diagnostic => diagnostic.Line)
                    .ThenBy(diagnostic => diagnostic.Column).ToArray()
            }, null);
        }
        catch (ParseFailure error)
        {
            return new(null, new(error.Code, error.Mark.Line, error.Mark.Column));
        }
        catch (YamlException error)
        {
            // Library messages and inner exceptions can contain secret-bearing YAML.
            return new(null, new("InvalidYaml", error.Start.Line, error.Start.Column));
        }
    }

    private static void InterpolateValues(YamlNode node, IReadOnlyDictionary<string, string?> variables,
        ref int remaining, HashSet<YamlNode> visited)
    {
        if (!visited.Add(node))
            return;
        if (node is YamlMappingNode mapping)
        {
            foreach (var value in mapping.Children.Values)
                InterpolateValues(value, variables, ref remaining, visited);
        }
        else if (node is YamlSequenceNode sequence)
        {
            foreach (var value in sequence.Children)
                InterpolateValues(value, variables, ref remaining, visited);
        }
        else if (node is YamlScalarNode { Value: { } text } scalar)
        {
            scalar.Value = Interpolate(text, variables, scalar.Start, remaining);
            remaining -= scalar.Value.Length;
            // Expanded data stays text, even when it resembles a YAML null or number.
            if (text.Contains('$'))
                scalar.Style = ScalarStyle.DoubleQuoted;
        }
    }

    private static string Interpolate(string text, IReadOnlyDictionary<string, string?> variables,
        Mark mark, int limit, int depth = 0)
    {
        if (depth >= 64)
            throw new ParseFailure("InterpolationTooDeep", mark);
        var result = new StringBuilder();
        for (var index = 0; index < text.Length;)
        {
            var start = index++;
            if (text[start] != '$' || index == text.Length ||
                text[index] != '{' && text[index] != '$' && !NameStart(text[index]))
            {
                AppendCharacter(text[start]);
                continue;
            }
            if (text[index] == '$')
            {
                Append("$");
                index++;
                continue;
            }
            var braced = text[index] == '{';
            var nameStart = braced ? ++index : index;
            if (index == text.Length || !NameStart(text[index]))
                throw new ParseFailure("InvalidInterpolation", mark);
            while (index < text.Length && (NameStart(text[index]) || char.IsAsciiDigit(text[index])))
                index++;
            var name = text[nameStart..index];
            var operation = '\0';
            var emptyIsUnset = false;
            var operand = "";
            if (braced)
            {
                var end = FindInterpolationEnd(text, start);
                if (end < 0)
                    throw new ParseFailure("InvalidInterpolation", mark);
                if (index < end)
                {
                    if (text[index] == ':')
                    {
                        emptyIsUnset = true;
                        index++;
                    }
                    if (index == end || text[index] is not ('-' or '?' or '+'))
                        throw new ParseFailure("UnsupportedInterpolation", mark);
                    operation = text[index++];
                    operand = text[index..end];
                }
                index = end + 1;
            }
            var isSet = variables.TryGetValue(name, out var value) && value is not null;
            var missing = !isSet || emptyIsUnset && value!.Length == 0;
            if (operation == '+')
            {
                Append(missing ? "" : Interpolate(operand, variables, mark,
                    limit - result.Length, depth + 1));
            }
            else if (missing)
            {
                if (operation == '-')
                    Append(Interpolate(operand, variables, mark, limit - result.Length, depth + 1));
                else
                    throw new ParseFailure(operation == '?' ? "RequiredVariable" : "UnsetVariable", mark);
            }
            else
                Append(value!);
        }
        return result.ToString();

        void Append(string value)
        {
            if (value.Length > limit - result.Length)
                throw new ParseFailure("InterpolationTooLarge", mark);
            result.Append(value);
        }

        void AppendCharacter(char value)
        {
            if (limit - result.Length < 1)
                throw new ParseFailure("InterpolationTooLarge", mark);
            result.Append(value);
        }
    }

    private static int FindInterpolationEnd(string text, int start)
    {
        var depth = 1;
        for (var index = start + 2; index < text.Length; index++)
        {
            if (text[index] != '$' || index + 1 >= text.Length)
            {
                if (text[index] == '}' && --depth == 0)
                    return index;
                continue;
            }
            if (text[index + 1] == '$')
            {
                index++;
                continue;
            }
            if (text[index + 1] == '{')
            {
                depth++;
                index++;
            }
        }
        return -1;
    }

    private static bool NameStart(char value) => value == '_' || char.IsAsciiLetter(value);

    private static void ValidateCharacters(string yaml)
    {
        var line = 1;
        var column = 1;
        for (var index = 0; index < yaml.Length; index++)
        {
            // YAML c-printable excludes controls, unpaired surrogates, and FFFE/FFFF.
            // Validate before scanning: YamlDotNet treats literal NUL as end of input.
            if (!Rune.TryGetRuneAt(yaml, index, out var rune) ||
                rune.Value is not (9 or 10 or 13 or >= 0x20 and <= 0x7E or 0x85 or
                    >= 0xA0 and <= 0xD7FF or >= 0xE000 and <= 0xFFFD or >= 0x10000))
                throw new ParseFailure("InvalidYamlCharacter", new Mark(index, line, column));
            if (rune.Value is '\r' or '\n' or 0x85 or 0x2028 or 0x2029)
            {
                if (rune.Value != '\n' || index == 0 || yaml[index - 1] != '\r')
                    line++;
                column = 1;
            }
            else
                column += rune.Utf16SequenceLength;
            index += rune.Utf16SequenceLength - 1;
        }
    }

    private static bool MoveNext(Parser parser, Scanner scanner)
    {
        try
        {
            return parser.MoveNext();
        }
        catch (InvalidOperationException error) when (
            error.TargetSite?.DeclaringType == typeof(Scanner) &&
            error.TargetSite.Name == "ScanPlainScalar")
        {
            // YamlDotNet 18.1.0 uses an invariant exception for invalid flow indentation.
            throw new ParseFailure("InvalidYaml", scanner.CurrentPosition);
        }
    }

    private static Dictionary<string, YamlNode> Mapping(YamlNode node)
    {
        if (node is not YamlMappingNode mapping)
            throw new ParseFailure("ExpectedMapping", node.Start);
        var result = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping.Children)
            result.Add(Text(key), value);
        return result;
    }

    private static void ExpandMerges(YamlNode node, HashSet<YamlNode> visiting,
        HashSet<YamlNode> expanded, int depth)
    {
        if (depth >= 64)
            throw new ParseFailure("NestingTooDeep", node.Start);
        if (expanded.Contains(node))
            return;
        if (!visiting.Add(node))
            throw new ParseFailure("YamlAliasCycle", node.Start);
        try
        {
            if (node is YamlMappingNode mapping)
            {
                var entries = mapping.Children.ToArray();
                foreach (var entry in entries)
                    ExpandMerges(entry.Value, visiting, expanded, depth + 1);
                var merges = entries.Where(entry => IsMergeKey(entry.Key)).ToArray();
                if (merges.Length != 0)
                {
                    var values = new Dictionary<string, (YamlNode Key, YamlNode Value)>(StringComparer.Ordinal);
                    foreach (var merge in merges)
                    {
                        foreach (var source in MergeSources(merge.Value))
                            foreach (var entry in source.Children)
                                values.TryAdd(Text(entry.Key), (entry.Key, entry.Value));
                    }
                    foreach (var entry in entries.Where(entry => !IsMergeKey(entry.Key)))
                        values[Text(entry.Key)] = (entry.Key, entry.Value);
                    mapping.Children.Clear();
                    foreach (var (key, value) in values.Values)
                        mapping.Add(key, value);
                }
            }
            else if (node is YamlSequenceNode sequence)
                foreach (var item in sequence.Children)
                    ExpandMerges(item, visiting, expanded, depth + 1);
            expanded.Add(node);
        }
        finally
        {
            visiting.Remove(node);
        }
    }

    private static IEnumerable<YamlMappingNode> MergeSources(YamlNode node)
    {
        if (node is YamlMappingNode mapping)
            return [mapping];
        if (node is YamlSequenceNode sequence && sequence.Children.All(item => item is YamlMappingNode))
            return sequence.Children.Cast<YamlMappingNode>();
        throw new ParseFailure("ExpectedMergeMapping", node.Start);
    }

    private static bool IsMergeKey(YamlNode node) =>
        node is YamlScalarNode { Style: ScalarStyle.Plain, Value: "<<" };

    private static void AddUnsupportedKeyDiagnostics(YamlNode node, HashSet<string> supported,
        List<ComposeDiagnostic> diagnostics)
    {
        if (node is not YamlMappingNode mapping)
            return;
        foreach (var key in mapping.Children.Keys)
        {
            var name = Text(key);
            if (!supported.Contains(name) && !name.StartsWith("x-", StringComparison.Ordinal))
                diagnostics.Add(new("UnsupportedKey", key.Start.Line, key.Start.Column)
                {
                    Source = "compose.yaml"
                });
        }
    }

    private static string? TakeText(Dictionary<string, YamlNode> fields, string key) =>
        fields.Remove(key, out var value) ? Text(value) : null;

    private static ComposeStringOrList? TakeStringOrList(Dictionary<string, YamlNode> fields, string key)
    {
        if (!fields.Remove(key, out var value))
            return null;
        if (value is YamlScalarNode scalar)
        {
            if (scalar.Style == ScalarStyle.Plain &&
                scalar.Value is null or "" or "~" or "null" or "Null" or "NULL")
                return new(null, null);
            if (scalar.Value is { } text)
                return new(text, null);
        }
        if (value is YamlSequenceNode sequence)
        {
            var values = sequence.Children.Select(child =>
            {
                if (child is not YamlScalarNode { Value: { } item })
                    throw new ParseFailure("ExpectedStringList", child.Start);
                return item;
            }).ToArray();
            return new(null, Array.AsReadOnly(values));
        }
        throw new ParseFailure("ExpectedStringOrList", value.Start);
    }

    private static string Text(YamlNode node)
    {
        if (node is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value) ||
            scalar.Style == ScalarStyle.Plain && scalar.Value is "~" or "null" or "Null" or "NULL")
            throw new ParseFailure("ExpectedNonemptyText", node.Start);
        return scalar.Value;
    }

    private sealed class ParseFailure(string code, Mark mark) : Exception
    {
        public string Code { get; } = code;
        public Mark Mark { get; } = mark;
    }
}
