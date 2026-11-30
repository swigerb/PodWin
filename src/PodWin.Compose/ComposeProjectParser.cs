using System.Text;
using System.Security.Cryptography;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace PodWin.Compose;

public sealed record ComposeProjectInput(string ProjectRoot, IComposeFileAccess Files)
{
    public IReadOnlyList<string> EnvironmentFiles { get; init; } = [];
    public IReadOnlyDictionary<string, string?> Variables { get; init; } =
        new Dictionary<string, string?>();
}

public static partial class ComposeParser
{
    /// <summary>
    /// Resolves explicitly selected project files and service env_file values. All returned values
    /// and retained YAML nodes are sensitive in-memory data, not loggable diagnostics.
    /// </summary>
    public static async Task<ComposeParseResult> ParseProjectAsync(string yaml, ComposeProjectInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Files);
        ArgumentNullException.ThrowIfNull(input.EnvironmentFiles);
        ArgumentNullException.ThrowIfNull(input.Variables);
        cancellationToken.ThrowIfCancellationRequested();
        var source = "compose.yaml";
        try
        {
            if (!ComposeFileAccess.IsRoot(input.ProjectRoot))
                throw new ParseFailure("UnsafeProjectRoot", Mark.Empty);
            var supplied = new Dictionary<string, string?>(input.Variables, StringComparer.Ordinal);
            var variables = new Dictionary<string, string?>(supplied, StringComparer.Ordinal);
            var projectFiles = input.EnvironmentFiles.ToArray();
            var remaining = 1_048_576;
            var fileCount = 0;
            for (var index = 0; index < projectFiles.Length; index++)
            {
                source = $"project.env_file[{index}]";
                var entries = await ReadFile(projectFiles[index], Mark.Empty, variables, supplied)
                    .ConfigureAwait(false);
                foreach (var (name, entry) in entries)
                    if (!supplied.ContainsKey(name))
                        variables[name] = entry.Value;
            }
            source = "compose.yaml";
            var parsed = Parse(yaml, variables);
            if (parsed.Error is { } error)
                return new(null, error with { Source = source });
            var document = parsed.Document!;
            var services = new Dictionary<string, ComposeService>(StringComparer.Ordinal);
            var serviceIndex = 0;
            foreach (var (name, service) in document.Services)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var environment = new Dictionary<string, ComposeEnvironmentValue>(StringComparer.Ordinal);
                var serviceVariables = new Dictionary<string, string?>(variables, StringComparer.Ordinal);
                if (service.UnknownKeys.TryGetValue("env_file", out var files))
                {
                    var paths = files is YamlSequenceNode sequence ? sequence.Children.ToArray() : [files];
                    for (var index = 0; index < paths.Length; index++)
                    {
                        source = "compose.yaml";
                        var pathNode = paths[index];
                        var required = true;
                        var raw = false;
                        if (pathNode is YamlMappingNode)
                        {
                            var fields = Mapping(pathNode);
                            if (!fields.Remove("path", out pathNode!))
                                throw new ParseFailure("ExpectedEnvironmentFilePath", paths[index].Start);
                            if (fields.Remove("required", out var requiredNode))
                                required = Text(requiredNode) switch
                                {
                                    "true" => true,
                                    "false" => false,
                                    _ => throw new ParseFailure("ExpectedBoolean", requiredNode.Start)
                                };
                            if (fields.Remove("format", out var formatNode))
                                raw = Text(formatNode) switch
                                {
                                    "raw" => true,
                                    _ => throw new ParseFailure("UnsupportedEnvironmentFileFormat", formatNode.Start)
                                };
                            if (fields.Count != 0)
                                throw new ParseFailure("UnsupportedEnvironmentFileOption", paths[index].Start);
                        }
                        var path = Text(pathNode);
                        // File identities deliberately exclude secret-bearing, interpolated path text.
                        source = $"services[{serviceIndex}].env_file[{index}]";
                        foreach (var (key, entry) in await ReadFile(path, pathNode.Start,
                            serviceVariables, variables, required, raw)
                            .ConfigureAwait(false))
                        {
                            environment[key] = entry;
                            if (!variables.ContainsKey(key))
                                serviceVariables[key] = entry.Value;
                        }
                    }
                }
                source = "compose.yaml";
                if (service.UnknownKeys.TryGetValue("environment", out var node))
                    ReadServiceEnvironment(node, variables, environment);
                services.Add(name, service with { ContainerEnvironment = environment.AsReadOnly() });
                serviceIndex++;
            }
            return new(document with
            {
                Services = services.AsReadOnly(),
                IsProjectResolved = true,
                ProjectScope = ComputeProjectScope(input.ProjectRoot)
            }, null);

