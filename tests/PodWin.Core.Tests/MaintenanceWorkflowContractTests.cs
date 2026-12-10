using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class MaintenanceWorkflowContractTests
{
    [Fact]
    public void CoreEvidenceUploadsOnceAfterStrictNativeValidation()
        => AssertCoreEvidenceContract(ReadBuildWorkflow());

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
                "throw \"$scenario failed with exit code $LASTEXITCODE.\"",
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
            "Build native app with warnings as errors", "Publish native app", "Verify published WinUI resources",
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
        Assert.Contains("throw \"$scenario failed with exit code $LASTEXITCODE.\"", smoke, StringComparison.Ordinal);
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
                 })
        {
            Assert.Contains($"'{scenario}'", scenarioList, StringComparison.Ordinal);
        }
        Assert.Contains("'-PrerequisiteRetry'", scenarioList, StringComparison.Ordinal);
        Assert.Contains("'-Arm64'", scenarioList, StringComparison.Ordinal);
        Assert.Contains(
            "$extra = if ($scenario -in @('-RetainedStorage', '-OwnedSession', '-Volumes', '-UpdateRestartFailure', '-CloseWithDialog'))",
            smoke, StringComparison.Ordinal);
        var core = Assert.Single(steps, step => step.StartsWith("      - name: Core and presentation contracts and bounded process behavior\n", StringComparison.Ordinal));
        Assert.Contains("if ($LASTEXITCODE -ne 0) { throw \"Core tests failed with exit code $LASTEXITCODE.\" }", core);
        Assert.Contains(@".\tools\Test-CoreTestResults.ps1 -Path $report", core);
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
