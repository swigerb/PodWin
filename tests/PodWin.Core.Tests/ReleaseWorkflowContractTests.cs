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

    [Theory]
    [InlineData("lag")]
    [InlineData("id-mismatch")]
    public async Task GuardedDraftFailsClosedWhenDiscoverySourcesDisagree(string scenario)
    {
        using var fixture = await GuardedDraftFixture.CreateAsync(scenario);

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

        public static async Task<GuardedDraftFixture> CreateAsync(string scenario)
        {
            var directory = Path.Combine(
                SourceTree.Root(), "artifacts", "guarded-draft-tests", Guid.NewGuid().ToString("N"));
            var assets = Path.Combine(directory, "assets");
            Directory.CreateDirectory(assets);
            await File.WriteAllTextAsync(Path.Combine(directory, "notes.md"), "Release notes");
            await File.WriteAllTextAsync(Path.Combine(assets, "a.txt"), "a");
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
                '{"ref":"refs/tags/v1.3.0-rc.1"}'
            }
            elseif ($joined -like '*releases?per_page=100*') {
                if ($scenario -in @('reused', 'bad-draft', 'bad-tag', 'id-mismatch')) {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'published') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":false}'
                }
                if ($scenario -eq 'two') {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                    '{"id":702,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
            }
            elseif ($GhArguments -contains 'graphql') {
                if ($scenario -in @('lag', 'reused', 'bad-draft', 'bad-tag')) {
                    '{"id":701,"tag_name":"v1.3.0-rc.1","draft":true}'
                }
                if ($scenario -eq 'id-mismatch') {
                    '{"id":702,"tag_name":"v1.3.0-rc.1","draft":true}'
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
                '{"id":701}'
            }
            elseif ($joined -like '*api repos/swigerb/PodWin/releases/701') {
                $draft = if ($scenario -eq 'bad-draft') { 'false' } else { 'true' }
                $tag = if ($scenario -eq 'bad-tag') { 'v1.3.0' } else { 'v1.3.0-rc.1' }
                "{`"id`":701,`"tag_name`":`"$tag`",`"draft`":$draft,`"assets`":[]}"
            }
            else {
                '{}'
            }
            exit 0
            """;
    }

    private sealed record PowerShellResult(int ExitCode, string Output, string Error);
}