            async Task<Dictionary<string, ComposeEnvironmentValue>> ReadFile(string path, Mark mark,
                IReadOnlyDictionary<string, string?> context, IReadOnlyDictionary<string, string?> priority,
                bool required = true, bool raw = false)
            {
                if (!ComposeFileAccess.IsRelativeFile(path))
                    throw new ParseFailure("UnsafeEnvironmentFilePath", mark);
                if (++fileCount > 32)
                    throw new ParseFailure("TooManyEnvironmentFiles", mark);
                ComposeFileReadResult read;
                try
                {
                    read = await input.Files.ReadTextAsync(input.ProjectRoot, path, remaining, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    ArgumentException or NotSupportedException or System.Security.SecurityException)
                {
                    throw new ParseFailure("EnvironmentFileUnreadable", mark);
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (!required && read.Failure == ComposeFileFailure.Missing)
                    return new(StringComparer.Ordinal);
                if (read.Failure is { } failure)
                    throw new ParseFailure(failure switch
                    {
                        ComposeFileFailure.Missing => "EnvironmentFileMissing",
                        ComposeFileFailure.Unsafe => "UnsafeEnvironmentFilePath",
                        ComposeFileFailure.TooLarge => "EnvironmentFilesTooLarge",
                        _ => "EnvironmentFileUnreadable"
                    }, mark);
                if (read.Content is null)
                    throw new ParseFailure("EnvironmentFileUnreadable", mark);
                if (read.Content.Length > remaining)
                    throw new ParseFailure("EnvironmentFilesTooLarge", mark);
                remaining -= read.Content.Length;
                return ReadEnvironmentFile(read.Content, context, priority, source, raw, ref remaining);
            }
        }
        catch (ParseFailure error)
        {
            return new(null, new(error.Code, error.Mark.Line, error.Mark.Column) { Source = source });
        }
    }

