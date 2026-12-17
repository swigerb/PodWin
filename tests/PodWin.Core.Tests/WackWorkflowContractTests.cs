using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class WackWorkflowContractTests
{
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
        Assert.Matches(@"(?m)^  push:$", workflow);
        Assert.Contains("branches: [dev]", workflow, StringComparison.Ordinal);
        Assert.Contains("'.github/workflows/wack.yml'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Test-StoreUpload.ps1'", workflow, StringComparison.Ordinal);
        Assert.Contains("'tools/Invoke-WackValidation.ps1'", workflow, StringComparison.Ordinal);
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

    private static string Wack() => WorkflowText.Load("wack.yml");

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
