using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

internal static class HarnessSource
{
    private const string entry = "Test-Startup.ps1";

    private static readonly Regex include = new(
        @"(?m)^\. \(Join-Path \$PSScriptRoot '(?<part>Test-Startup\.[A-Za-z0-9]+\.ps1)'\)\r?\n",
        RegexOptions.CultureInvariant);
    internal static string SourceEntry => Path.Combine(SourceTree.Root(), "tools", entry);

    internal static string OutputEntry => Path.Combine(
        AppContext.BaseDirectory, "StartupDiagnostics", entry);

    internal static string ReadSource() => ReadSource(SourceEntry);

    internal static string ReadSource(string entryPath) => Expand(entryPath);

    internal static string ReadOutput() => ReadOutput(OutputEntry);

    internal static string ReadOutput(string entryPath) => Expand(entryPath);

    /// <summary>The built harness without its comments. See <see cref="StripComments"/>.</summary>
    internal static string ReadOutputCode() => StripComments(ReadOutput());

    /// <summary>
    /// The script without its comments, for the tests that look for what the harness does: a call that is commented out
    /// with <c>#</c> does nothing, so it must not be found. Every comment character becomes a space and every line break
    /// stays, so offsets and lines are what they were. Strings and here-strings are kept whole, because a <c>#</c> inside
    /// them is text, as in <c>'#32770'</c>.
    /// </summary>
    internal static string StripComments(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var result = new System.Text.StringBuilder(script.Length);
        var index = 0;
        ScanCode(script, ref index, result, inSubexpression: false);
        return result.ToString();
    }

    private static void ScanCode(string text, ref int index, System.Text.StringBuilder result, bool inSubexpression)
    {
        var depth = 0;
        while (index < text.Length)
        {
            var current = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';
            if (current == '`' && index + 1 < text.Length)
            {
                // A backtick escapes the next character, so an escaped quote or # starts nothing.
                result.Append(current).Append(next);
                index += 2;
            }
            else if (current == '<' && next == '#')
            {
                var end = text.IndexOf("#>", index + 2, StringComparison.Ordinal);
                var stop = end < 0 ? text.Length : end + 2;
                for (; index < stop; index++)
                    result.Append(text[index] is '\r' or '\n' ? text[index] : ' ');
            }
            else if (current == '#' && StartsToken(text, index))
            {
                for (; index < text.Length && text[index] is not ('\r' or '\n'); index++)
                    result.Append(' ');
            }
            else if (current == '@' && next is '\'' or '"' && StartsHereString(text, index))
            {
                CopyHereString(text, ref index, result);
            }
            else if (current == '\'')
            {
                CopySingleQuoted(text, ref index, result);
            }
            else if (current == '"')
            {
                CopyDoubleQuoted(text, ref index, result);
            }
            else
            {
                if (current == '(')
                    depth++;
                else if (current == ')')
                {
                    if (inSubexpression && depth == 0)
                        return;
                    depth--;
                }
                result.Append(current);
                index++;
            }
        }
    }

    // A # begins a comment where a token begins. Inside a word, as in a color like #FF00FF, it is part of the word.
    private static bool StartsToken(string text, int index) =>
        index == 0 || char.IsWhiteSpace(text[index - 1]) || text[index - 1] is ';' or '(' or '{' or '|';

    private static bool StartsHereString(string text, int index)
    {
        var after = index + 2;
        while (after < text.Length && text[after] is ' ' or '\t')
            after++;
        return after < text.Length && text[after] is '\r' or '\n';
    }

    // A here-string ends at a line that begins with its closing quote and @.
    private static void CopyHereString(string text, ref int index, System.Text.StringBuilder result)
    {
        var terminator = $"{text[index + 1]}@";
        result.Append(text, index, 2);
        index += 2;
        while (index < text.Length)
        {
            if (text[index] == '\n' && string.CompareOrdinal(text, index + 1, terminator, 0, 2) == 0)
            {
                result.Append('\n').Append(terminator);
                index += 3;
                return;
            }
            result.Append(text[index]);
            index++;
        }
    }

    // A doubled quote is a quote.
    private static void CopySingleQuoted(string text, ref int index, System.Text.StringBuilder result)
    {
        result.Append(text[index++]);
        while (index < text.Length)
        {
            var current = text[index++];
            result.Append(current);
            if (current != '\'')
                continue;
            if (index < text.Length && text[index] == '\'')
            {
                result.Append('\'');
                index++;
                continue;
            }
            return;
        }
    }

    // A backtick escapes a character, a doubled quote is a quote, and $( ) holds code that may hold strings of its own.
    private static void CopyDoubleQuoted(string text, ref int index, System.Text.StringBuilder result)
    {
        result.Append(text[index++]);
        while (index < text.Length)
        {
            var current = text[index];
            if (current == '`' && index + 1 < text.Length)
            {
                result.Append(current).Append(text[index + 1]);
                index += 2;
            }
            else if (current == '"')
            {
                result.Append(current);
                index++;
                if (index < text.Length && text[index] == '"')
                {
                    result.Append('"');
                    index++;
                    continue;
                }
                return;
            }
            else if (current == '$' && index + 1 < text.Length && text[index + 1] == '(')
            {
                result.Append("$(");
                index += 2;
                ScanCode(text, ref index, result, inSubexpression: true);
                if (index < text.Length)
                {
                    result.Append(text[index]);
                    index++;
                }
            }
            else
            {
                result.Append(current);
                index++;
            }
        }
    }

