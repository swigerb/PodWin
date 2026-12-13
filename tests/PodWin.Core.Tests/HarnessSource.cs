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
