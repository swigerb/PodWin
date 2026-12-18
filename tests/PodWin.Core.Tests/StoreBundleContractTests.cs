using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class StoreBundleContractTests
{
    [Fact]
    public void ApprovedLocalesMatchTheManifestAndAreAppliedToPriResources()
    {
        var project = XDocument.Parse(Read("src", "PodWin.App", "PodWin.App.csproj"));
        var manifest = XDocument.Parse(Read("src", "PodWin.App", "Package.appxmanifest"));
        var manifestNamespace = manifest.Root!.Name.Namespace;
        var approved = Assert.Single(project.Descendants("PodWinApprovedLocales"))
            .Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"], approved);
        var declared = manifest.Descendants(manifestNamespace + "Resource")
            .Select(resource => (string?)resource.Attribute("Language"))
            .Where(language => language is not null)
            .Cast<string>()
            .ToArray();

        Assert.Equal(
            approved.Select(locale => locale.ToUpperInvariant()).Order(),
            declared.Select(locale => locale.ToUpperInvariant()).Order());

        Assert.Contains(
            project.Descendants("PodWinApprovedLocale"),
            locale => (string?)locale.Attribute("Include") == "$(PodWinApprovedLocales)");
        var target = Assert.Single(
            project.Descendants("Target"),
            element => (string?)element.Attribute("Name") == "IncludePodWinApprovedLocales");
        Assert.Null(target.Attribute("Condition"));
        var localeResources = Assert.Single(target.Descendants("_PodWinApprovedLocaleResource"));
        Assert.Equal(
            @"Strings\%(PodWinApprovedLocale.Identity)\**\*.resw",
            (string?)localeResources.Attribute("Include"));
        Assert.Equal(
            "@(_PodWinApprovedLocaleResource)",
            (string?)Assert.Single(target.Descendants("PRIResource")).Attribute("Include"));
        Assert.Contains(
            project.Descendants("DefaultItemExcludes"),
            excludes => excludes.Value.Contains(@"Strings\**\*.resw", StringComparison.Ordinal));

        var allowedLocaleResourceTargets = new HashSet<string>(
            ["IncludePodWinApprovedLocales", "IncludePodWinPseudoLocale"],
            StringComparer.Ordinal);
        var localeResourceItems = project.Descendants("PRIResource")
            .Where(item => ((string?)item.Attribute("Include"))?.StartsWith(
                @"Strings\",
                StringComparison.OrdinalIgnoreCase) is true);
        Assert.All(localeResourceItems, item =>
        {
            var owner = item.Ancestors("Target").Single();
            Assert.Contains(owner.Attribute("Name")!.Value, allowedLocaleResourceTargets);
        });
    }

    [Fact]
    public void StoreBundlePinsTheX64AndArm64ArchitecturePair()
    {
        var build = Read(".github", "workflows", "build-and-test.yml");
        var prepare = Read("tools", "Prepare-StoreBundle.ps1");
        var upload = Read("tools", "New-StoreUpload.ps1");
        var publish = Read(".github", "workflows", "store-publish.yml");

        AssertDualArchitectureStoreBuild(build);
        Assert.Contains("Expected only the gated x64 and ARM64 artifact directories.", prepare,
            StringComparison.Ordinal);
        Assert.Contains("foreach ($architecture in 'x64', 'arm64')", prepare, StringComparison.Ordinal);
        Assert.Contains(
            "& (Join-Path $PSScriptRoot 'Test-StorePayload.ps1') -Package $files[0].FullName -Architecture $architecture",
            prepare, StringComparison.Ordinal);
        Assert.Contains("Join-Path $inputPath \"$($package.Architecture).msix\"", prepare,
            StringComparison.Ordinal);
        AssertUploadPinsIdentityVersionAndArchitectures(upload);
        Assert.Contains("New-StoreUpload re-gates the reserved identity and the x64 and ARM64 bundle.", publish,
            StringComparison.Ordinal);
        Assert.Contains("New-StoreUpload.ps1 -Bundle $bundle -Destination $regated", publish,
            StringComparison.Ordinal);
        Assert.Contains("workflow_dispatch:", publish, StringComparison.Ordinal);
        Assert.Contains("environment: microsoft-store", publish, StringComparison.Ordinal);
        Assert.Contains(".github/workflows/build-and-test.yml", publish, StringComparison.Ordinal);
        Assert.Contains("name: store-msixbundle", publish, StringComparison.Ordinal);
        Assert.Contains("$arguments = @('publish', $regated, '-id', '9P48Q1CXZ8KH', '--noCommit')", publish,
            StringComparison.Ordinal);
    }

    [Fact]
    public void BundleContractRejectsAMissingArm64DownloadMutation()
    {
        var build = Read(".github", "workflows", "build-and-test.yml");
        var arm64Download = Assert.Single(Regex.Matches(
            build,
            @"(?m)^      - uses: actions/download-artifact@[^\r\n]+\r?\n        with:\r?\n          name: store-package-arm64\r?\n          path: [^\r\n]+"))
            .Value;
        var mutated = build.Replace(arm64Download, string.Empty, StringComparison.Ordinal);

        Assert.NotEqual(build, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertDualArchitectureStoreBuild(mutated));
    }

    [Fact]
    public void UploadContractRejectsAMissingArm64PackageMutation()
    {
        var upload = Read("tools", "New-StoreUpload.ps1");
        var mutated = upload.Replace(
            "if (($architectures -join ',') -cne 'arm64,x64')",
            "if (($architectures -join ',') -cne 'x64')",
            StringComparison.Ordinal);

        Assert.NotEqual(upload, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertUploadPinsIdentityVersionAndArchitectures(mutated));
    }

    [Fact]
    public void UploadContractRejectsAnExtraBundlePackageRegression()
    {
        var upload = Read("tools", "New-StoreUpload.ps1");
        var mutated = upload.Replace(
            "if ($packages.Count -ne 2 -or $applications.Count -ne 2)",
            "if ($applications.Count -ne 2)",
            StringComparison.Ordinal);

        Assert.NotEqual(upload, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertUploadPinsIdentityVersionAndArchitectures(mutated));
    }

    [Fact]
    public void UploadContractRejectsIdentityAndVersionPinMutations()
    {
        var upload = Read("tools", "New-StoreUpload.ps1");

        foreach (var (original, replacement) in new[]
                 {
                     ("MightyB.PodWin", "Other.PodWin"),
                     ("CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166", "CN=Other"),
                     ("1.5.0.0", "1.5.0.1")
                 })
        {
            var mutated = upload.Replace(original, replacement, StringComparison.Ordinal);
            Assert.NotEqual(upload, mutated);
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(
                () => AssertUploadPinsIdentityVersionAndArchitectures(mutated));
        }
    }

    private static void AssertDualArchitectureStoreBuild(string build)
    {
        var store = Regex.Match(build, @"(?ms)^  store:\r?\n.*?(?=^  store-bundle:)").Value;
        Assert.NotEmpty(store);
        Assert.Contains("- architecture: x64", store, StringComparison.Ordinal);
        Assert.Contains("- architecture: arm64", store, StringComparison.Ordinal);
        Assert.Contains("name: store-package-${{ matrix.architecture }}", build, StringComparison.Ordinal);
        Assert.Contains(
            "Test-StorePayload.ps1 -Package $packages[0].FullName -Architecture '${{ matrix.architecture }}'",
            build, StringComparison.Ordinal);

        var job = Regex.Match(build, @"(?ms)^  store-bundle:\r?\n.*\z").Value;
        Assert.NotEmpty(job);
        Assert.Equal(2, Regex.Count(job, @"(?m)^      - uses: actions/download-artifact@"));
        Assert.Contains("name: store-package-x64", job, StringComparison.Ordinal);
        Assert.Contains(@"path: ${{ steps.store_staging.outputs.root }}\downloads\x64", job,
            StringComparison.Ordinal);
        Assert.Contains("name: store-package-arm64", job, StringComparison.Ordinal);
        Assert.Contains(@"path: ${{ steps.store_staging.outputs.root }}\downloads\arm64", job,
            StringComparison.Ordinal);
        Assert.Contains("name: Bundle gated architecture packages without signing", job,
            StringComparison.Ordinal);
    }

    private static void AssertUploadPinsIdentityVersionAndArchitectures(string upload)
    {
        Assert.Contains("$identity.Name -cne 'MightyB.PodWin'", upload, StringComparison.Ordinal);
        Assert.Contains("$identity.Publisher -cne 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166'", upload,
            StringComparison.Ordinal);
        Assert.Contains("$identity.Version -cne '1.5.0.0'", upload, StringComparison.Ordinal);
        Assert.Contains("$packages = @($manifest.Bundle.Packages.Package)", upload, StringComparison.Ordinal);
        Assert.Contains("$applications = @($packages | Where-Object Type -eq 'application')", upload,
            StringComparison.Ordinal);
        Assert.Contains("if ($packages.Count -ne 2 -or $applications.Count -ne 2)", upload,
            StringComparison.Ordinal);
        Assert.Contains("if (($architectures -join ',') -cne 'arm64,x64')", upload, StringComparison.Ordinal);
        Assert.Contains("Store bundle must contain exactly two application packages", upload,
            StringComparison.Ordinal);
        Assert.Contains("found $($packages.Count) total packages and $($applications.Count) applications",
            upload, StringComparison.Ordinal);
        Assert.Contains("Bundle must contain only arm64 and x64 applications", upload, StringComparison.Ordinal);
    }

    private static string Read(params string[] relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var solution = Path.Combine(directory.FullName, "PodWin.slnx");
            if (File.Exists(solution))
                return File.ReadAllText(Path.Combine([directory.FullName, .. relative])).Replace("\r\n", "\n");
        }

        throw new DirectoryNotFoundException("PodWin.slnx");
    }
}
