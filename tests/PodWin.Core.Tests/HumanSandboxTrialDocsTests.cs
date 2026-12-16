using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialDocsTests
{
    private const string heading = "Try an image in a sandbox";

    [Fact]
    public void UserGuideDocumentsHumanSandboxTrialSeparatelyFromMcpWithoutSupportClaims()
    {
        var guide = Read("docs", "user-guide.rst");
        var section = Subsection(guide);
        var flat = Regex.Replace(section, @"\s+", " ");

        foreach (var phrase in new[]
                 {
                     "**Try in sandbox**",
                     "A local image ID is not a pull reference.",
                     "works with the MCP listener off",
                     "needs no MCP setup",
                     "MCP integration guide",
                     "network pull",
                     "separate sandbox session",
                     "``cat /etc/os-release``",
                     "deny all",
                     "600 seconds",
                     "60 seconds",
                     "16,384 UTF-8 bytes",
                     "**Cancel** creates nothing",
                     "observed exit code",
                     "truncated",
                     "timed out",
                     "stop was requested",
                     "stop was confirmed",
                     "does not delete retained sandbox storage",
                     "separate consent",
                     "stays unavailable, with its reason shown, until PodWin observes a qualified native runtime",
                     "unavailable on real hosts"
                 })
        {
            Assert.Contains(phrase, flat, StringComparison.OrdinalIgnoreCase);
        }

        // "not supported" is also rejected: the subsection makes no support statement at all.
        foreach (var banned in new[]
                 {
                     @"\bDirect\b", @"\bVelopack\b", @"\bwinget\b", @"\bsupported\b",
                     @"\bqualified and available\b", @"\bavailable now\b", @"\btested on\b"
                 })
        {
            Assert.DoesNotMatch(new Regex(banned, RegexOptions.IgnoreCase), flat);
        }

        Assert.True(guide.IndexOf("Images\n------", StringComparison.Ordinal)
            < guide.IndexOf(heading, StringComparison.Ordinal));
        Assert.True(guide.IndexOf(heading,  StringComparison.Ordinal)
            < guide.IndexOf("Run an image as a container\n----", StringComparison.Ordinal));
    }

    [Fact]
    public void McpGuideSeparatesTheHumanTrialAndLinksToIt()
    {
        var mcp = Regex.Replace(Read("docs", "mcp-integration.rst"), @"\s+", " ");

        Assert.Contains($"**{heading}**", mcp);
        Assert.Contains("user guide", mcp);
        Assert.Contains("separate from MCP", mcp);
    }

    private static string Subsection(string guide)
    {
        var match = Regex.Match(
            guide,
            $@"^{Regex.Escape(heading)}\n~+\n(?<body>.*?)(?=^[^\n]+\n[-=~]{{4,}}\n|\z)",
            RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(match.Success, $"docs\\user-guide.rst has no '{heading}' subsection.");
        return match.Groups["body"].Value;
    }

    private static string Read(params string[] relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, .. relative])).Replace("\r\n", "\n");
    }
}
