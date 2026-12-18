using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class ReleaseWorkflowContractTests
{
    private static string Release() => WorkflowText.Load("release.yml");

    [Fact]
    public void ReleaseWorkflowIsDraftOnly() => AssertDraftOnly(ReleaseAndPublisher());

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
    public void ReleaseWorkflowRechecksPublishedStateBeforeEveryMutation() => AssertGuarded(ReleaseAndPublisher());

    [Fact]
    public void ReleaseWorkflowDelegatesGuardedDraftMutationToIdAddressedScript()
    {
        var text = Release();
        Assert.Contains("& .\\tools\\Publish-GuardedDraft.ps1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("gh release create", text, StringComparison.Ordinal);
        Assert.DoesNotContain("gh release upload", text, StringComparison.Ordinal);
        AssertGuarded(ReleaseAndPublisher());
    }

    [Fact]
    public void ReleaseWorkflowGatesTheSmokeFixture() => AssertSmokeGateBeforePack(Release());

    [Fact]
    public void ReleaseWorkflowUsesVersionedCuratedNotesForVelopackAndDraft()
    {
        var text = Release();

        AssertCuratedReleaseNotesContract(text);
        Assert.Contains("--releaseNotes artifacts\\release-notes.md", text, StringComparison.Ordinal);
        Assert.Contains(
            "-InputNotesFile (Join-Path $root 'release-notes-win-x64.md')",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("## Recent changes", text, StringComparison.Ordinal);
        Assert.DoesNotContain("release candidate", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("git --no-pager log", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("copy")]
    public void ReleaseNotesContractRejectsMissingCuratedNotesGuards(string mutation)
    {
        var text = Release();
        var mutated = mutation switch
        {
            "missing" => text.Replace(
                "if (-not (Test-Path -LiteralPath $curatedNotesPath -PathType Leaf))",
                "if ($false)",
                StringComparison.Ordinal),
            "empty" => text.Replace(
                "if ([string]::IsNullOrWhiteSpace($curatedNotes))",
                "if ($false)",
                StringComparison.Ordinal),
            "copy" => text.Replace(
                "Copy-Item -LiteralPath $curatedNotesPath -Destination artifacts\\release-notes.md",
                "Write-Output 'generated notes'",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };

        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCuratedReleaseNotesContract(mutated));
    }

    [Fact]
    public void CuratedReleaseNotesHaveA150ExampleWithoutGeneratedValidation()
    {
        var notes = File.ReadAllText(
                Path.Combine(SourceTree.Root(), "release-notes", "1.5.0.md"))
            .ReplaceLineEndings("\n");

        Assert.StartsWith("# PodWin 1.5.0\n", notes, StringComparison.Ordinal);
        Assert.Contains("## What's new", notes, StringComparison.Ordinal);
        Assert.Contains("## What was fixed", notes, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## Store package validation",
            notes,
            StringComparison.Ordinal);
    }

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

    private static void AssertCuratedReleaseNotesContract(string text)
    {
        Assert.Contains(
            "$curatedNotesPath = \"release-notes\\$env:VERSION.md\"",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (-not (Test-Path -LiteralPath $curatedNotesPath -PathType Leaf))",
            text,
            StringComparison.Ordinal);
        Assert.Contains("Missing curated release notes:", text, StringComparison.Ordinal);
        Assert.Contains(
            "$curatedNotes = Get-Content -LiteralPath $curatedNotesPath -Raw",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ([string]::IsNullOrWhiteSpace($curatedNotes))",
            text,
            StringComparison.Ordinal);
        Assert.Contains("Curated release notes are empty:", text, StringComparison.Ordinal);
        Assert.Contains(
            "Copy-Item -LiteralPath $curatedNotesPath -Destination artifacts\\release-notes.md",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseDraftRequiresSameRunWackEvidence()
    {
        var text = Release();
        var validateStart = text.IndexOf("\n  validate:", StringComparison.Ordinal);
        var uploadStart = text.IndexOf("\n  store-upload:", validateStart, StringComparison.Ordinal);
        var wackStart = text.IndexOf("\n  wack:", uploadStart, StringComparison.Ordinal);
        var draftStart = text.IndexOf("\n  draft:", wackStart, StringComparison.Ordinal);
        Assert.True(uploadStart > validateStart && wackStart > uploadStart && draftStart > wackStart);

        var wack = text[wackStart..draftStart];
        Assert.Contains("needs: [validate, store-upload]", wack, StringComparison.Ordinal);
        Assert.Contains(
            "uses: ./.github/workflows/wack.yml",
            wack,
            StringComparison.Ordinal);
        Assert.Contains(
            "upload_artifact: release-store-upload",
            wack,
            StringComparison.Ordinal);
        Assert.Contains(
            "version: ${{ needs.validate.outputs.version }}",
            wack,
            StringComparison.Ordinal);

        var draft = text[draftStart..];
        Assert.Matches(@"(?m)^    needs: \[[^\]]*\bwack\b[^\]]*\]$", draft);
        Assert.Contains("needs.wack.result == 'success'", draft, StringComparison.Ordinal);
        Assert.Contains("name: wack-evidence", draft, StringComparison.Ordinal);
        Assert.Contains(
            @".\tools\Test-WackEvidence.ps1",
            draft,
            StringComparison.Ordinal);
        Assert.Contains("-EvidenceDirectory artifacts\\wack-evidence", draft);
        Assert.Contains("-StorePackageDirectory $root", draft);
        Assert.Contains("GITHUB_RUN_URL", draft, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseDraftRejectsRemovingWackFromNeeds()
    {
        var text = Release();
        var mutated = Regex.Replace(
            text,
            @"(?m)^(    needs: \[[^\]]*)wack,\s*([^\]]*\])$",
            "$1$2");
        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertReleaseDraftNeedsWack(mutated));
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
    [InlineData("no-rest-discovery")]
    [InlineData("no-graphql-discovery")]
    [InlineData("no-published-guard")]
    [InlineData("no-id-upload")]
    [InlineData("no-tag-guard")]
    [InlineData("secret")]
    [InlineData("unguarded-upload")]
    [InlineData("write-all-top")]
    public void ContractRejectsReleaseWorkflowRegressions(string mutation)
    {
        var text = ReleaseAndPublisher();
        var mutated = mutation switch
        {
            "draft-false" => text.Replace("'-F' 'draft=true'", "'-F' 'draft=false'"),
            "edit" => text + "\n      - run: gh release edit v1 --draft=false\n",
            "latest" => text + "\n      - run: gh release create v1 --latest\n",
            "vpk-upload" => text + "\n      - run: dotnet tool run vpk -- upload github\n",
            "no-rest-discovery" => text.Replace("repos/$Repository/releases?per_page=100", "repos/$Repository/releases"),
            "no-graphql-discovery" => text.Replace("'api' 'graphql' '--paginate'", "'api' 'rest-graph-missing' '--paginate'"),
            "no-published-guard" => text.Replace(
                "throw 'Refusing to modify a published release.'", "throw 'Release state changed.'"),
            "no-id-upload" => text.Replace(
                "https://uploads.github.com/repos/$Repository/releases/$releaseId/assets?name=", "https://uploads.github.com/repos/$Repository/releases/tags/$Tag/assets?name="),
            "no-tag-guard" => text.Replace(
                "if ($release.tag_name -cne $Tag) { throw 'The expected draft changed tags.' }", ""),
            "secret" => text.Replace("GH_TOKEN: ${{ github.token }}", "GH_TOKEN: ${{ secrets.RELEASE_TOKEN }}"),
            "unguarded-upload" => text.Replace("$release = Assert-DraftForTag -Id $releaseId", "$release = Get-ReleaseById -Id $releaseId"),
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

    [Fact]
    public async Task GuardedDraftCreatesOnceAndUploadsEveryAssetByNumericId()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("first");

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        var calls = fixture.Calls();
        var create = Assert.Single(calls, call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        Assert.Contains("tag_name=v1.3.0-rc.1", create, StringComparison.Ordinal);
        Assert.Contains("name=PodWin v1.3.0-rc.1", create, StringComparison.Ordinal);
        Assert.Contains("body=@", create, StringComparison.Ordinal);
        Assert.Contains("draft=true", create, StringComparison.Ordinal);
        Assert.Contains("prerelease=true", create, StringComparison.Ordinal);
        Assert.True(Array.FindIndex(calls, call => call.Contains(
            "git/ref/tags/v1.3.0-rc.1", StringComparison.Ordinal)) <
            Array.IndexOf(calls, create));
        var uploads = calls.Where(call => call.Contains(
            "https://uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=",
            StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, uploads.Length);
        Assert.True(calls.Count(call => call.Contains(
            "api repos/swigerb/PodWin/releases/701", StringComparison.Ordinal)) >= 3);
    }

    [Fact]
    public async Task GuardedDraftReusesGraphqlDraftWhenRestListLags()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("lag");

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        Assert.Equal(2, fixture.Calls().Count(call => call.Contains(
            "https://uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=",
            StringComparison.Ordinal)));
    }

    [Fact]
    public async Task GuardedDraftReusesRestOnlyDraftAfterGetById()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("rest-only-draft", singleAsset: true);

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        var calls = fixture.Calls();
        Assert.DoesNotContain(calls, call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        var getIndex = Array.IndexOf(calls, "api repos/swigerb/PodWin/releases/701");
        var uploadIndex = Array.FindIndex(calls, call => call.Contains(
            "https://uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=", StringComparison.Ordinal));
        Assert.True(getIndex >= 0 && uploadIndex > getIndex);
        Assert.Single(calls, call => call.Contains("uploads.github.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("rest-only-published")]
    [InlineData("graphql-only-published")]
    public async Task GuardedDraftRefusesOneSidedPublishedRelease(string scenario)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Refusing to modify a published release.", result.Output);
        var calls = fixture.Calls();
        Assert.DoesNotContain(calls, call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        Assert.DoesNotContain(calls, call => call.Contains("uploads.github.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GuardedDraftFailsClosedWhenDiscoveryIdsDisagree()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("id-mismatch");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("REST and GraphQL release discovery disagree.", result.Output);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GuardedDraftReusesTheSameDraftWhenDiscoverySourcesAgree()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("reused");

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GuardedDraftRefusesPublishedRelease()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("published");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Refusing to modify a published release.", result.Output);
    }

    [Fact]
    public async Task GuardedDraftRefusesMultipleReleasesForTag()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("two");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Ambiguous release state.", result.Output);
    }

    [Theory]
    [InlineData("bad-draft", "Refusing to modify a published release.")]
    [InlineData("bad-tag", "The expected draft changed tags.")]
    public async Task GuardedDraftRefusesChangedReleaseStateBeforeUpload(string scenario, string error)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(error, result.Output);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("gh-rest-list-failure")]
    [InlineData("gh-graphql-failure")]
    [InlineData("gh-create-failure")]
    [InlineData("gh-get-failure")]
    [InlineData("gh-upload-failure")]
    public async Task GuardedDraftFailsClosedForGhNonzeroExit(string scenario)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("GitHub API command failed:", result.Output);
        var calls = fixture.Calls();
        var createCalls = calls.Count(call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        var uploadCalls = calls.Count(call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
        Assert.Equal(
            scenario is "gh-rest-list-failure" or "gh-graphql-failure" ? 0 : 1,
            createCalls);
        Assert.Equal(scenario == "gh-upload-failure" ? 1 : 0, uploadCalls);
    }

    [Fact]
    public async Task GuardedDraftRefusesMissingTagRefBeforeCreateOrUpload()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("missing-tag-ref");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("GitHub API command failed:", result.Output);
        var calls = fixture.Calls();
        Assert.Contains(calls, call => call.Contains(
            "repos/swigerb/PodWin/git/ref/tags/v1.3.0-rc.1", StringComparison.Ordinal));
        Assert.DoesNotContain(calls, call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
        Assert.DoesNotContain(calls, call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GuardedDraftRefusesGetByIdReleaseIdMismatchBeforeUpload()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("get-id-mismatch");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Release-state ID mismatch: expected 701.", result.Output);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("create-no-id")]
    [InlineData("create-zero-id")]
    public async Task GuardedDraftRefusesCreateResponseWithoutPositiveNumericId(string scenario)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Draft creation returned no numeric ID.", result.Output);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GuardedDraftDeletesOnlySameNamedExistingAssetBeforeEveryUpload()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("reused-with-assets");

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        var calls = fixture.Calls();
        Assert.DoesNotContain(calls, call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));

        var deleteIndex = Array.FindIndex(calls, call => call.Contains(
            "-X DELETE repos/swigerb/PodWin/releases/assets/9001", StringComparison.Ordinal));
        Assert.True(deleteIndex >= 0);
        Assert.DoesNotContain(calls, call => call.Contains(
            "/releases/assets/9002", StringComparison.Ordinal));

        var uploadNames = calls.Where(call => call.Contains(
            "uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=",
            StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, uploadNames.Length);
        Assert.Contains(uploadNames, call => call.Contains("assets?name=a.txt", StringComparison.Ordinal));
        Assert.Contains(uploadNames, call => call.Contains("assets?name=b.bin", StringComparison.Ordinal));

        var firstUploadIndex = Array.FindIndex(calls, call => call.Contains(
            "uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=a.txt",
            StringComparison.Ordinal));
        Assert.True(deleteIndex < firstUploadIndex);
    }

    [Fact]
    public async Task GuardedDraftRechecksReleaseByIdAfterAssetDeleteAndBeforeUpload()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("reused-with-assets");

        var result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        var calls = fixture.Calls();
        var deleteIndex = Array.FindIndex(calls, call => call.Contains(
            "-X DELETE repos/swigerb/PodWin/releases/assets/9001", StringComparison.Ordinal));
        var getIndexAfterDelete = Array.FindIndex(calls, deleteIndex + 1, call => call.Equals(
            "api repos/swigerb/PodWin/releases/701", StringComparison.Ordinal));
        var uploadIndex = Array.FindIndex(calls, call => call.Contains(
            "uploads.github.com/repos/swigerb/PodWin/releases/701/assets?name=a.txt",
            StringComparison.Ordinal));

        Assert.True(deleteIndex >= 0);
        Assert.True(getIndexAfterDelete > deleteIndex);
        Assert.True(uploadIndex > getIndexAfterDelete);
    }

    [Fact]
    public async Task GuardedDraftRefusesGraphqlDraftDisagreementBeforeUpload()
    {
        using var fixture = await GuardedDraftFixture.CreateAsync("graphql-draft-disagreement");

        var result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Refusing to modify a published release.", result.Output);
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "uploads.github.com", StringComparison.Ordinal));
        Assert.DoesNotContain(fixture.Calls(), call => call.Contains(
            "-X POST repos/swigerb/PodWin/releases -f", StringComparison.Ordinal));
    }

    private static void AssertDraftOnly(string text)
    {
        Assert.Contains("Publish-GuardedDraft.ps1", text);
        Assert.Contains("'draft=true'", text);
        Assert.Contains("git/ref/tags/$tagPath", text);
        Assert.Contains("'-X' 'POST' \"repos/$Repository/releases\"", text);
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
        Assert.Contains("repos/$Repository/releases?per_page=100", text);
        Assert.Contains("'api' 'graphql' '--paginate'", text);
        Assert.Contains("REST and GraphQL release discovery disagree.", text);
        Assert.Contains("$release = Assert-DraftForTag -Id $releaseId", text);
        Assert.Contains("if ($release.tag_name -cne $Tag)", text);
        Assert.Contains(
            "https://uploads.github.com/repos/$Repository/releases/$releaseId/assets?name=", text);
        Assert.DoesNotContain("gh release upload", text, StringComparison.Ordinal);
    }

    private static string ReleaseAndPublisher() =>
        Release() + "\n" + SourceTree.Read(@"tools\Publish-GuardedDraft.ps1");

    private static void AssertSmokeGateBeforePack(string text)
    {
        var gate = text.IndexOf("Test-UiSmokePayload.ps1 -Assembly artifacts\\publish\\PodWin.dll -Mode Production", StringComparison.Ordinal);
        var publish = text.IndexOf("dotnet publish src\\PodWin.App\\PodWin.App.csproj -c Release", StringComparison.Ordinal);
        var pack = text.IndexOf("dotnet tool run vpk -- pack", StringComparison.Ordinal);
        Assert.True(publish > 0 && gate > publish && gate < pack, "The smoke boundary gate must run after publish and before vpk pack.");
    }

    private static void AssertReleaseDraftNeedsWack(string text)
    {
        var draft = Regex.Match(text, @"(?ms)^  draft:\r?\n.*\z").Value;
        Assert.NotEmpty(draft);
        var needs = Regex.Match(
            draft,
            @"(?m)^    needs: \[(?<jobs>[^\]]+)\]$");
        Assert.True(needs.Success);
        Assert.Contains("wack", needs.Groups["jobs"].Value.Split(',').Select(value => value.Trim()));
        Assert.Contains("needs.wack.result == 'success'", draft, StringComparison.Ordinal);
    }

    private sealed class GuardedDraftFixture : IDisposable
    {
        private readonly string directory;
        private readonly string assets;
        private readonly string fake;
        private readonly string calls;
        private readonly string scenario;

        private GuardedDraftFixture(string directory, string assets, string fake, string calls, string scenario)
        {
            this.directory = directory;
            this.assets = assets;
            this.fake = fake;
            this.calls = calls;
            this.scenario = scenario;
        }

        public static async Task<GuardedDraftFixture> CreateAsync(string scenario, bool singleAsset = false)
        {
            var directory = Path.Combine(
                SourceTree.Root(), "artifacts", "guarded-draft-tests", Guid.NewGuid().ToString("N"));
            var assets = Path.Combine(directory, "assets");
            Directory.CreateDirectory(assets);
            await File.WriteAllTextAsync(Path.Combine(directory, "notes.md"), "Release notes");
            await File.WriteAllTextAsync(Path.Combine(assets, "a.txt"), "a");
            if (!singleAsset)
                await File.WriteAllTextAsync(Path.Combine(assets, "b.bin"), "b");
            var fake = Path.Combine(directory, "Fake-Gh.ps1");
            await File.WriteAllTextAsync(fake, fakeGhScript);
            return new GuardedDraftFixture(
                directory, assets, fake, Path.Combine(directory, "calls.txt"), scenario);
        }

        public async Task<PowerShellResult> RunAsync()
        {
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in new[]
                     {
                         "-NoLogo", "-NoProfile", "-NonInteractive", "-File",
                         Path.Combine(SourceTree.Root(), "tools", "Publish-GuardedDraft.ps1"),
                         "-Repository", "swigerb/PodWin",
                         "-Tag", "v1.3.0-rc.1",
                         "-AssetDirectory", assets,
                         "-NotesFile", Path.Combine(directory, "notes.md"),
                         "-GhCommand", fake,
                     })
            {
                start.ArgumentList.Add(argument);
            }
            start.Environment["FAKE_GH_SCENARIO"] = scenario;
            start.Environment["FAKE_GH_CALLS"] = calls;

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start.");
            }
            catch (Win32Exception)
            {
                return new PowerShellResult(-1, "pwsh is unavailable.", "");
            }

            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                    throw;
                }

                var output = await stdout;
                var error = await stderr;
                return new PowerShellResult(process.ExitCode, output + error, error);
            }
        }

        public string[] Calls() => File.Exists(calls) ? File.ReadAllLines(calls) : [];

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        private const string fakeGhScript = """
            param([Parameter(ValueFromRemainingArguments = $true)][string[]] $GhArguments)
            $joined = (($GhArguments -join ' ') -replace "`r", ' ' -replace "`n", ' ')
            Add-Content -LiteralPath $env:FAKE_GH_CALLS -Value $joined
            $scenario = $env:FAKE_GH_SCENARIO

            if ($joined -like '*git/ref/tags/*') {
                if ($scenario -in @('missing-tag-ref', 'gh-tag-failure')) {
                    exit 7
                }
                '{"ref":"refs/tags/v1.3.0-rc.1"}'
            }
            elseif ($scenario -eq 'gh-rest-list-failure' -and $joined -like '*releases?per_page=100*') {
                exit 7
            }
            elseif ($joined -like '*releases?per_page=100*') {
                if ($scenario -in @('reused', 'bad-draft', 'bad-tag', 'id-mismatch', 'get-id-mismatch', 'reused-with-assets', 'graphql-draft-disagreement')) {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'published') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'rest-only-draft') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'rest-only-published') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'two') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                    '{"id":702,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
            }
            elseif ($GhArguments -contains 'graphql') {
                if ($scenario -eq 'gh-graphql-failure') {
                    exit 7
                }
                if ($scenario -in @('lag', 'reused', 'bad-draft', 'bad-tag', 'get-id-mismatch', 'reused-with-assets')) {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'id-mismatch') {
                    '{"id":702,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'graphql-draft-disagreement') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'graphql-only-published') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'published') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'two') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                    '{"id":702,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
            }
            elseif ($joined -like '*-X POST repos/swigerb/PodWin/releases -f*') {
                if ($scenario -eq 'gh-create-failure') {
                    exit 7
                }
                if ($scenario -eq 'create-no-id') {
                    '{"tag_name":"v1.3.0-rc.1"}'
                }
                elseif ($scenario -eq 'create-zero-id') {
                    '{"id":0}'
                }
                else {
                    '{"id":701}'
                }
            }
            elseif ($joined -like '*api repos/swigerb/PodWin/releases/701') {
                if ($scenario -eq 'gh-get-failure') {
                    exit 7
                }
                $draft = if ($scenario -eq 'bad-draft') { 'false' } else { 'true' }
                $tag = if ($scenario -eq 'bad-tag') { 'v1.3.0' } else { 'v1.3.0-rc.1' }
                if ($scenario -eq 'get-id-mismatch') {
                    "{`"id`":702,`"tag_name`":`"$tag`",`"draft`":$draft,`"assets`":[]}"
                }
                elseif ($scenario -eq 'reused-with-assets') {
                    "{`"id`":701,`"tag_name`":`"$tag`",`"draft`":$draft,`"assets`":[{`"id`":9001,`"name`":`"a.txt`"},{`"id`":9002,`"name`":`"other.txt`"}]}"
                }
                else {
                    "{`"id`":701,`"tag_name`":`"$tag`",`"draft`":$draft,`"assets`":[]}"
                }
            }
            elseif ($joined -like '*uploads.github.com*') {
                if ($scenario -eq 'gh-upload-failure') {
                    exit 7
                }
                '{}'
            }
            else {
                '{}'
            }
            exit 0
            """;
    }

    private sealed record PowerShellResult(int ExitCode, string Output, string Error);
}
