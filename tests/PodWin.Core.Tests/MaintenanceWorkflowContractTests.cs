using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class MaintenanceWorkflowContractTests
{
    // About 12.3m of estimated ARM64 setup (9.1m measured before the Store smoke build, plus about 3.2m for it) with margin.
    private const int setupAllowanceMinutes = 17;
    private const int nativeSmokeJobTimeoutMinutes = 95;

    [Fact]
    public void CoreEvidenceUploadsOnceAfterStrictNativeValidation()
        => AssertCoreEvidenceContract(ReadBuildWorkflow());

    [Fact]
    public void NativeSmokeRetainsPerScenarioFailureRecordsAndEvidence()
        => AssertNativeSmokeDiagnosticsContract(ReadBuildWorkflow());

    [Fact]
    public void NativeSmokeRunsEveryScenarioBeforeReportingAggregateFailure()
        => AssertNativeSmokeRunToCompletionContract(ReadBuildWorkflow());

    [Theory]
    [InlineData("missing-failed-lane-summary")]
    [InlineData("conditional-lane-result")]
    [InlineData("green-step")]
    public void NativeSmokeRunToCompletionContractRejectsWorkflowRegressions(string mutation)
    {
        var workflow = ReadBuildWorkflow();
        var mutated = mutation switch
        {
            "missing-failed-lane-summary" => workflow.Replace(
                "foreach ($result in $scenarioResults)",
                "foreach ($result in @($scenarioResults | Where-Object { $_.ExitCode -eq 0 }))",
                StringComparison.Ordinal),
            "conditional-lane-result" => workflow.Replace(
                "$scenarioResults += [pscustomobject]@{\n" +
                "                Scenario = $scenario\n" +
                "                ExitCode = $LASTEXITCODE\n" +
                "              }",
                "if ($LASTEXITCODE -eq 0) {\n" +
                "                $scenarioResults += [pscustomobject]@{\n" +
                "                  Scenario = $scenario\n" +
                "                  ExitCode = $LASTEXITCODE\n" +
                "                }\n" +
                "              }",
                StringComparison.Ordinal),
            "green-step" => workflow.Replace(
                "throw \"NativeSmoke scenarios failed: $($failures -join ', ').\"",
                "Write-Output 'native smoke failures ignored'",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeRunToCompletionContract(mutated));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("condition")]
    [InlineData("continue-on-error")]
    [InlineData("pin")]
    [InlineData("paths")]
    [InlineData("scenario-record")]
    [InlineData("combined-record")]
    public void NativeSmokeDiagnosticsContractRejectsWorkflowRegressions(string mutation)
    {
        var workflow = ReadBuildWorkflow();
        var smoke = NativeSmokeJob(workflow);
        var upload = Assert.Single(ExtractSteps(smoke), step =>
            step.StartsWith("      - name: Upload NativeSmoke diagnostics\n", StringComparison.Ordinal));
        var mutated = mutation switch
        {
            "missing" => workflow.Replace(upload, string.Empty, StringComparison.Ordinal),
            "condition" => workflow.Replace(
                "      - name: Upload NativeSmoke diagnostics\n        if: always()\n",
                "      - name: Upload NativeSmoke diagnostics\n",
                StringComparison.Ordinal),
            "continue-on-error" => workflow.Replace(
                upload,
                upload.Replace(
                    "        continue-on-error: ${{ github.event.repository.private }}\n",
                    string.Empty,
                    StringComparison.Ordinal),
                StringComparison.Ordinal),
            "pin" => workflow.Replace(
                upload,
                upload.Replace(
                    "actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02 # v4",
                    "actions/upload-artifact@v4",
                    StringComparison.Ordinal),
                StringComparison.Ordinal),
            "paths" => workflow.Replace(
                "            artifacts\\ci\\native-smoke-failures\n            artifacts\\ci\\native-smoke-evidence",
                "            artifacts\\ci\\native-smoke-failures",
                StringComparison.Ordinal),
            "scenario-record" => workflow.Replace(
                "\"artifacts\\ci\\native-smoke-failures\\${{ matrix.architecture }}-$($scenario.TrimStart('-')).json\"",
                "\"artifacts\\ci\\native-smoke-failures\\shared.json\"",
                StringComparison.Ordinal),
            "combined-record" => workflow.Replace(
                "artifacts\\ci\\native-smoke-failures\\${{ matrix.architecture }}-$recordName.json",
                "artifacts\\ci\\native-smoke-failures\\shared.json",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeDiagnosticsContract(mutated));
    }

    [Fact]
    public void NativeSmokeWorkflowPinsCombinedScenariosAndEvidenceBudget()
    {
        var workflow = ReadBuildWorkflow();
        AssertNativeSmokeWorkflowPinsCombinedScenariosAndEvidenceBudget(workflow);
    }

    [Fact]
    public void NativeSmokeJobTimeoutPinsD3Arm64Headroom()
    {
        var workflow = ReadBuildWorkflow();
        AssertNativeSmokeJobTimeout(workflow);
        var smoke = NativeSmokeJob(workflow);
        var perScenario = Regex.Match(
            smoke,
            @"(?m)^      - name: Smoke native navigation themes consent prerequisites and failure\r?$");
        Assert.True(perScenario.Success);
        var perScenarioStart = perScenario.Index;
        var perScenarioEnd = smoke.IndexOf(
            "\n      - name:",
            perScenarioStart + perScenario.Length,
            StringComparison.Ordinal);
        var perScenarioStep = smoke[perScenarioStart..perScenarioEnd];
        Assert.Contains("timeout-minutes: 30", perScenarioStep, StringComparison.Ordinal);
        Assert.Contains("timeout-minutes: 40", smoke, StringComparison.Ordinal);
        AssertNativeSmokeStepTimeouts(workflow);
        var stepMutant = workflow.Replace(
            "        timeout-minutes: 30",
            "        timeout-minutes: 36",
            StringComparison.Ordinal);
        var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeStepTimeouts(stepMutant));
        Assert.Contains(
            "The native-smoke step timeout sum plus the 17-minute setup allowance " +
            "must stay within the native-smoke job timeout.",
            error.Message);
        var jobMutant = workflow.Replace(
                $"    timeout-minutes: {nativeSmokeJobTimeoutMinutes}\n", "    timeout-minutes: 45\n",
                StringComparison.Ordinal);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeJobTimeout(jobMutant));
        var jobBudgetError = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeStepTimeouts(jobMutant));
        Assert.Contains(
            "The native-smoke step timeout sum plus the 17-minute setup allowance " +
            "must stay within the native-smoke job timeout.",
            jobBudgetError.Message);
    }

    [Fact]
    public void NativeSmokePerScenarioListIncludesSandboxDestinationsWithoutEvidence()
    {
        var smoke = NativeSmokeJob(ReadBuildWorkflow());
        var list = Regex.Match(
            smoke,
            @"(?ms)^\s*\$scenarios = @\(\r?\n(?<body>.*?^\s*\))");
        Assert.True(list.Success);
        var exactScenarios = new[]
        {
            "-Maximize", "-LargeInventory", "-AltF4Close", "-PrerequisiteRetry",
            "-RetainedReusableCancelRaceClose", "-RetainedReusableClose",
            "-RetainedStorage", "-UpdateRestart", "-UpdateRestartFailure",
            "-AgentSandboxKill", "-AgentOperationConsent", "-OwnedSession",
            "-OwnedStartFailure", "-ImagePull", "-Volumes", "-CloseWithDialog",
            "-UnknownArchitecture", "-SandboxDestinations", "-ImageLoad", "-ContainerRun"
        };
        var actualScenarios = Regex.Matches(
                list.Groups["body"].Value,
                @"(?m)^\s*'(?<scenario>-[A-Za-z0-9]+)'\s*$")
            .Select(match => match.Groups["scenario"].Value)
            .ToArray();
        Assert.Equal(exactScenarios, actualScenarios);

        var scenarioStart = smoke.IndexOf(
            "              '-SandboxDestinations'",
            StringComparison.Ordinal);
        Assert.True(scenarioStart >= 0);
        var evidenceExtra = smoke.IndexOf(
            "$extra = if ($scenario -in",
            scenarioStart,
            StringComparison.Ordinal);
        Assert.True(evidenceExtra >= 0);
        Assert.DoesNotContain(
            "-SandboxDestinations', '-EvidenceDirectory",
            smoke,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeSmokeRunsTheStoreBuildForEveryScenarioExceptTheLegacyDirectOnes()
    {
        const string storeSmoke = @".\artifacts\ci\native-smoke\PodWin.exe";
        const string directSmoke = @".\artifacts\ci\native-smoke-direct\PodWin.exe";
        string[] legacyDirectScenarios = ["-UpdateRestart", "-UpdateRestartFailure"];

        var perScenario = new List<string>();
        await RunStepAsync(perScenarioStepName, "none", "", 0, false, 0, perScenario);
        var combined = new List<string>();
        await RunStepAsync(combinedStepName, "none", "", 0, false, 0, combined);

        Assert.Equal(20, perScenario.Count);
        Assert.Equal(36, combined.Count);
        foreach (var record in perScenario)
        {
            var arguments = record.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var scenario = Assert.Single(arguments, argument => argument.StartsWith('-') &&
                argument is not ("-Executable" or "-ExpectChannel" or "-FailureRecordPath" or "-EvidenceDirectory"));
            var legacy = legacyDirectScenarios.Contains(scenario);
            Assert.Equal(legacy ? directSmoke : storeSmoke, arguments[Array.IndexOf(arguments, "-Executable") + 1]);
            Assert.Equal(legacy ? "Direct" : "Store", arguments[Array.IndexOf(arguments, "-ExpectChannel") + 1]);
        }

        Assert.Equal(legacyDirectScenarios.Order(), perScenario
            .Where(record => record.Contains(directSmoke, StringComparison.Ordinal))
            .Select(record => legacyDirectScenarios.Single(scenario => record.Contains($" {scenario} ", StringComparison.Ordinal)))
            .Order());
        Assert.All(combined, record =>
        {
            var arguments = record.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(storeSmoke, arguments[Array.IndexOf(arguments, "-Executable") + 1]);
            Assert.Equal("Store", arguments[Array.IndexOf(arguments, "-ExpectChannel") + 1]);
        });
    }

    [Fact]
    public void NativeSmokePublishesTheStoreBuildAsTheMainOneAndGatesBothAgainstTheirProductionBuilds()
    {
        var smoke = NativeSmokeJob(ReadBuildWorkflow());
        var steps = ExtractSteps(smoke);
        var restore = Assert.Single(steps, step => step.StartsWith("      - name: Restore Store channel\n", StringComparison.Ordinal));
        var publish = Assert.Single(steps, step => step.StartsWith(
            "      - name: Publish production and isolated NativeSmoke apps\n", StringComparison.Ordinal));
        var gate = Assert.Single(steps, step => step.StartsWith(
            "      - name: Prove compiled smoke boundary rejects regressions\n", StringComparison.Ordinal));
        var resources = Assert.Single(steps, step => step.StartsWith(
            "      - name: Prove resource index gate rejects regressions\n", StringComparison.Ordinal));

        Assert.Contains("-r win-${{ matrix.architecture }} -p:PodWinChannel=Store", restore, StringComparison.Ordinal);
        Assert.Contains(
            "-c NativeSmoke -p:PodWinChannel=Store -r win-${{ matrix.architecture }} `\n" +
            "            --no-restore -o artifacts\\ci\\native-smoke\n",
            publish, StringComparison.Ordinal);
        Assert.Contains(
            "-c NativeSmoke -r win-${{ matrix.architecture }} `\n            --no-restore -o artifacts\\ci\\native-smoke-direct\n",
            publish, StringComparison.Ordinal);
        Assert.Contains("-p:GenerateAppxPackageOnBuild=false", publish, StringComparison.Ordinal);
        Assert.Contains("-o artifacts\\ci\\store-production", publish, StringComparison.Ordinal);
        Assert.True(
            Array.IndexOf(steps, restore) < Array.IndexOf(steps, publish) &&
            Array.IndexOf(steps, publish) < Array.IndexOf(steps, resources) &&
            Array.IndexOf(steps, resources) < Array.IndexOf(steps, gate));

        Assert.Contains(
            @"-SmokeAssembly artifacts\ci\native-smoke-direct\PodWin.dll `" + "\n" +
            @"            -ProductionAssembly artifacts\ci\native-production\PodWin.dll `" + "\n" +
            @"            -StoreSmokeAssembly artifacts\ci\native-smoke\PodWin.dll `" + "\n" +
            @"            -StoreProductionAssembly artifacts\ci\store-production\PodWin.dll",
            gate, StringComparison.Ordinal);
        Assert.Contains(@"-LocalizedPri artifacts\ci\native-smoke\PodWin.pri", resources, StringComparison.Ordinal);
        Assert.Contains(@"-LocalizedPri artifacts\ci\native-smoke-direct\PodWin.pri", resources, StringComparison.Ordinal);

        // Only the legacy scenarios may start the Direct build.
        var combinedStep = Assert.Single(steps, step => step.Contains("- name: " + combinedStepName + "\n", StringComparison.Ordinal));
        Assert.DoesNotContain("native-smoke-direct", combinedStep, StringComparison.Ordinal);
    }

    // Every push compiles and gates the unpackaged Store NativeSmoke build, so a break in the Store-only smoke code
    // fails the push instead of waiting for the manual native-smoke job. The Store job already restored the Store
    // channel and is not the longest job, so the check adds one compile and no second restore or production build.
    // It runs after the production package's gate proof and upload, so a broken smoke build cannot skip either one.
    [Fact]
    public void StoreJobCompilesAndGatesTheStoreSmokeBuildOnEveryPush()
    {
        var workflow = ReadBuildWorkflow();
        var store = Regex.Match(workflow, @"(?ms)^  store:\n.*?(?=^  store-bundle:)").Value;
        Assert.NotEmpty(store);
        var steps = ExtractSteps(store);
        var restore = Assert.Single(steps, step => step.StartsWith("      - name: Restore Store channel\n", StringComparison.Ordinal));
        var package = Assert.Single(steps, step => step.StartsWith("      - name: Build unsigned Store package\n", StringComparison.Ordinal));
        var payload = Assert.Single(steps, step => step.StartsWith("      - name: Gate unsigned Store payload\n", StringComparison.Ordinal));
        var proof = Assert.Single(steps, step => step.StartsWith("      - name: Prove Store gate rejects payload regressions\n", StringComparison.Ordinal));
        var upload = Assert.Single(steps, step => step.Contains("actions/upload-artifact@", StringComparison.Ordinal));
        var smoke = Assert.Single(steps, step => step.StartsWith("      - name: Build and gate the Store smoke app\n", StringComparison.Ordinal));

        // A failed step skips the steps after it. No step of the production package may come after the smoke build.
        var smokeIndex = Array.IndexOf(steps, smoke);
        Assert.All(
            new[] { restore, package, payload, proof, upload },
            step => Assert.True(
                Array.IndexOf(steps, step) < smokeIndex,
                "The Store smoke build must run after every step that builds, gates or uploads the Store package."));
        Assert.All(
            steps.Skip(smokeIndex + 1),
            step => Assert.DoesNotMatch(@"STORE_ROOT|store_staging|store-package", step));
        Assert.DoesNotMatch(@"(?m)^        (?:if|continue-on-error):", smoke);
        Assert.Contains("- architecture: x64", store, StringComparison.Ordinal);
        Assert.Contains("- architecture: arm64", store, StringComparison.Ordinal);

        // One warnings-as-errors compile that reuses the job's restore.
        Assert.Equal(1, Regex.Count(smoke, @"(?m)^          dotnet build "));
        Assert.Contains(
            "-c NativeSmoke -p:PodWinChannel=Store -r win-${{ matrix.architecture }} -warnaserror --no-restore",
            smoke, StringComparison.Ordinal);
        Assert.Contains("-o artifacts\\ci\\store-native-smoke", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("dotnet restore", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("dotnet publish", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("-c Release", smoke, StringComparison.Ordinal);

        // The gate: the smoke payload check on the compiled assembly, which must name the Store channel.
        Assert.Contains(
            @".\tools\Test-UiSmokePayload.ps1 -Assembly artifacts\ci\store-native-smoke\PodWin.dll -Mode NativeSmoke",
            smoke, StringComparison.Ordinal);
        Assert.Contains("$report -cnotcontains 'NativeSmokeChannel=Store'", smoke, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyDirectScenarioNamesMatchTheHarnessThatRefusesAStoreBuild()
    {
        var smoke = NativeSmokeJob(ReadBuildWorkflow());
        var legacy = Regex.Match(smoke, @"\$legacyDirectScenarios = @\((?<list>[^)]*)\)").Groups["list"].Value;
        var workflowLegacy = Regex.Matches(legacy, "'(?<name>-[A-Za-z]+)'").Select(match => match.Groups["name"].Value).ToArray();

        // The harness refuses exactly the scenarios the workflow sends to the Direct build.
        var harness = HarnessSource.ReadSource();
        var refusal = Regex.Match(harness, @"if \(\$Channel -eq 'Store' -and \((?<flags>[^)]*)\)\)").Groups["flags"].Value;
        var harnessLegacy = Regex.Matches(refusal, @"\$(?<name>[A-Za-z]+)")
            .Select(match => "-" + match.Groups["name"].Value).ToArray();

        Assert.Equal(["-UpdateRestart", "-UpdateRestartFailure"], workflowLegacy);
        Assert.Equal(workflowLegacy.Order(), harnessLegacy.Order());
    }

    [Theory]
    [InlineData("W1-launch-removed")]
    [InlineData("W2-failure-gate-dead")]
    [InlineData("W3-empty-picker-de-language-dropped")]
    [InlineData("W4-image-prune-evidence-dropped")]
    [InlineData("W6-combined-step-disabled")]
    [InlineData("M12b-combined-always-after-cancel")]
    [InlineData("W7-image-remove-runs-prune")]
    [InlineData("M2-reorder-combined-table")]
    [InlineData("M3-add-eleventh-combined-entry")]
    [InlineData("W8-human-trial-listener-off-removed")]
    [InlineData("M12-combined-continue-on-error")]
    public void NativeSmokeWorkflowCombinedScenarioMutantsAreRejected(string mutation)
    {
        var workflow = ReadBuildWorkflow();
        var mutated = mutation switch
        {
            "W1-launch-removed" => workflow.Replace(
                "& powershell.exe @arguments",
                "# launch removed",
                StringComparison.Ordinal),
            "W2-failure-gate-dead" => workflow.Replace(
                "if ($failedScenarios.Count -gt 0)",
                "if ($false)",
                StringComparison.Ordinal),
            "W3-empty-picker-de-language-dropped" => workflow.Replace(
                "[pscustomobject]@{ Name = 'EmptyPicker-Language-de-DE'; Arguments = @('-EmptyPicker', '-Language', 'de-DE') }",
                "[pscustomobject]@{ Name = 'EmptyPicker-Language-de-DE'; Arguments = @('-EmptyPicker') }",
                StringComparison.Ordinal),
            "W4-image-prune-evidence-dropped" => workflow.Replace(
                "[pscustomobject]@{ Name = 'ImagePrune'; Arguments = @('-ImagePrune', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
                "[pscustomobject]@{ Name = 'ImagePrune'; Arguments = @('-ImagePrune') }",
                StringComparison.Ordinal),
            "W6-combined-step-disabled" => workflow.Replace(
                "      - name: Smoke native combined NativeSmoke scenarios\n        if: ${{ !cancelled() }}\n",
                "      - name: Smoke native combined NativeSmoke scenarios\n        if: false\n",
                StringComparison.Ordinal),
            "M12b-combined-always-after-cancel" => workflow.Replace(
                "      - name: Smoke native combined NativeSmoke scenarios\n        if: ${{ !cancelled() }}\n",
                "      - name: Smoke native combined NativeSmoke scenarios\n        if: always()\n",
                StringComparison.Ordinal),
            "W7-image-remove-runs-prune" => workflow.Replace(
                "[pscustomobject]@{ Name = 'ImageRemove'; Arguments = @('-ImageRemove', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
                "[pscustomobject]@{ Name = 'ImageRemove'; Arguments = @('-ImagePrune', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
                StringComparison.Ordinal),
            "M2-reorder-combined-table" => workflow.Replace(
                "[pscustomobject]@{ Name = 'MinimumSize'; Arguments = @('-MinimumSize') }\n" +
                "            [pscustomobject]@{ Name = 'LargeInventory-MinimumSize'; Arguments = @('-LargeInventory', '-MinimumSize', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
                "[pscustomobject]@{ Name = 'LargeInventory-MinimumSize'; Arguments = @('-LargeInventory', '-MinimumSize', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }\n" +
                "            [pscustomobject]@{ Name = 'MinimumSize'; Arguments = @('-MinimumSize') }",
                StringComparison.Ordinal),
            "M3-add-eleventh-combined-entry" => workflow.Replace(
                "            [pscustomobject]@{ Name = 'ImagePrune'; Arguments = @('-ImagePrune', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
                "            [pscustomobject]@{ Name = 'ImagePrune'; Arguments = @('-ImagePrune', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }\n" +
                "            [pscustomobject]@{ Name = 'ExtraScenario'; Arguments = @('-ExtraScenario') }",
                StringComparison.Ordinal),
            "W8-human-trial-listener-off-removed" => workflow.Replace(
                "            [pscustomobject]@{ Name = 'HumanTrialListenerOff'; Arguments = @('-HumanTrialListenerOff') }\n",
                string.Empty,
                StringComparison.Ordinal),
            "M12-combined-continue-on-error" => workflow.Replace(
                "      - name: Smoke native combined NativeSmoke scenarios\n        if: ${{ !cancelled() }}\n",
                "      - name: Smoke native combined NativeSmoke scenarios\n        continue-on-error: true\n        if: always()\n",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeSmokeWorkflowPinsCombinedScenariosAndEvidenceBudget(mutated));
    }

    // A journey that passes with only the startup picture leaves an audit nothing to look at (#376), so it fails the run. The
    // startup picture and the picture of a failure don't count.
    [Fact]
    public void AUiJourneyThatSavesNoPictureAfterStartupFails()
    {
        var workflow = WorkflowText.Load("ui-journeys.yml");

        Assert.Contains("Get-ChildItem -LiteralPath $evidence -Filter *.png -File", workflow, StringComparison.Ordinal);
        Assert.Contains("Where-Object Name -NotIn '001-environment.png', 'failure.png').Count", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "Result = if ($journey.ExitCode -eq 0 -and $pictures -gt 0) { 'PASS' } else { 'FAIL' }", workflow, StringComparison.Ordinal);
    }

    // Every journey of ui-journeys.yml runs in the manual ARM64 smoke, or the comment above its second step names it as
    // left out, so a journey that is added there can't skip ARM64 unnoticed.
    [Fact]
    public void EveryUiJourneyRunsInTheManualArm64SmokeOrIsNamedAsLeftOut()
    {
        var missing = JourneysWithoutArm64(WorkflowText.Load("ui-journeys.yml"), ReadBuildWorkflow());

        Assert.True(missing.Length == 0,
            "These journeys of ui-journeys.yml run neither in the first smoke step nor in the second, and the comment " +
            "above the second step doesn't name them as left out. Add each to the second step, or name it in that " +
            $"comment with its seconds, like the others:\n{string.Join("\n", missing)}");
    }

    [Theory]
    [InlineData("a-new-journey")]
    [InlineData("first-step-entry-dropped")]
    [InlineData("second-step-entry-dropped")]
    [InlineData("left-out-name-dropped")]
    public void AJourneyThatRunsNowhereOnArm64IsFound(string mutation)
    {
        var ui = WorkflowText.Load("ui-journeys.yml");
        var build = ReadBuildWorkflow();
        var (mutatedUi, mutatedBuild, lost) = mutation switch
        {
            "a-new-journey" => (Regex.Replace(ui, @"(\$all = @\(\n\s*)", "$1'-BrandNew', "), build, "-BrandNew"),
            "first-step-entry-dropped" => (ui, Regex.Replace(build, @"(?m)^ +'-ImageLoad'\n", string.Empty), "-ImageLoad"),
            "second-step-entry-dropped" => (ui, build.Replace(
                "            [pscustomobject]@{ Name = 'Events'; Arguments = @('-Events') }\n",
                string.Empty, StringComparison.Ordinal), "-Events"),
            "left-out-name-dropped" => (ui, Regex.Replace(
                build, @"-DialogGeometry \(about \d[\d,]* s\),", string.Empty), "-DialogGeometry"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        Assert.True(mutatedUi != ui || mutatedBuild != build, "The mutation changed nothing.");
        Assert.Equal(new[] { lost }, JourneysWithoutArm64(mutatedUi, mutatedBuild));
    }

    // A journey can be named in the comment before it lands in ui-journeys.yml, so that its landing keeps the test green.
    [Fact]
    public void AJourneyThatIsNamedBeforeItLandsHasItsPlaceWhenItLands()
    {
        var landed = Regex.Replace(
            WorkflowText.Load("ui-journeys.yml"), @"(\$all = @\(\n\s*)", "$1'-BrandNew -Language fr-FR', ");
        var build = ReadBuildWorkflow();
        var named = build.Replace(
            "is named here as left out.\n",
            "is named here as left out.\n        # Left out for the same reason, with guesses for the seconds: -BrandNew -Language fr-FR (about 10 s).\n",
            StringComparison.Ordinal);

        Assert.NotEqual(build, named);
        Assert.Equal("-BrandNew -Language fr-FR", Assert.Single(JourneysWithoutArm64(landed, build)));
        Assert.Empty(JourneysWithoutArm64(landed, named));
    }

    [Fact]
    public void OrdinaryBuildRunsUiSmokePayloadGateAfterIsolatedPublishes()
        => AssertUiSmokePayloadGateContract(ReadBuildWorkflow());

    [Theory]
    [InlineData("missing", "Expected exactly one compiled UI-smoke payload gate step in the build job; found 0.")]
    [InlineData("architecture-condition", "The build-job UI-smoke payload gate must be unconditional.")]
    [InlineData("dispatch-condition", "The build-job UI-smoke payload gate must be unconditional.")]
    [InlineData("continue-on-error", "The build-job UI-smoke payload gate must not continue on error.")]
    [InlineData("bin-output", "The build-job UI-smoke payload gate must use the isolated NativeSmoke publish.")]
    [InlineData("early", "The build-job UI-smoke payload gate must run after the isolated NativeSmoke publish.")]
    [InlineData("native-missing", "NativeSmoke must run the UI-smoke payload gate before Set-HostedDisplay.")]
    public void UiSmokePayloadGateContractRejectsWorkflowRegressions(string mutation, string expectedMessage)
    {
        var workflow = ReadBuildWorkflow();
        var buildSteps = ExtractBuildSteps(workflow);
        var buildGate = Assert.Single(
            buildSteps,
            step => step.Contains(@"tools\Test-UiSmokePayloadGate.ps1", StringComparison.Ordinal));
        var nativeSmoke = Regex.Match(workflow, @"(?m)^  native-smoke:\n[\s\S]*?(?=^  store:)").Value;
        var nativeGate = Regex.Match(
            nativeSmoke,
            @"(?m)^      - name: Prove compiled smoke boundary rejects regressions\n[\s\S]*?(?=^      - |\z)").Value;
        Assert.NotEmpty(nativeGate);
        var mutated = mutation switch
        {
            "missing" => workflow.Replace(buildGate, string.Empty, StringComparison.Ordinal),
            "architecture-condition" => workflow.Replace(
                "      - name: Prove compiled smoke boundary rejects regressions\n        run:",
                "      - name: Prove compiled smoke boundary rejects regressions\n        if: matrix.architecture == 'x64'\n        run:",
                StringComparison.Ordinal),
            "dispatch-condition" => workflow.Replace(
                "      - name: Prove compiled smoke boundary rejects regressions\n        run:",
                "      - name: Prove compiled smoke boundary rejects regressions\n        if: github.event_name == 'workflow_dispatch'\n        run:",
                StringComparison.Ordinal),
            "continue-on-error" => workflow.Replace(
                "      - name: Prove compiled smoke boundary rejects regressions\n        run:",
                "      - name: Prove compiled smoke boundary rejects regressions\n        continue-on-error: true\n        run:",
                StringComparison.Ordinal),
            "bin-output" => workflow.Replace(
                buildGate,
                buildGate.Replace(
                    @"-SmokeAssembly artifacts\ci\${{ matrix.architecture }}-native-smoke\PodWin.dll",
                    @"-SmokeAssembly artifacts\ci\bin\NativeSmoke\PodWin.dll",
                    StringComparison.Ordinal),
                StringComparison.Ordinal),
            "early" => workflow.Replace(buildGate, string.Empty, StringComparison.Ordinal)
                .Replace(
                    "      - name: Build native app with warnings as errors\n",
                    buildGate + "      - name: Build native app with warnings as errors\n",
                    StringComparison.Ordinal),
            "native-missing" => workflow.Replace(nativeGate, string.Empty, StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertUiSmokePayloadGateContract(mutated));
        Assert.Contains(expectedMessage, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-Maximize")]
    [InlineData("-AltF4Close")]
    [InlineData("-RetainedReusableCancelRaceClose")]
    [InlineData("-RetainedReusableClose")]
    [InlineData("-RetainedStorage")]
    [InlineData("-UpdateRestart")]
    [InlineData("-UpdateRestartFailure")]
    [InlineData("-AgentSandboxKill")]
    [InlineData("-AgentOperationConsent")]
    [InlineData("-OwnedSession")]
    [InlineData("-OwnedStartFailure")]
    [InlineData("-ImagePull")]
    [InlineData("-Volumes")]
    public void NativeSmokeJourneyContractRejectsMissingCommandOrFailureCheck(string scenario)
    {
        var workflow = ReadBuildWorkflow();
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertCoreEvidenceContract(workflow.Replace(
                $"            '{scenario}'\n", string.Empty, StringComparison.Ordinal)));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertCoreEvidenceContract(workflow.Replace(
                "throw \"NativeSmoke scenarios failed: $($failures -join ', ').\"",
                "Write-Output 'missing native smoke failure check'", StringComparison.Ordinal)));
    }

    [Fact]
    public void NativeAppRidRestoreIsLastProjectRestore()
        => AssertNativeAppRidRestoreIsLastProjectRestore(ReadBuildWorkflow());

    [Theory]
    [InlineData("early")]
    [InlineData("duplicate")]
    [InlineData("condition")]
    [InlineData("pin")]
    [InlineData("path")]
    [InlineData("retention")]
    [InlineData("missing")]
    [InlineData("relaxed")]
    [InlineData("status")]
    public void CoreEvidenceContractRejectsWorkflowRegressions(string mutation)
    {
        var workflow = ReadBuildWorkflow();
        var upload = Regex.Match(workflow, @"(?m)^      - name: Upload Core test results\n[\s\S]*?(?=^  native-smoke:)").Value;
        Assert.NotEmpty(upload);
        var mutated = mutation switch
        {
            "early" => workflow.Replace(upload, "").Replace("      - name: Build native app with warnings as errors", upload + "      - name: Build native app with warnings as errors"),
            "duplicate" => workflow.Replace(upload, upload + upload),
            "condition" => workflow.Replace("if: always()", "if: matrix.architecture == 'x64'"),
            "pin" => workflow.Replace("actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02", "actions/upload-artifact@v4"),
            "path" => workflow.Replace(
                @"path: artifacts\test-results\${{ matrix.architecture }}\*.trx",
                @"path: artifacts\*.trx"),
            "retention" => workflow.Replace("retention-days: 14", "retention-days: 1"),
            "missing" => workflow.Replace("if-no-files-found: error", "if-no-files-found: ignore"),
            "relaxed" => workflow.Replace("      - name: Build native app with warnings as errors\n", "      - name: Build native app with warnings as errors\n        continue-on-error: true\n"),
            "status" => workflow.Replace("      - name: Build native app with warnings as errors\n", "      - name: Build native app with warnings as errors\n        if: always()\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCoreEvidenceContract(mutated));
    }

    [Theory]
    [InlineData("old-order")]
    [InlineData("ridless-project-after")]
    [InlineData("ridless-project-after-literal")]
    [InlineData("ridless-project-after-folded")]
    [InlineData("list-run-step")]
    [InlineData("mid-line-semicolon")]
    [InlineData("one-line-if")]
    [InlineData("one-line-foreach")]
    [InlineData("dotnet-exe")]
    [InlineData("call-operator")]
    [InlineData("path-qualified-dotnet-exe")]
    [InlineData("start-process")]
    [InlineData("msbuild-restore")]
    public void NativeAppRidRestoreContractRejectsWorkflowRegressions(string mutation)
    {
        var workflow = ReadBuildWorkflow();
        var steps = ExtractBuildSteps(workflow);
        var testRestore = Assert.Single(steps,
            step => step.StartsWith("      - name: Restore Core and presentation tests\n", StringComparison.Ordinal));
        var appRestore = Assert.Single(steps,
            step => step.StartsWith("      - name: Restore native app\n", StringComparison.Ordinal));
        var noticeCheck = Assert.Single(steps,
            step => step.StartsWith("      - name: Verify third-party notices are current\n", StringComparison.Ordinal));
        const string otherProjectRestore = @"dotnet restore src\PodWin.Core\PodWin.Core.csproj";
        var mutated = mutation switch
        {
            "old-order" => workflow.Replace(testRestore, "").Replace(noticeCheck, noticeCheck + testRestore),
            "ridless-project-after" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + $"        run: {otherProjectRestore}\n"),
            "ridless-project-after-literal" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: |\n"
                    + "          Write-Output 'before restore'\n"
                    + $"          {otherProjectRestore}\n"
                    + "          Write-Output 'after restore'\n"),
            "ridless-project-after-folded" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: >\n"
                    + $"          {otherProjectRestore}\n"),
            "list-run-step" => workflow.Replace(
                appRestore,
                appRestore + $"      - run: {otherProjectRestore}\n"),
            "mid-line-semicolon" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + $"        run: Write-Output 'before restore'; {otherProjectRestore}\n"),
            "one-line-if" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + $"        run: if ($env:CI) {{ {otherProjectRestore} }}\n"),
            "one-line-foreach" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore remaining projects\n"
                    + "        run: foreach ($project in @('PodWin.Core')) { dotnet restore $project }\n"),
            "dotnet-exe" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: dotnet.exe restore src\\PodWin.Core\\PodWin.Core.csproj\n"),
            "call-operator" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: |\n"
                    + "          & 'dotnet' restore src\\PodWin.Core\\PodWin.Core.csproj\n"),
            "path-qualified-dotnet-exe" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: |\n"
                    + "          & 'C:\\SDK\\dotnet.exe' restore src\\PodWin.Core\\PodWin.Core.csproj\n"),
            "start-process" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: Start-Process dotnet -ArgumentList 'restore', 'src\\PodWin.Core\\PodWin.Core.csproj' -Wait\n"),
            "msbuild-restore" => workflow.Replace(
                appRestore,
                appRestore + "      - name: Restore another project\n"
                    + "        run: dotnet msbuild src\\PodWin.Core\\PodWin.Core.csproj -t:Restore\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        var expectedStep = mutation switch
        {
            "old-order" => "Restore Core and presentation tests",
            "list-run-step" => "<unnamed>",
            "one-line-foreach" => "Restore remaining projects",
            _ => "Restore another project"
        };
        var expectedCommand = mutation switch
        {
            "old-order" => @"dotnet restore tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj",
            "one-line-foreach" => "dotnet restore $project",
            "dotnet-exe" => @"dotnet.exe restore src\PodWin.Core\PodWin.Core.csproj",
            "call-operator" => @"'dotnet' restore src\PodWin.Core\PodWin.Core.csproj",
            "path-qualified-dotnet-exe" => @"'C:\SDK\dotnet.exe' restore src\PodWin.Core\PodWin.Core.csproj",
            "start-process" =>
                @"Start-Process dotnet -ArgumentList 'restore', 'src\PodWin.Core\PodWin.Core.csproj' -Wait",
            "msbuild-restore" => @"dotnet msbuild src\PodWin.Core\PodWin.Core.csproj -t:Restore",
            _ => otherProjectRestore
        };
        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertNativeAppRidRestoreIsLastProjectRestore(mutated));
        Assert.Contains(nativeRestoreOrderFailure, failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedStep, failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedCommand, failure.Message, StringComparison.Ordinal);
    }

    private static string ReadBuildWorkflow()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", "build-and-test.yml")).Replace("\r\n", "\n");

    private static string[] ExtractBuildSteps(string workflow)
    {
        var build = Regex.Match(workflow, @"(?m)^  build:\n[\s\S]*?(?=^  native-smoke:)").Value;
        Assert.NotEmpty(build);
        return Regex.Matches(build, @"(?m)^      - [\s\S]*?(?=^      - |\z)")
            .Select(match => match.Value).ToArray();
    }

    private const string nativeRestoreOrderFailure =
        "The last explicit dotnet restore in the build job must restore the native app with the matrix RID.";

    private static void AssertNativeAppRidRestoreIsLastProjectRestore(string workflow)
    {
        var projectRestores = ExtractBuildSteps(workflow)
            .SelectMany(step => ExtractRunLines(step)
                .SelectMany(ExtractRestoreCommands)
                .Select(command => (Step: step, Command: command)))
            .ToArray();
        if (projectRestores.Length == 0)
        {
            Assert.Fail($"{nativeRestoreOrderFailure}\nLast restore step: <none>\nLast restore command: <none>");
        }

        var lastRestore = projectRestores[^1];
        if (!lastRestore.Step.StartsWith("      - name: Restore native app\n", StringComparison.Ordinal)
            || lastRestore.Command != "dotnet restore src\\PodWin.App\\PodWin.App.csproj -r win-${{ matrix.architecture }}")
        {
            var stepName = Regex.Match(lastRestore.Step, @"(?m)^      - name: (.*)$").Groups[1].Value;
            if (stepName.Length == 0)
                stepName = "<unnamed>";
            Assert.Fail(
                $"{nativeRestoreOrderFailure}\n"
                + $"Last restore step: {stepName}\n"
                + $"Last restore command: {lastRestore.Command}");
        }
    }

    private static string[] ExtractRunLines(string step)
    {
        var lines = step.Replace("\r\n", "\n").Split('\n');
        var runIndex = Array.FindIndex(
            lines,
            line => Regex.IsMatch(line, @"^ {6}(?:- )?run:|^ {8}run:"));
        if (runIndex < 0)
            return [];
        var runLine = lines[runIndex];
        var run = Regex.Match(runLine, @"^(?: {6}- | {8})run:\s*(?<value>.*)$");
        Assert.True(run.Success, $"Could not parse workflow run line: {runLine}");
        var scalar = run.Groups["value"].Value.Trim();
        var contentIndentation = runLine.IndexOf("run:", StringComparison.Ordinal) + 2;
        IEnumerable<string> runLines;
        if (scalar.StartsWith('|') || scalar.StartsWith('>'))
        {
            runLines = lines.Skip(runIndex + 1)
                .TakeWhile(line =>
                    line.Length == 0 ||
                    line.All(char.IsWhiteSpace) ||
                    line.Length - line.TrimStart(' ').Length >= contentIndentation)
                .Select(line => line.Trim());
            if (scalar.StartsWith('>'))
                runLines = [string.Join(" ", runLines.Where(line => line.Length > 0))];
        }
        else
        {
            if (scalar.Length >= 2
                && ((scalar[0] == '\'' && scalar[^1] == '\'')
                    || (scalar[0] == '"' && scalar[^1] == '"')))
                scalar = scalar[1..^1];
            runLines = [scalar];
        }

        var commands = new List<string>();
        var command = "";
        foreach (var line in runLines)
        {
            var part = line.Trim();
            var continued = part.EndsWith('`') || part.EndsWith('\\');
            if (continued)
                part = part[..^1].TrimEnd();
            command += (command.Length == 0 ? "" : " ") + part;
            if (continued)
                continue;
            if (command.Length > 0)
                commands.Add(command);
            command = "";
        }
        if (command.Length > 0)
            commands.Add(command);
        return commands.Select(NormalizeCommand).Where(item => item.Length > 0).ToArray();
    }

    private static string[] ExtractRestoreCommands(string command)
    {
        const string executable =
            """(?:'(?:[^'\r\n]*[\\/])?dotnet(?:\.exe)?'|"(?:[^"\r\n]*[\\/])?dotnet(?:\.exe)?"|(?:(?:[A-Za-z]:)?[^\s;|&'"{}]*[\\/])?dotnet(?:\.exe)?)""";
        const string tail = @"(?:(?:\$\{\{[^}]*\}\})|[^\r\n;}])*";
        var pattern =
            @"(?<![\w.-])(?:Start-Process\b(?=" + tail + @"\brestore\b)" + tail + executable + tail +
            @"|(?:&[ \t]+)?" + executable + @"[ \t]+(?:restore\b" + tail +
            @"|msbuild\b(?=" + tail + @"(?:-t:|/t:|--target:|/target:)Restore\b)" + tail + @"))";
        return Regex.Matches(
                command,
                pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(match => NormalizeCommand(match.Value)).ToArray();
    }

    private static void AssertNativeSmokeDiagnosticsContract(string workflow)
    {
        var smoke = NativeSmokeJob(workflow);
        var steps = ExtractSteps(smoke);
        var upload = Assert.Single(steps, step =>
            step.StartsWith("      - name: Upload NativeSmoke diagnostics\n", StringComparison.Ordinal));
        Assert.Equal(steps[^1], upload);
        Assert.Equal(
            """
                  - name: Upload NativeSmoke diagnostics
                    if: always()
                    continue-on-error: ${{ github.event.repository.private }}
                    uses: actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02 # v4
                    with:
                      name: native-smoke-diagnostics-${{ matrix.architecture }}
                      path: |
                        artifacts\ci\native-smoke-failures
                        artifacts\ci\native-smoke-evidence
                      if-no-files-found: ignore
                      retention-days: 14
            """.Replace("\r\n", "\n").TrimEnd(), upload.TrimEnd());
        Assert.Contains(
            "New-Item -ItemType Directory -Path 'artifacts\\ci\\native-smoke-failures' -Force | Out-Null",
            smoke, StringComparison.Ordinal);
        Assert.Contains(
            "\"artifacts\\ci\\native-smoke-failures\\${{ matrix.architecture }}-$($scenario.TrimStart('-')).json\"",
            smoke, StringComparison.Ordinal);
        Assert.Contains(
            "\"artifacts\\ci\\native-smoke-failures\\${{ matrix.architecture }}-$recordName.json\"",
            smoke, StringComparison.Ordinal);
        Assert.Equal(
            2,
            Regex.Count(smoke, @"-FailureRecordPath", RegexOptions.CultureInvariant));
    }

    private static void AssertNativeSmokeRunToCompletionContract(string workflow)
    {
        var smoke = NativeSmokeJob(workflow);
        Assert.Contains("$scenarioResults = @()", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("if ($LASTEXITCODE -ne 0) { throw \"$scenario failed", smoke,
            StringComparison.Ordinal);
        Assert.Equal(
            2,
            Regex.Count(smoke, @"\$scenarioResults \+= \[pscustomobject\]@\{",
                RegexOptions.CultureInvariant));
        Assert.Matches(
            @"(?m)^\s*& powershell\.exe @arguments\r?\n\s*\$scenarioResults \+= \[pscustomobject\]@\{\r?\n\s*Scenario = \$scenario\r?\n\s*ExitCode = \$LASTEXITCODE\r?\n\s*\}",
            smoke);
        Assert.Contains("foreach ($result in $scenarioResults)", smoke, StringComparison.Ordinal);
        Assert.Contains(
            "Write-Output \"NativeSmokeSummary; Scenario=$($result.Scenario); Result=$status; ExitCode=$($result.ExitCode)\"",
            smoke, StringComparison.Ordinal);
        Assert.Contains(
            "$failedScenarios = @($scenarioResults | Where-Object { $_.ExitCode -ne 0 })",
            smoke, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"NativeSmoke scenarios failed: $($failures -join ', ').\"",
            smoke, StringComparison.Ordinal);
        Assert.True(
            smoke.IndexOf("Receive-Job -Job $intruderWatcher", StringComparison.Ordinal) >
            smoke.IndexOf("throw \"NativeSmoke scenarios failed:", StringComparison.Ordinal),
            "The aggregate failure must remain inside the intruder-watcher cleanup scope.");
    }

    private static string NativeSmokeJob(string workflow) =>
        Regex.Match(workflow, @"(?m)^  native-smoke:\n[\s\S]*?(?=^  store:)").Value;

    private static string[] ExtractSteps(string job) =>
        Regex.Matches(job, @"(?m)^      - [\s\S]*?(?=^      - |\z)")
            .Select(match => match.Value).ToArray();

    private static void AssertNativeSmokeWorkflowPinsCombinedScenariosAndEvidenceBudget(string workflow)
    {
        var smoke = NativeSmokeJob(workflow);
        var combinedStep = Assert.Single(
            ExtractSteps(smoke),
            step => step.Contains("- name: Smoke native combined NativeSmoke scenarios\n", StringComparison.Ordinal));

        var headerEnd = combinedStep.IndexOf("        run:", StringComparison.Ordinal);
        Assert.True(headerEnd >= 0);
        var header = combinedStep[..headerEnd];
        Assert.Contains("        if: ${{ !cancelled() }}", header, StringComparison.Ordinal);
        Assert.DoesNotContain("continue-on-error:", header, StringComparison.Ordinal);
        Assert.Contains("timeout-minutes: 40", header, StringComparison.Ordinal);
        Assert.Contains("hosted x64 10m38s", combinedStep, StringComparison.Ordinal);
        Assert.Contains("hosted ARM64 12m10s", combinedStep, StringComparison.Ordinal);

        var exactEntries = new[]
        {
            "[pscustomobject]@{ Name = 'default'; Arguments = @() }",
            "[pscustomobject]@{ Name = 'MinimumSize'; Arguments = @('-MinimumSize') }",
            "[pscustomobject]@{ Name = 'LargeInventory-MinimumSize'; Arguments = @('-LargeInventory', '-MinimumSize', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
            "[pscustomobject]@{ Name = 'Volumes-RightToLeft'; Arguments = @('-Volumes', '-RightToLeft') }",
            "[pscustomobject]@{ Name = 'ContainerActions-PseudoLocale'; Arguments = @('-ContainerActions', '-PseudoLocale') }",
            "[pscustomobject]@{ Name = 'EmptyPicker'; Arguments = @('-EmptyPicker') }",
            "[pscustomobject]@{ Name = 'EmptyPicker-Language-de-DE'; Arguments = @('-EmptyPicker', '-Language', 'de-DE') }",
            "[pscustomobject]@{ Name = 'ContainerActions'; Arguments = @('-ContainerActions', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
            "[pscustomobject]@{ Name = 'ImageRemove'; Arguments = @('-ImageRemove', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
            "[pscustomobject]@{ Name = 'ImagePrune'; Arguments = @('-ImagePrune', '-EvidenceDirectory', 'artifacts\\ci\\native-smoke-evidence') }",
            "[pscustomobject]@{ Name = 'HumanTrialFull'; Arguments = @('-HumanTrialFull') }",
            "[pscustomobject]@{ Name = 'HumanTrialDecline'; Arguments = @('-HumanTrialDecline') }",
            "[pscustomobject]@{ Name = 'HumanTrialBusy'; Arguments = @('-HumanTrialBusy') }",
            "[pscustomobject]@{ Name = 'HumanTrialTimeout'; Arguments = @('-HumanTrialTimeout') }",
            "[pscustomobject]@{ Name = 'HumanTrialStop'; Arguments = @('-HumanTrialStop') }",
            "[pscustomobject]@{ Name = 'HumanTrialListenerOff'; Arguments = @('-HumanTrialListenerOff') }",
            "[pscustomobject]@{ Name = 'HumanTrialProbes'; Arguments = @('-HumanTrialProbes') }",
            "[pscustomobject]@{ Name = 'MissingGuide'; Arguments = @('-MissingGuide') }",
            "[pscustomobject]@{ Name = 'ConsentPreview'; Arguments = @('-ConsentPreview') }",
            "[pscustomobject]@{ Name = 'EmptyPicker-OwnedSession'; Arguments = @('-EmptyPicker', '-OwnedSession') }",
            "[pscustomobject]@{ Name = 'SessionSwitch'; Arguments = @('-SessionSwitch') }",
            "[pscustomobject]@{ Name = 'LateTermination'; Arguments = @('-LateTermination') }",
            "[pscustomobject]@{ Name = 'LongSessionName'; Arguments = @('-LongSessionName') }",
            "[pscustomobject]@{ Name = 'CommandPalette-RightToLeft'; Arguments = @('-CommandPalette', '-RightToLeft') }",
            "[pscustomobject]@{ Name = 'AccessKeyTips'; Arguments = @('-AccessKeyTips') }",
            "[pscustomobject]@{ Name = 'ImagePicker'; Arguments = @('-ImagePicker') }",
            "[pscustomobject]@{ Name = 'PseudoLocale'; Arguments = @('-PseudoLocale') }",
            "[pscustomobject]@{ Name = 'PullAndRun'; Arguments = @('-PullAndRun') }",
            "[pscustomobject]@{ Name = 'ContainerShell'; Arguments = @('-ContainerShell') }",
            "[pscustomobject]@{ Name = 'ContainerStart'; Arguments = @('-ContainerStart') }",
            "[pscustomobject]@{ Name = 'Events'; Arguments = @('-Events') }",
            "[pscustomobject]@{ Name = 'AgentSandboxes'; Arguments = @('-AgentSandboxes') }",
            "[pscustomobject]@{ Name = 'AgentSandboxMcpEnable'; Arguments = @('-AgentSandboxMcpEnable') }",
            "[pscustomobject]@{ Name = 'ContainerCopy'; Arguments = @('-ContainerCopy') }",
            "[pscustomobject]@{ Name = 'StorageInsights'; Arguments = @('-StorageInsights') }",
            "[pscustomobject]@{ Name = 'ImageTag'; Arguments = @('-ImageTag') }"
        };
        var table = Regex.Match(
            combinedStep,
            @"(?ms)\$combinedScenarios = @\(\r?\n(?<body>.*?)^\s*\)\r?$");
        Assert.True(table.Success, "The combined scenario table must be bounded.");
        var actualEntries = Regex.Matches(
                table.Groups["body"].Value,
                @"(?m)^\s*(?<entry>\[pscustomobject\]@\{.*\})\s*$")
            .Select(match => match.Groups["entry"].Value.Trim())
            .ToArray();
        Assert.Equal(exactEntries, actualEntries);

        var loopStart = combinedStep.IndexOf("foreach ($scenario in $combinedScenarios)", StringComparison.Ordinal);
        var summaryStart = combinedStep.IndexOf("foreach ($result in $scenarioResults)", loopStart, StringComparison.Ordinal);
        Assert.True(loopStart >= 0 && summaryStart > loopStart);
        var loop = combinedStep[loopStart..summaryStart];
        var sweep = loop.IndexOf("& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once", StringComparison.Ordinal);
        var launch = loop.IndexOf("& powershell.exe @arguments", StringComparison.Ordinal);
        var append = loop.IndexOf("$scenarioResults += [pscustomobject]@{", StringComparison.Ordinal);
        Assert.True(sweep >= 0 && launch > sweep && append > launch,
            "The combined loop must sweep intruders, launch, then append each scenario result.");

        Assert.Contains(
            "$recordName = @(($scenario.Name -split '\\s+') | ForEach-Object { $_.Trim().TrimStart('-') } | Where-Object { $_ }) -join '-'",
            combinedStep,
            StringComparison.Ordinal);
        Assert.Contains("if ($failedScenarios.Count -gt 0)", combinedStep, StringComparison.Ordinal);
        Assert.Contains("throw \"NativeSmoke scenarios failed:", combinedStep, StringComparison.Ordinal);
        Assert.DoesNotContain("LargeInventoryMinimumSizeFailureRecord", combinedStep, StringComparison.Ordinal);
    }

    // The journeys of ui-journeys.yml that the manual ARM64 smoke runs in neither step and does not name as left out.
    private static string[] JourneysWithoutArm64(string uiJourneys, string buildWorkflow)
    {
        var list = Regex.Match(uiJourneys, @"(?s)\$all = @\(\n(?<body>.*?)\n\s*\)\n");
        Assert.True(list.Success, "ui-journeys.yml must keep its $all list of journeys.");
        var all = Regex.Matches(list.Groups["body"].Value, "'(?<journey>[^']+)'")
            .Select(match => Regex.Replace(match.Groups["journey"].Value.Trim(), @"\s+", " ")).ToArray();

        var smoke = NativeSmokeJob(buildWorkflow);
        var firstStep = Regex.Match(smoke, @"(?ms)^\s*\$scenarios = @\(\n(?<body>.*?)^\s*\)").Groups["body"].Value;
        var first = Regex.Matches(firstStep, @"(?m)^\s*'(?<journey>-[A-Za-z0-9]+)'\s*$")
            .Select(match => match.Groups["journey"].Value).ToArray();

        var secondStep = Assert.Single(
            ExtractSteps(smoke),
            step => step.Contains("- name: Smoke native combined NativeSmoke scenarios\n", StringComparison.Ordinal));
        var runStart = secondStep.IndexOf("        run:", StringComparison.Ordinal);
        Assert.True(runStart >= 0);
        var table = Regex.Match(
            secondStep[runStart..], @"(?ms)\$combinedScenarios = @\(\n(?<body>.*?)^\s*\)$").Groups["body"].Value;
        var second = Regex.Matches(table, @"\[pscustomobject\]@\{ Name = '[^']+'; Arguments = @\((?<arguments>[^)]*)\) \}")
            .Select(match => SecondStepJourney(match.Groups["arguments"].Value)).ToArray();

        var comment = Regex.Replace(secondStep[..runStart], @"\n\s*# ?", " ");
        var leftOut = Regex.Matches(comment, @"Left out (?:because they don't fit|for the same reason[^:]*): (?<list>.+?\))\.")
            .SelectMany(sentence => Regex.Matches(
                sentence.Groups["list"].Value,
                @"(?<journey>-[A-Za-z]+(?: (?:-[A-Za-z]+|[a-z]{2}-[A-Z]{2}))*) \((?:about )?\d[\d,]* s\)"))
            .Select(match => match.Groups["journey"].Value).ToArray();

        Assert.True(
            all.Length > 0 && first.Length > 0 && second.Length > 0 && leftOut.Length > 0,
            "The journeys of ui-journeys.yml, of both smoke steps and of the left-out sentence must all be readable.");
        return all.Where(journey => !first.Contains(journey) && !second.Contains(journey) && !leftOut.Contains(journey))
            .ToArray();
    }

    // The switches of one entry of the second step, without the evidence folder: the same text as in ui-journeys.yml.
    private static string SecondStepJourney(string arguments)
    {
        var parts = Regex.Matches(arguments, "'(?<argument>[^']*)'").Select(match => match.Groups["argument"].Value).ToList();
        var evidence = parts.IndexOf("-EvidenceDirectory");
        if (evidence >= 0)
            parts.RemoveRange(evidence, Math.Min(2, parts.Count - evidence));
        return parts.Count == 0 ? "default" : string.Join(' ', parts);
    }

    [Fact]
    public void NativeSmokeCombinedStepRunsAndStopsTheIntruderWatcher()
    {
        var workflow = WorkflowText.Load("build-and-test.yml");
        AssertCombinedStepWatcher(workflow);
        var combined = CombinedStep(workflow);
        var mutated = workflow.Replace(
            combined,
            combined.Replace("Start-Job -ScriptBlock", "Write-Output 'watcher removed'", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.NotEqual(workflow, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCombinedStepWatcher(mutated));
        var noFinally = workflow.Replace(
            combined,
            combined.Replace("Stop-Job -Job $intruderWatcher", "Write-Output 'no stop'", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCombinedStepWatcher(noFinally));
    }

    private const string perScenarioStepName = "Smoke native navigation themes consent prerequisites and failure";
    private const string combinedStepName = "Smoke native combined NativeSmoke scenarios";
    private const string podWinWslLine = "Process=wsl; Pid=11; PodWinLaunchedWsl=True; Chain=PodWin.exe:12";
    private const string untraceableWslLine = "ChainFailed; Process=wsl; Pid=11; Reason=RuntimeException";
    private const string exitCheck = "if ($LASTEXITCODE -ne 0) { $intruderFailure = $true }";

    [Theory]
    [InlineData(perScenarioStepName)]
    [InlineData(combinedStepName)]
    public void NativeSmokeStepsPinTheIntruderFailureChecks(string stepName)
    {
        var step = Assert.Single(
            WorkflowText.Steps(WorkflowText.Load("build-and-test.yml")),
            candidate => candidate.Contains("- name: " + stepName, StringComparison.Ordinal));
        var onceCalls = Regex.Count(step, Regex.Escape("& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once"));
        Assert.True(onceCalls >= 1);
        Assert.Equal(onceCalls, Regex.Count(
            step,
            Regex.Escape("-Once\n") + "[ ]*" + Regex.Escape(exitCheck)));
        var finallyBlock = step[step.LastIndexOf("finally {", StringComparison.Ordinal)..];
        Assert.Contains("Receive-Job -Job $intruderWatcher", finallyBlock, StringComparison.Ordinal);
        Assert.Contains("PodWinLaunchedWsl=True|ChainFailed; Process=wsl", finallyBlock, StringComparison.Ordinal);
        Assert.Contains("throw $message", finallyBlock, StringComparison.Ordinal);
        Assert.True(
            finallyBlock.IndexOf("-Once", StringComparison.Ordinal) <
            finallyBlock.IndexOf("Stop-Job", StringComparison.Ordinal));
        Assert.Contains("$intruderWatcher.State -notin", finallyBlock, StringComparison.Ordinal);
        Assert.True(
            finallyBlock.IndexOf("Stop-Job", StringComparison.Ordinal) <
            finallyBlock.IndexOf("Receive-Job", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(perScenarioStepName, "once", podWinWslLine, 0, true)]
    [InlineData(perScenarioStepName, "watch", podWinWslLine, 0, true)]
    [InlineData(perScenarioStepName, "watch", untraceableWslLine, 0, true)]
    [InlineData(perScenarioStepName, "watch", podWinWslLine, 1, true)]
    [InlineData(perScenarioStepName, "watch", "Process=WindowsTerminal; Pid=5; MainWindow=Present", 0, false)]
    [InlineData(perScenarioStepName, "final", podWinWslLine, 0, true)]
    [InlineData(combinedStepName, "final", podWinWslLine, 0, true)]
    [InlineData(perScenarioStepName, "dead", podWinWslLine, 0, true)]
    [InlineData(combinedStepName, "dead", podWinWslLine, 0, true)]
    [InlineData(combinedStepName, "once", podWinWslLine, 0, true)]
    [InlineData(combinedStepName, "watch", podWinWslLine, 0, true)]
    [InlineData(combinedStepName, "watch", untraceableWslLine, 0, true)]
    [InlineData(combinedStepName, "watch", podWinWslLine, 1, true)]
    [InlineData(combinedStepName, "watch", "ChainFailed; Process=WindowsTerminal; Pid=5; Reason=RuntimeException", 0, false)]
    public async Task NativeSmokeStepFailsWhenTheSweepReportsAPodWinOrUntraceableWsl(
        string stepName, string mode, string line, int startupExit, bool expectFailure)
    {
        var lastStartup = 0;
        if (mode == "final")
        {
            lastStartup = await RunStepAsync(stepName, "none", line, 0, false, 0);
        }

        await RunStepAsync(stepName, mode, line, startupExit, expectFailure, lastStartup);
    }

    private static async Task<int> RunStepAsync(
        string stepName, string mode, string line, int startupExit, bool expectFailure, int lastStartup,
        List<string>? records = null)
    {
        var step = Assert.Single(
            WorkflowText.Steps(WorkflowText.Load("build-and-test.yml")),
            candidate => candidate.Contains("- name: " + stepName, StringComparison.Ordinal));
        var run = step[(step.IndexOf("run: |\n", StringComparison.Ordinal) + "run: |\n".Length)..];
        var body = string.Join(
            "\n",
            run.Split('\n').Select(text => text.StartsWith("          ", StringComparison.Ordinal) ? text[10..] : text.TrimStart()))
            .Replace("${{ matrix.architecture }}", "arm64", StringComparison.Ordinal);
        var dir = Path.Combine(Path.GetTempPath(), "podwin-step-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "tools"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "step.ps1"), "$ErrorActionPreference = 'Stop'\n" + body);
            File.WriteAllText(
                Path.Combine(dir, "tools", "Stop-HostedForegroundIntruders.ps1"),
                """
                param([switch] $Once, [int] $WatchSeconds)
                if ($Once) {
                    if ($env:STUB_MODE -eq 'final' -and (Test-Path $env:STUB_COUNTER) -and @(Get-Content $env:STUB_COUNTER).Count -eq [int] $env:STUB_LAST) { Write-Output "HostedForegroundIntruder; $env:STUB_LINE"; exit 1 }
                    if ($env:STUB_MODE -eq 'once') { Write-Output "HostedForegroundIntruder; $env:STUB_LINE"; exit 1 }
                    exit 0
                }
                # The watcher emits and then lingers until Stop-Job, as the real one does mid-scenario.
                if ($env:STUB_MODE -eq 'watch') {
                    Write-Output "HostedForegroundIntruder; $env:STUB_LINE"
                    Set-Content -Path $env:STUB_MARKER -Value 'emitted'
                }
                if ($env:STUB_MODE -eq 'dead') { throw 'watcher crashed' }
                Start-Sleep -Seconds 120
                exit 1
                """);
            File.WriteAllText(
                Path.Combine(dir, "tools", "Test-Start" + "up.ps1"),
                """
                if ($env:STUB_MODE -eq 'watch') {
                    for ($i = 0; $i -lt 300 -and -not (Test-Path $env:STUB_MARKER); $i++) { Start-Sleep -Milliseconds 100 }
                }
                Add-Content -Path $env:STUB_COUNTER -Value ('run ' + ($args -join ' '))
                exit ([int] $env:STUB_STARTUP_EXIT)
                """);
            var start = new ProcessStartInfo(step.Contains("shell: powershell", StringComparison.Ordinal) ? "powershell.exe" : "pwsh.exe")
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", ". '.\\step.ps1'" })
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment["STUB_MODE"] = mode;
            start.Environment["STUB_LINE"] = line;
            start.Environment["STUB_MARKER"] = Path.Combine(dir, "marker.txt");
            start.Environment["STUB_COUNTER"] = Path.Combine(dir, "counter.txt");
            start.Environment["STUB_LAST"] = lastStartup.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.Environment["STUB_STARTUP_EXIT"] = startupExit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("powershell did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            // The step starts one fake for each scenario of its list, which takes minutes on a busy ARM64 runner.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }

            var output = await stdout + await stderr;
            var summaries = Regex.Count(output, "NativeSmokeSummary; Scenario=");
            Assert.True(summaries > 0, output);
            Assert.Equal(expectFailure || startupExit != 0, process.ExitCode != 0);
            Assert.Equal(
                expectFailure,
                Regex.Replace(Regex.Replace(output, @"\u001b\[[0-9;]*m", string.Empty), @"[\s|\u2502]+", " ").Contains("Hosted foreground sweep failed:", StringComparison.Ordinal));
            if (startupExit != 0 && expectFailure)
            {
                var flat = Regex.Replace(Regex.Replace(output, @"\u001b\[[0-9;]*m", string.Empty), @"[\s|\u2502]+", " ");
                Assert.True(flat.Contains("Earlier failure: NativeSmoke scenarios failed", StringComparison.Ordinal), flat);
            }

            var counter = Path.Combine(dir, "counter.txt");
            var recorded = File.Exists(counter) ? File.ReadAllLines(counter) : [];
            records?.AddRange(recorded);
            return recorded.Length;
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CombinedStep(string workflow) =>
        Assert.Single(
            WorkflowText.Steps(workflow),
            step => step.Contains("- name: Smoke native combined NativeSmoke scenarios", StringComparison.Ordinal));

    private static void AssertCombinedStepWatcher(string workflow)
    {
        var step = CombinedStep(workflow);
        var start = step.IndexOf("$intruderWatcher = Start-Job -ScriptBlock", StringComparison.Ordinal);
        var firstSweep = step.IndexOf("& .\\tools\\Stop-HostedForegroundIntruders.ps1 -Once", StringComparison.Ordinal);
        var loop = step.IndexOf("foreach ($scenario in $combinedScenarios)", StringComparison.Ordinal);
        var finallyIndex = step.IndexOf("finally {", StringComparison.Ordinal);
        Assert.True(start >= 0 && start < firstSweep && firstSweep < loop && loop < finallyIndex,
            "The combined step must start the intruder watcher before its sweeps and scenarios, and clean up in finally.");
        Assert.Contains("& $ScriptPath -WatchSeconds 2400", step, StringComparison.Ordinal);
        Assert.Contains("Stop-Job -Job $intruderWatcher", step[finallyIndex..], StringComparison.Ordinal);
        Assert.Contains("Receive-Job -Job $intruderWatcher", step[finallyIndex..], StringComparison.Ordinal);
        Assert.Contains("throw \"NativeSmoke scenarios failed:", step[..finallyIndex], StringComparison.Ordinal);
    }

    private static void AssertNativeSmokeJobTimeout(string workflow)
    {
        Assert.Equal(nativeSmokeJobTimeoutMinutes, ReadNativeSmokeJobTimeout(workflow));
    }

    private static void AssertNativeSmokeStepTimeouts(string workflow)
    {
        var smoke = NativeSmokeJob(workflow);
        var jobTimeout = ReadNativeSmokeJobTimeout(workflow);
        var stepTimeouts = Regex.Matches(
                smoke,
                @"(?m)^        timeout-minutes:[ \t]*(\d+)\r?$").Select(
            match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Assert.True(stepTimeouts.Length == 4,
            "The native-smoke step timeout contract must remain observable.");
        Assert.True(stepTimeouts.Sum() + setupAllowanceMinutes <= jobTimeout,
            "The native-smoke step timeout sum plus the 17-minute setup allowance " +
            "must stay within the native-smoke job timeout.");
    }

    private static int ReadNativeSmokeJobTimeout(string workflow)
    {
        var smoke = NativeSmokeJob(workflow);
        var timeout = Regex.Matches(
                smoke[..smoke.IndexOf("    strategy:", StringComparison.Ordinal)],
                @"(?m)^    timeout-minutes:[ \t]*(\d+)\r?$")
            .Select(match => int.Parse(
                match.Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Assert.True(timeout.Length == 1,
            "The native-smoke job timeout must remain observable.");
        return timeout[0];
    }

    private static string NormalizeCommand(string command)
    {
        command = Regex.Replace(command.Trim(), @"\s+", " ");
        return command.StartsWith("& ", StringComparison.Ordinal) ? command[2..].TrimStart() : command;
    }

    private static void AssertCoreEvidenceContract(string workflow)
    {
        var build = Regex.Match(workflow, @"(?m)^  build:\n[\s\S]*?(?=^  native-smoke:)").Value;
        Assert.NotEmpty(build);
        var steps = Regex.Matches(build, @"(?m)^      - [\s\S]*?(?=^      - |\z)")
            .Select(match => match.Value).ToArray();
        Assert.All(
            steps.Where(step => !step.StartsWith("      - name: Upload Core test results\n", StringComparison.Ordinal)),
            step => Assert.DoesNotContain("continue-on-error:", step));
        var upload = Assert.Single(steps, step => step.Contains("actions/upload-artifact@"));
        Assert.Equal(steps[^1], upload);
        Assert.Equal(
            """
                  - name: Upload Core test results
                    if: always()
                    continue-on-error: ${{ github.event.repository.private }}
                    uses: actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02 # v4
                    with:
                      name: core-test-results-${{ matrix.architecture }}
                      path: artifacts\test-results\${{ matrix.architecture }}\*.trx
                      if-no-files-found: error
                      retention-days: 14
            """.Replace("\r\n", "\n").TrimEnd(), upload.TrimEnd());
        var strictNames = new[]
        {
            "Build native app with warnings as errors", "Publish isolated NativeSmoke app", "Publish native app",
            "Prove compiled smoke boundary rejects regressions", "Verify published WinUI resources",
            "Headless startup and prerequisite smoke"
        };
        var lastIndex = -1;
        foreach (var name in strictNames)
        {
            var step = Assert.Single(steps, step => step.StartsWith($"      - name: {name}\n", StringComparison.Ordinal));
            var index = Array.IndexOf(steps, step);
            Assert.True(index > lastIndex && index < steps.Length - 1, $"Strict step out of order: {name}");
            lastIndex = index;
            var conditions = Regex.Matches(step, @"(?m)^        if: (.*)$");
            Assert.Empty(conditions);
            Assert.Contains("        run: ", step);
        }
        var smoke = Regex.Match(workflow, @"(?m)^  native-smoke:\n[\s\S]*?(?=^  store:)").Value;
        Assert.NotEmpty(smoke);
        var scenarioList = Regex.Match(
            smoke,
            @"(?ms)^\s*\$scenarios = @\(\r?\n(?<body>.*?^\s*\))")
            .Groups["body"].Value;
        Assert.NotEmpty(scenarioList);
        Assert.Contains("if: github.event_name == 'workflow_dispatch'", smoke, StringComparison.Ordinal);
        var displayIndex = smoke.IndexOf(
            @"run: .\tools\Set-HostedDisplay.ps1 -Width 1920 -Height 1080",
            StringComparison.Ordinal);
        var smokeIndex = smoke.IndexOf(
            "- name: Smoke native navigation themes consent prerequisites and failure",
            StringComparison.Ordinal);
        Assert.True(displayIndex > 0 && displayIndex < smokeIndex,
            "NativeSmoke must configure and verify the required hosted display before any UIA scenario.");
        Assert.Contains("& powershell.exe @arguments", smoke, StringComparison.Ordinal);
        AssertNativeSmokeRunToCompletionContract(workflow);
        foreach (var scenario in new[]
                 {
                     "-Maximize",
                     "-AltF4Close",
                     "-RetainedReusableCancelRaceClose",
                     "-RetainedReusableClose",
                     "-RetainedStorage",
                     "-UpdateRestart",
                     "-UpdateRestartFailure",
                     "-AgentSandboxKill",
                     "-AgentOperationConsent",
                     "-OwnedSession",
                     "-OwnedStartFailure",
                     "-ImagePull",
                     "-Volumes",
                     "-CloseWithDialog",
                     "-ContainerRun",
                 })
        {
            Assert.Contains($"'{scenario}'", scenarioList, StringComparison.Ordinal);
        }
        Assert.Contains("'-PrerequisiteRetry'", scenarioList, StringComparison.Ordinal);
        Assert.Contains("'-UnknownArchitecture'", scenarioList, StringComparison.Ordinal);
        Assert.Contains(
            "$extra = if ($scenario -in @('-RetainedStorage', '-OwnedSession', '-Volumes', '-CloseWithDialog'))",
            smoke, StringComparison.Ordinal);
        // The Direct updater isn't in the Store build, so a picture of it in the Store evidence fails the step.
        Assert.Contains(
            @"$directCaptures = @(Get-ChildItem -LiteralPath 'artifacts\ci\native-smoke-evidence' -Recurse -File -Filter 'update-restart*')",
            smoke, StringComparison.Ordinal);
        Assert.Contains("if ($directCaptures.Count -gt 0) {", smoke, StringComparison.Ordinal);
        var core = Assert.Single(steps, step => step.StartsWith("      - name: Core and presentation contracts and bounded process behavior\n", StringComparison.Ordinal));
        Assert.Contains("if ($LASTEXITCODE -ne 0) { throw \"Core tests failed with exit code $LASTEXITCODE.\" }", core);
        Assert.Contains(@".\tools\Test-CoreTestResults.ps1 -Path $report", core);
    }

    private static void AssertUiSmokePayloadGateContract(string workflow)
    {
        var steps = ExtractBuildSteps(workflow);
        var gates = steps.Where(
            step => step.Contains(@"tools\Test-UiSmokePayloadGate.ps1", StringComparison.Ordinal)).ToArray();
        Assert.True(
            gates.Length == 1,
            $"Expected exactly one compiled UI-smoke payload gate step in the build job; found {gates.Length}.");
        var gate = gates[0];
        Assert.True(
            !Regex.IsMatch(gate, @"(?m)^        if:", RegexOptions.CultureInvariant),
            "The build-job UI-smoke payload gate must be unconditional.");
        Assert.True(
            !gate.Contains("continue-on-error:", StringComparison.Ordinal),
            "The build-job UI-smoke payload gate must not continue on error.");

        const string isolatedSmokeAssembly =
            @"-SmokeAssembly artifacts\ci\${{ matrix.architecture }}-native-smoke\PodWin.dll";
        Assert.True(
            gate.Contains(isolatedSmokeAssembly, StringComparison.Ordinal)
            && !gate.Contains(@"\bin\NativeSmoke\", StringComparison.Ordinal),
            "The build-job UI-smoke payload gate must use the isolated NativeSmoke publish.");
        Assert.Contains(
            @"-ProductionAssembly artifacts\ci\${{ matrix.architecture }}\PodWin.dll",
            gate,
            StringComparison.Ordinal);

        var build = Assert.Single(
            steps,
            step => step.StartsWith(
                "      - name: Build native app with warnings as errors\n",
                StringComparison.Ordinal));
        var isolatedPublish = Assert.Single(
            steps,
            step => step.StartsWith("      - name: Publish isolated NativeSmoke app\n", StringComparison.Ordinal));
        var productionPublish = Assert.Single(
            steps,
            step => step.StartsWith("      - name: Publish native app\n", StringComparison.Ordinal));
        var upload = Assert.Single(
            steps,
            step => step.StartsWith("      - name: Upload Core test results\n", StringComparison.Ordinal));
        var buildIndex = Array.IndexOf(steps, build);
        var isolatedPublishIndex = Array.IndexOf(steps, isolatedPublish);
        var productionPublishIndex = Array.IndexOf(steps, productionPublish);
        var gateIndex = Array.IndexOf(steps, gate);
        var uploadIndex = Array.IndexOf(steps, upload);
        Assert.True(
            buildIndex < isolatedPublishIndex,
            "The isolated NativeSmoke publish must run after the NativeSmoke build.");
        Assert.True(
            gateIndex > isolatedPublishIndex,
            "The build-job UI-smoke payload gate must run after the isolated NativeSmoke publish.");
        Assert.True(
            gateIndex > productionPublishIndex,
            "The build-job UI-smoke payload gate must run after the Release publish.");
        Assert.True(
            gateIndex < uploadIndex,
            "The build-job UI-smoke payload gate must run before Upload.");

        var buildJob = Regex.Match(workflow, @"(?m)^  build:\n[\s\S]*?(?=^  native-smoke:)").Value;
        Assert.Contains("architecture: x64", buildJob, StringComparison.Ordinal);
        Assert.Contains("architecture: arm64", buildJob, StringComparison.Ordinal);
        var nativeSmoke = Regex.Match(workflow, @"(?m)^  native-smoke:\n[\s\S]*?(?=^  store:)").Value;
        var nativeGateIndex = nativeSmoke.IndexOf(
            @"tools\Test-UiSmokePayloadGate.ps1",
            StringComparison.Ordinal);
        var displayIndex = nativeSmoke.IndexOf(
            @"tools\Set-HostedDisplay.ps1",
            StringComparison.Ordinal);
        Assert.True(
            nativeGateIndex >= 0 && displayIndex > nativeGateIndex,
            "NativeSmoke must run the UI-smoke payload gate before Set-HostedDisplay.");
    }

    [Fact]
    public async Task HeartbeatProvisionsNodeBeforeMockedTriageWithoutPackageManagerCaching()
    {
        var startInfo = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-File",
            Path.Combine(AppContext.BaseDirectory, "MaintenanceContracts", "tools", "Test-MaintenanceWorkflows.ps1") })
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        var output = await stdout;
        var errors = await stderr;
        Assert.True(process.ExitCode == 0, $"Maintenance workflow contract failed: {output}\n{errors}");
        Assert.Contains("PASS: four hosted runner labels; pinned Node 24 setup before use without package-manager caching; heartbeat missing/directory/present output and exact Node argv.", output);
    }
}
