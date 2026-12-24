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
                     "**Try in sandbox…**",
                     "A local image ID is not a pull reference.",
                     "A row without one is refused when you choose it.",
                     "works with the MCP listener off",
                     "needs no MCP setup",
                     "see Agent Sandboxes and opt-in MCP in this guide.",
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
                     "**Agent Sandboxes** > **Retained sandbox data**",
                     "`Retained sandbox data`_",
                     "any build from 26100 on",
                     "newer than 26300",
                     "\"The sandbox trial hasn't been checked on ARM64 with Windows build 28000 yet.\"",
                     "an Arm64-only image on an x64 PC",
                     "PodWin also runs a small helper with the image's shell to track the command.",
                     "``/tmp/.podwin-command-pids``",
                     "The five commands only read, and the sandbox has no network.",
                     "PodWin runs one trial sandbox at a time.",
                     "The review of the next trial names that sandbox in its last field, **Closes first**, with the first eight characters of its ID",
                     "PodWin closes that sandbox first, as closing PodWin does, and then starts the new trial.",
                     "Closing deletes nothing: the storage of that sandbox stays on this PC",
                     "**Cancel** closes nothing, and the next review names the same sandbox.",
                     "While that sandbox still runs, the new trial tells you to stop it first.",
                     "If PodWin can't tell that the sandbox stopped, it does not close it, and the new trial tells you to close PodWin.",
                     "If PodWin can't close the sandbox, the new trial does not start, and the result says so.",
                     "stays unavailable, with its reason shown, until PodWin observes a qualified native runtime on this PC. On other PCs it stays disabled."
                 })
        {
            Assert.Contains(phrase, flat, StringComparison.OrdinalIgnoreCase);
        }

        // "not supported" is also rejected: the subsection makes no support statement at all.
        foreach (var banned in new[]
                 {
                     @"\bDirect\b", @"\bVelopack\b", @"\bwinget\b", @"\bsupported\b",
                     @"\bqualified and available\b", @"\bavailable now\b", @"\btested on\b",
                     // Multi-word phrases only, so the conditional "stays unavailable" sentence is not caught.
                     @"\bunavailable on real hosts\b", @"\bin this release it is unavailable\b",
                     @"\bcan['’]t run today\b", @"\bcannot run today\b", @"\bcan run today\b",
                     @"\bavailable once\b", @"\bready to use\b", @"\bworks on your PC\b",
                     @"\bMCP integration guide\b"
                 })
        {
            Assert.DoesNotMatch(new Regex(banned, RegexOptions.IgnoreCase), flat);
        }

        var images = guide.IndexOf("Images\n------", StringComparison.Ordinal);
        var trial = guide.IndexOf(heading, StringComparison.Ordinal);
        var run = guide.IndexOf("Run an image as a container\n----", StringComparison.Ordinal);
        Assert.True(images >= 0 && trial >= 0 && run >= 0, "A heading is missing from docs\\user-guide.rst.");
        Assert.True(images < trial && trial < run);
        Assert.Equal(1, Regex.Count(guide, $@"^{Regex.Escape(heading)}\n~+$", RegexOptions.Multiline));
    }

    [Fact]
    public void McpGuideSeparatesTheHumanTrialAndLinksToIt()
    {
        var mcp = Regex.Replace(Read("docs", "mcp-integration.rst"), @"\s+", " ");

        Assert.Contains($"**{heading}**", mcp);
        Assert.Contains("user guide", mcp);
        Assert.Contains("separate from MCP", mcp);
    }

    // The link under a starter is in the section of the Pull dialog, where a person looks for it, and says what it does and does not.
    [Fact]
    public void UserGuideSaysWhatTheTrialLinkUnderAStarterDoes()
    {
        var guide = Regex.Replace(Read("docs", "user-guide.rst"), @"\s+", " ");
        var starters = guide[guide.IndexOf("* **Safe starters** lists", StringComparison.Ordinal)..];
        starters = starters[..starters.IndexOf("* The pin button on a row", StringComparison.Ordinal)];

        foreach (var phrase in new[]
                 {
                     "A starter that is good for a sandbox trial, and whose image is already on this PC, also has **Try in sandbox…** under it.",
                     "It closes the dialog and starts the trial of that image, which shows its own review.",
                     "It pulls nothing, and nothing starts until you confirm that review.",
                     "The link is not there while the trial is off on this PC.",
                     "If the image has no build for this PC, the row says so and offers no trial."
                 })
            Assert.Contains(phrase, starters, StringComparison.Ordinal);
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
        return File.ReadAllText(Path.Combine([SourceTree.Root(), .. relative])).Replace("\r\n", "\n");
    }
}
