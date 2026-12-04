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
        var sites = Directory.EnumerateFiles(
                Path.Combine(root, "tests", "PodWin.Core.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetFullPath(path).Equals(thisFile, StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, Initializers: FindProcessStartInfoInitializers(File.ReadAllText(path))))
            .SelectMany(file => file.Initializers
                .Where(initializer => Regex.IsMatch(initializer, @"\bUseShellExecute\s*=\s*false\b"))
                .Select(initializer => (file.Path, Initializer: initializer)))
            .ToArray();
        var violations = sites
            .Where(site => !Regex.IsMatch(site.Initializer, @"\bCreateNoWindow\s*=\s*true\b"))
            .Select(site => Path.GetRelativePath(root, site.Path))
            .ToArray();

        Assert.NotEmpty(sites);
        Assert.Empty(violations);
    }

    [Fact]
    public void AutomatedTestsAndToolsNeverInvokeRealWslOrDocker()
    {
        var root = Root();
        var cs = SourceFiles(Path.Combine(root, "tests"));
        var scripts = Directory.GetFiles(Path.Combine(root, "tools"), "*.ps1");
        var workflows = Directory.GetFiles(Path.Combine(root, ".github", "workflows"), "*.yml");
        Assert.True(cs.Length > 50 && scripts.Length > 5 && workflows.Length == 9, "The scanner found too few files to be meaningful.");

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

    private static string[] FindProcessStartInfoInitializers(string source)
    {
        var initializers = new List<string>();
        foreach (Match match in Regex.Matches(source,
                     @"\bnew\s+(?:System\.Diagnostics\.)?ProcessStartInfo\s*\("))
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
                initializers.Add(source[brace..(closeBrace + 1)]);
        }
        return initializers.ToArray();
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
