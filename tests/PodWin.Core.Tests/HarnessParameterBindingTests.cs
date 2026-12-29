using System.Diagnostics;
using System.Text.Json;

namespace PodWin.Core.Tests;

public sealed class HarnessParameterBindingTests
{
    [Fact]
    public async Task WindowsPowerShellBindsEverySupportedNativeSmokeScenario()
    {
        var powershell = Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var cases = new[]
        {
            Case("default", "Startup"),
            Case("-Maximize", "Startup"),
            Case("-MinimumSize", "MinimumSize"),
            Case("-MinimumSize -ExpectTextScale 2.0", "MinimumSize"),
            Case("-MinimumSize -ExpectHighContrast", "MinimumSize"),
            Case("-Volumes", "Volumes"),
            Case("-Volumes -MinimumSize", "Volumes"),
            Case("-AgentSandboxes", "AgentSandboxes"),
            Case("-AgentSandboxes -RightToLeft", "AgentSandboxes"),
            Case("-AgentSandboxes -MinimumSize", "AgentSandboxesMinimumSize"),
            Case("-LargeInventory", "LargeInventory"),
            Case("-LargeInventory -MinimumSize", "LargeInventoryMinimumSize"),
            Case("-PseudoLocale", "PseudoLocale"),
            Case("-AgentSandboxes -PseudoLocale", "AgentSandboxesPseudoLocale"),
            Case("-ContainerDetails -PseudoLocale", "ContainerDetailsPseudoLocale"),
            Case("-ContainerDetails -Language de-DE", "ContainerDetails"),
            Case("-ContainerActions -PseudoLocale", "ContainerActions"),
            Case("-Volumes -PseudoLocale", "Volumes"),
            Case("-ImagePull -PseudoLocale", "ImagePull"),
            Case("-CommandPalette -PseudoLocale", "CommandPalettePseudoLocale"),
            Case("-ContainerDetails", "ContainerDetails"),
            Case("-ContainerActions", "ContainerActions"),
            Case("-ContainerStart", "ContainerStart"),
            Case("-ContainerRun", "ContainerRun"),
            Case("-ContainerCopy", "ContainerCopy"),
            Case("-ContainerCopy -PseudoLocale", "ContainerCopy"),
            Case("-ContainerCopy -Language de-DE", "ContainerCopy"),
            Case("-ContainerCopy -Language fr-FR", "ContainerCopy"),
            Case("-PullAndRun", "PullAndRun"),
            Case("-PullAndRun -ExpectTextScale 2.0", "PullAndRun"),
            Case("-PullAndRun -ExpectHighContrast", "PullAndRun"),
            Case("-ContainerShell", "ContainerShell"),
            Case("-ContainerShell -ExpectTextScale 2.0", "ContainerShell"),
            Case("-ContainerShell -ExpectHighContrast", "ContainerShell"),
            Case("-PrerequisiteRetry", "PrerequisiteRetry"),
            Case("-CrashPreview Saved", "CrashPreview"),
            Case("-CrashPreview Saved -CrashPreviewAppearance Light", "CrashPreview"),
            Case("-OwnedSession", "OwnedSession"),
            Case("-SessionSwitch", "SessionSwitch"),
            Case("-Events", "Events"),
            Case("-AltF4Close", "AltF4Close"),
            Case("-CloseWithDialog -CloseDialog UserGuideDialog", "CloseWithDialog"),
            Case("-ImagePull", "ImagePull"),
            Case("-ImagePicker", "ImagePicker"),
            Case("-ImagePicker -MinimumSize", "ImagePicker"),
            Case("-ManagedPolicy", "ManagedPolicy"),
            Case("-ManagedPolicy -MinimumSize", "ManagedPolicy"),
            Case("-ImagePicker -PseudoLocale", "ImagePicker"),
            Case("-ImageTag", "ImageTag"),
            Case("-ImageTag -MinimumSize", "ImageTag"),
            Case("-ImageTag -PseudoLocale", "ImageTag"),
            Case("-ImageLoad", "ImageLoad"),
            Case("-ImageLoad -MinimumSize", "ImageLoad"),
            Case("-ImageLoad -PseudoLocale", "ImageLoad"),
            Case("-ImageRemove", "ImageRemove"),
            Case("-ImagePrune", "ImagePrune"),
            Case("-RetainedStorage", "RetainedStorage"),
            Case("-StorageInsights", "StorageInsights"),
            Case("-Cleanup", "Cleanup"),
            Case("-Cleanup -ExpectTextScale 2.0", "Cleanup"),
            Case("-AgentSandboxKill", "AgentSandboxKill"),
            Case("-AgentSandboxMcpEnable", "AgentSandboxMcpEnable"),
            Case("-AgentOperationConsent", "AgentOperationConsent"),
            Case("-OwnedStartFailure", "OwnedStartFailure"),
            Case("-LateTermination -RightToLeft", "LateTermination"),
            Case("-RetainedReusablePlainClose", "RetainedReusablePlainClose"),
            Case("-RetainedReusableClose", "RetainedReusableClose"),
            Case("-RetainedReusableSettingsClose", "RetainedReusableSettingsClose"),
            Case("-RetainedReusableCancelRaceClose", "RetainedReusableCancelRaceClose"),
            Case("-LongSessionName", "LongSessionName"),
            Case("-SecondInstance", "SecondInstance"),
            Case("-CommandPalette", "CommandPalette"),
            Case("-AccessKeyTips", "AccessKeyTips"),
            Case("-OffscreenPlacement", "OffscreenPlacement"),
            Case("-TitleBar", "TitleBar"),
            Case("-DialogGeometry", "DialogGeometry"),
            Case("-ConsentPreview", "ConsentPreview"),
            Case("-UpdateRestart", "UpdateRestart"),
            Case("-UpdateRestartFailure", "UpdateRestartFailure"),
            Case("-MissingGuide", "MissingGuide"),
            Case("-UnknownArchitecture", "Startup"),
            Case("-RightToLeft", "Startup"),
            Case("-ExpectDisplayScale 1.5", "Startup"),
            Case("-ExpectHighContrast", "Startup"),
            Case("-ExpectTextScale 2.0", "Startup"),
            Case("-EvidenceDirectory .", "Startup"),
            Case("-FailureRecordPath failure.json", "Startup"),
            Case("-ExpectChannel Store", "Startup"),
            Case("-ExpectChannel Direct -UpdateRestart", "UpdateRestart"),
            Case("-MinimumSize -FailureRecordPath failure.json", "MinimumSize"),
            Case("-TimeoutSeconds 5", "Startup"),
            Invalid("-AgentSandboxes -LargeInventory"),
            Invalid("-CrashPreviewAppearance Light"),
            Invalid("-CloseDialog UserGuideDialog"),
            Invalid("-CloseDialogPath AltF4"),
            Invalid("-CloseDialogRepeatCount 2"),
            Invalid("-CloseDialogOwnedSession"),
            Invalid("-CloseDialogFast"),
            Invalid("-MinimumSize -PseudoLocale"),
            Invalid("-MinimumSize -CommandPalette"),
            Invalid("-ImageRemove -ImagePrune"),
            Invalid("-ImageTag -Events"),
            Invalid("-ImageTag -ImageRemove"),
            Invalid("-ImageRemove -MinimumSize"),
            Invalid("-ImagePrune -PseudoLocale"),
            Invalid("-PseudoLocale -MinimumSize -AgentSandboxes"),
            Invalid("-TitleBar -DialogGeometry"),
            Invalid("-ContainerRun -UnknownArchitecture"),
            Invalid("-ContainerRun -ContainerActions"),
            Invalid("-ContainerRun -PseudoLocale"),
            Invalid("-ContainerRun -ContainerStart"),
            Invalid("-ContainerRun -OwnedSession"),
            Invalid("-ContainerRun -ImagePull"),
            Invalid("-ImagePicker -ImagePull"),
            Invalid("-ManagedPolicy -ImagePicker"),
            Invalid("-ManagedPolicy -PseudoLocale"),
            Invalid("-ContainerRun -Volumes"),
            Invalid("-ContainerCopy -ContainerRun"),
            Invalid("-ContainerCopy -ContainerActions"),
            Invalid("-ContainerCopy -OwnedSession"),
            Invalid("-ContainerCopy -UnknownArchitecture"),
            Invalid("-ContainerCopy -RightToLeft"),
            Invalid("-StorageInsights -RightToLeft"),
            Invalid("-StorageInsights -UnknownArchitecture"),
            Invalid("-StorageInsights -Language de-DE"),
            Invalid("-Cleanup -RightToLeft"),
            Invalid("-Cleanup -Language de-DE"),
            Invalid("-Cleanup -StorageInsights"),
            Invalid("-PullAndRun -ContainerRun"),
            Invalid("-PullAndRun -ImagePicker"),
            Invalid("-PullAndRun -ImagePull"),
            Invalid("-PullAndRun -OwnedSession"),
            Invalid("-PullAndRun -PseudoLocale"),
            Invalid("-PullAndRun -MinimumSize"),
            Invalid("-PullAndRun -UnknownArchitecture"),
            Invalid("-PullAndRun -RightToLeft"),
            Invalid("-PullAndRun -Language de-DE"),
            Invalid("-ContainerShell -UnknownArchitecture"),
            Invalid("-ContainerShell -RightToLeft"),
            Invalid("-ContainerShell -Language de-DE"),
            Invalid("-ContainerShell -PseudoLocale"),
            Invalid("-ContainerShell -ContainerRun"),
            Invalid("-ContainerShell -ContainerActions"),
            Invalid("-ContainerShell -OwnedSession"),
            Invalid("-SessionSwitch -OwnedSession"),
            Invalid("-SessionSwitch -EmptyPicker"),
            Invalid("-SessionSwitch -RetainedReusableClose")
        };

        var script = """
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $resolver = $ast.Find(
                { param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Resolve-NativeSmokeScenario'
                }, $true)
            if (-not $resolver) { throw 'Resolve-NativeSmokeScenario was not found.' }
            $param = $ast.ParamBlock
            if (-not $param) { throw 'The script param block was not found.' }
            $attributes = @(
                $param.Attributes | ForEach-Object { $_.Extent.Text })
            $stub = [scriptblock]::Create(@(
                ($attributes -join "`n")
                $param.Extent.Text
                $resolver.Extent.Text
                'Resolve-NativeSmokeScenario $PSBoundParameters'
            ) -join "`n")

            $declaredSets = New-Object 'System.Collections.Generic.HashSet[string]'
            $defaultSet = $param.Attributes |
                Where-Object { $_.TypeName.Name -ceq 'CmdletBinding' } |
                ForEach-Object {
                    $_.NamedArguments |
                        Where-Object { $_.ArgumentName -ceq 'DefaultParameterSetName' } |
                        ForEach-Object {
                            [string]$_.Argument.Extent.Text.Trim("'`"")
                        }
                }
            if ($defaultSet) { [void]$declaredSets.Add($defaultSet) }
            foreach ($parameter in $param.Parameters) {
                foreach ($attribute in $parameter.Attributes |
                    Where-Object { $_.TypeName.Name -ceq 'Parameter' }) {
                    foreach ($argument in $attribute.NamedArguments |
                        Where-Object { $_.ArgumentName -ceq 'ParameterSetName' }) {
                        [void]$declaredSets.Add([string]$argument.Argument.Extent.Text.Trim("'`""))
                    }
                }
            }
            $parameterSetCount = $declaredSets.Count
            $parametersWithParameterSetName = @(
                $param.Parameters |
                    ForEach-Object {
                        $_.Attributes |
                            Where-Object {
                                $_ -is [System.Management.Automation.Language.AttributeAst] -and
                                $_.TypeName.Name -ceq 'Parameter'
                            } |
                            ForEach-Object {
                                $_.NamedArguments |
                                    Where-Object { $_.ArgumentName -ceq 'ParameterSetName' }
                            }
                    })
            $commonSwitches = @(
                'Maximize', 'UnknownArchitecture', 'RightToLeft', 'ExpectHighContrast',
                'CloseDialogOwnedSession', 'CloseDialogFast')
            $scenarioSwitches = @(
                $param.Parameters | Where-Object {
                    $_.Attributes | Where-Object {
                        $_ -is [System.Management.Automation.Language.TypeConstraintAst] -and
                        $_.TypeName.Name -eq 'switch'
                    }
                } | ForEach-Object { $_.Name.VariablePath.UserPath } |
                    Where-Object { $_ -notin $commonSwitches } | Sort-Object -Unique)
            $allowedPairKeys = @(
                $resolver.FindAll(
                { param($node)
                    $node -is [System.Management.Automation.Language.HashtableAst]
                }, $true) |
                ForEach-Object {
                    $_.KeyValuePairs | ForEach-Object {
                        [string]$_.Item1.SafeGetValue()
                    }
                } | Where-Object { $_ })

            $results = @()
            $cases = [System.Collections.ArrayList]@()
            foreach ($inputCase in (ConvertFrom-Json $env:PODWIN_BINDING_CASES)) {
                [void]$cases.Add($inputCase)
            }
            foreach ($scenarioSwitch in $scenarioSwitches) {
                $standalone = "-$scenarioSwitch"
                if (-not @($cases | Where-Object {
                        $_.Args -eq $standalone -and $_.Valid
                    })) {
                    [void]$cases.Add([pscustomobject]@{
                        Args = $standalone
                        Expected = $scenarioSwitch
                        Valid = $true
                    })
                }
            }
            foreach ($scenarioSwitch in $scenarioSwitches) {
                foreach ($otherScenarioSwitch in $scenarioSwitches) {
                    if ($otherScenarioSwitch -ceq $scenarioSwitch) { continue }
                    $pairKey = (@($scenarioSwitch, $otherScenarioSwitch) |
                        Sort-Object -Unique) -join '+'
                    if ($allowedPairKeys -notcontains $pairKey) {
                        $standalone = "-$scenarioSwitch"
                        $invalidArgs = "-$scenarioSwitch -$otherScenarioSwitch"
                        if (-not @($cases | Where-Object { $_.Args -eq $invalidArgs })) {
                            [void]$cases.Add([pscustomobject]@{
                                Args = $invalidArgs
                                Expected = $null
                                Valid = $false
                            })
                        }
                        break
                    }
                }
            }
            foreach ($case in $cases) {
                $scenarioArguments = if ($case.Args -eq 'default') { '' } else { $case.Args }
                $actual = $null
                $failure = $null
                try {
                    $command =
                        "& `$stub -Executable 'C:\native-smoke-does-not-run.exe' $scenarioArguments"
                    $actual = [string](Invoke-Expression $command)
                }
                catch { $failure = $_.Exception.Message }
                if ($case.Valid) {
                    if ($failure -or $actual -cne $case.Expected) {
                        throw "Binding '$($case.Args)' failed; expected=$($case.Expected); actual=$actual; error=$failure"
                    }
                }
                elseif (-not $failure) {
                    throw "Binding '$($case.Args)' unexpectedly resolved to '$actual'."
                }
                elseif ($failure -notmatch 'Invalid native smoke scenario combination|requires -') {
                    throw "Binding '$($case.Args)' rejected with an unexpected error: $failure"
                }
                $results += [pscustomobject]@{
                    Args = $case.Args
                    Expected = $case.Expected
                    Actual = $actual
                    Rejected = [bool]$failure
                }
            }

            $testedScenarioSwitches = @(
                $results | Where-Object { $_.Rejected -eq $false } |
                    ForEach-Object { $_.Args -replace '^\-' -split ' ' } |
                    Where-Object {
                        $_ -and $_ -notmatch '^[A-Za-z]:\\' -and
                        $_ -notin @('2.0', '1.5', '.', '5')
                    })
            foreach ($scenarioSwitch in $scenarioSwitches) {
                if ($testedScenarioSwitches -notcontains $scenarioSwitch) {
                    throw "Scenario switch -$scenarioSwitch was not exercised by the AST-derived binding table."
                }
            }
            [pscustomobject]@{
                ParameterSetCount = $parameterSetCount
                ParameterSetNameParameterCount = $parametersWithParameterSetName.Count
                ScenarioSwitches = $scenarioSwitches
                Results = $results
            } | ConvertTo-Json -Compress -Depth 5
            """;

        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedOutputPath();
        start.Environment["PODWIN_BINDING_CASES"] = JsonSerializer.Serialize(cases);
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(cancellation.Token);
        Assert.True(process.ExitCode == 0, $"PowerShell 5.1 binding failed:\n{await error}\n{await output}");
        using var document = JsonDocument.Parse((await output).Trim());
        Assert.True(
            document.RootElement.GetProperty("ParameterSetNameParameterCount").GetInt32() == 0,
            "A harness parameter declares ParameterSetName.");
        Assert.True(
            document.RootElement.GetProperty("ParameterSetCount").GetInt32() == 1,
            "The harness must declare exactly one parameter set (Startup).");
        Assert.NotEmpty(
            document.RootElement.GetProperty("ScenarioSwitches").EnumerateArray());
    }

