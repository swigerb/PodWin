using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class ReleaseWorkflowContractTests
{
    private static string Release() => WorkflowText.Load("release.yml");

    [Fact]
    public void ReleaseWorkflowIsDraftOnly() => AssertDraftOnly(Release());

    [Fact]
    public void ReleaseWorkflowIsTriggeredOnlyByVersionTags()
        => Assert.StartsWith("name: Release\non:\n  push:\n    tags: ['v*.*.*']\npermissions: {}\n", Release());

    [Fact]
    public void ReleaseWorkflowHasNoDefaultWritePermission()
    {
        var text = Release();
        Assert.Contains("\npermissions: {}\n", text);
        Assert.Single(Regex.Matches(text, @"(?m)^\s+contents: write$"));
        var draft = Regex.Match(text, @"(?m)^  draft:\n[\s\S]*\z").Value;
        Assert.Contains("contents: write", draft);
    }

    [Fact]
    public void ReleaseWorkflowUsesOnlyShaPinnedActions()
        => WorkflowHardeningContractTests.AssertEveryUsesPinned("release.yml", Release());

    [Fact]
    public void ReleaseCheckoutDoesNotPersistCredentials()
        => WorkflowHardeningContractTests.AssertCheckoutsDisablePersistence("release.yml", Release());

    [Fact]
    public void ReleaseWorkflowReferencesNoSecrets() => AssertNoSecrets(Release());

    [Fact]
    public void ReleaseWorkflowRechecksPublishedStateBeforeEveryMutation() => AssertGuarded(Release());

    [Fact]
    public void ReleaseWorkflowWaitsBoundedlyForTheCreatedDraftBeforeUploading()
    {
        var text = Release();
        var create = text.IndexOf("if ($LASTEXITCODE -ne 0) { throw 'Draft creation failed.' }", StringComparison.Ordinal);
        var wait = text.IndexOf("$attempt -le 12 -and -not (Get-TagRelease); $attempt++) { Start-Sleep -Seconds 5 }", StringComparison.Ordinal);
        var upload = text.IndexOf("gh release upload", StringComparison.Ordinal);
        Assert.True(create > 0 && wait > create && upload > wait, "The draft lookup must retry a bounded number of times after creation and before any upload.");
    }

    [Fact]
    public void ReleaseWorkflowGatesTheSmokeFixture() => AssertSmokeGateBeforePack(Release());

    [Fact]
    public void ReleaseBuildsNativeDirectAndStoreOutputs()
    {
        var text = Release();
        Assert.Contains("- rid: win-x64", text, StringComparison.Ordinal);
        Assert.Contains("- rid: win-arm64", text, StringComparison.Ordinal);
        Assert.Contains("- architecture: x64", text, StringComparison.Ordinal);
        Assert.Contains("- architecture: arm64", text, StringComparison.Ordinal);
        Assert.Contains("runner: windows-11-vs2026-arm", text, StringComparison.Ordinal);
        Assert.Contains("PodWin.msixupload", text, StringComparison.Ordinal);
        Assert.Contains("SHA256SUMS-$env:RID.txt", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseReportsStoreIdentityMismatchesAndAttestsPublicArtifacts()
    {
        var text = Release();
        Assert.Contains("Store manifest identity", text, StringComparison.Ordinal);
        Assert.Contains("MightyB.PodWin", text, StringComparison.Ordinal);
        Assert.Contains("CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166", text, StringComparison.Ordinal);
        Assert.Contains("9P48Q1CXZ8KH", text, StringComparison.Ordinal);
        Assert.Contains("mismatch: expected", text, StringComparison.Ordinal);
        Assert.Contains("if: github.event.repository.private == false", text, StringComparison.Ordinal);
        Assert.Contains("subject-path: artifacts/attestation/*", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_ATTESTATIONS_SUPPORTED", text, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreProductValidationPatternMatchesThePublishWorkflow()
    {
        // The validate step must use a single-quoted literal; a double-quoted one interpolates $arguments.
        var literal = Regex.Match(Release(), @"\$publishWorkflow,\n\s*'((?:[^']|'')*)'\)").Groups[1];
        Assert.True(literal.Success);
        var pattern = literal.Value.Replace("''", "'", StringComparison.Ordinal);
        var matches = Regex.Matches(WorkflowText.Load("store-publish.yml"), pattern);
        Assert.Single(matches);
        Assert.Equal("9P48Q1CXZ8KH", matches[0].Groups["id"].Value);
    }

    [Fact]
    public void SmokeGateCheckRejectsMissingOrLateGate()
    {
        var text = Release();
        var gate = "          .\\tools\\Test-UiSmokePayload.ps1 -Assembly artifacts\\publish\\PodWin.dll -Mode Production\n";
        Assert.Contains(gate, text);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSmokeGateBeforePack(text.Replace(gate, "")));
    }

    [Fact]
    public void SelfContainedReleasePublishDoesNotFlowIntoTheMcpLibraryReference()
    {
        Assert.Contains("--self-contained true", Release());
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        var reference = Assert.Single(project.Descendants("ProjectReference"),
            element => (string?)element.Attribute("Include") == @"..\PodWin.McpServer\PodWin.McpServer.csproj");
        Assert.Contains("SelfContained", ((string?)reference.Attribute("GlobalPropertiesToRemove") ?? "").Split(';'));
    }

    [Fact]
    public void StoreMcpPublishPinsTheSidecarAsSelfContained()
    {
        var project = System.Xml.Linq.XDocument.Load(
            Path.Combine(SourceTree.Root(), @"src\PodWin.McpServer\PodWin.McpServer.csproj"));
        var property = Assert.Single(project.Descendants("SelfContained"));

        Assert.Equal("true", property.Value);
        Assert.Equal(
            "'$(PublishMcpSidecar)' == 'true' and '$(PodWinChannel)' == 'Store'",
            (string?)property.Attribute("Condition"));
    }

    [Theory]
    [InlineData("draft-false")]
    [InlineData("edit")]
    [InlineData("latest")]
    [InlineData("vpk-upload")]
    [InlineData("no-verify-tag")]
    [InlineData("no-draft")]
    [InlineData("secret")]
    [InlineData("unguarded-upload")]
    [InlineData("write-all-top")]
    public void ContractRejectsReleaseWorkflowRegressions(string mutation)
    {
        var text = Release();
        var mutated = mutation switch
        {
            "draft-false" => text.Replace("'--verify-tag', '--draft',", "'--verify-tag', '--draft=false',"),
            "edit" => text + "\n      - run: gh release edit v1 --draft=false\n",
            "latest" => text.Replace("'--verify-tag',", "'--verify-tag', '--latest',"),
            "vpk-upload" => text + "\n      - run: dotnet tool run vpk -- upload github\n",
            "no-verify-tag" => text.Replace("'--verify-tag', ", ""),
            "no-draft" => text.Replace("'--draft', ", ""),
            "secret" => text.Replace("GH_TOKEN: ${{ github.token }}", "GH_TOKEN: ${{ secrets.RELEASE_TOKEN }}"),
            "unguarded-upload" => text.Replace(
                "            $release = Get-TagRelease\n            if (-not $release) { throw 'The expected draft disappeared.' }\n            gh release upload",
                "            gh release upload"),
            "write-all-top" => text.Replace("\npermissions: {}\n", "\npermissions: write-all\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
        {
            AssertDraftOnly(mutated);
            AssertNoSecrets(mutated);
            AssertGuarded(mutated);
            Assert.Contains("\npermissions: {}\n", mutated);
        });
    }

    private static void AssertDraftOnly(string text)
    {
        Assert.Contains("'--verify-tag'", text);
        Assert.Contains("'--draft'", text);
        Assert.Contains("'release', 'create',", text);
        foreach (var forbidden in forbiddenFragments)
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
    }

    private static readonly string[] forbiddenFragments =
        ["--draft=false", "gh release edit", "--latest", "vpk upload", "vpk -- upload", "--publish"];

    private static void AssertNoSecrets(string text)
    {
        const string authorizedSigningSecret = "secrets.PODWIN_UPDATE_SIGNING_KEY";
        Assert.Single(Regex.Matches(text, Regex.Escape(authorizedSigningSecret)));
        Assert.DoesNotContain("secrets.", text.Replace(
            authorizedSigningSecret, string.Empty, StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.DoesNotContain("::set-output", text, StringComparison.Ordinal);
    }

    private static void AssertGuarded(string text)
    {
        Assert.Contains("throw 'Refusing to modify a published release.'", text);
        var upload = text.IndexOf("gh release upload", StringComparison.Ordinal);
        Assert.True(upload > 0);
        var window = text[Math.Max(0, upload - 200)..upload];
        Assert.Contains("$release = Get-TagRelease", window);
        Assert.Contains("throw 'The expected draft disappeared.'", window);
    }

    private static void AssertSmokeGateBeforePack(string text)
    {
        var gate = text.IndexOf("Test-UiSmokePayload.ps1 -Assembly artifacts\\publish\\PodWin.dll -Mode Production", StringComparison.Ordinal);
        var publish = text.IndexOf("dotnet publish src\\PodWin.App\\PodWin.App.csproj -c Release", StringComparison.Ordinal);
        var pack = text.IndexOf("dotnet tool run vpk -- pack", StringComparison.Ordinal);
        Assert.True(publish > 0 && gate > publish && gate < pack, "The smoke boundary gate must run after publish and before vpk pack.");
    }
}
