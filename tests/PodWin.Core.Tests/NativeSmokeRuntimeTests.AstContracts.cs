using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task StartupHarnessDoesNotAssignReadOnlyAutomaticVariables()
    {
        var run = await RunAutomaticVariableAstScanAsync();

        Assert.True(run.ExitCode == 0, $"Automatic-variable scan failed: {run.Output}\n{run.Error}");
        var assignments = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(assignments);
    }

    [Fact]
    public async Task StartupHarnessDoesNotShadowTypedParametersWithDifferentCasing()
    {
        var run = await RunTypedParameterCaseShadowScanAsync();

        Assert.True(run.ExitCode == 0, $"Typed-parameter case-shadow scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(findings);
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractRejectsTheSentinelRegression()
    {
        var sourcePath = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var source = await File.ReadAllTextAsync(sourcePath);
        const string fixedTarget =
            "$sentinelElement = Wait-VisiblePageContent $Destination $Sentinel";
        const string regressedTarget =
            "$sentinel = Wait-VisiblePageContent $Destination $Sentinel";
        var targetOffset = source.IndexOf(fixedTarget, StringComparison.Ordinal);
        Assert.True(targetOffset >= 0, "The fixed page-layout sentinel assignment was not found.");
        Assert.Equal(targetOffset, source.LastIndexOf(fixedTarget, StringComparison.Ordinal));
        var line = source[..targetOffset].Count(character => character == '\n') + 1;
        var mutationPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-mutation-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(
                mutationPath, source.Replace(fixedTarget, regressedTarget, StringComparison.Ordinal));

            var run = await RunTypedParameterCaseShadowScanAsync(mutationPath);

            Assert.True(run.ExitCode == 0, $"Typed-parameter mutation scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                [$"Measure-PageLayout:{line}: assignment '$sentinel' differs from typed parameter '$Sentinel'."],
                findings);
        }
        finally
        {
            File.Delete(mutationPath);
        }
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractIncludesNestedScriptBlocks()
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-nested-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, """
                function Probe-NestedParameter([string] $Name) {
                    & {
                        $name = 'nested'
                    }
                }
                """);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"Nested typed-parameter scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                ["Probe-NestedParameter:3: assignment '$name' differs from typed parameter '$Name'."],
                findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    public static TheoryData<string, string, string> TypedParameterCaseShadowMutations => new()
    {
        {
            "foreach loop variable",
            """
            function Probe-Foreach([string] $Sentinel) {
                foreach ($sentinel in @('value')) { }
            }
            """,
            "Probe-Foreach:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "multiple assignment",
            """
            function Probe-Multiple([string] $Sentinel) {
                $other, $sentinel = 'other', 'value'
            }
            """,
            "Probe-Multiple:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "type-constrained assignment",
            """
            function Probe-Typed([string] $Sentinel) {
                [object] $sentinel = 'value'
            }
            """,
            "Probe-Typed:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "local-scoped assignment",
            """
            function Probe-Scoped([string] $Sentinel) {
                $local:sentinel = 'value'
            }
            """,
            "Probe-Scoped:2: assignment '$local:sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "OutVariable assignment",
            """
            function Probe-OutVariable([string] $Sentinel) {
                Get-Item . -OutVariable sentinel
            }
            """,
            "Probe-OutVariable:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "script parameter assignment",
            """
            param([switch] $Volumes)
            $volumes = $true
            """,
            "<script>:2: assignment '$volumes' differs from typed parameter '$Volumes'."
        },
        {
            "script-block typed parameter",
            """
            & {
                param([int] $Count)
                $count = 1
            }
            """,
            "<scriptblock@1>:3: assignment '$count' differs from typed parameter '$Count'."
        }
    };

    [Theory]
    [MemberData(nameof(TypedParameterCaseShadowMutations))]
    public async Task TypedParameterCaseShadowContractRejectsEveryBindingForm(
        string mutation, string source, string expected)
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, source);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"{mutation} scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal([expected], findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractAllowsSameCaseReassignment()
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-same-case-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, """
                param([switch] $Volumes)
                $Volumes = $true
                function Probe-SameCase([string] $Sentinel) {
                    foreach ($Sentinel in @('value')) { }
                    $other, $Sentinel = 'other', 'value'
                    [object] $Sentinel = 'value'
                    $local:Sentinel = 'value'
                    Get-Item . -OutVariable Sentinel
                }
                & {
                    param([int] $Count)
                    $Count = 1
                }
                """);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"Same-case scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Empty(findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    [Fact]
    public async Task StartupJourneyFunctionsDoNotUseFunctionLocalPhase()
    {
        var run = await RunTypedParameterCaseShadowScanAsync(scanFunctionPhase: true);

        Assert.True(run.ExitCode == 0, $"Journey phase scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(findings);
    }

    [Fact]
    public async Task JourneyPhaseContractRejectsFunctionLocalPhaseMutation()
    {
        var sourcePath = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var source = await File.ReadAllTextAsync(sourcePath);
        const string fixedTarget =
            "$script:phase = 'large inventory filter timing'";
        var targetOffset = source.IndexOf(fixedTarget, StringComparison.Ordinal);
        Assert.True(targetOffset >= 0, "The fixed LargeInventory phase assignment was not found.");
        var line = source[..targetOffset].Count(character => character == '\n') + 1;
        var mutationPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-journey-phase-mutation-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(
                mutationPath,
                source.Replace(
                    fixedTarget,
                    "$phase = 'large inventory filter timing'",
                    StringComparison.Ordinal));
            var run = await RunTypedParameterCaseShadowScanAsync(
                mutationPath, scanFunctionPhase: true);

            Assert.True(run.ExitCode == 0, $"Journey phase mutation scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                [$"Assert-LargeInventory:{line}: function-local '$phase' assignment."],
                findings);
        }
        finally
        {
            File.Delete(mutationPath);
        }
    }

    [Fact]
    public async Task AutomaticVariableContractScansBindingsReferencesAndCommonParameters()
    {
        var run = await RunAutomaticVariableAstScanAsync("""
            param($Host, $ExecutionContext)
            foreach ($PSVersionTable in @()) { }
            $_ = 'pipeline'
            $PSBoundParameters = @{}
            & fixture ([ref] $MyInvocation)
            Get-Item . -OutVariable PSHOME -ErrorVariable ShellId
            """);

        Assert.True(run.ExitCode == 0, $"Automatic-variable fixture scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        foreach (var name in new[]
                 {
                     "Host", "ExecutionContext", "PSVersionTable", "_", "PSBoundParameters",
                     "MyInvocation", "PSHOME", "ShellId"
                 })
        {
            Assert.Contains(findings, finding => finding.StartsWith(name + "@", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AutomaticVariableScanRejectsAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Automatic-variable scan did not finish within {bound.TotalSeconds:0} seconds after it started.";

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => RunAutomaticVariableAstScanAsync("$null", completionBound: bound, injectHang: true));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task ExtractedHarnessFunctionsRejectAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Extracted harness functions did not finish within {bound.TotalSeconds:0} seconds after it started.";

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => RunExtractedHarnessFunctionsAsync(
                ["Format-FocusedElementFailureDetails"], "$null",
                injectHang: true, completionBound: bound));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task ExtractedHarnessFunctionsRunUnderStrictMode()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Format-FocusedElementFailureDetails"],
            """
            $errors = @(
                try { $undefinedStrictModeProbe } catch { $_.FullyQualifiedErrorId }
                try { ([pscustomobject]@{}).MissingStrictModeProbe } catch { $_.FullyQualifiedErrorId }
                try { @(1)[5] } catch { $_.FullyQualifiedErrorId }
            )
            ConvertTo-Json -InputObject $errors -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Strict-mode probe failed: {run.Output}\n{run.Error}");
        var errors = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Equal(
            ["VariableIsUndefined", "PropertyNotFoundStrict", "System.IndexOutOfRangeException"],
            errors);
    }

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Focused-element diagnostic audit did not finish within {bound.TotalSeconds:0} seconds after it started.";
        var harnessPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-focused-audit-harness-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(harnessPath, "function Probe-Safe { $safe = 1; Write-Host $safe }");

        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(
                () => RunFocusedElementDiagnosticAuditAsync(
                    injectHang: true, completionBound: bound, harnessPath: harnessPath));

            Assert.Equal(message, error.Message);
        }
        finally
        {
            File.Delete(harnessPath);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAutomaticVariableAstScanAsync(
        string? input = null, bool injectHang = false, TimeSpan? completionBound = null)
    {
        const string script = """
            [IO.File]::WriteAllText($env:PODWIN_AUTOVARIABLE_STARTED, 'started')
            if ($env:PODWIN_AUTOVARIABLE_HANG -eq 'true') { Start-Sleep -Seconds 60 }
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            if ($null -ne $env:PODWIN_AUTOVARIABLE_INPUT) {
                $ast = [System.Management.Automation.Language.Parser]::ParseInput(
                    $env:PODWIN_AUTOVARIABLE_INPUT, [ref]$tokens, [ref]$errors)
            }
            else {
                $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                    $env:PODWIN_AUTOVARIABLE_HARNESS, [ref]$tokens, [ref]$errors)
            }
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $automatic = @(
                'Host', 'Input', 'Args', 'Error', 'Matches', 'Event', 'EventArgs', 'Sender',
                'PID', 'Home', 'PWD', 'Profile', 'PSItem', 'This', 'ForEach', 'Switch', '_',
                'ExecutionContext', 'PSHOME', 'ShellId', 'PSVersionTable', 'MyInvocation',
                'PSBoundParameters')
            $found = @()
            function Add-AutomaticFinding([string] $Name, [int] $Line) {
                if (-not $Name) { return }
                $nameText = $Name
                if ($nameText.StartsWith('$')) { $nameText = $nameText.Substring(1) }
                if ($nameText.StartsWith('+')) { $nameText = $nameText.Substring(1) }
                $parts = $nameText.Split(':')
                $nameText = $parts[$parts.Length - 1]
                if ($automatic -contains $nameText) {
                    $script:found += "$nameText@$Line"
                }
            }
            foreach ($assignment in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] }, $true))) {
                $variables = @($assignment.Left.FindAll(
                    { param($node) $node -is [System.Management.Automation.Language.VariableExpressionAst] }, $true))
                if ($assignment.Left -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $variables += $assignment.Left
                }
                foreach ($variable in $variables) {
                    Add-AutomaticFinding $variable.VariablePath.UserPath $assignment.Extent.StartLineNumber
                }
            }
            foreach ($loop in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ForEachStatementAst] }, $true))) {
                Add-AutomaticFinding $loop.Variable.VariablePath.UserPath $loop.Extent.StartLineNumber
            }
            foreach ($parameter in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ParameterAst] }, $true))) {
                Add-AutomaticFinding $parameter.Name.VariablePath.UserPath $parameter.Extent.StartLineNumber
            }
            foreach ($reference in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ConvertExpressionAst] -and
                    $node.Type.Extent.Text -ieq '[ref]' }, $true))) {
                $variables = @($reference.Child.FindAll(
                    { param($node) $node -is [System.Management.Automation.Language.VariableExpressionAst] }, $true))
                if ($reference.Child -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $variables += $reference.Child
                }
                foreach ($variable in $variables) {
                    Add-AutomaticFinding $variable.VariablePath.UserPath $reference.Extent.StartLineNumber
                }
            }
            foreach ($command in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.CommandAst] }, $true))) {
                $elements = @($command.CommandElements)
                for ($index = 0; $index -lt $elements.Count; $index++) {
                    $element = $elements[$index]
                    if ($element -isnot [System.Management.Automation.Language.CommandParameterAst] -or
                        $element.ParameterName -notin 'OutVariable', 'ErrorVariable') {
                        continue
                    }
                    $target = $element.Argument
                    if (-not $target -and $index + 1 -lt $elements.Count) {
                        $target = $elements[$index + 1]
                    }
                    if ($target -is [System.Management.Automation.Language.VariableExpressionAst]) {
                        Add-AutomaticFinding $target.VariablePath.UserPath $element.Extent.StartLineNumber
                    }
                    elseif ($target -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
                        Add-AutomaticFinding $target.Value $element.Extent.StartLineNumber
                    }
                }
            }
            ConvertTo-Json -InputObject @($found | Sort-Object -Unique) -Compress
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_AUTOVARIABLE_HARNESS"] = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-autovariable-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_AUTOVARIABLE_STARTED"] = startedPath;
        if (input is not null)
            start.Environment["PODWIN_AUTOVARIABLE_INPUT"] = input;
        if (injectHang)
            start.Environment["PODWIN_AUTOVARIABLE_HANG"] = "true";
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var exit = process.WaitForExitAsync();
        using var markerCancellation = new CancellationTokenSource();
        var marker = WaitForFileAsync(
            startedPath, automaticVariableStartupBound,
            $"Automatic-variable scan did not start within {automaticVariableStartupBound.TotalSeconds:0} seconds.",
            markerCancellation.Token);
        try
        {
            var startupWinner = await Task.WhenAny(marker, exit);
            if (ReferenceEquals(marker, startupWinner))
            {
                await marker;
                var bound = completionBound ?? automaticVariableCompletionBound;
                try
                {
                    await exit.WaitAsync(bound);
                }
                catch (TimeoutException)
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                    await exit;
                    throw new TimeoutException(
                        $"Automatic-variable scan did not finish within {bound.TotalSeconds:0} seconds after it started.");
                }
            }
            else
            {
                await exit;
            }

            return (process.ExitCode, await output, await error);
        }
        finally
        {
            markerCancellation.Cancel();
            try
            {
                await marker;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
            }
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await exit;
            }
            File.Delete(startedPath);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)>
        RunTypedParameterCaseShadowScanAsync(string? harnessPath = null, bool scanFunctionPhase = false)
    {
        const string script = """
            [IO.File]::WriteAllText($env:PODWIN_TYPED_PARAMETER_STARTED, 'started')
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_TYPED_PARAMETER_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }

            function Get-TypeConstrainedParameters($Scope) {
                $parameters = @()
                if ($Scope -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    if ($Scope.Parameters) {
                        $parameters += @($Scope.Parameters)
                    }
                    if ($Scope.Body.ParamBlock -and $Scope.Body.ParamBlock.Parameters) {
                        $parameters += @($Scope.Body.ParamBlock.Parameters)
                    }
                }
                elseif ($Scope -is [System.Management.Automation.Language.ScriptBlockAst] -and
                    $Scope.ParamBlock -and $Scope.ParamBlock.Parameters) {
                    $parameters += @($Scope.ParamBlock.Parameters)
                }
                @($parameters | Where-Object {
                    $_ -and $_.Name -and @($_.Attributes | Where-Object {
                        $_ -is [System.Management.Automation.Language.TypeConstraintAst]
                    }).Count -gt 0
                })
            }

            function New-VariableTarget($Name, $Line) {
                $nameText = $Name
                if ($nameText.StartsWith('$')) {
                    $nameText = $nameText.Substring(1)
                }
                $comparisonName = $nameText
                $separator = $comparisonName.LastIndexOf(':')
                if ($separator -ge 0) {
                    $comparisonName = $comparisonName.Substring($separator + 1)
                }
                [pscustomobject]@{
                    Name = $nameText
                    ComparisonName = $comparisonName
                    Display = '$' + $nameText
                    Line = $Line
                }
            }

            function Get-AssignmentTargets($Node) {
                if ($Node -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    return New-VariableTarget $Node.VariablePath.UserPath $Node.Extent.StartLineNumber
                }
                if ($Node -is [System.Management.Automation.Language.ArrayLiteralAst]) {
                    foreach ($element in @($Node.Elements)) {
                        Get-AssignmentTargets $element
                    }
                    return
                }
                if ($Node -is [System.Management.Automation.Language.ConvertExpressionAst]) {
                    Get-AssignmentTargets $Node.Child
                    return
                }
                if ($Node -is [System.Management.Automation.Language.MemberExpressionAst]) {
                    Get-AssignmentTargets $Node.Expression
                    return
                }
                if ($Node -is [System.Management.Automation.Language.IndexExpressionAst]) {
                    Get-AssignmentTargets $Node.Target
                    return
                }
            }

            function Get-ParameterScopes($Node) {
                $scopes = @()
                $current = $Node.Parent
                while ($current) {
                    if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        $parameters = @(Get-TypeConstrainedParameters $current)
                        if ($parameters.Count -gt 0) {
                            $scopes += [pscustomobject]@{
                                Name = $current.Name
                                Parameters = $parameters
                            }
                        }
                        break
                    }
                    if ($current -is [System.Management.Automation.Language.ScriptBlockAst] -and
                        $current.Parent -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        $parameters = @(Get-TypeConstrainedParameters $current)
                        if ($parameters.Count -gt 0) {
                            $scopes += [pscustomobject]@{
                                Name = if ($current.Parent) {
                                    "<scriptblock@$($current.Extent.StartLineNumber)>"
                                }
                                else {
                                    '<script>'
                                }
                                Parameters = $parameters
                            }
                        }
                        if (-not $current.Parent) {
                            break
                        }
                    }
                    $current = $current.Parent
                }
                $scopes
            }

            function Get-OwningFunction($Node) {
                $current = $Node
                while ($current) {
                    if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        return $current
                    }
                    $current = $current.Parent
                }
            }

            function Add-TypedParameterFindings($Findings, $Target, $Scopes) {
                foreach ($scope in @($Scopes)) {
                    foreach ($parameter in @($scope.Parameters)) {
                        $parameterName = $parameter.Name.VariablePath.UserPath
                        if (-not $parameterName) {
                            continue
                        }
                        $parameterComparisonName = $parameterName
                        $separator = $parameterComparisonName.LastIndexOf(':')
                        if ($separator -ge 0) {
                            $parameterComparisonName = $parameterComparisonName.Substring($separator + 1)
                        }
                        if ([string]::Equals(
                                $Target.ComparisonName, $parameterComparisonName,
                                [StringComparison]::OrdinalIgnoreCase) -and
                            -not [string]::Equals(
                                $Target.ComparisonName, $parameterComparisonName,
                                [StringComparison]::Ordinal)) {
                            $null = $Findings.Add(
                                "$($scope.Name):$($Target.Line): assignment '$($Target.Display)' " +
                                "differs from typed parameter '`$$parameterName'.")
                        }
                    }
                }
            }

            $typedFindings = [System.Collections.ArrayList]::new()
            $localPhaseFindings = [System.Collections.ArrayList]::new()
            foreach ($assignment in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] },
                $true))) {
                $targets = @(Get-AssignmentTargets $assignment.Left)
                foreach ($target in $targets) {
                    Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $assignment)
                    $owner = Get-OwningFunction $assignment
                    if ($owner -and
                        $target.ComparisonName -ieq 'phase' -and
                        -not $target.Name.StartsWith('script:', [StringComparison]::OrdinalIgnoreCase) -and
                        -not $target.Name.StartsWith('global:', [StringComparison]::OrdinalIgnoreCase)) {
                        $null = $localPhaseFindings.Add(
                            "$($owner.Name):$($target.Line): " +
                            "function-local '$($target.Display)' assignment.")
                    }
                }
            }
            foreach ($loop in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ForEachStatementAst] },
                $true))) {
                $target = New-VariableTarget `
                    $loop.Variable.VariablePath.UserPath $loop.Variable.Extent.StartLineNumber
                Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $loop)
            }
            foreach ($command in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.CommandAst] },
                $true))) {
                $elements = @($command.CommandElements)
                for ($index = 1; $index -lt $elements.Count; $index++) {
                    $parameter = $elements[$index]
                    if ($parameter -isnot
                            [System.Management.Automation.Language.CommandParameterAst] -or
                        $parameter.ParameterName -ine 'OutVariable') {
                        continue
                    }
                    $argument = $parameter.Argument
                    if (-not $argument -and $index + 1 -lt $elements.Count) {
                        $candidate = $elements[$index + 1]
                        if ($candidate -is
                            [System.Management.Automation.Language.StringConstantExpressionAst]) {
                            $argument = $candidate
                        }
                    }
                    if ($argument -isnot
                        [System.Management.Automation.Language.StringConstantExpressionAst]) {
                        continue
                    }
                    $target = New-VariableTarget $argument.Value $parameter.Extent.StartLineNumber
                    Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $parameter)
                }
            }

            $findings = if ($env:PODWIN_TYPED_PARAMETER_SCAN_KIND -eq 'phase') {
                $localPhaseFindings
            }
            else {
                $typedFindings
            }
            ConvertTo-Json -InputObject @($findings | Sort-Object -Unique) -Compress
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_TYPED_PARAMETER_HARNESS"] = harnessPath ?? Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_TYPED_PARAMETER_STARTED"] = startedPath;
        start.Environment["PODWIN_TYPED_PARAMETER_SCAN_KIND"] =
            scanFunctionPhase ? "phase" : "parameter";
        foreach (var argument in new[]
                 { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, harnessHelperCompletionBound, "Typed-parameter case-shadow scan");
    }

    [Fact]
    public async Task FailureRecordWriterIsInvokedOnceInsideTheMainCatchAfterTheSmokeScriptLine()
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], """
            $commandType = [System.Management.Automation.Language.CommandAst]
            $calls = @($ast.FindAll({ param($node)
                $node -is $commandType -and $node.GetCommandName() -ceq 'Write-LocalFailureRecord' }, $true))
            if ($calls.Count -ne 1) { throw "Write-LocalFailureRecord is invoked $($calls.Count) times; expected 1." }
            $definitions = @($ast.FindAll({ param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Write-LocalFailureRecord' }, $true))
            if ($definitions.Count -ne 1) { throw 'The writer must be defined exactly once.' }

            $mainCatches = @($ast.FindAll({ param($node)
                $node -is [System.Management.Automation.Language.CatchClauseAst] -and
                @($node.Body.Statements | Where-Object { $_.Extent.Text -ceq '$failed = $true' }).Count -eq 1 -and
                $node.Body.Extent.Text.Contains('exception details were withheld') }, $true))
            if ($mainCatches.Count -ne 1) { throw 'The main catch was not found exactly once.' }
            $mainCatch = $mainCatches[0]

            $enclosingStatement = $null
            $insideMainCatch = $false
            for ($node = $calls[0]; $node; $node = $node.Parent) {
                if ($node -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    throw "The writer is invoked inside function $($node.Name)."
                }
                if ($node.Parent -eq $mainCatch.Body -and -not $enclosingStatement) { $enclosingStatement = $node }
                if ($node -eq $mainCatch) { $insideMainCatch = $true }
            }
            if (-not $insideMainCatch) { throw 'The writer is not invoked inside the main catch.' }

            $statements = @($mainCatch.Body.Statements)
            $smokeIndex = -1; $callIndex = -1; $exitIndex = -1
            for ($i = 0; $i -lt $statements.Count; $i++) {
                if ($statements[$i].Extent.Text.Contains('SmokeScriptLine=')) { $smokeIndex = $i }
                if ($statements[$i] -eq $enclosingStatement) { $callIndex = $i }
                if ($statements[$i].Extent.Text -ceq 'exit 1') { $exitIndex = $i }
            }
            if ($smokeIndex -lt 0 -or $callIndex -ne $smokeIndex + 1 -or $exitIndex -ne $callIndex + 1) {
                throw "Catch order is wrong: smoke=$smokeIndex call=$callIndex exit=$exitIndex."
            }
            $expected = "try { Write-LocalFailureRecord `$failure } catch { [Console]::Error.WriteLine('Local failure record unavailable.') }"
            if ($enclosingStatement.Extent.Text -cne $expected) { throw "Unexpected guarded call: $($enclosingStatement.Extent.Text)" }
            'ok'
            """);

        Assert.True(run.ExitCode == 0, $"Failure-record AST pin failed: {run.Output}\n{run.Error}");
        Assert.Equal("ok", run.Output.Trim());
    }

    [Fact]
    public async Task FailureRecordPathParameterIsAStringAndNotAScenario()
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Resolve-NativeSmokeScenario"], """
            $parameter = @($ast.ParamBlock.Parameters | Where-Object {
                $_.Name.VariablePath.UserPath -ceq 'FailureRecordPath' })
            if ($parameter.Count -ne 1) { throw 'FailureRecordPath must be declared exactly once.' }
            if ($parameter[0].StaticType -ne [string]) { throw 'FailureRecordPath must be a [string].' }
            if ($parameter[0].Attributes | Where-Object {
                    $_ -is [System.Management.Automation.Language.AttributeAst] -and $_.TypeName.Name -ceq 'Parameter' }) {
                throw 'FailureRecordPath must not declare Parameter attributes.'
            }
            $list = @($ast.FindAll({ param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left.Extent.Text -ceq '$nonScenarioParameters' }, $true))
            if ($list.Count -ne 1 -or -not $list[0].Right.Extent.Text.Contains("'FailureRecordPath'")) {
                throw 'FailureRecordPath is missing from $nonScenarioParameters.'
            }
            'ok'
            """);

        Assert.True(run.ExitCode == 0, $"Failure-record parameter pin failed: {run.Output}\n{run.Error}");
        Assert.Equal("ok", run.Output.Trim());
    }
}