    [Fact]
    public async Task PowerShellEnginesBindDocumentedArgumentCombinations()
    {
        var cases = new[]
        {
            "default",
            "-Volumes",
            "-ImagePull",
            "-ImagePicker",
            "-ImagePicker -MinimumSize",
            "-Maximize",
            "-MinimumSize",
            "-MinimumSize -Volumes",
            "-MinimumSize -Maximize",
            "-DialogGeometry",
            "-Volumes -PseudoLocale",
            "-ImagePull -PseudoLocale",
            "-ContainerDetails -PseudoLocale",
            "-ContainerDetails -Language de-DE",
            "-ContainerCopy -PseudoLocale",
            "-ContainerCopy -Language de-DE",
            "-ContainerActions -PseudoLocale",
            "-AccessKeyTips",
            "-CommandPalette",
            "-LargeInventory -MinimumSize",
            "-ImageTag",
            "-FailureRecordPath failure.json"
        };
        var engines = new[]
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            FindPowerShellOnPath()
        }.Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var engine in engines)
        {
            Assert.True(File.Exists(engine), $"PowerShell engine not found: {engine}");
            var script = """
                $ErrorActionPreference = 'Stop'
                $tokens = $null
                $errors = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                    $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
                if ($errors.Count -ne 0) {
                    throw "Harness parse failed: $($errors -join '; ')"
                }
                $param = $ast.ParamBlock
                $attributes = @(
                    $param.Attributes | ForEach-Object { $_.Extent.Text })
                $stub = [scriptblock]::Create(@(
                    ($attributes -join "`n")
                    $param.Extent.Text
                    "'bound'"
                ) -join "`n")
                foreach ($scenario in (ConvertFrom-Json $env:PODWIN_BINDING_MATRIX)) {
                    $arguments = if ($scenario -eq 'default') { '' } else { $scenario }
                    try {
                        $command = "& `$stub -Executable 'C:\native-smoke-does-not-run.exe' $arguments"
                        $actual = [string](Invoke-Expression $command)
                    }
                    catch {
                        throw "Binding '$scenario' failed in $($PSVersionTable.PSVersion): $($_.Exception.Message)"
                    }
                    if ($actual -cne 'bound') {
                        throw "Binding '$scenario' returned '$actual' instead of 'bound'."
                    }
                }
                'ok'
                """;
            var start = new ProcessStartInfo(engine)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedOutputPath();
            start.Environment["PODWIN_BINDING_MATRIX"] = JsonSerializer.Serialize(cases);
            foreach (var argument in new[]
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
            })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await process.WaitForExitAsync(cancellation.Token);
            Assert.True(process.ExitCode == 0,
                $"{engine} binding failed:\n{await error}\n{await output}");
            Assert.Equal("ok", (await output).Trim());
        }
    }

    [Fact]
    public async Task TopLevelResolverCallIsTheFirstExecutableNativeSmokeStatement()
    {
        var powershell = Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var script = """
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $firstExecutable = @(
                $ast.EndBlock.Statements |
                    Where-Object {
                        $_ -isnot [System.Management.Automation.Language.FunctionDefinitionAst]
                    })[0]
            if ($firstExecutable -isnot [System.Management.Automation.Language.AssignmentStatementAst]) {
                throw "The first executable top-level statement is not the resolved scenario assignment."
            }
            if ($firstExecutable.Left.VariablePath.UserPath -cne 'resolvedScenario') {
                throw "The first assignment does not assign `$resolvedScenario."
            }
            if ($firstExecutable.Right -isnot [System.Management.Automation.Language.PipelineAst] -or
                $firstExecutable.Right.PipelineElements.Count -ne 1) {
                throw "`$resolvedScenario is not assigned from a single command pipeline."
            }
            $command = $firstExecutable.Right.PipelineElements[0]
            if ($command -isnot [System.Management.Automation.Language.CommandAst] -or
                $command.CommandElements.Count -ne 2) {
                throw "`$resolvedScenario is not assigned from an exact resolver command."
            }
            $resolverName = $command.CommandElements[0]
            $boundParameters = $command.CommandElements[1]
            if ($resolverName -isnot [System.Management.Automation.Language.StringConstantExpressionAst] -or
                $resolverName.Value -cne 'Resolve-NativeSmokeScenario') {
                throw "The resolved scenario assignment does not invoke Resolve-NativeSmokeScenario."
            }
            if ($boundParameters -isnot [System.Management.Automation.Language.VariableExpressionAst] -or
                $boundParameters.VariablePath.UserPath -cne 'PSBoundParameters') {
                throw "Resolve-NativeSmokeScenario is not invoked with `$PSBoundParameters."
            }
            'ok'
            """;

        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedSourcePath();
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(cancellation.Token);
        Assert.True(process.ExitCode == 0, $"Resolver top-level AST pin failed:\n{await error}\n{await output}");
        Assert.Equal("ok", (await output).Trim());
    }

    [Fact]
    public async Task InvalidResolverPairStopsBeforeHarnessLaunch()
    {
        var powershell = Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(powershell))
            return;

        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
        {
            "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
            FindSourceFile("tools", "Test-Startup.ps1"),
            "-TitleBar", "-DialogGeometry", "-Executable",
            Path.Combine(Path.GetTempPath(), "podwin-native-smoke-does-not-exist.exe")
        })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(cancellation.Token);
        Assert.True(process.ExitCode == 1, $"Expected guard exit 1; stdout:\n{await output}\nstderr:\n{await error}");
        Assert.Contains(
            "Invalid native smoke scenario combination",
            await error,
            StringComparison.Ordinal);
    }

    private static string FindSourceFile(params string[] parts)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var solution = Path.Combine(directory.FullName, "PodWin.slnx");
            if (File.Exists(solution))
                return Path.Combine([directory.FullName, .. parts]);
        }
        throw new FileNotFoundException("PodWin.slnx");
    }

    private static string FindPowerShellOnPath()
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, "pwsh.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException("pwsh.exe");
    }

    private static BindingCase Case(string args, string expected) =>
        new(args, expected, true);

    private static BindingCase Invalid(string args) =>
        new(args, null, false);

    private sealed record BindingCase(string Args, string? Expected, bool Valid);
}
