using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class WackWorkflowContractTests
{
    private const string storeVersion = "1." + "5.0.0";

    [Fact]
    public void WackWorkflowExposesReusableDispatchAndDevPushSources()
    {
        string workflow = Wack();
        Assert.Matches(@"(?m)^  workflow_call:$", workflow);
        Assert.Matches(@"(?m)^      upload_artifact:$", workflow);
        Assert.Matches(@"(?m)^      version:$", workflow);
        Assert.Matches(@"(?m)^      source_ref:$", workflow);
        Assert.Matches(@"(?m)^  workflow_dispatch:$", workflow);
        Assert.Contains("release_tag:", workflow, StringComparison.Ordinal);
        Assert.Contains("run_id:", workflow, StringComparison.Ordinal);
        Assert.Contains("artifact_name:", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "description: SemVer or four-part Store version",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "description: Published release tag whose Store release assets are tested",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "description: release.yml run ID whose release-store artifacts are tested",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "description: Must be release-store-upload when run_id is supplied",
            workflow,
            StringComparison.Ordinal);
        Assert.Matches(@"(?m)^  push:$", workflow);
        Assert.Contains("branches: [dev]", workflow, StringComparison.Ordinal);
        Assert.Contains("'.github/workflows/wack.yml'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Test-StoreUpload.ps1'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Test-WackEvidence.ps1'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Test-StorePayload.ps1'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Invoke-WackValidation.ps1'", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveStepRejectsAnInvalidTagEvenWhenVersionIsSupplied()
    {
        PowerShellResult result = await RunSourceStepAsync(new Dictionary<string, string>
        {
            ["EVENT_NAME"] = "workflow_dispatch",
            ["RELEASE_TAG"] = "main",
            ["DISPATCH_VERSION"] = storeVersion
        });

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("not a strict v-prefixed SemVer tag", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveStepRejectsAnInvalidCallerSourceRef()
    {
        PowerShellResult result = await RunSourceStepAsync(new Dictionary<string, string>
        {
            ["EVENT_NAME"] = "workflow_call",
            ["CALL_UPLOAD_ARTIFACT"] = "release-store-upload",
            ["CALL_VERSION"] = storeVersion,
            ["CALL_SOURCE_REF"] = "refs/heads/dev"
        });

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(
            "source_ref must be a 40-hex commit SHA or a strict v-prefixed SemVer tag",
            result.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveStepAcceptsAFullCommitSourceRef()
    {
        const string sourceRef = "0123456789abcdef0123456789abcdef01234567";
        PowerShellResult result = await RunSourceStepAsync(new Dictionary<string, string>
        {
            ["EVENT_NAME"] = "workflow_call",
            ["CALL_UPLOAD_ARTIFACT"] = "release-store-upload",
            ["CALL_VERSION"] = storeVersion,
            ["CALL_SOURCE_REF"] = sourceRef
        });

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"source_ref={sourceRef}", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveStepRejectsNonReleaseArtifactsForRunIdMode()
    {
        string source = ResolveSourceRun(Wack());

        Assert.Contains(
            "if ($mode -eq 'run' -and $env:ARTIFACT_NAME -cne 'release-store-upload')",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "build-and-test.yml store-msixbundle is a different build (#296)",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "cannot be validated by this workflow",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EveryJobAndEvidenceUploadStayFailClosed()
    {
        string workflow = Wack();
        foreach (string job in Jobs(workflow))
        {
            string permissions = Regex.Match(
                job,
                @"(?m)^    permissions:\r?\n(?<body>(?:^      [^\r\n]+(?:\r?\n|$))+)")
                .Groups["body"].Value;
            Assert.NotEmpty(permissions);
            Assert.DoesNotContain("write", permissions, StringComparison.OrdinalIgnoreCase);
            Assert.Matches(@"(?m)^      actions: read$", permissions);
            Assert.Matches(@"(?m)^      contents: read$", permissions);
        }

        foreach (string run in RunBlocks(workflow))
            Assert.DoesNotMatch(@"\$\{\{\s*(inputs|steps)\.", run);

        string evidence = Regex.Match(
            workflow,
            @"(?ms)^      - name: Preserve WACK evidence.*?(?=^  [A-Za-z0-9_-]+:\s*$|\z)")
            .Value;
        Assert.NotEmpty(evidence);
        Assert.Contains("if: always()", evidence, StringComparison.Ordinal);
        Assert.Contains("retention-days: 14", evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void WackExpectedVersionIsAnArgumentAndScriptDocumentsPowerShell7()
    {
        string workflow = Wack();
        string step = Regex.Match(
            workflow,
            @"(?ms)^      - name: Run WACK against the extracted x64 and ARM64 packages.*?(?=^      - name:)")
            .Value;
        AssertWackExpectedVersion(step);

        AssertWackMutantRejected(
            "ExpectedVersion moved to a comment",
            step.Replace(
                "            -ExpectedVersion $env:VERSION",
                "            # -ExpectedVersion $env:VERSION"));
        AssertWackMutantRejected(
            "ExpectedVersion moved to echo",
            step.Replace(
                "            -ExpectedVersion $env:VERSION",
                "            echo '-ExpectedVersion $env:VERSION'"));
        AssertWackMutantRejected(
            "ExpectedVersion removed",
            step.Replace("            -ExpectedVersion $env:VERSION", ""));

        string script = SourceTree.Read(@"tools\Test-WackEvidence.ps1");
        Assert.Contains("#Requires -Version 7.0", script, StringComparison.Ordinal);
        Assert.Contains(".NOTES", script, StringComparison.Ordinal);
        Assert.Contains("PowerShell 7", script, StringComparison.Ordinal);
    }

    [Fact]
    public void WackStepPassesTheResolvedExpectedVersion()
    {
        string workflow = Wack();
        string step = Regex.Match(
            workflow,
            @"(?ms)^      - name: Run WACK against the extracted x64 and ARM64 packages.*?(?=^      - name:)")
            .Value;

        Assert.NotEmpty(step);
        Assert.Contains(
            "VERSION: ${{ steps.source.outputs.version }}",
            step,
            StringComparison.Ordinal);
        Assert.Contains(
            "-ExpectedVersion $env:VERSION",
            step,
            StringComparison.Ordinal);
    }

    [Fact]
    public void WackWorkflowUsesAnIndependentConcurrencyGroupAndPassesEventsThroughEnv()
    {
        string workflow = Wack();
        string group = Regex.Match(
            workflow,
            @"(?m)^  group:\s*(?<value>[^\n]+)").Groups["value"].Value;
        Assert.NotEmpty(group);
        Assert.DoesNotContain("github.workflow", group, StringComparison.Ordinal);
        Assert.Contains("github.run_id", group, StringComparison.Ordinal);
        foreach (string run in RunBlocks(workflow))
            Assert.DoesNotContain("${{ github.event.", run, StringComparison.Ordinal);
    }

    [Fact]
    public void WackWorkflowVerifiesTheUploadRunsTheKitAndPreservesEvidence()
    {
        string workflow = Wack();
        Assert.Contains("actions/checkout@", workflow, StringComparison.Ordinal);
        Assert.Contains("actions/download-artifact@", workflow, StringComparison.Ordinal);
        Assert.Contains("actions/upload-artifact@", workflow, StringComparison.Ordinal);
        Assert.Contains(".\\tools\\Test-StoreUpload.ps1", workflow, StringComparison.Ordinal);
        Assert.Contains(".\\tools\\Invoke-WackValidation.ps1", workflow, StringComparison.Ordinal);
        Assert.Contains("Get-AuthenticodeSignature", workflow, StringComparison.Ordinal);
        Assert.Contains("OptionId.WindowsSoftwareLogoToolkit", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("$installer /list", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("OptionId.WindowsAppCertificationKit", workflow, StringComparison.Ordinal);
        Assert.Contains("wack-summary.json", workflow, StringComparison.Ordinal);
        Assert.Contains("$env:GITHUB_STEP_SUMMARY", workflow, StringComparison.Ordinal);
        Assert.Contains("sha256sums-store.txt", workflow, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path: source", workflow, StringComparison.Ordinal);
        Assert.Contains("source_ref=", workflow, StringComparison.Ordinal);
        Assert.Contains("SourceRoot = $sourceRoot", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "OutputDirectory = 'artifacts\\wack-packages'",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "Copy-Item `\n" +
            "            -LiteralPath 'artifacts\\wack-packages\\upload-verification.json'",
            workflow,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "artifacts\\wack-evidence\\packages",
            workflow,
            StringComparison.Ordinal);
    }

    [Fact]
    public void HistoricalSourcesAndGithubQueriesAreExplicit()
    {
        string workflow = Wack();
        Assert.Contains("GH_TOKEN: ${{ github.token }}", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "gh release view --repo $env:GITHUB_REPOSITORY",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "gh run view $env:RUN_ID --repo $env:GITHUB_REPOSITORY --json headSha",
            workflow,
            StringComparison.Ordinal);
        string historicalCheckout = Regex.Match(
            workflow,
            @"(?ms)^      - name: Checkout the historical package source.*?(?=^      - name:)").Value;
        Assert.NotEmpty(historicalCheckout);
        Assert.Contains("steps.source.outputs.mode == 'release'", historicalCheckout);
        Assert.Contains("steps.source.outputs.mode == 'run'", historicalCheckout);
        Assert.Contains("ref: ${{ steps.source.outputs.source_ref }}", historicalCheckout);
        Assert.Contains("path: source", historicalCheckout);
        Assert.Contains("persist-credentials: false", historicalCheckout);
    }

    [Fact]
    public void HistoricalSourceCheckoutCannotBeRemoved()
    {
        string workflow = Wack();
        string checkout = Regex.Match(
            workflow,
            @"(?ms)^      - name: Checkout the historical package source.*?(?=^      - name:)").Value;
        string mutated = workflow.Replace(checkout, string.Empty, StringComparison.Ordinal);
        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertHistoricalCheckout(mutated));
    }

    [Fact]
    public void Arm64ProbeIsInformationalAndDoesNotRunForReusableCalls()
    {
        string workflow = Wack();
        AssertArm64ProbeInformational(workflow);
        string mutated = workflow.Replace(
            "    continue-on-error: true",
            "    continue-on-error: false",
            StringComparison.Ordinal);
        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertArm64ProbeInformational(mutated));
    }

    [Fact]
    public void ReusableCallsSelectModeFromInputsAndKeyAllStepsByMode()
    {
        string workflow = Wack();
        AssertInputDrivenModes(workflow);
        string checkout = Regex.Match(
            workflow,
            @"(?ms)^      - name: Checkout the historical package source.*?(?=^      - name:)").Value;
        Assert.Contains(
            "steps.source.outputs.mode == 'run' || steps.source.outputs.source_ref != ''",
            checkout,
            StringComparison.Ordinal);
        Assert.Contains(
            "$env:SOURCE_MODE -eq 'artifact' -and -not $env:SOURCE_REF",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "SOURCE_REF: ${{ steps.source.outputs.source_ref }}",
            workflow,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ModeContractsRejectReturningToCallerEventGuards()
    {
        string workflow = Wack();
        string modeMutation = workflow.Replace(
            "if ($env:CALL_UPLOAD_ARTIFACT)",
            "if ($env:EVENT_NAME -eq 'workflow_call')",
            StringComparison.Ordinal);
        string stepMutation = workflow.Replace(
            "if: steps.source.outputs.mode == 'artifact'",
            "if: github.event_name == 'workflow_call'",
            StringComparison.Ordinal);

        Assert.NotEqual(workflow, modeMutation);
        Assert.NotEqual(workflow, stepMutation);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertInputDrivenModes(modeMutation));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertInputDrivenModes(stepMutation));
    }

    [Fact]
    public void ConcurrencyPinRejectsUsingTheCallersWorkflowGroup()
    {
        string workflow = Wack();
        string mutated = workflow.Replace(
            "wack-${{ github.run_id }}",
            "wack-${{ github.workflow }}-${{ github.run_id }}",
            StringComparison.Ordinal);
        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => Assert.DoesNotContain(
                "github.workflow",
                Regex.Match(
                    mutated,
                    @"(?m)^  group:\s*(?<value>[^\n]+)").Groups["value"].Value));
    }

    private static void AssertArm64ProbeInformational(string workflow)
    {
        string job = Regex.Match(
            workflow,
            @"(?ms)^  arm64-probe:\r?\n(?<body>.*?)(?=^  [A-Za-z0-9_-]+:\s*$|\z)").Value;
        Assert.NotEmpty(job);
        Assert.Contains(
            "if: inputs.upload_artifact == '' && (github.event_name == 'workflow_dispatch' || github.event_name == 'push')",
            job,
            StringComparison.Ordinal);
        Assert.Contains("runs-on: windows-11-vs2026-arm", job, StringComparison.Ordinal);
        Assert.Contains("continue-on-error: true", job, StringComparison.Ordinal);
        Assert.Contains("appcert.exe", job, StringComparison.Ordinal);
        Assert.Contains("throw", job, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Test-StoreUpload.ps1", job, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-WackValidation.ps1", job, StringComparison.Ordinal);
    }

    [Fact]
    public void Arm64ProbeUsesTheVerifiedSdkFallbackWithoutBecomingAGate()
    {
        string workflow = Wack();
        string job = Regex.Match(
            workflow,
            @"(?ms)^  arm64-probe:\r?\n(?<body>.*?)(?=^  [A-Za-z0-9_-]+:\s*$|\z)").Value;

        Assert.NotEmpty(job);
        Assert.Contains("continue-on-error: true", job, StringComparison.Ordinal);
        Assert.Contains("Get-AuthenticodeSignature", job, StringComparison.Ordinal);
        Assert.Contains("OptionId.WindowsSoftwareLogoToolkit", job, StringComparison.Ordinal);
        Assert.DoesNotContain("$installer /list", job, StringComparison.Ordinal);
        Assert.DoesNotContain("OptionId.WindowsAppCertificationKit", job, StringComparison.Ordinal);
        Assert.Contains("Start-Process -FilePath $installer -Wait -PassThru", job, StringComparison.Ordinal);
        Assert.Contains(
            "$state = if ($installerAttempted) { 'installed' } else { 'present' }",
            job,
            StringComparison.Ordinal);
        Assert.Contains("AppCert=failed", job, StringComparison.Ordinal);
        Assert.Contains("InstallerExitCode=", job, StringComparison.Ordinal);
        Assert.Contains("Version=$kitVersion", job, StringComparison.Ordinal);
    }

    [Fact]
    public void AppcertUsageExitNeverBecomesAGate()
    {
        string workflow = Wack();
        AssertUsageExitIsInformational(workflow);

        string ensureMutation = workflow.Replace(
            "          Write-Output \"Using appcert.exe $version at $appcert.\"",
            "          & $appcert /? *> $null\n" +
            "          if ($LASTEXITCODE -ne 0) { throw \"appcert.exe /? exited $LASTEXITCODE\" }\n" +
            "          Write-Output \"Using appcert.exe $version at $appcert.\"",
            StringComparison.Ordinal);
        string probeMutation = workflow.Replace(
            "            $usageExitCode = $LASTEXITCODE",
            "            $usageExitCode = $LASTEXITCODE\n" +
            "            if ($usageExitCode -ne 0) { throw \"appcert.exe /? exited $usageExitCode\" }",
            StringComparison.Ordinal);

        Assert.NotEqual(workflow, ensureMutation);
        Assert.NotEqual(workflow, probeMutation);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertUsageExitIsInformational(ensureMutation));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertUsageExitIsInformational(probeMutation));
    }

    private static void AssertWackExpectedVersion(string step)
    {
        Assert.Contains(
            "VERSION: ${{ steps.source.outputs.version }}",
            step,
            StringComparison.Ordinal);
        Assert.Matches(
            @"(?ms)& .\\tools\\Invoke-WackValidation\.ps1.*?^\s+-ExpectedVersion \$env:VERSION\s*$",
            step);
    }

    private static void AssertWackMutantRejected(string name, string mutant)
    {
        try
        {
            AssertWackExpectedVersion(mutant);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"{name} mutant was accepted.");
    }

    private static string Wack() => WorkflowText.Load("wack.yml");

    private static string ResolveSourceRun(string workflow)
        => RunBlocks(Regex.Match(
            workflow,
            @"(?ms)^      - name: Resolve WACK source.*?(?=^      - name:)")
            .Value).Single();

    private static IEnumerable<string> Jobs(string workflow)
    {
        string jobs = Regex.Match(
                workflow,
                @"(?ms)^jobs:\r?\n(?<body>.*)\z")
            .Groups["body"].Value;
        return Regex.Matches(
                jobs,
                @"(?ms)^  (?<name>[A-Za-z0-9_-]+):\s*\r?\n(?<body>.*?)(?=^  [A-Za-z0-9_-]+:\s*$|\z)")
            .Cast<Match>()
            .Select(match => match.Value);
    }

    private static async Task<PowerShellResult> RunSourceStepAsync(
        IReadOnlyDictionary<string, string> values)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "podwin-wack-workflow-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string output = Path.Combine(directory, "output.txt");
        try
        {
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in new[]
                     {
                         "-NoLogo", "-NoProfile", "-NonInteractive",
                         "-Command", ResolveSourceRun(Wack())
                     })
            {
                start.ArgumentList.Add(argument);
            }

            foreach (string name in new[]
                     {
                         "CALL_UPLOAD_ARTIFACT", "CALL_VERSION", "CALL_SOURCE_REF",
                         "RELEASE_TAG", "RUN_ID", "ARTIFACT_NAME", "DISPATCH_VERSION",
                         "EVENT_NAME", "GITHUB_REPOSITORY"
                     })
            {
                start.Environment[name] = string.Empty;
            }

            start.Environment["GITHUB_REPOSITORY"] = "swigerb/PodWin";
            start.Environment["GITHUB_OUTPUT"] = output;
            foreach ((string name, string value) in values)
                start.Environment[name] = value;

            using Process process = Process.Start(start) ??
                throw new InvalidOperationException("pwsh did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string generated = File.Exists(output)
                ? await File.ReadAllTextAsync(output)
                : string.Empty;
            return new PowerShellResult(
                process.ExitCode,
                (await stdout) + generated + (await stderr));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record PowerShellResult(int ExitCode, string Output);

    private static void AssertInputDrivenModes(string workflow)
    {
        Assert.DoesNotContain(
            "github.event_name == 'workflow_call'",
            workflow,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "'workflow_call' {",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($env:CALL_UPLOAD_ARTIFACT) {\n            'artifact'\n",
            workflow,
            StringComparison.Ordinal);
        Assert.Equal(
            3,
            Regex.Count(
                workflow,
                @"(?m)^        if: steps\.source\.outputs\.mode == 'artifact'$"));
        Assert.Equal(
            3,
            Regex.Count(
                workflow,
                @"(?m)^        if: steps\.source\.outputs\.mode == 'run'$"));
        Assert.DoesNotMatch(
            @"(?m)^        if: .*\bgithub\.event_name\b",
            workflow);
    }

    private static void AssertUsageExitIsInformational(string workflow)
    {
        string ensure = Regex.Match(
            workflow,
            @"(?ms)^      - name: Ensure the Windows App Certification Kit is available.*?(?=^      - name:)").Value;
        string probe = Regex.Match(
            workflow,
            @"(?ms)^  arm64-probe:\r?\n.*?(?=^  [A-Za-z0-9_-]+:\s*$|\z)").Value;

        Assert.NotEmpty(ensure);
        Assert.NotEmpty(probe);
        Assert.DoesNotContain("& $appcert /?", ensure, StringComparison.Ordinal);
        Assert.DoesNotContain("appcert.exe /? exited", ensure, StringComparison.Ordinal);
        Assert.Contains("& $appcert /?", probe, StringComparison.Ordinal);
        Assert.Contains("$usageExitCode = $LASTEXITCODE", probe, StringComparison.Ordinal);
        Assert.Contains("UsageExitCode=$usageExitCode", probe, StringComparison.Ordinal);
        Assert.Contains("Runs=true", probe, StringComparison.Ordinal);
        Assert.DoesNotContain("appcert.exe /? exited", probe, StringComparison.Ordinal);
    }

    private static void AssertHistoricalCheckout(string workflow)
    {
        string checkout = Regex.Match(
            workflow,
            @"(?ms)^      - name: Checkout the historical package source.*?(?=^      - name:)").Value;
        Assert.NotEmpty(checkout);
        Assert.Contains("path: source", checkout, StringComparison.Ordinal);
        Assert.Contains("ref: ${{ steps.source.outputs.source_ref }}", checkout, StringComparison.Ordinal);
    }

    private static IEnumerable<string> RunBlocks(string workflow)
    {
        string[] lines = workflow.ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            Match match = Regex.Match(lines[index], @"^(?<indent>\s*)run:\s*(?<style>.*)$");
            if (!match.Success)
                continue;
            if (!match.Groups["style"].Value.StartsWith('|') &&
                !match.Groups["style"].Value.StartsWith('>'))
            {
                yield return match.Groups["style"].Value;
                continue;
            }

            int bodyIndent = match.Groups["indent"].Value.Length;
            yield return string.Join(
                "\n",
                lines.Skip(index + 1).TakeWhile(
                    line => line.Length == 0 ||
                            line.TakeWhile(char.IsWhiteSpace).Count() > bodyIndent));
        }
    }
}