    internal static string ExpandedSourcePath() =>
        ExpandedSourcePath(SourceEntry, Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "expanded"));

    internal static string ExpandedSourcePath(string entryPath, string expandedRoot) =>
        Materialize(ReadSource(entryPath), expandedRoot);

    internal static string ExpandedOutputPath() =>
        ExpandedOutputPath(OutputEntry, Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "expanded"));

    internal static string ExpandedOutputPath(string entryPath, string expandedRoot) =>
        Materialize(ReadOutput(entryPath), expandedRoot);

    internal static IReadOnlyList<string> IncludedParts(string entryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(entryPath);
        var root = File.ReadAllText(entryPath);
        return include.Matches(root)
            .Cast<Match>()
            .Select(match => match.Groups["part"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    internal static string Expand(string entryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(entryPath);

        var rootText = File.ReadAllText(entryPath);
        var matches = include.Matches(rootText).Cast<Match>().ToArray();
        var included = new HashSet<string>(StringComparer.Ordinal);
        var result = new System.Text.StringBuilder(rootText.Length);
        var position = 0;

        foreach (var match in matches)
        {
            var partName = match.Groups["part"].Value;
            if (!included.Add(partName))
                throw new InvalidDataException($"Duplicate harness include: {partName}");

            result.Append(rootText, position, match.Index - position);

            var partPath = Path.Combine(Path.GetDirectoryName(entryPath)!, partName);
            if (!File.Exists(partPath))
                throw new FileNotFoundException($"Harness include part is missing: {partName}", partPath);

            var partText = File.ReadAllText(partPath);
            if (!partText.EndsWith('\n'))
                throw new InvalidDataException($"Harness include part lacks a final newline: {partName}");
            if (include.IsMatch(partText))
                throw new InvalidDataException($"Nested harness include is not allowed: {partName}");

            result.Append(partText);
            position = match.Index + match.Length;
        }

        result.Append(rootText, position, rootText.Length - position);
        var expanded = result.ToString();

        if (include.IsMatch(expanded))
            throw new InvalidDataException("The expanded harness still contains an include.");
        if (expanded.Contains('\uFEFF'))
            throw new InvalidDataException("The expanded harness contains a BOM character.");

        var directory = Path.GetDirectoryName(entryPath)!;
        foreach (var file in Directory.EnumerateFiles(directory, "Test-Startup.*.ps1", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(file);
            if (!fileName.Equals(entry, StringComparison.Ordinal) &&
                !included.Contains(fileName))
                throw new InvalidDataException($"Unknown harness part: {fileName}");
        }

        return expanded;
    }

    internal static string Materialize(string expandedText, string expandedRoot)
    {
        ArgumentNullException.ThrowIfNull(expandedText);
        ArgumentException.ThrowIfNullOrEmpty(expandedRoot);

        var encoding = new System.Text.UTF8Encoding(true);
        var expected = encoding.GetPreamble()
            .Concat(encoding.GetBytes(expandedText))
            .ToArray();
        var sha = System.Security.Cryptography.SHA256.HashData(
            new System.Text.UTF8Encoding(false).GetBytes(expandedText));
        var sha16 = Convert.ToHexString(sha)[..16].ToLowerInvariant();
        var targetDirectory = Path.Combine(expandedRoot, sha16);
        var targetPath = Path.Combine(targetDirectory, entry);
        Directory.CreateDirectory(targetDirectory);

        var tempPath = Path.Combine(targetDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, expected);
            try
            {
                File.Move(tempPath, targetPath, false);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                var existing = ReadExistingBytes(targetPath);
                if (existing is null || !existing.SequenceEqual(expected))
                    throw new InvalidDataException(
                        $"Materialized harness content differs at {targetPath}.", null);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        if (!File.Exists(targetPath))
            throw new InvalidDataException($"Materialized harness is missing: {targetPath}");
        var verified = ReadExistingBytes(targetPath);
        if (verified is null || !verified.SequenceEqual(expected))
            throw new InvalidDataException(
                $"Materialized harness content differs at {targetPath}.", null);

        return targetPath;
    }

    private static byte[]? ReadExistingBytes(string path)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException) when (attempt < 49)
            {
                Thread.Sleep(10);
            }
        }

        return null;
    }

    internal static string ReadNativeSmokeRuntimeTestsSource() =>
        ReadNativeSmokeRuntimeTestsSource(Path.Combine(SourceTree.Root(), "tests", "PodWin.Core.Tests"));

    internal static string ReadNativeSmokeRuntimeTestsSource(string directory)
    {
        var result = new System.Text.StringBuilder();
        result.Append(File.ReadAllText(Path.Combine(directory, "NativeSmokeRuntimeTests.cs")));

        foreach (var file in Directory.EnumerateFiles(
                     directory, "NativeSmokeRuntimeTests.*.cs", SearchOption.TopDirectoryOnly)
                     .OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            result.Append(File.ReadAllText(file));
        }

        return result.ToString();
    }
}
