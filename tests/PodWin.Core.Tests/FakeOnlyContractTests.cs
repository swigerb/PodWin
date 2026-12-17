using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class FakeOnlyContractTests
{
    private const string forbiddenNames = "wsl|wslc|docker|podman";

    private static readonly Regex csLaunch = new(
        $@"(?:ProcessStartInfo|Process\.Start)\s*\(\s*@?""(?:[^""]*[\\/])?(?:{forbiddenNames})(?:\.exe)?""", RegexOptions.IgnoreCase);

    private static readonly Regex scriptLaunch = new(
        $@"^\s*(?:&\s*)?(?:{forbiddenNames})(?:\.exe)?(?:\s|$)|^\s*(?:&\s*)?['""](?:[^'""]*[\\/])?(?:{forbiddenNames})(?:\.exe)?['""]\s|Start-Process\s+['""]?(?:{forbiddenNames})\b",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Regex shutdown = new("--" + "shut" + "down\\b", RegexOptions.IgnoreCase);

    [Fact]
    public void DirectTestProcessesSuppressConsoleWindows()
    {
        string root = Root();
        string thisFile = Path.GetFullPath(Path.Combine(
            root, "tests", "PodWin.Core.Tests", nameof(FakeOnlyContractTests) + ".cs"));
        var testFiles = Directory.EnumerateFiles(
                Path.Combine(root, "tests", "PodWin.Core.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetFullPath(path).Equals(thisFile, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var sources = testFiles
            .Select(path => (Path: path, Source: File.ReadAllText(path)))
            .ToArray();
        var sites = sources
            .SelectMany(file => FindExplicitProcessStartInfoLaunchSites(file.Source)
                .Select(site => (file.Path, site.Initializer)))
            .ToArray();
        var violations = sources
            .SelectMany(file => FindConsoleWindowViolations(
                Path.GetRelativePath(root, file.Path),
                file.Source))
            .ToArray();

        Assert.True(sites.Length >= 10,
            $"The console-launch guard found only {sites.Length} parsed explicit ProcessStartInfo launch sites.");
        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("safe-baseline",
        "ProcessStartInfo info = new(\"tool.exe\") { UseShellExecute = false, CreateNoWindow = true };",
        null)]
    [InlineData("explicit-process-start-info-missing-create-no-window",
        "var info = new ProcessStartInfo(\"tool.exe\") { UseShellExecute = false };",
        "ProcessStartInfo: missing CreateNoWindow = true")]
    [InlineData("explicit-qualified-process-start-info-missing-create-no-window",
        "var info = new System.Diagnostics.ProcessStartInfo(\"tool.exe\") { UseShellExecute = false };",
        "ProcessStartInfo: missing CreateNoWindow = true")]
    [InlineData("explicit-process-start-info-safe",
        "var info = new ProcessStartInfo(\"tool.exe\") { UseShellExecute = false, CreateNoWindow = true };",
        null)]
    [InlineData("target-typed-missing-create-no-window",
        "ProcessStartInfo info = new(\"tool.exe\") { UseShellExecute = false };",
        "target-typed ProcessStartInfo")]
    [InlineData("direct-process-start",
        "ProcessStartInfo info = new(\"tool.exe\") { UseShellExecute = false, CreateNoWindow = true }; " +
        "\nProcess.Start(\"tool.exe\", \"--help\");",
        "direct Process.Start")]
    [InlineData("create-no-window-false",
        "ProcessStartInfo info = new(\"tool.exe\") { UseShellExecute = false, CreateNoWindow = true }; " +
        "\ninfo.CreateNoWindow = false;",
        "CreateNoWindow=false assignment")]
    [InlineData("safe-after-fix",
        "ProcessStartInfo info = new(\"tool.exe\") { UseShellExecute = false, CreateNoWindow = true }; " +
        "\nProcess.Start(info);",
        null)]
    public void ConsoleWindowGuardFixtures(string form, string source, string? expectedForm)
    {
        var violations = FindConsoleWindowViolations("fixture.cs", source);

        if (expectedForm is null)
        {
            Assert.True(violations.Count == 0, $"{form}: safe fixture was rejected: {string.Join("; ", violations)}");
        }
        else
        {
            var violation = Assert.Single(violations);
            Assert.Contains(expectedForm, violation, StringComparison.Ordinal);
            Assert.StartsWith("fixture.cs:", violation, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AutomatedTestsAndToolsNeverInvokeRealWslOrDocker()
    {
        var root = Root();
        var cs = SourceFiles(Path.Combine(root, "tests"));
        var scripts = Directory.GetFiles(Path.Combine(root, "tools"), "*.ps1");
        var workflows = Directory.GetFiles(Path.Combine(root, ".github", "workflows"), "*.yml");
        Assert.True(
            cs.Length > 50 && scripts.Length > 5 && workflows.Length == WorkflowText.Files.Count,
            "The scanner found too few files to be meaningful.");

        var violations = cs.SelectMany(path => FindCsViolations(Path.GetRelativePath(root, path), File.ReadAllText(path)))
            .Concat(scripts.Concat(workflows).SelectMany(path => FindScriptViolations(Path.GetRelativePath(root, path), File.ReadAllText(path))))
            .ToArray();
        Assert.True(violations.Length == 0, "Forbidden real-runtime invocation: " + string.Join("; ", violations));
    }

    [Theory]
    [InlineData("cs", "var p = new ProcessStartInfo(\"{0}\");")]
    [InlineData("cs", "Process.Start(@\"C:\\Windows\\System32\\{0}.exe\", \"--list\");")]
    [InlineData("cs", "args.Add(\"--{1}\");")]
    [InlineData("ps1", "{0} --list")]
    [InlineData("ps1", "& {0}.exe ps")]
    [InlineData("ps1", "    & '{0}' ps")]
    [InlineData("ps1", "Start-Process {0} -ArgumentList ps")]
    [InlineData("ps1", "      run: {0} --{1}")]
    public void ScannerFlagsPlantedForbiddenInvocations(string kind, string template)
    {
        // Names are assembled at run time so this file never contains a literal launch pattern.
        var name = "ws" + "lc";
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, name, "shut" + "down");
        var found = kind == "cs" ? FindCsViolations("planted.cs", text) : FindScriptViolations("planted.ps1", text);
        Assert.NotEmpty(found);
    }

    [Theory]
    [InlineData("ps1", "'WSL version',")]
    [InlineData("ps1", "Write-Output 'checking wsl health text'")]
    [InlineData("cs", "var image = new ImagePullRequest(\"docker.io/library/alpine:latest\");")]
    [InlineData("cs", "var p = new ProcessStartInfo(\"pwsh\");")]
    public void ScannerIgnoresBenignText(string kind, string text)
    {
        var found = kind == "cs" ? FindCsViolations("benign.cs", text) : FindScriptViolations("benign.ps1", text);
        Assert.Empty(found);
    }

    internal static IReadOnlyList<string> FindCsViolations(string path, string text) =>
        text.Split('\n').Select((line, index) => (line, number: index + 1))
            .Where(item => csLaunch.IsMatch(item.line) || shutdown.IsMatch(item.line))
            .Select(item => $"{path}:{item.number}").ToArray();

    internal static IReadOnlyList<string> FindScriptViolations(string path, string text) =>
        text.Split('\n').Select((line, index) => (line, number: index + 1))
            .Where(item => scriptLaunch.IsMatch(item.line) || shutdown.IsMatch(item.line))
            .Select(item => $"{path}:{item.number}").ToArray();

    internal static IReadOnlyList<string> FindConsoleWindowViolations(string path, string source)
    {
        var violations = new List<string>();

        foreach (var site in FindExplicitProcessStartInfoLaunchSites(source))
        {
            if (Regex.IsMatch(site.Initializer, @"\bUseShellExecute\s*=\s*false\b") &&
                !Regex.IsMatch(site.Initializer, @"\bCreateNoWindow\s*=\s*true\b"))
            {
                violations.Add($"{path}:{LineNumber(source, site.Brace)}: ProcessStartInfo: missing CreateNoWindow = true");
            }
        }

        foreach (Match match in Regex.Matches(source,
                     @"\bProcessStartInfo\s+[A-Za-z_]\w*\s*=\s*new\s*\("))
        {
            FindUnsafeInitializer(
                source,
                path,
                match.Index + match.Length - 1,
                "target-typed ProcessStartInfo",
                violations);
        }

        foreach (Match match in Regex.Matches(source,
                     @"\b(?:System\.Diagnostics\.)?Process\.Start\s*\("))
        {
            int openParenthesis = match.Index + match.Length - 1;
            int closeParenthesis = FindMatchingDelimiter(source, openParenthesis, '(', ')');
            if (closeParenthesis < 0)
                continue;

            string arguments = source[(openParenthesis + 1)..closeParenthesis];
            if (!IsLegitimateSingleArgumentStart(arguments))
            {
                violations.Add($"{path}:{LineNumber(source, match.Index)}: direct Process.Start");
            }
        }

        foreach (Match match in Regex.Matches(source, @"\bCreateNoWindow\s*=\s*false\b"))
        {
            violations.Add($"{path}:{LineNumber(source, match.Index)}: CreateNoWindow=false assignment");
        }

        return violations
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<(int Brace, string Initializer)> FindExplicitProcessStartInfoLaunchSites(string source)
    {
        var sites = new List<(int Brace, string Initializer)>();
        foreach (Match match in Regex.Matches(source,
                     @"\b(?:System\.Diagnostics\.)?ProcessStartInfo\s*\("))
        {
            int closeParenthesis = FindMatchingDelimiter(source, match.Index + match.Length - 1, '(', ')');
            if (closeParenthesis < 0)
                continue;

            int brace = closeParenthesis + 1;
            while (brace < source.Length && char.IsWhiteSpace(source[brace]))
                brace++;
            if (brace >= source.Length || source[brace] != '{')
                continue;

            int closeBrace = FindMatchingDelimiter(source, brace, '{', '}');
            if (closeBrace >= 0)
                sites.Add((brace, source[brace..(closeBrace + 1)]));
        }
        return sites;
    }

    private static void FindUnsafeInitializer(
        string source,
        string path,
        int openParenthesis,
        string form,
        List<string> violations)
    {
        int closeParenthesis = FindMatchingDelimiter(source, openParenthesis, '(', ')');
        if (closeParenthesis < 0)
            return;

        int brace = closeParenthesis + 1;
        while (brace < source.Length && char.IsWhiteSpace(source[brace]))
            brace++;
        if (brace >= source.Length || source[brace] != '{')
            return;

        int closeBrace = FindMatchingDelimiter(source, brace, '{', '}');
        if (closeBrace < 0)
            return;

        string initializer = source[brace..(closeBrace + 1)];
        if (Regex.IsMatch(initializer, @"\bUseShellExecute\s*=\s*false\b") &&
            !Regex.IsMatch(initializer, @"\bCreateNoWindow\s*=\s*true\b"))
        {
            violations.Add($"{path}:{LineNumber(source, brace)}: {form}: missing CreateNoWindow = true");
        }
    }

    private static bool IsLegitimateSingleArgumentStart(string arguments)
    {
        string first = arguments.Trim();
        if (first.Length == 0)
            return true;

        int comma = FindTopLevelComma(first);
        if (comma >= 0)
            return false;

        if (first.StartsWith('"') ||
            first.StartsWith("@\"", StringComparison.Ordinal) ||
            first.StartsWith("$\"", StringComparison.Ordinal) ||
            first.StartsWith("$@\"", StringComparison.Ordinal) ||
            first.StartsWith("@$\"", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static int FindTopLevelComma(string text)
    {
        var depth = 0;
        var inString = false;
        var inCharacter = false;
        var inLineComment = false;
        var inBlockComment = false;
        for (var index = 0; index < text.Length; index++)
        {
            char current = text[index];
            char next = index + 1 < text.Length ? text[index + 1] : '\0';
            if (inLineComment)
            {
                if (current == '\n')
                    inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (current == '*' && next == '/')
                {
                    inBlockComment = false;
                    index++;
                }
                continue;
            }
            if (inString)
            {
                if (current == '\\')
                    index++;
                else if (current == '"')
                    inString = false;
                continue;
            }
            if (inCharacter)
            {
                if (current == '\\')
                    index++;
                else if (current == '\'')
                    inCharacter = false;
                continue;
            }
            if (current == '/' && next == '/')
            {
                inLineComment = true;
                index++;
            }
            else if (current == '/' && next == '*')
            {
                inBlockComment = true;
                index++;
            }
            else if (current == '"')
                inString = true;
            else if (current == '\'')
                inCharacter = true;
            else if (current is '(' or '[' or '{')
                depth++;
            else if (current is ')' or ']' or '}')
                depth--;
            else if (current == ',' && depth == 0)
                return index;
        }
        return -1;
    }

    private static int LineNumber(string source, int index)
    {
        return source[..index].Count(character => character == '\n') + 1;
    }

    private static int FindMatchingDelimiter(string source, int open, char opening, char closing)
    {
        var depth = 0;
        var inString = false;
        var inCharacter = false;
        var inLineComment = false;
        var inBlockComment = false;
        for (var index = open; index < source.Length; index++)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (inLineComment)
            {
                if (current == '\n')
                    inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (current == '*' && next == '/')
                {
                    inBlockComment = false;
                    index++;
                }
                continue;
            }
            if (inString)
            {
                if (current == '\\')
                    index++;
                else if (current == '"')
                    inString = false;
                continue;
            }
            if (inCharacter)
            {
                if (current == '\\')
                    index++;
                else if (current == '\'')
                    inCharacter = false;
                continue;
            }
            if (current == '/' && next == '/')
            {
                inLineComment = true;
                index++;
                continue;
            }
            if (current == '/' && next == '*')
            {
                inBlockComment = true;
                index++;
                continue;
            }
            if (current == '"')
            {
                inString = true;
                continue;
            }
            if (current == '\'')
            {
                inCharacter = true;
                continue;
            }
            if (current == opening)
                depth++;
            else if (current == closing && --depth == 0)
                return index;
        }
        return -1;
    }

    private static string Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    private static string[] SourceFiles(string root)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.TryPop(out var directory))
        {
            files.AddRange(Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly));

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    continue;

                pending.Push(child);
            }
        }

        return files.ToArray();
    }
}
