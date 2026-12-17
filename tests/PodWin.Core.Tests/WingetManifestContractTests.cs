namespace PodWin.Core.Tests;

public sealed class WingetManifestContractTests
{
    private static readonly string[] retiredMarkers =
    [
        "winget-pkgs",
        "wingetcreate",
        "PODWIN_WINGET_AUTOPUBLISH",
        "WINGET_TOKEN",
        "WINGET_FORK_USER",
        "winget validate --manifest",
        "Manifest validation failed.",
        "Manifest Error:",
        "Manifest Warning: Unknown field.",
        "MSStoreProductIdentifier",
        "InstallerType: msstore"
    ];

    [Fact]
    public void CommunityWingetAssetsAreRetired()
    {
        var root = SourceTree.Root();

        Assert.False(File.Exists(Path.Combine(root, ".github", "workflows", "publish-winget.yml")));
        Assert.False(Directory.Exists(Path.Combine(root, "winget")));
        Assert.False(File.Exists(Path.Combine(root, "tools", "New-WingetManifest.ps1")));
    }

    [Fact]
    public void DocsAndWorkflowsDoNotClaimCommunityWingetDistribution()
    {
        var root = SourceTree.Root();
        var files = Directory
            .EnumerateFiles(Path.Combine(root, "docs"), "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".md" or ".rst")
            .Prepend(Path.Combine(root, "README.rst"))
            .Concat(Directory.EnumerateFiles(
                Path.Combine(root, ".github", "workflows"), "*.yml"))
            .Concat(Directory.EnumerateFiles(
                Path.Combine(root, "store-submission"), "*.md"))
            .Concat(Directory.EnumerateFiles(
                Path.Combine(root, "tools"), "*.ps1"))
            .Concat(Directory.EnumerateFiles(
                Path.Combine(root, ".github"), "*.md"));

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var marker in retiredMarkers)
                Assert.DoesNotContain(marker, text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(
            "winget install --id 9P48Q1CXZ8KH --source msstore",
            SourceTree.Read("README.rst"),
            StringComparison.Ordinal);
        Assert.Contains(
            "winget install --id 9P48Q1CXZ8KH --source msstore",
            SourceTree.Read(@"docs\distribution\direct-release-runbook.rst"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ReadmePublishesOfficialStoreAndDirectInstallRoutes()
    {
        var readme = SourceTree.Read("README.rst");
        Assert.Contains(
            "https://apps.microsoft.com/detail/9P48Q1CXZ8KH", readme);
        Assert.Contains(
            "ms-windows-store://pdp/?productid=9P48Q1CXZ8KH", readme);
        Assert.Contains(
            "winget install --id 9P48Q1CXZ8KH --source msstore", readme);
        Assert.Contains("optional unsigned Velopack", readme,
            StringComparison.Ordinal);
        Assert.Contains("Windows SmartScreen may warn", readme,
            StringComparison.Ordinal);
        Assert.DoesNotContain("winget-pkgs pull request", readme,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("winget install MightyB.PodWin", readme,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("winget install PodWin", readme,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "MightyB is the Microsoft Store publisher handle for Brian Swiger (mightybs.com).",
            readme);
        Assert.DoesNotContain("no public release", readme, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not published yet", readme, StringComparison.OrdinalIgnoreCase);
    }
}
