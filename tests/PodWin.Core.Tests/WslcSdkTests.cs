using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class WslcSdkTests
{
    [Fact]
    public void CodeNamesThePackageVersionThatIsRestored()
    {
        var pin = Assert.Single(
            XDocument.Parse(SourceTree.Read("Directory.Packages.props")).Descendants("PackageVersion"),
            item => (string?)item.Attribute("Include") == "Microsoft.WSL.Containers");
        Assert.Equal(WslcSdk.PackageVersion, (string?)pin.Attribute("Version"));
    }

    [Fact]
    public void RuntimeContextsTakeTheSdkVersionFromOnePlace()
    {
        // In every runtime context the SDK version sits next to the Windows build or the architecture.
        var literal = new Regex(
            @"""\d+\.\d+\.\d+""\s*,\s*(?:(?:System\.)?Environment\.OSVersion|\d{5}\b)|" +
            @"HostArchitecture\.Current\(\)\s*,\s*""\d+\.\d+");
        // A line that names the SDK next to a quoted version, such as a const. QualifiedSdkVersion is deliberate:
        // it records the SDK that Load was last proven with, which is not always the bundled one.
        var namedLiteral = new Regex(
            @"sdk[^\r\n]*""\d+\.\d+\.\d+(?:\.\d+)?""|""\d+\.\d+\.\d+(?:\.\d+)?""[^\r\n]*sdk",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var source = Path.Combine(SourceTree.Root(), "src");
        var offenders = SourceFiles(source, "*.cs")
            .Where(file => literal.IsMatch(File.ReadAllText(file)) ||
                File.ReadLines(file).Any(line =>
                    !line.Contains("QualifiedSdkVersion", StringComparison.Ordinal) && namedLiteral.IsMatch(line)))
            .Select(file => Path.GetRelativePath(source, file));
        Assert.Empty(offenders);
    }

    [Fact]
    public void ShippedTextNamesOnlyTheBundledSdkVersion()
    {
        var root = SourceTree.Root();
        var offenders = new List<string>();
        foreach (var file in ShippedTextFiles(root))
        {
            var inCode = file.EndsWith(".cs", StringComparison.Ordinal);
            foreach (var statement in SdkVersionStatements(WithoutPreviousReleaseNotes(File.ReadAllText(file))))
            {
                // Code does not state the SDK version in prose either: it names WslcSdk instead.
                if (inCode || statement.Version != WslcSdk.PackageVersion)
                    offenders.Add($"{Path.GetRelativePath(root, file)}:{statement.Line} says \"{statement.Text}\"");
            }
        }
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void AboutNamesTheBundledSdkInEveryLocale(string locale)
    {
        var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw");
        var body = Assert.Single(
            XDocument.Load(path).Root!.Elements("data"),
            item => (string?)item.Attribute("name") == "AboutNotesQualifiedBody.Text").Element("value")!.Value;

        var statement = Assert.Single(SdkVersionStatements(body));
        Assert.Equal(WslcSdk.PackageVersion, statement.Version);
    }

    [Theory]
    [InlineData("The exact SDK package remains 3.0.3.")]
    [InlineData("keep every SDK gate: the exact SDK package 3.0.3, and the installed-runtime floor.")]
    [InlineData("The SDK is pinned\r\n  at 3.0.3. On builds 26100 and 26200")]
    [InlineData("SDK 3.0.3 does not establish prompt remote cancellation.")]
    [InlineData("PodWin's built-in WSLc SDK at exactly version 3.0.3; and installed WSLc runtime")]
    [InlineData("Microsoft.WSL.Containers 3.0.3 is an App dependency.")]
    [InlineData("PodWin wird mit dem WSLc-SDK 3.0.3 erstellt.")]
    [InlineData("PodWinはWSLc SDK 3.0.3でビルドされています。")]
    public void StaleSdkStatementsAreFoundInEveryForm(string text)
    {
        var statement = Assert.Single(SdkVersionStatements(text));
        Assert.Equal("3.0.3", statement.Version);
    }

    [Theory]
    [InlineData(".NET SDK 11.0.100 for development.")]
    [InlineData("implemented with the official ModelContextProtocol 2.4.0 SDK.")]
    [InlineData("Windows App SDK 2.6.5 with WinUI 3")]
    [InlineData("agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later.")]
    [InlineData("use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor.")]
    public void SdkStatementsIgnoreOtherSdksAndRuntimeVersions(string text) =>
        Assert.Empty(SdkVersionStatements(text));

    private sealed record SdkStatement(string Version, int Line, string Text);

    // The number sits right after "SDK" or the package name, optionally after a few plain words such as "package
    // remains pinned to". The translations keep that form on purpose, so one scan covers every language.
    private static readonly Regex sdkVersionStatement = new(
        @"(?<!\.NET\s|Windows App\s)\bSDK(?:\s+package)?(?:\s+(?:remains|is|are|pinned|to|at|exactly|version))*" +
        @"\s+(?<version>\d+\.\d+\.\d+)(?!\.?\d)|" +
        @"\bMicrosoft\.WSL\.Containers[ /]+(?<version>\d+\.\d+\.\d+)(?!\.?\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<SdkStatement> SdkVersionStatements(string text) =>
        sdkVersionStatement.Matches(text).Select(match => new SdkStatement(
            match.Groups["version"].Value,
            text.AsSpan(0, match.Index).Count('\n') + 1,
            Regex.Replace(match.Value, @"\s+", " ")));

    // Release notes of earlier versions keep describing the SDK that those versions shipped with.
    private static string WithoutPreviousReleaseNotes(string text)
    {
        var heading = Regex.Match(text, @"^#{2,3} Previous release notes[^\n]*\n", RegexOptions.Multiline);
        if (!heading.Success)
            return text;
        var start = heading.Index + heading.Length;
        var next = Regex.Match(text[start..], @"^#{1,3} ", RegexOptions.Multiline);
        var end = next.Success ? start + next.Index : text.Length;
        return string.Concat(text.AsSpan(0, heading.Index), new string('\n', text.AsSpan(heading.Index, end - heading.Index).Count('\n')),
            text.AsSpan(end));
    }

    private static IEnumerable<string> ShippedTextFiles(string root)
    {
        var docs = Path.Combine(root, "docs");
        IEnumerable<string>[] groups =
        [
            Directory.EnumerateFiles(Path.Combine(root, "src", "PodWin.App", "Strings"), "*.resw", SearchOption.AllDirectories),
            Directory.EnumerateFiles(docs, "*.rst", SearchOption.AllDirectories),
            Directory.EnumerateFiles(docs, "*.md", SearchOption.AllDirectories),
            Directory.EnumerateFiles(Path.Combine(root, "store-submission"), "*.md"),
            [Path.Combine(root, "README.rst")],
            SourceFiles(Path.Combine(root, "src"), "*.xaml"),
            SourceFiles(Path.Combine(root, "src"), "*.cs")
        ];
        return groups.SelectMany(files => files);
    }

    private static IEnumerable<string> SourceFiles(string directory, string pattern) =>
        Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));
}
