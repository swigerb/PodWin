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
    public void ReleaseWorkflowUsesVersionedCuratedNotesForTheStoreDraft()
    {
        var text = Release();

        AssertCuratedReleaseNotesContract(text);
        Assert.DoesNotContain("## Recent changes", text, StringComparison.Ordinal);
        Assert.DoesNotContain("release candidate", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("git --no-pager log", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("wrong-input")]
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
            "wrong-input" => text.Replace(
                "-InputNotesFile \"release-notes\\$env:VERSION.md\"",
                "-InputNotesFile 'generated.md'",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };

        Assert.NotEqual(text, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCuratedReleaseNotesContract(mutated));
    }

    [Fact]
    public void CuratedReleaseNotesHaveAnExampleWithoutGeneratedValidation()
    {
        var notes = File.ReadAllText(
                Path.Combine(SourceTree.Root(), "release-notes", "2.0.0.md"))
            .ReplaceLineEndings("\n");

        Assert.StartsWith("# PodWin 2.0.0\n", notes, StringComparison.Ordinal);
        Assert.Contains("## What's new", notes, StringComparison.Ordinal);
        Assert.Contains("## Fixed", notes, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## Store package validation",
            notes,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseBuildsAndAttestsOnlyTheTwoStorePackagesAndTheirUpload()
    {
        var text = Release();
        Assert.Equal(["validate", "store", "performance", "store-upload", "wack", "provenance", "draft"],
            Regex.Matches(text.Split("\njobs:\n")[1], @"(?m)^  ([\w-]+):$")
                .Select(match => match.Groups[1].Value).ToArray());
        Assert.DoesNotMatch(@"(?i)\b(?:direct|vpk|velopack)\b|Sign-UpdateManifest|PODWIN_UPDATE_|\.nupkg|update-manifests", text);
        Assert.Contains("- architecture: x64\n            runner: windows-2025", text);
        Assert.Contains("- architecture: arm64\n            runner: windows-11-vs2026-arm", text);
        var commands = Regex.Matches(Regex.Replace(text, @"`\n +", " "), @"(?m)^ +dotnet (?:restore|build|publish)\b.*$");
        Assert.Equal(2, commands.Count);
        Assert.All(commands, command => Assert.Contains("-p:PodWinChannel=Store", command.Value));
        Assert.DoesNotContain("merge-multiple:", text);
        Assert.DoesNotContain("pattern:", text);
        foreach (var job in new[] { "provenance", "draft" })
        {
            var block = Regex.Match(text, $@"(?ms)^  {job}:\n.*?(?=^  [\w-]+:|\z)").Value;
            foreach (var artifact in new[] { "release-store-package-x64", "release-store-package-arm64", "release-store-upload" })
                Assert.Contains("name: " + artifact, block);
        }
        Assert.Contains("github.event.repository.private == true && needs.provenance.result == 'skipped'", text);
        Assert.Contains("SHA256SUMS-store.txt", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReleaseMetadataRequiresTheTaggedProductVersion(bool mismatch)
    {
        var root = SourceTree.Root();
        var props = System.Xml.Linq.XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var version = Assert.Single(props.Descendants("Version")).Value;
        var step = Assert.Single(WorkflowText.Steps(Release()), item => item.Contains("id: metadata", StringComparison.Ordinal));
        var script = step.Split("run: |\n", StringSplitOptions.None)[1];
        var output = Path.GetTempFileName();
        try
        {
            var start = new ProcessStartInfo("pwsh")
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }
            };
            start.Environment["GITHUB_OUTPUT"] = output;
            start.Environment["GITHUB_REF_TYPE"] = "tag";
            start.Environment["GITHUB_REF_NAME"] = mismatch ? "v99.98.97" : "v" + version;
            using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var message = await stdout + await stderr;
            if (mismatch)
            {
                Assert.NotEqual(0, process.ExitCode);
                Assert.Contains("Product version mismatch", message);
                Assert.Empty(await File.ReadAllTextAsync(output));
            }
            else
            {
                Assert.True(process.ExitCode == 0, message);
                Assert.Equal(["version=" + version, "store_version=" + version + ".0"], await File.ReadAllLinesAsync(output));
            }
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static void AssertCuratedReleaseNotesContract(string text)
    {
        Assert.Contains(
            "$curatedNotesPath = \"release-notes\\$version.md\"",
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
            "-InputNotesFile \"release-notes\\$env:VERSION.md\"",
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
        var verify = draft.IndexOf(@".\tools\Test-StoreUpload.ps1", StringComparison.Ordinal);
        var evidence = draft.IndexOf(@".\tools\Test-WackEvidence.ps1", StringComparison.Ordinal);
        var mutate = draft.IndexOf(@".\tools\Publish-GuardedDraft.ps1", StringComparison.Ordinal);
        Assert.True(verify >= 0 && verify < evidence && evidence < mutate);
        Assert.Contains("-ReleaseAssetsDirectory $root", draft[verify..evidence]);
        Assert.Contains("-ChecksumsFile $checksums", draft[verify..evidence]);
        Assert.Contains("-ExpectedCommit", draft[mutate..]);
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
        Assert.Contains("mismatch: expected", text, StringComparison.Ordinal);
        Assert.Contains("if: github.event.repository.private == false", text, StringComparison.Ordinal);
        Assert.Contains("artifacts/attestation/PodWin.msixupload", text, StringComparison.Ordinal);
        Assert.Contains("artifacts/attestation/PodWin.App_${{ needs.validate.outputs.store_version }}_x64.msix", text);
        Assert.Contains("artifacts/attestation/PodWin.App_${{ needs.validate.outputs.store_version }}_arm64.msix", text);
        Assert.DoesNotContain("PRIVATE_ATTESTATIONS_SUPPORTED", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseDoesNotDependOnTheStorePublishWorkflow()
    {
        Assert.DoesNotContain("store-publish.yml", Release(), StringComparison.Ordinal);
        Assert.DoesNotContain("publishWorkflow", Release(), StringComparison.Ordinal);
    }

    [Fact]
    public void SmokeGateCheckRejectsMissingOrLateGate()
    {
        var text = Release();
        var gate = "          .\\tools\\Test-UiSmokePayload.ps1 -Assembly $assembly -Mode Production\n";
        Assert.Contains(gate, text);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSmokeGateBeforePack(text.Replace(gate, "")));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSmokeGateBeforePack(text.Replace(gate, "") + gate));
    }

    [Fact]
    public void SelfContainedStoreBuildDoesNotFlowIntoTheMcpLibraryReference()
    {
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        Assert.Equal("true", Assert.Single(project.Descendants("SelfContained")).Value);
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

    [Theory]
    [InlineData("changed-tag-commit", "does not point to the checked-out commit")]
    [InlineData("stale-body", "draft body differs")]
    [InlineData("foreign-asset", "unexpected asset")]
    public async Task GuardedDraftRejectsMixedReleaseEvidenceBeforeMutation(string scenario, string error)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);
        var result = await fixture.RunAsync();
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(error, result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.Calls(), call =>
            call.Contains("-X POST", StringComparison.Ordinal) || call.Contains("-X DELETE", StringComparison.Ordinal));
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
        Assert.DoesNotMatch(@"(?i)\bsecrets\s*[.\[]", text);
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
        var build = text.IndexOf(@"dotnet build src\PodWin.App\PodWin.App.csproj -c Release", StringComparison.Ordinal);
        var payload = text.IndexOf(@"Test-StorePayload.ps1 -Package $packages[0].FullName", StringComparison.Ordinal);
        var gate = text.IndexOf("Test-UiSmokePayload.ps1 -Assembly $assembly -Mode Production", StringComparison.Ordinal);
        var upload = text.IndexOf("uses: actions/upload-artifact@", StringComparison.Ordinal);
        Assert.True(build > 0 && build < payload && payload < gate && gate < upload,
            "Gate the production DLL from the actual Store package before uploading it.");
        Assert.Contains("GetEntry('PodWin.dll')", text[payload..gate]);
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
                         "-ExpectedCommit", new string('a', 40),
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
                $target = if ($scenario -eq 'changed-tag-commit') { 'b' * 40 } else { 'a' * 40 }
                if ($scenario -eq 'reused') {
                    @{ref='refs/tags/v1.3.0-rc.1';object=@{type='tag';sha=('c' * 40)}} | ConvertTo-Json -Compress
                }
                else {
                    @{ref='refs/tags/v1.3.0-rc.1';object=@{type='commit';sha=$target}} | ConvertTo-Json -Compress
                }
            }
            elseif ($joined -like '*git/tags/*') {
                @{object=@{type='commit';sha=('a' * 40)}} | ConvertTo-Json -Compress
            }
            elseif ($scenario -eq 'gh-rest-list-failure' -and $joined -like '*releases?per_page=100*') {
                exit 7
            }
            elseif ($joined -like '*releases?per_page=100*') {
                if ($scenario -in @('reused', 'bad-draft', 'bad-tag', 'id-mismatch', 'get-id-mismatch', 'reused-with-assets', 'graphql-draft-disagreement', 'foreign-asset', 'stale-body')) {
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
                else {
                    $body = if ($scenario -eq 'stale-body') { 'Earlier validation' } else { 'Release notes' }
                    $assets = @()
                    if ($scenario -in 'reused-with-assets','foreign-asset') { $assets += @{id=9001;name='a.txt'} }
                    if ($scenario -eq 'foreign-asset') { $assets += @{id=9002;name='other.txt'} }
                    @{id=701;tag_name=$tag;draft=($draft -eq 'true');body=$body;assets=$assets} | ConvertTo-Json -Compress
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
