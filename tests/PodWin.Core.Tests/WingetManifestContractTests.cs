namespace PodWin.Core.Tests;

public sealed class WingetManifestContractTests
{
    [Fact]
    public void GeneratorPinsCurrentSchemaAndActualVelopackRegistration()
    {
        var script = SourceTree.Read(@"tools\New-WingetManifest.ps1");
        const string root = @"winget\manifests\m\MightyB\PodWin\1.1.0";
        var installer = SourceTree.Read($@"{root}\MightyB.PodWin.installer.yaml");
        var locale = SourceTree.Read($@"{root}\MightyB.PodWin.locale.en-US.yaml");
        var version = SourceTree.Read($@"{root}\MightyB.PodWin.yaml");

        Assert.Contains("Get-FileHash", script);
        Assert.Contains("winget validate --manifest $OutputDirectory", script);
        Assert.Contains(@"winget\manifests\m\MightyB\PodWin\$Version", script);
        Assert.Contains("ManifestVersion: 1.28.0", version);
        Assert.Contains("winget-manifest.version.1.28.0.schema.json", version);
        Assert.Contains("PackageIdentifier: MightyB.PodWin", version);
        Assert.Contains("ManifestVersion: 1.28.0", installer);
        Assert.Contains("winget-manifest.installer.1.28.0.schema.json", installer);
        Assert.Contains("InstallerType: exe", installer);
        Assert.Contains("Scope: user", installer);
        Assert.Equal(2, Count(installer, "  InstallerSha256: "));
        Assert.Equal(2, Count(installer, "\n  ProductCode: PodWin"));
        Assert.Equal(2, Count(installer, "    ProductCode: PodWin"));
        Assert.Equal(2, Count(installer, "\n  - DisplayName: PodWin"));
        Assert.Equal(2, Count(installer, "    DisplayVersion: 1.1.0"));
        Assert.Contains("Publisher: Brian Swiger", installer);
        Assert.Contains("Silent: --silent", installer);
        Assert.Contains("SilentWithProgress: --silent", installer);
        Assert.Contains("Publisher: MightyB", locale);
        Assert.Contains("winget-manifest.defaultLocale.1.28.0.schema.json", locale);
        Assert.Contains("PublisherUrl: https://mightybs.com", locale);
        Assert.Contains("PublisherSupportUrl: https://podwin.app", locale);
        Assert.Contains("PrivacyUrl: https://podwin.app/privacy", locale);
        Assert.Contains("License: Apache-2.0", locale);
        Assert.Contains(
            "LicenseUrl: https://github.com/swigerb/podwin/blob/main/LICENSE", locale);
        Assert.Contains("PackageUrl: https://podwin.app", locale);
        Assert.Contains("PackageName: PodWin", locale);
        Assert.Contains("Tags: [wsl, wslc, containers, winui3, fluent, mcp, ai-sandbox]", locale);
    }

    [Fact]
    public void PublishedWinGetWorkflowWaitsForTheFirstManualSubmission()
    {
        var workflow = SourceTree.Read(@".github\workflows\publish-winget.yml");
        Assert.Contains("types: [published]", workflow);
        Assert.Contains("vars.PODWIN_WINGET_AUTOPUBLISH == 'true'", workflow);
        Assert.Contains("needs.owner_switch.outputs.enabled == 'true'", workflow);
        Assert.Contains(
            "uses: vedantmgoyal9/winget-releaser@b7370d4d152efdce803a26cc6ca9eee58cb2ad54",
            workflow);
        Assert.Contains("secrets.WINGET_TOKEN", workflow);
        Assert.Contains(
            "fork-user: ${{ vars.WINGET_FORK_USER || github.repository_owner }}", workflow);
        Assert.Contains(
            "[string]::IsNullOrWhiteSpace($env:WINGET_TOKEN)", workflow);
        Assert.Contains("identifier: MightyB.PodWin", workflow);

        var runbook = SourceTree.Read(@"docs\distribution\direct-release-runbook.rst");
        Assert.Contains("Community", runbook);
        Assert.Contains("``winget-pkgs`` distribution", runbook);
        Assert.Contains("is retired", runbook);
        Assert.Contains("winget install --id 9P48Q1CXZ8KH --source msstore", runbook);
        Assert.DoesNotContain("wingetcreate new", runbook);
        Assert.DoesNotContain("PODWIN_WINGET_AUTOPUBLISH", runbook);
        Assert.DoesNotContain("WINGET_TOKEN", runbook);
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

    private static int Count(string value, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }
}