    private static string ComputeProjectScope(string projectRoot)
    {
        var fullPath = Path.GetFullPath(projectRoot);
        var pathRoot = Path.GetPathRoot(fullPath);
        if (!string.Equals(fullPath, pathRoot, StringComparison.OrdinalIgnoreCase))
            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())))
            .ToLowerInvariant();
    }

    private static Dictionary<string, ComposeEnvironmentValue> ReadEnvironmentFile(string text,
        IReadOnlyDictionary<string, string?> variables, IReadOnlyDictionary<string, string?> priority,
        string source, bool raw, ref int remaining)
    {
        var result = new Dictionary<string, ComposeEnvironmentValue>(StringComparer.Ordinal);
        var context = new Dictionary<string, string?>(variables, StringComparer.Ordinal);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            for (var column = 0; column < lines[index].Length; column++)
                if (char.IsControl(lines[index][column]) && lines[index][column] != '\t')
                    throw new ParseFailure("InvalidEnvironmentFile", new Mark(0, index + 1, column + 1));
        }
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            var lineNumber = lineIndex + 1;
            var offset = 0;
            while (offset < line.Length && line[offset] is ' ' or '\t')
                offset++;
            if (offset == line.Length || line[offset] == '#')
                continue;
            var mark = new Mark(0, lineNumber, offset + 1);
            if (line.AsSpan(offset).StartsWith("export", StringComparison.Ordinal) &&
                offset + 6 < line.Length && line[offset + 6] is ' ' or '\t')
            {
                offset += 6;
                while (offset < line.Length && line[offset] is ' ' or '\t')
                    offset++;
            }
            var start = offset;
            if (offset == line.Length || !NameStart(line[offset++]))
                throw new ParseFailure("InvalidEnvironmentFile", mark);
            while (offset < line.Length && (NameStart(line[offset]) || char.IsAsciiDigit(line[offset])))
                offset++;
            var name = line[start..offset];
            while (offset < line.Length && line[offset] is ' ' or '\t')
                offset++;
            string? value = null;
            if (offset < line.Length && line[offset] != '#')
            {
                if (line[offset++] != '=')
                    throw new ParseFailure("InvalidEnvironmentFile", new Mark(0, lineNumber, offset));
                while (offset < line.Length && line[offset] is ' ' or '\t')
                    offset++;
                mark = new Mark(0, lineNumber, offset + 1);
                value = ReadEnvironmentValue(lines, ref lineIndex, offset, mark, raw);
                if (!raw && (offset >= line.Length || line[offset] != '\''))
                    value = Interpolate(value, context, mark, remaining);
                if (value.Length > remaining)
                    throw new ParseFailure("EnvironmentFilesTooLarge", mark);
                remaining -= value.Length;
            }
            result[name] = new(value, new(source, mark.Line, mark.Column));
            if (!priority.ContainsKey(name))
                context[name] = value;
        }
        return result;
    }

    private static string ReadEnvironmentValue(string[] lines, ref int lineIndex, int offset,
        Mark mark, bool raw)
    {
        var line = lines[lineIndex];
        if (offset == line.Length)
            return "";
        if (raw)
            return line[offset..];
        var quote = line[offset];
        if (quote is not ('\'' or '"'))
        {
            for (var index = offset; index < line.Length; index++)
                if (line[index] == '#' && (index == offset || char.IsWhiteSpace(line[index - 1])))
                    return line[offset..index].TrimEnd();
            return line[offset..].TrimEnd();
        }
        var result = new StringBuilder();
        for (var index = offset + 1;; index++)
        {
            if (index >= line.Length)
            {
                if (quote != '\'' || lineIndex + 1 >= lines.Length)
                    throw new ParseFailure("UnsupportedMultilineEnvironmentValue", mark);
                result.Append('\n');
                line = lines[++lineIndex];
                index = -1;
                continue;
            }
            var current = line[index];
            if (current == quote)
            {
                var tail = line[(index + 1)..];
                var trimmedTail = tail.TrimStart();
                if (trimmedTail.Length != 0 &&
                    (tail.Length == 0 || !char.IsWhiteSpace(tail[0]) || trimmedTail[0] != '#'))
                    throw new ParseFailure("InvalidEnvironmentFile", mark);
                return result.ToString();
            }
            if (current == '\\' && index + 1 < line.Length)
            {
                var next = line[index + 1];
                if (next == quote || quote == '"' && next == '\\')
                {
                    result.Append(next);
                    index++;
                    continue;
                }
                if (quote == '"')
                {
                    result.Append(next switch
                    {
                        'n' => "\n", 'r' => "\r", 't' => "\t", '$' => "$$",
                        _ => throw new ParseFailure("UnsupportedEnvironmentEscape", mark)
                    });
                    index++;
                    continue;
                }
            }
            result.Append(current);
        }
    }

    private static void ReadServiceEnvironment(YamlNode node, Dictionary<string, string?> variables,
        Dictionary<string, ComposeEnvironmentValue> target)
    {
        if (node is YamlMappingNode mapping)
        {
            foreach (var (key, value) in mapping.Children)
            {
                var name = Text(key);
                if (value is not YamlScalarNode scalar)
                    throw new ParseFailure("ExpectedEnvironmentValue", value.Start);
                Set(name, scalar.Style == ScalarStyle.Plain &&
                    scalar.Value is null or "" or "~" or "null" or "Null" or "NULL" ? null : scalar.Value,
                    value.Start);
            }
        }
        else if (node is YamlSequenceNode sequence)
        {
            foreach (var entry in sequence.Children)
            {
                var text = Text(entry);
                var equals = text.IndexOf('=');
                Set(equals < 0 ? text : text[..equals], equals < 0 ? null : text[(equals + 1)..], entry.Start);
            }
        }
        else
            throw new ParseFailure("ExpectedEnvironmentMappingOrList", node.Start);

        void Set(string name, string? value, Mark mark)
        {
            if (name.Length == 0 || !NameStart(name[0]) ||
                name.Any(c => !NameStart(c) && !char.IsAsciiDigit(c)))
                throw new ParseFailure("InvalidEnvironmentName", mark);
            if (value is null)
                variables.TryGetValue(name, out value);
            target[name] = new(value, new("compose.yaml", mark.Line, mark.Column));
        }
    }
}
