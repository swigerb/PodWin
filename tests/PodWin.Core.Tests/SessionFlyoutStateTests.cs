using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionFlyoutStateTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string externalName = "External QA";
    private const string ownedName = "podwin-owned";

    [Fact]
    public async Task RetainedReusableReconnectCancelPinsNativeConsentItems()
        => await VerifyRetainedReusableReconnectCancelPinsAsync(
            HarnessSource.ExpandedSourcePath(),
            runEmbeddedMutantAssertions: true);

    private static async Task VerifyRetainedReusableReconnectCancelPinsAsync(
        string harnessPath, bool runEmbeddedMutantAssertions)
    {
        var original = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var astScript = """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $function = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Assert-RetainedReusableClose'
            }, $true)
            if (-not $function) { throw 'Could not AST-extract Assert-RetainedReusableClose.' }

            $altFIf = $null
            $altFClause = $null
            foreach ($ifNode in $function.Body.FindAll({
                param($node) $node -is [System.Management.Automation.Language.IfStatementAst]
            }, $true)) {
                foreach ($clause in $ifNode.Clauses) {
                    $condition = $clause.Item1
                    $binary = $condition.Find({
                        param($node)
                        $node -is [System.Management.Automation.Language.BinaryExpressionAst]
                    }, $true)
                    if ($condition.Extent.Text.Trim() -ceq '$Variant -eq ''AltF''' -and
                        $binary -is [System.Management.Automation.Language.BinaryExpressionAst] -and
                        $binary.Operator -eq [System.Management.Automation.Language.TokenKind]::Ieq -and
                        $binary.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                        $binary.Left.VariablePath.UserPath -ceq 'Variant' -and
                        $binary.Right -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                        $binary.Right.Value -ceq 'AltF') {
                        $altFIf = $ifNode
                        $altFClause = $clause
                    }
                }
            }
            if (-not $altFClause) { throw 'The exact $Variant -eq AltF clause is missing.' }

            $block = $altFClause.Item2

            function Test-DirectCommand {
                param([string] $Name, [string] $Contains)
                foreach ($command in $block.FindAll({
                    param($node) $node -is [System.Management.Automation.Language.CommandAst]
                }, $true)) {
                    if ($command.GetCommandName() -ceq $Name -and
                        ($Contains.Length -eq 0 -or $command.Extent.Text.Contains($Contains))) {
                        $pipeline = $command.Parent
                        if ($pipeline -is [System.Management.Automation.Language.PipelineAst] -and
                            $pipeline.PipelineElements.Count -eq 1) {
                            $directPipeline = $block.Statements -contains $pipeline
                            $assignment = $pipeline.Parent
                            $directAssignment = $assignment -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                                $assignment.Right -eq $pipeline -and
                                $block.Statements -contains $assignment
                            if ($directPipeline -or $directAssignment) {
                                return $true
                            }
                        }
                    }
                }
                return $false
            }

            foreach ($bad in $block.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.ReturnStatementAst] -or
                $node -is [System.Management.Automation.Language.ExitStatementAst] -or
                $node -is [System.Management.Automation.Language.BreakStatementAst] -or
                $node -is [System.Management.Automation.Language.ContinueStatementAst] -or
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -or
                $node -is [System.Management.Automation.Language.ForeachStatementAst] -or
                $node -is [System.Management.Automation.Language.SwitchStatementAst] -or
                $node -is [System.Management.Automation.Language.WhileStatementAst] -or
                $node -is [System.Management.Automation.Language.ForStatementAst] -or
                $node -is [System.Management.Automation.Language.DoWhileStatementAst] -or
                $node -is [System.Management.Automation.Language.DoUntilStatementAst] -or
                $node -is [System.Management.Automation.Language.TrapStatementAst] -or
                $node -is [System.Management.Automation.Language.TryStatementAst]
            }, $true)) {
                throw "Forbidden dead-code wrapper or control statement in AltF clause: $($bad.GetType().Name)"
            }

            $requiredDirect = @{
                Title = Test-DirectCommand 'Wait-ForUi' 'retained-session reconnect consent title'
                Layout = Test-DirectCommand 'Assert-ConsentLayout' 'Reconnect consent'
                Tone = Test-DirectCommand 'Assert-ConsentTone' 'Reconnect consent'
                Geometry = Test-DirectCommand 'Assert-DialogGeometry' 'Reconnect consent'
                CheckTheme = Test-DirectCommand 'Assert-DialogGeometry' '-CheckTheme'
                ExplanationWait = Test-DirectCommand 'Wait-ForUi' 'Reconnect consent explanation'
                MemoryWait = Test-DirectCommand 'Wait-ForUi' 'Reconnect consent memory field'
                WaitPrimary = Test-DirectCommand 'Wait-ConsentPrimaryWithoutSessionFlyout' 'Reconnect consent'
                Focus = Test-DirectCommand 'Assert-FocusedId' 'CloseButton'
                Close = Test-DirectCommand 'Invoke-Button' 'CloseButton'
                ReadStatus = Test-DirectCommand 'Read-OwnedStatus' 'reconnect declined status'
                Calls = Test-DirectCommand 'Assert-Calls' '0'
            }
            foreach ($name in $requiredDirect.Keys) {
                if (-not $requiredDirect[$name]) { throw "Required direct statement missing or wrapped: $name" }
            }

            $fieldWait = @($block.FindAll({
                param($node) $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Wait-ForUi'
            }, $true) | Where-Object { $_.Extent.Text.Contains("ConsentFieldValue2") })
            if ($fieldWait.Count -ne 1) { throw 'ConsentFieldValue2 memory field wait is missing or duplicated.' }

            $memory2048 = @($block.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.BinaryExpressionAst] -and
                    $node.Extent.Text.Contains("'2048'")
            }, $true))
            if ($memory2048.Count -ne 1) { throw 'The memory 2048 statement is missing or duplicated.' }

            $explanationCne = @($block.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.BinaryExpressionAst] -and
                    $node.Operator -eq [System.Management.Automation.Language.TokenKind]::Cne
            }, $true) | Where-Object {
                $_.Extent.Text.Contains('.Current.Name') -and
                $_.Right.Extent.Text.Contains('$expectedExplanation')
            })
            if ($explanationCne.Count -ne 1) { throw 'Explanation -cne comparison is missing or mutated.' }
            $explanationThrow = @($block.FindAll({
                param($node) $node -is [System.Management.Automation.Language.IfStatementAst]
            }, $true) | Where-Object {
                $_.Clauses.Count -eq 1 -and
                $_.Extent.Text.Contains('$explanation.Current.Name') -and
                $_.Clauses[0].Item1.Extent.Text.Contains('$expectedExplanation')
            })
            $explanationCondition = if ($explanationThrow.Count -eq 1 -and
                $explanationThrow[0].Clauses[0].Item1.PipelineElements.Count -eq 1) {
                    $explanationThrow[0].Clauses[0].Item1.PipelineElements[0].Expression
                }
            if ($explanationThrow.Count -ne 1 -or
                -not ($block.Statements -contains $explanationThrow[0]) -or
                $explanationThrow[0].Clauses[0].Item2.Statements.Count -ne 1 -or
                -not ($explanationThrow[0].Clauses[0].Item2.Statements[0] -is [System.Management.Automation.Language.ThrowStatementAst]) -or
                -not ($explanationCondition -is [System.Management.Automation.Language.BinaryExpressionAst]) -or
                $explanationCondition.Operator -ne [System.Management.Automation.Language.TokenKind]::Cne -or
                $explanationCondition.Left.Extent.Text.Trim() -cne '$explanation.Current.Name' -or
                $explanationCondition.Right.Extent.Text.Trim() -cne '$expectedExplanation') {
                throw 'Explanation condition must be a direct statement with the exact -cne check and exactly one ThrowStatementAst.'
            }

            $memoryCne = @($block.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.BinaryExpressionAst] -and
                    $node.Operator -eq [System.Management.Automation.Language.TokenKind]::Cne
            }, $true) | Where-Object {
                $_.Extent.Text.Contains('.Current.Name') -and
                $_.Right.Extent.Text.Contains('$expectedMemory')
            })
            if ($memoryCne.Count -ne 1) { throw 'Memory -cne comparison is missing or mutated.' }
            $memoryThrow = @($block.FindAll({
                param($node) $node -is [System.Management.Automation.Language.IfStatementAst]
            }, $true) | Where-Object {
                $_.Clauses.Count -eq 1 -and
                $_.Extent.Text.Contains('$memory.Current.Name') -and
                $_.Clauses[0].Item1.Extent.Text.Contains('$expectedMemory')
            })
            $memoryCondition = if ($memoryThrow.Count -eq 1 -and
                $memoryThrow[0].Clauses[0].Item1.PipelineElements.Count -eq 1) {
                    $memoryThrow[0].Clauses[0].Item1.PipelineElements[0].Expression
                }
            if ($memoryThrow.Count -ne 1 -or
                -not ($block.Statements -contains $memoryThrow[0]) -or
                $memoryThrow[0].Clauses[0].Item2.Statements.Count -ne 1 -or
                -not ($memoryThrow[0].Clauses[0].Item2.Statements[0] -is [System.Management.Automation.Language.ThrowStatementAst]) -or
                -not ($memoryCondition -is [System.Management.Automation.Language.BinaryExpressionAst]) -or
                $memoryCondition.Operator -ne [System.Management.Automation.Language.TokenKind]::Cne -or
                $memoryCondition.Left.Extent.Text.Trim() -cne '$memory.Current.Name' -or
                $memoryCondition.Right.Extent.Text.Trim() -cne '$expectedMemory') {
                throw 'Memory condition must be a direct statement with the exact -cne check and exactly one ThrowStatementAst.'
            }

            $positions = [ordered]@{}
            foreach ($pair in @(
                @('Title','retained-session reconnect consent title'),
                @('Layout','Assert-ConsentLayout ''Reconnect consent'''),
                @('Tone','Assert-ConsentTone ''Reconnect consent'''),
                @('Geometry','Assert-DialogGeometry ''Reconnect consent'''),
                @('Memory','ConsentFieldValue2'),
                @('Primary','Wait-ConsentPrimaryWithoutSessionFlyout ''Reconnect consent'''),
                @('Focus','Assert-FocusedId ''CloseButton'''),
                @('Close','Invoke-Button ''CloseButton'''),
                @('Read','Read-OwnedStatus $declinedMessage'),
                @('Calls','Assert-Calls 0 $startupTrace')
            )) {
                $positions[$pair[0]] = $block.Extent.Text.IndexOf($pair[1])
            }
            $ordered = @('Title','Layout','Tone','Geometry','Memory','Primary','Focus','Close','Read','Calls')
            for ($i = 1; $i -lt $ordered.Count; $i++) {
                if ($positions[$ordered[$i]] -le $positions[$ordered[$i - 1]]) {
                    throw "AltF statements are out of order at $($ordered[$i])."
                }
            }

            [pscustomobject]@{
                ExactGate = $true
                DirectStatements = $true
                Memory2048 = $true
                ExplanationCne = $true
                MemoryCne = $true
                FieldIndex = $true
            } | ConvertTo-Json -Compress
            """;

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(astScript));
        var startInfo = new ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(encoded);
        startInfo.Environment["PODWIN_HARNESS"] = harnessPath;

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("PowerShell AST pin could not start.");
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"PowerShell AST pin failed:\n{output}\n{error}");

        using var document = JsonDocument.Parse(output.Trim());
        var root = document.RootElement;
        foreach (var property in new[]
                 {
                     "ExactGate", "DirectStatements", "Memory2048",
                     "ExplanationCne", "MemoryCne", "FieldIndex"
                 })
            Assert.True(root.GetProperty(property).GetBoolean(), $"S-304-a pin failed: {property}");

        if (!runEmbeddedMutantAssertions)
            return;

        var sourceBeforeMutants = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var mutants = new Dictionary<string, (string Old, string New)>
        {
            ["X1-invert-gate"] = ("if ($Variant -eq 'AltF')", "if ($Variant -ne 'AltF')"),
            ["X2-or-true-gate"] = ("if ($Variant -eq 'AltF')", "if ($Variant -eq 'AltF' -or $true)"),
            ["X3-memory-1024"] = ("-f '2048'", "-f '1024'"),
            ["X4-explanation-ceq"] = ("-cne $expectedExplanation", "-ceq $expectedExplanation"),
            ["X5-remove-read-owned-status"] = (
                "                $null = Read-OwnedStatus $declinedMessage 'reconnect declined status'\n",
                ""),
            ["X6-remove-tone"] = (
                "                Assert-ConsentTone 'Reconnect consent'\n",
                ""),
            ["X7-layout-in-if0"] = (
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                if (0) { Assert-ConsentLayout 'Reconnect consent' 'PodWin' }\n"),
            ["X8-tone-in-empty-try"] = (
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                try { Assert-ConsentTone 'Reconnect consent' } catch { }\n"),
            ["X9-comment-primary-wait"] = (
                "                $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Reconnect consent'\n",
                "                # $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Reconnect consent'\n"),
            ["X10-focus-primary"] = (
                "Assert-FocusedId 'CloseButton'",
                "Assert-FocusedId 'PrimaryButton'"),
            ["X11-calls-1"] = (
                "Assert-Calls 0 $startupTrace",
                "Assert-Calls 1 $startupTrace"),
            ["X12-memory-field-1"] = (
                "By-Id 'ConsentFieldValue2'",
                "By-Id 'ConsentFieldValue1'"),
            ["X14-tone-in-while-false"] = (
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                while ($false) { Assert-ConsentTone 'Reconnect consent' }\n"),
            ["Z1b-layout-foreach-empty"] = (
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                foreach ($skip in @()) { Assert-ConsentLayout 'Reconnect consent' 'PodWin' }\n"),
            ["Z2b-tone-uninvoked-scriptblock"] = (
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                $null = { Assert-ConsentTone 'Reconnect consent' }\n"),
            ["Z4-layout-early-return"] = (
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                if ($true) { return }\n                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n"),
            ["Z5-explanation-verbose-not-throw"] = (
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n",
                "                    Write-Verbose \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n"),
            ["Z6-memory-verbose-not-throw"] = (
                "                    throw \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n",
                "                    Write-Verbose \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n"),
            ["Z10-calls-never-called-function"] = (
                "                Assert-Calls 0 $startupTrace\n",
                "                function Skip-Calls { Assert-Calls 0 $startupTrace }\n"),
            ["ZSwitch-layout-switch-wrapper"] = (
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                switch (0) { 1 { Assert-ConsentLayout 'Reconnect consent' 'PodWin' } }\n"),
            ["ZDo-tone-do-wrapper"] = (
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                do { Assert-ConsentTone 'Reconnect consent' } while ($false)\n")
        };

        foreach (var mutant in mutants)
        {
            var mutated = sourceBeforeMutants.Replace(mutant.Value.Old, mutant.Value.New, StringComparison.Ordinal);
            Assert.NotEqual(original, mutated);
            var mutantPath = Path.Combine(
                Path.GetTempPath(),
                $"PodWin-S304-{Guid.NewGuid():N}.ps1");
            try
            {
                File.WriteAllText(mutantPath, mutated);
                var result = await RunSessionFlyoutAstPinAsync(mutantPath, astScript);
                Assert.True(result.ExitCode != 0 || result.Output.IndexOf("\"ExactGate\":true",
                    StringComparison.Ordinal) < 0,
                    $"{mutant.Key} survived.");
            }
            finally
            {
                File.Delete(mutantPath);
            }
        }
    }

    [Theory]
    [InlineData("Z1b-layout-foreach-empty")]
    [InlineData("Z2b-tone-uninvoked-scriptblock")]
    [InlineData("Z4-layout-early-return")]
    [InlineData("Z10-calls-never-called-function")]
    [InlineData("Z5-explanation-verbose-not-throw")]
    [InlineData("Z6-memory-verbose-not-throw")]
    [InlineData("ZSwitch-layout-switch-wrapper")]
    [InlineData("ZDo-tone-do-wrapper")]
    [InlineData("Y1i-tone-if-assignment")]
    [InlineData("Y2i-tone-scriptblock-pipeline")]
    [InlineData("Y3i-tone-array-subexpression")]
    [InlineData("Y4i-tone-while-assignment")]
    [InlineData("Y5i-layout-for-assignment")]
    [InlineData("Y10i-calls-foreach-object")]
    [InlineData("R4-explanation-if-false-wrapper")]
    [InlineData("R5-explanation-try-catch-wrapper")]
    [InlineData("R6-memory-uninvoked-scriptblock")]
    [InlineData("R7-trap-first-statement")]
    public async Task RetainedReusableReconnectCancelRejectsAstWrapperTheoryRows(string mutation)
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var mutated = mutation switch
        {
            "Z1b-layout-foreach-empty" => source.Replace(
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                foreach ($skip in @()) { Assert-ConsentLayout 'Reconnect consent' 'PodWin' }\n",
                StringComparison.Ordinal),
            "Z2b-tone-uninvoked-scriptblock" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                $null = { Assert-ConsentTone 'Reconnect consent' }\n",
                StringComparison.Ordinal),
            "Z4-layout-early-return" => source.Replace(
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                if ($true) { return }\n                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                StringComparison.Ordinal),
            "Z10-calls-never-called-function" => source.Replace(
                "                Assert-Calls 0 $startupTrace\n",
                "                function Skip-Calls { Assert-Calls 0 $startupTrace }\n",
                StringComparison.Ordinal),
            "Z5-explanation-verbose-not-throw" => source.Replace(
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n",
                "                    Write-Verbose \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n",
                StringComparison.Ordinal),
            "Z6-memory-verbose-not-throw" => source.Replace(
                "                    throw \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n",
                "                    Write-Verbose \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n",
                StringComparison.Ordinal),
            "ZSwitch-layout-switch-wrapper" => source.Replace(
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                switch (0) { 1 { Assert-ConsentLayout 'Reconnect consent' 'PodWin' } }\n",
                StringComparison.Ordinal),
            "ZDo-tone-do-wrapper" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                do { Assert-ConsentTone 'Reconnect consent' } while ($false)\n",
                StringComparison.Ordinal),
            "Y1i-tone-if-assignment" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                $null = if ($false) { Assert-ConsentTone 'Reconnect consent' }\n",
                StringComparison.Ordinal),
            "Y2i-tone-scriptblock-pipeline" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                Write-Output { Assert-ConsentTone 'Reconnect consent' } | Out-Null\n",
                StringComparison.Ordinal),
            "Y3i-tone-array-subexpression" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                $null = @({ Assert-ConsentTone 'Reconnect consent' })\n",
                StringComparison.Ordinal),
            "Y4i-tone-while-assignment" => source.Replace(
                "                Assert-ConsentTone 'Reconnect consent'\n",
                "                $null = while ($false) { Assert-ConsentTone 'Reconnect consent' }\n",
                StringComparison.Ordinal),
            "Y5i-layout-for-assignment" => source.Replace(
                "                Assert-ConsentLayout 'Reconnect consent' 'PodWin'\n",
                "                $null = for (;$false;) { Assert-ConsentLayout 'Reconnect consent' 'PodWin' }\n",
                StringComparison.Ordinal),
            "Y10i-calls-foreach-object" => source.Replace(
                "                Assert-Calls 0 $startupTrace\n",
                "                $null = @() | ForEach-Object { Assert-Calls 0 $startupTrace }\n",
                StringComparison.Ordinal),
            "R4-explanation-if-false-wrapper" => source.Replace(
                "                if ($explanation.Current.Name -cne $expectedExplanation) {\n" +
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n" +
                "                }\n",
                "                if ($false) {\n" +
                "                if ($explanation.Current.Name -cne $expectedExplanation) {\n" +
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n" +
                "                }\n" +
                "                }\n",
                StringComparison.Ordinal),
            "R5-explanation-try-catch-wrapper" => source.Replace(
                "                if ($explanation.Current.Name -cne $expectedExplanation) {\n" +
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n" +
                "                }\n",
                "                try {\n" +
                "                if ($explanation.Current.Name -cne $expectedExplanation) {\n" +
                "                    throw \"Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'.\"\n" +
                "                }\n" +
                "                } catch { }\n",
                StringComparison.Ordinal),
            "R6-memory-uninvoked-scriptblock" => source.Replace(
                "                if ($memory.Current.Name -cne $expectedMemory) {\n" +
                "                    throw \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n" +
                "                }\n",
                "                $null = {\n" +
                "                if ($memory.Current.Name -cne $expectedMemory) {\n" +
                "                    throw \"Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'.\"\n" +
                "                }\n" +
                "                }\n",
                StringComparison.Ordinal),
            "R7-trap-first-statement" => source.Replace(
                "            if ($Variant -eq 'AltF') {\n" +
                "                $null = Wait-ForUi {\n",
                "            if ($Variant -eq 'AltF') {\n" +
                "                trap { $null }\n" +
                "                $null = Wait-ForUi {\n",
                StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };
        Assert.NotEqual(source, mutated);

        var mutantPath = Path.Combine(
            Path.GetTempPath(),
            $"PodWin-S304-theory-{Guid.NewGuid():N}.ps1");
        try
        {
            File.WriteAllText(mutantPath, mutated);
            Exception? rejection = null;
            try
            {
                await VerifyRetainedReusableReconnectCancelPinsAsync(
                    mutantPath,
                    runEmbeddedMutantAssertions: false);
            }
            catch (Exception exception)
            {
                rejection = exception;
            }

            Assert.NotNull(rejection);
            Assert.Contains(
                "PowerShell AST pin failed:",
                rejection.Message,
                StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(mutantPath);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunSessionFlyoutAstPinAsync(
        string harnessPath,
        string astScript)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(astScript));
        var startInfo = new ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(encoded);
        startInfo.Environment["PODWIN_HARNESS"] = harnessPath;

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("PowerShell AST pin could not start.");
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, output, error);
    }

    public static IEnumerable<object[]> ActionTable()
    {
        yield return [
            "connected owned session offers CheckState, Disconnect and Terminate only",
            Input(connectedName: ownedName, connectedIsOwned: true, inventory: ContainerInventoryState.Ready,
                hasOwnedTarget: true, ownedState: SessionState.Running),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Disconnect },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "connected external session offers only Disconnect and no Terminate",
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready),
            new[] { SessionFlyoutAction.Disconnect },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "connected external session with a pending pick offers Switch before Disconnect",
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready,
                hasPendingSessionSwitch: true),
            new[] { SessionFlyoutAction.Switch, SessionFlyoutAction.Disconnect },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "connected owned session with a pending pick offers Switch before its owner actions",
            Input(connectedName: ownedName, connectedIsOwned: true, inventory: ContainerInventoryState.Ready,
                hasOwnedTarget: true, ownedState: SessionState.Running, hasPendingSessionSwitch: true),
            new[] { SessionFlyoutAction.Switch, SessionFlyoutAction.CheckState, SessionFlyoutAction.Disconnect },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "a pending pick is not switchable when the runtime is not ready",
            Input(connectedName: externalName, runtimeReady: false, hasPendingSessionSwitch: true),
            new[] { SessionFlyoutAction.Disconnect },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "a pending pick is not switchable after discovery fails",
            Input(connectedName: externalName, discoveryFailed: true, hasSuccessfulDiscovery: false,
                hasPendingSessionSwitch: true),
            new[] { SessionFlyoutAction.Disconnect, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "connected external session with failed discovery adds Discover for recovery",
            Input(connectedName: externalName, discoveryFailed: true, hasSuccessfulDiscovery: false),
            new[] { SessionFlyoutAction.Disconnect, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "not connected with a picked session and unknown retained state offers only Connect and Discover",
            Input(selectedSessionName: "dev", retainedSession: RetainedSessionProbeResult.Unknown),
            new[] { SessionFlyoutAction.Connect, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "not connected with a proven-Running owner and no pick offers Connect, CheckState and Terminate",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running),
            new[] { SessionFlyoutAction.Connect, SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "owner Running but its outcome is unknown withholds Connect and offers CheckState",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running, ownedOutcomeUnknown: true),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "owner Running with a failed flow withholds Connect and offers CheckState",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running, ownedFlowFailed: true),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "owner Stopped with no pick withholds Connect and offers CheckState",
            Input(hasOwnedTarget: true, ownedState: SessionState.Stopped),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "owner never checked with no pick withholds Connect and offers CheckState",
            Input(hasOwnedTarget: true, ownedState: SessionState.Unknown),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "nothing picked and no owner with unknown retained state offers only Discover",
            Input(retainedSession: RetainedSessionProbeResult.Unknown),
            new[] { SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "an exhausted retained probe offers CheckAgain before Discover",
            Input(retainedSession: RetainedSessionProbeResult.Unknown, retainedSessionProbeFailed: true),
            new[] { SessionFlyoutAction.CheckAgain, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "a validated retained owner hides Create and promotes Reconnect",
            Input(retainedSession: RetainedSessionProbeResult.Reusable),
            new[] { SessionFlyoutAction.Reconnect, SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "unusable retained data hides both lifecycle launch actions",
            Input(retainedSession: RetainedSessionProbeResult.Unusable),
            new[] { SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "not ready with a picked session offers only Discover",
            Input(selectedSessionName: "dev", runtimeReady: false),
            new[] { SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
        yield return [
            "not ready with an owner offers CheckState and Terminate but no Connect",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running, runtimeReady: false),
            new[] { SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover },
            new[] { SessionFlyoutAction.Terminate },
        ];
        yield return [
            "discovery not successful with a picked session offers only Discover",
            Input(selectedSessionName: "dev", discoveryFailed: true, hasSuccessfulDiscovery: false),
            new[] { SessionFlyoutAction.Discover },
            Array.Empty<SessionFlyoutAction>(),
        ];
    }

    [Theory]
    [MemberData(nameof(ActionTable))]
    public void ActionsShowExactlyTheApplicableActions(
        string label, SessionStatusInput input, SessionFlyoutAction[] primary, SessionFlyoutAction[] secondary)
    {
        var actions = SessionFlyoutActions.For(input);

        Assert.True(actions.Primary.SequenceEqual(primary), label);
        Assert.True(actions.Secondary.SequenceEqual(secondary), label);
        Assert.Equal(secondary.Contains(SessionFlyoutAction.Terminate), actions.IsVisible(SessionFlyoutAction.Terminate));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("dev", true)]
    public void UnsupportedOwnedSessionsHideCreateAndReconnectButPreserveReadActions(
        string? selectedSessionName, bool connectVisible)
    {
        var actions = SessionFlyoutActions.For(
            Input(selectedSessionName: selectedSessionName, ownedSessionsSupported: false));

        Assert.Equal(connectVisible, actions.IsVisible(SessionFlyoutAction.Connect));
        Assert.False(actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.True(actions.IsVisible(SessionFlyoutAction.Discover));
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.None, true, false, SessionStatusPrimaryAction.Create,
        "SessionStatusNone", null)]
    [InlineData(RetainedSessionProbeResult.Unknown, false, false, SessionStatusPrimaryAction.None,
        "FirstRunSessionCheckFailed", "FirstRunSessionCheckFailed")]
    [InlineData(RetainedSessionProbeResult.Reusable, false, true, SessionStatusPrimaryAction.Reconnect,
        "SessionStatusRetained", "SessionFlyoutRetainedSession")]
    [InlineData(RetainedSessionProbeResult.Unusable, false, false, SessionStatusPrimaryAction.None,
        "SessionStatusRetainedUnusable", "SessionStorageRetainedSessionUnusable")]
    public void RetainedProbeStateControlsActionsNoticeAndStatus(
        RetainedSessionProbeResult retainedSession, bool createVisible, bool reconnectVisible,
        SessionStatusPrimaryAction primaryAction, string statusKey, string? noticeKey)
    {
        var input = Input(
            retainedSession: retainedSession,
            retainedSessionProbeFailed: retainedSession == RetainedSessionProbeResult.Unknown);

        var state = SessionFlyoutState.Calculate(input, LocalizationTests.English);
        var summary = SessionStatusViewModel.Calculate(input, LocalizationTests.English);

        Assert.Equal(primaryAction, summary.PrimaryAction);
        Assert.Equal(createVisible, state.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.Equal(reconnectVisible, state.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.Equal(noticeKey is null ? null : LocalizationTests.English.GetString(noticeKey),
            state.StatusText);
        Assert.Equal(LocalizationTests.English.GetString(statusKey), summary.Text);
        if (retainedSession is RetainedSessionProbeResult.Reusable or RetainedSessionProbeResult.Unusable)
            Assert.Equal(summary.Text, state.Badge.Text);
    }

    [Fact]
    public void RetainedProbeCheckingAndFailedStatesNeverOfferCreate()
    {
        var checking = Input(
            retainedSession: RetainedSessionProbeResult.Unknown,
            retainedSessionProbeInFlight: true);
        var failed = Input(
            retainedSession: RetainedSessionProbeResult.Unknown,
            retainedSessionProbeFailed: true);

        var checkingSummary = SessionStatusViewModel.Calculate(checking, LocalizationTests.English);
        var failedSummary = SessionStatusViewModel.Calculate(failed, LocalizationTests.English);
        var checkingState = SessionFlyoutState.Calculate(checking, LocalizationTests.English);
        var failedState = SessionFlyoutState.Calculate(failed, LocalizationTests.English);

        Assert.Equal(LocalizationTests.English.GetString("FirstRunSessionChecking"), checkingSummary.Text);
        Assert.Equal(LocalizationTests.English.GetString("FirstRunSessionCheckFailed"), failedSummary.Text);
        Assert.Equal(SessionStatusPrimaryAction.None, checkingSummary.PrimaryAction);
        Assert.Equal(SessionStatusPrimaryAction.None, failedSummary.PrimaryAction);
        Assert.False(checkingState.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
        Assert.True(failedState.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
        Assert.False(checkingState.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(failedState.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(checkingState.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.False(failedState.Actions.IsVisible(SessionFlyoutAction.Reconnect));
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.Reusable, true, false)]
    [InlineData(RetainedSessionProbeResult.None, false, true)]
    public void RetainedProbeRecoveredStateReplacesUnknown(
        RetainedSessionProbeResult recovered, bool reconnectVisible, bool createVisible)
    {
        var unknown = SessionFlyoutState.Calculate(
            Input(
                retainedSession: RetainedSessionProbeResult.Unknown,
                retainedSessionProbeFailed: true),
            LocalizationTests.English);
        var result = SessionFlyoutState.Calculate(
            Input(retainedSession: recovered), LocalizationTests.English);

        Assert.True(unknown.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
        Assert.False(result.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
        Assert.Equal(reconnectVisible, result.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.Equal(createVisible, result.Actions.IsVisible(SessionFlyoutAction.Create));
    }

    [Fact]
    public void NoRetainedRecordNeverNamesReconnectAsApplicable()
    {
        var state = SessionFlyoutState.Calculate(
            Input(retainedSession: RetainedSessionProbeResult.None),
            LocalizationTests.English);

        Assert.Equal(
            [SessionFlyoutAction.Create, SessionFlyoutAction.Discover],
            state.Actions.Primary);
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Reconnect));
    }

    [Fact]
    public void EmptyPrivateRootShowsRemovalAsTheOnlySessionAction()
    {
        var input = Input(retainedSession: RetainedSessionProbeResult.EmptyPrivateRoot);

        var state = SessionFlyoutState.Calculate(input, LocalizationTests.English);
        var summary = SessionStatusViewModel.Calculate(input, LocalizationTests.English);

        Assert.Equal(
            [SessionFlyoutAction.RemoveEmptyRoot],
            state.Actions.Primary);
        Assert.Empty(state.Actions.Secondary);
        Assert.Equal(SessionStatusPrimaryAction.RemoveEmptyRoot, summary.PrimaryAction);
        Assert.Equal(
            LocalizationTests.English.GetString("SessionStatusEmptyPrivateRoot"),
            state.Badge.Text);
        Assert.Equal(
            LocalizationTests.English.GetString("SessionStorageEmptyPrivateRoot"),
            state.StatusText);
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.Reusable)]
    [InlineData(RetainedSessionProbeResult.Unusable)]
    public void RetainedStateDoesNotOverrideDiscoveryOrRuntimePrecedence(
        RetainedSessionProbeResult retainedSession)
    {
        var discoveryFailed = SessionStatusViewModel.Calculate(
            Input(retainedSession: retainedSession, discoveryFailed: true),
            LocalizationTests.English);
        var unavailable = SessionStatusViewModel.Calculate(
            Input(retainedSession: retainedSession, runtimeReady: false),
            LocalizationTests.English);
        var unknown = SessionStatusViewModel.Calculate(
            Input(retainedSession: retainedSession, hasSuccessfulDiscovery: false, runtimeReady: false),
            LocalizationTests.English);

        Assert.Equal(LocalizationTests.English.GetString("SessionStatusUnavailable"), discoveryFailed.Text);
        Assert.Equal(LocalizationTests.English.GetString("SessionStatusUnavailable"), unavailable.Text);
        Assert.Equal(LocalizationTests.English.GetString("SessionStatusWslcUnknown"), unknown.Text);
        Assert.Null(SessionFlyoutState.Calculate(
            Input(retainedSession: retainedSession, discoveryFailed: true),
            LocalizationTests.English).StatusText);
        Assert.Null(SessionFlyoutState.Calculate(
            Input(retainedSession: retainedSession, runtimeReady: false),
            LocalizationTests.English).StatusText);
        Assert.Null(SessionFlyoutState.Calculate(
            Input(retainedSession: retainedSession, hasSuccessfulDiscovery: false, runtimeReady: false),
            LocalizationTests.English).StatusText);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void RetainedProbeSkipsInFlightOperationsAndOwnedTargets(
        bool busy, bool hasOwnedTarget, bool expected)
    {
        Assert.Equal(expected, RetainedSessionProbePolicy.ShouldProbe(busy, hasOwnedTarget));
    }

    [Fact]
    public void RetainedProbeUnknownKeepsTheLastApplicableState()
    {
        foreach (var state in Enum.GetValues<RetainedSessionProbeResult>()
                     .Where(value => value != RetainedSessionProbeResult.Unknown))
            Assert.Equal(state, RetainedSessionProbePolicy.KeepLastOnUnknown(
                state, RetainedSessionProbeResult.Unknown));
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.Reusable)]
    [InlineData(RetainedSessionProbeResult.Unusable)]
    [InlineData(RetainedSessionProbeResult.None)]
    public async Task RetainedProbeBackoffStopsOnTerminalState(
        RetainedSessionProbeResult terminal)
    {
        var results = new Queue<RetainedSessionProbeResult>(
            [RetainedSessionProbeResult.Unknown, terminal]);
        var probes = 0;
        var delays = 0;

        var result = await RetainedSessionProbePolicy.ProbeWithBackoffAsync(
            _ =>
            {
                probes++;
                return Task.FromResult(results.Dequeue());
            },
            CancellationToken.None,
            (_, _) =>
            {
                delays++;
                return Task.CompletedTask;
            });

        Assert.Equal(terminal, result);
        Assert.Equal(2, probes);
        Assert.Equal(1, delays);
    }

    [Fact]
    public async Task RetainedProbeBackoffStopsOnCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var probes = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RetainedSessionProbePolicy.ProbeWithBackoffAsync(
                _ =>
                {
                    probes++;
                    return Task.FromResult(RetainedSessionProbeResult.Unknown);
                },
                cancellation.Token,
                (_, token) =>
                {
                    cancellation.Cancel();
                    return Task.Delay(Timeout.InfiniteTimeSpan, token);
                }));

        Assert.Equal(1, probes);
    }

    [Fact]
    public void RetainedProbeUsesProviderOutcomeAndRepairPath()
    {
        var storage = new ProviderProbeStorage();
        var request = new SessionCreationRequest("PodWin", 2, 2048);

        var result = RetainedSessionProbePolicy.Probe(storage, request);

        Assert.Equal(RetainedSessionProbeResult.Unusable, result.State);
        Assert.Equal("repair.json", result.RepairPath);
        Assert.Equal(1, storage.ProviderCalls);
        Assert.Equal(0, storage.FallbackCalls);
    }

    [Fact]
    public async Task RetainedProbeOutcomeBackoffStopsOnlyWhenKnown()
    {
        var outcomes = new Queue<RetainedSessionProbeOutcome>(
        [
            new(RetainedSessionProbeResult.Unknown, null),
            new(RetainedSessionProbeResult.Reusable, "ignored.json")
        ]);
        var delays = 0;

        var result = await RetainedSessionProbePolicy.ProbeWithBackoffAsync(
            _ => Task.FromResult(outcomes.Dequeue()),
            CancellationToken.None,
            (_, _) =>
            {
                delays++;
                return Task.CompletedTask;
            });

        Assert.Equal(RetainedSessionProbeResult.Reusable, result.State);
        Assert.Equal(1, delays);
    }

    [Fact]
    public void CancellationAppliesStatusOnlyWhileWindowRemainsOpen()
    {
        Assert.True(RetainedSessionProbePolicy.ShouldApplyStatusAfterCancellation(
            isClosing: false));
        Assert.False(RetainedSessionProbePolicy.ShouldApplyStatusAfterCancellation(
            isClosing: true));
    }

    [Fact]
    public void RetainedProbeLocksStorageAccess()
    {
        var source = SourceTree.Read(@"src\PodWin.App\PrivateSessionStorage.cs");
        var method = CompactSource(MethodBody(
            source, "public RetainedSessionProbeResult ProbeRetainedSession("));

        Assert.StartsWith(
            "lock(storageAccessGate){",
            method,
            StringComparison.Ordinal);
    }

    public static IEnumerable<object[]> BadgeTable()
    {
        yield return [
            "connected owned Running and ready reads as PodWin session",
            Input(connectedName: ownedName, connectedIsOwned: true, inventory: ContainerInventoryState.Ready,
                hasOwnedTarget: true, ownedState: SessionState.Running),
            "Connected · PodWin session", SessionStatusTone.Success,
        ];
        yield return [
            "connected external session reads with its own name",
            Input(connectedName: externalName, inventory: ContainerInventoryState.Ready),
            "Connected · External QA", SessionStatusTone.Success,
        ];
        yield return [
            "connected owned session with unknown state is flagged, not Connected",
            Input(connectedName: ownedName, connectedIsOwned: true, inventory: ContainerInventoryState.Ready,
                hasOwnedTarget: true, ownedState: SessionState.Unknown),
            "Connected · PodWin session (state unknown)", SessionStatusTone.Caution,
        ];
        yield return [
            "connected owned session that is Stopped is reported as stopped",
            Input(connectedName: ownedName, connectedIsOwned: true, inventory: ContainerInventoryState.Ready,
                hasOwnedTarget: true, ownedState: SessionState.Stopped),
            "Session stopped (connection stale)", SessionStatusTone.Caution,
        ];
        yield return [
            "detached owner proven Running by a consented check reads as Detached · Running",
            Input(hasOwnedTarget: true, ownedState: SessionState.Running),
            "Detached · Running", SessionStatusTone.Caution,
        ];
        yield return [
            "detached owner never checked is not claimed Running",
            Input(hasOwnedTarget: true, ownedState: SessionState.Unknown),
            "Detached · State not checked", SessionStatusTone.Caution,
        ];
        yield return [
            "detached owner with an unconfirmed outcome reads as state unknown",
            Input(hasOwnedTarget: true, ownedState: SessionState.Unknown, ownedOutcomeUnknown: true),
            "Detached · State unknown", SessionStatusTone.Caution,
        ];
        yield return [
            "detached owner Stopped reads as Detached · Stopped",
            Input(hasOwnedTarget: true, ownedState: SessionState.Stopped),
            "Detached · Stopped", SessionStatusTone.Neutral,
        ];
        yield return [
            "validated retained storage reads as available without claiming runtime state",
            Input(retainedSession: RetainedSessionProbeResult.Reusable),
            "Retained PodWin session available", SessionStatusTone.Caution,
        ];
        yield return [
            "unusable retained storage reads as requiring attention",
            Input(retainedSession: RetainedSessionProbeResult.Unusable),
            "Retained PodWin session data cannot be reused", SessionStatusTone.Caution,
        ];
        yield return [
            "no successful discovery yet reads as WSLc state unknown",
            Input(hasSuccessfulDiscovery: false, runtimeReady: false),
            "WSLc state unknown", SessionStatusTone.Neutral,
        ];
        yield return [
            "failed discovery reads as unavailable",
            Input(discoveryFailed: true, hasSuccessfulDiscovery: false),
            "WSLc unavailable", SessionStatusTone.Critical,
        ];
        yield return [
            "nothing connected or retained reads as Disconnected",
            Input(),
            "Disconnected", SessionStatusTone.Neutral,
        ];
    }

    [Theory]
    [MemberData(nameof(BadgeTable))]
    public void BadgeStatesOnlyWhatIsProven(string label, SessionStatusInput input, string text, SessionStatusTone tone)
    {
        var badge = SessionFlyoutState.CalculateBadge(input, LocalizationTests.English);

        Assert.True(badge.Text == text, $"{label}: got '{badge.Text}'");
        Assert.True(badge.Tone == tone, $"{label}: got {badge.Tone}");
    }

    [Fact]
    public void DisconnectButtonHasAutomationIdAndNameContainingItsVisibleLabel()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        var button = shell.Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == "DisconnectButton");

        Assert.Equal("DisconnectButton", (string?)button.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("ShellDisconnectButton", (string?)button.Attribute(xaml + "Uid"));

        var visible = LocalizationTests.English.GetString("ShellDisconnectButton.Content");
        var name = LocalizationTests.English.GetString("ShellDisconnectButton.AutomationProperties.Name");
        Assert.Contains(visible, name);
    }

    [Fact]
    public void RetainedSessionNoticeHasStableAutomationIdAndProgrammaticName()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        var notice = shell.Descendants().Single(e =>
            (string?)e.Attribute(xaml + "Name") == "RetainedSessionStatusText");
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var apply = MethodBody(source, "public void ApplyState(");

        Assert.Equal("RetainedSessionStatusText",
            (string?)notice.Attribute("AutomationProperties.AutomationId"));
        // The session status button announces the same change, so this line stays silent instead of repeating it.
        Assert.Null(notice.Attribute("AutomationProperties.LiveSetting"));
        Assert.Null(LiveRegionSource.Announces(notice));
        Assert.Contains(
            "AutomationProperties.SetName(parts.RetainedStatusText, state.StatusText ?? string.Empty);",
            apply, StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedProbeCheckAgainIsLocalizedAndAccessible()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        var button = shell.Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Name") == "CheckAgainButton");

        Assert.Equal("CheckAgainButton",
            (string?)button.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("SessionFlyoutCheckAgain", (string?)button.Attribute(xaml + "Uid"));
        Assert.Equal("1", (string?)button.Attribute("AccessKey"));
        Assert.Equal("Check again",
            LocalizationTests.English.GetString("SessionFlyoutCheckAgain.Content"));
        Assert.Equal("Check again for a retained PodWin session",
            LocalizationTests.English.GetString(
                "SessionFlyoutCheckAgain.AutomationProperties.Name"));
    }

    [Fact]
    public void PresenterRetainedProbeUsesTheRealShouldProbeDelegate()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(
            @"\(\)\s*=>\s*RetainedSessionProbePolicy\.ShouldProbe\(\s*" +
            @"sessionFlow\.IsBusy,\s*sessionFlow\.Target\s+is\s+not\s+null\s*\)\);",
            source);
    }

    [Fact]
    public void PresenterRetainedProbeUsesTheRealClosingDelegate()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(
            @"\(\)\s*=>\s*disposed\s*\|\|\s*callbacks\.IsClosing\(\),\s*" +
            @"action\s*=>\s*parts\.Root\.DispatcherQueue",
            source);
    }

    [Fact]
    public void PresenterRetainedProbeDispatchesStatusOnTheDispatcherQueue()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(
            @"action\s*=>\s*parts\.Root\.DispatcherQueue\.TryEnqueue\(\(\)\s*=>\s*action\(\)\),\s*" +
            @"\(\)\s*=>\s*RetainedSessionProbePolicy\.ShouldProbe",
            source);
    }

    [Fact]
    public void PresenterRetainedProbeRunsStorageWorkOnATask()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(
            @"retainedSessionProbeCoordinator\s*=\s*new\(\s*" +
            @"token\s*=>\s*Task\.Run\(\(\)\s*=>\s*\{",
            source);
    }

    [Fact]
    public void PresenterMapsCheckAgainActionToItsButton()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var apply = MethodBody(source, "public void ApplyState(");

        Assert.Matches(
            @"\(\s*SessionFlyoutAction\.CheckAgain,\s*parts\.CheckAgainButton\s*\)",
            apply);
    }

    [Fact]
    public void EmptyRootRemovalFailuresReachBoundaryAndAlwaysRefresh()
    {
        var presenterSource = SourceTree.Read(
            @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var windowSource = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var remove = MethodBody(presenterSource,
            "public async Task RemoveEmptySessionRootAsync()");
        var firstRun = MethodBody(windowSource,
            "private async void FirstRunSessionAction_Click(");
        var operation = MethodBody(windowSource,
            "private async Task RunOperationAsync(");

        Assert.DoesNotMatch(@"\bcatch\b", remove);
        Assert.Contains("await callbacks.RunOperationAsync(token =>", remove,
            StringComparison.Ordinal);
        var removalOperation = MethodBody(remove, "await callbacks.RunOperationAsync(token =>");
        Assert.Contains("remover.RemoveEmptyPrivateSessionRoot();", removalOperation,
            StringComparison.Ordinal);
        var finallyAt = remove.IndexOf("finally", StringComparison.Ordinal);
        var removalAt = remove.IndexOf("remover.RemoveEmptyPrivateSessionRoot();",
            StringComparison.Ordinal);
        var refreshAt = remove.IndexOf(
            "await RefreshRetainedSessionAsync(callbacks.LifetimeToken);",
            StringComparison.Ordinal);
        Assert.True(finallyAt >= 0, "Removal must use a finally block.");
        Assert.True(removalAt < finallyAt,
            "Removal must run inside the guarded operation before finally.");
        Assert.True(refreshAt > finallyAt, "Refresh must run from the removal finally block.");
        Assert.Matches(
            @"private async void RemoveEmptySessionRoot_Click\([^)]*\)\s*=>\s*await RemoveEmptySessionRootAsync\(\);",
            presenterSource);
        Assert.Contains("await sessionFlyout.RemoveEmptySessionRootAsync();", firstRun);
        Assert.Contains("operation => RunOperationAsync(operation),", windowSource);
        Assert.Contains("OperationErrorBoundary.RunAsync", operation);
    }

    [Fact]
    public void DisconnectClickOnlyClearsTheLocalConnection()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var presenterSource = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var click = MethodBody(presenterSource, "private void Disconnect_Click(");
        var body = MethodBody(source, "private void DisconnectSession()");
        var presenter = MethodBody(presenterSource, "public void DisconnectFromFlyout()");

        Assert.Contains("DisconnectFromFlyout();", click);
        Assert.Contains("DisconnectFlow.RunAsync(DisconnectQuestion(), Disconnect)", presenter);
        Assert.Contains("ClearConnection();", body);
        Assert.DoesNotContain("SessionPicker.SelectedItem", body, StringComparison.Ordinal);
        Assert.DoesNotMatch(
            @"\b(RunOperationAsync|Stop|Terminate|Consent|Create|Discover|Destroy|Start|Reconnect|Confirm|Dialog)\w*\s*\(",
            body);
    }

    [Fact]
    public void PickerKeepsTheCurrentConnectionUntilASeparateAcceptedSwitch()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var selection = MethodBody(
            SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"),
            "private void Picker_SelectionChanged(");
        var confirmation = MethodBody(source,
            "async Task<bool> IConnectionDialogs.ConfirmConnectionAsync(");

        Assert.Contains(
            "callbacks.ConnectedSession() is null && !callbacks.IsBusy()", selection);
        Assert.Contains("parts.Picker.SelectedItem is not SessionPickerItem", selection);
        Assert.Equal(1, Regex.Count(selection, @"callbacks\.ClearConnection\(\);"));
        Assert.Contains("callbacks.ShowDisconnectedSelectionNotice();", selection);
        Assert.Contains("SessionConsentText.ConnectOrSwitch", confirmation);
        Assert.Contains("sessionFlyout.SelectConnectedSession(connectedSession);", confirmation);
        Assert.Contains("ClearConnection();", confirmation);
    }

    [Fact]
    public void SessionPickerHasOneSynchronizationWriterAndFlyoutOpenNeverDiscovers()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var flyoutOpen = MethodBody(presenter, "private void Flyout_Opened(");
        var sync = MethodBody(presenter, "private void Select(");
        var disconnect = MethodBody(presenter, "private void Disconnect()");

        Assert.DoesNotContain("SessionPicker.ItemsSource", window, StringComparison.Ordinal);
        Assert.DoesNotContain("ShellSessionsNone", window, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(presenter, @"parts\.Picker\.ItemsSource\s*="));
        Assert.Contains("parts.Picker.ItemsSource = items;", sync);
        Assert.Contains("SessionPickerItem.Build(", sync);
        Assert.Contains("sessionFlow.ExternalSessions", sync);
        Assert.DoesNotContain("Discover", flyoutOpen, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyDiscoveredSessions", flyoutOpen, StringComparison.Ordinal);
        Assert.DoesNotContain("RefreshExternalSessions", flyoutOpen, StringComparison.Ordinal);
        Assert.Contains("Select(null);", disconnect);
        Assert.Contains("callbacks.Disconnect();", disconnect);
    }

    [Fact]
    public void MainWindowPinsSessionPickerDiscoveryTransitions()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var discover = CompactSource(MethodBody(window, "private async Task DiscoverAsync()"));
        var operation = CompactSource(MethodBody(window,
            "private async Task RunOperationAsync(Func<CancellationToken, Task> operation"));

        Assert.Contains(
            "viewModel.EnvironmentPage.ApplyDiscovery(null);sessionFlow.BeginDiscovery();" +
            "SetRuntimeVersion(null);discoveryFailed=false;discoveryInProgress=true;",
            discover, StringComparison.Ordinal);
        Assert.Matches(
            @"if\(discovery\|\|exisRuntimePrerequisiteException\)discoveryFailed=true;" +
            @"if\(discovery\)\{sessionFlow\.FailDiscovery\(\);SetRuntimeVersion\(null\);" +
            @"viewModel\.EnvironmentPage\.ApplyDiscovery\(null,failed:true,",
            operation);
    }

    [Fact]
    public void SessionPickerUsesTheViewModelForSingleOwnerGatingAndEmptyProjection()
    {
        var windowXaml = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml");
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Contains(
            "IsEnabled=\"{x:Bind sessionFlow.SessionPickerIsEnabled, Mode=OneWay}\"",
            windowXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SessionPickerEmptyPlaceholder", windowXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SessionPickerEmptyVisibility", window, StringComparison.Ordinal);
        var picker = XDocument.Parse(windowXaml).Descendants()
            .Single(element => (string?)element.Attribute(xaml + "Name") == "SessionPicker");
        var wrapper = Assert.Single(picker.Ancestors(), element => element.Name.LocalName == "ContentControl");
        Assert.Equal("False", (string?)wrapper.Attribute("IsTabStop"));
        Assert.DoesNotContain("SessionPicker.IsEnabled", window, StringComparison.Ordinal);
        Assert.Contains("sessionFlow.SetCanUseRuntime(canUseRuntime);", window, StringComparison.Ordinal);
    }

    [Fact]
    public void FlyoutEventWiringAndLifecycleStayOutOfWindowCodeBehind()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));
        foreach (var name in new[]
        {
            "SessionPicker", "ConnectButton", "SwitchSessionButton", "ObserveOwnedSessionButton",
            "DisconnectButton", "CreateOwnedSessionButton", "ReconnectOwnedSessionButton",
            "CheckAgainButton", "DiscoverButton", "TerminateOwnedSessionButton"
        })
        {
            var control = shell.Descendants().Single(element =>
                (string?)element.Attribute(xaml + "Name") == name);
            Assert.Null(control.Attribute("Click"));
            Assert.Null(control.Attribute("SelectionChanged"));
        }

        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        Assert.DoesNotMatch(
            @"\b(?:SessionPicker_SelectionChanged|CreateOwnedSession_Click|ReconnectOwnedSession_Click|" +
            @"ObserveOwnedSession_Click|TerminateOwnedSession_Click)\b", window);
        Assert.Contains("parts.Picker.SelectionChanged += Picker_SelectionChanged;", presenter,
            StringComparison.Ordinal);
        Assert.Contains("sessionFlow.PropertyChanged += SessionFlow_PropertyChanged;", presenter,
            StringComparison.Ordinal);
        Assert.Contains("parts.Picker.SelectionChanged -= Picker_SelectionChanged;", presenter,
            StringComparison.Ordinal);
        Assert.Contains("sessionFlow.PropertyChanged -= SessionFlow_PropertyChanged;", presenter,
            StringComparison.Ordinal);
        Assert.Contains("parts.CheckAgainButton.Click += CheckAgain_Click;", presenter,
            StringComparison.Ordinal);
        Assert.Contains("parts.CheckAgainButton.Click -= CheckAgain_Click;", presenter,
            StringComparison.Ordinal);
        Assert.Matches(
            @"private async void CheckAgain_Click\([^)]*\)\s*=>\s*" +
            @"await CheckAgainAsync\(\);",
            presenter);
        Assert.Contains("sessionFlyout.Dispose();", window, StringComparison.Ordinal);
    }

    [Fact]
    public void AwaitingConsentPropertyReactionReappliesSessionStatus()
    {
        Assert.Equal(
            SessionFlowPropertyReaction.ApplySessionStatus,
            SessionFlyoutPresenterPolicy.ReactionFor(
                nameof(SessionLaunchFlowViewModel.IsAwaitingConsent)));
    }

    [Theory]
    [InlineData(nameof(SessionLaunchFlowViewModel.IsBusy))]
    [InlineData(nameof(SessionLaunchFlowViewModel.FlowState))]
    [InlineData(nameof(SessionLaunchFlowViewModel.State))]
    [InlineData(nameof(SessionLaunchFlowViewModel.StatusText))]
    [InlineData(nameof(SessionLaunchFlowViewModel.RecoveryText))]
    [InlineData(null)]
    [InlineData("Unknown")]
    public void OtherSessionPropertiesKeepTheControlUpdateReaction(string? propertyName)
    {
        Assert.Equal(
            SessionFlowPropertyReaction.UpdateControls,
            SessionFlyoutPresenterPolicy.ReactionFor(propertyName));
    }

    [Fact]
    public void ApplicableCheckAgainCanNeverBeVisibleAndDisabled()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var update = MethodBody(source, "private void UpdateControls()");

        Assert.Contains("CheckAgainButton.IsEnabled = canUseRuntime;", update,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "CheckAgainButton.IsEnabled = canUseRuntime &&",
            update,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, "FirstRunSessionChecking", FirstRunSessionSetupState.Checking)]
    [InlineData(false, true, "FirstRunSessionCheckFailed", FirstRunSessionSetupState.CheckFailed)]
    [InlineData(false, false, "FirstRunSessionChecking", FirstRunSessionSetupState.Checking)]
    [InlineData(true, true, "FirstRunSessionChecking", FirstRunSessionSetupState.Checking)]
    public void FlyoutAndFirstRunAgreeOnUnknownRetainedProbeState(
        bool inFlight, bool failed, string resourceKey, FirstRunSessionSetupState expectedFirstRun)
    {
        var input = Input(
            retainedSession: RetainedSessionProbeResult.Unknown,
            retainedSessionProbeInFlight: inFlight,
            retainedSessionProbeFailed: failed);
        var expected = LocalizationTests.English.GetString(resourceKey);

        var summary = SessionStatusViewModel.Calculate(input, LocalizationTests.English);
        var state = SessionFlyoutState.Calculate(input, LocalizationTests.English);
        var firstRun = FirstRunSetupViewModel.FromRetainedProbe(
            RetainedSessionProbeResult.Unknown, inFlight, failed);

        Assert.Equal(expected, summary.Text);
        Assert.Equal(expected, state.Badge.Text);
        Assert.Equal(expected, state.StatusText);
        Assert.Equal(expectedFirstRun, firstRun);
        Assert.Equal(failed && !inFlight,
            state.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Create));
    }

    [Fact]
    public void PendingSwitchKeepsConnectedStatusButPromotesSwitchAsThePrimaryAction()
    {
        var input = Input(
            connectedName: externalName,
            inventory: ContainerInventoryState.Ready,
            selectedSessionName: ownedName,
            hasPendingSessionSwitch: true);

        var summary = SessionStatusViewModel.Calculate(input, LocalizationTests.English);
        var state = SessionFlyoutState.Calculate(input, LocalizationTests.English);

        Assert.Equal("Connected · External QA", summary.Text);
        Assert.Equal(SessionStatusPrimaryAction.Switch, summary.PrimaryAction);
        Assert.Equal(
            [SessionFlyoutAction.Switch, SessionFlyoutAction.Disconnect],
            state.Actions.Primary);
    }

    [Theory]
    [InlineData(null, false, SessionCapability.None)]
    [InlineData(externalName, false, SessionCapability.External)]
    [InlineData(ownedName, true, SessionCapability.Owned)]
    public void CapabilityLabelsOnlyProvenConnectedSessions(
        string? connectedName, bool connectedIsOwned, SessionCapability expected)
    {
        var state = SessionFlyoutState.Calculate(
            Input(connectedName: connectedName, connectedIsOwned: connectedIsOwned),
            LocalizationTests.English);

        Assert.Equal(expected, state.Capability);
        Assert.Equal(expected switch
        {
            SessionCapability.External => "External · Read-only",
            SessionCapability.Owned => "PodWin-owned",
            _ => null
        }, state.CapabilityText);
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.None, false, "SessionFlyoutGuidanceExternalCreate")]
    [InlineData(RetainedSessionProbeResult.Unknown, false, "SessionFlyoutGuidanceExternalCheck")]
    [InlineData(RetainedSessionProbeResult.Reusable, false, "SessionFlyoutGuidanceExternalReconnect")]
    [InlineData(RetainedSessionProbeResult.Unusable, false, "SessionFlyoutGuidanceExternalUnusable")]
    [InlineData(RetainedSessionProbeResult.None, true, "SessionFlyoutGuidanceOwned")]
    public void ExternalConnectionGuidanceCoversEveryOwnedSessionPath(
        RetainedSessionProbeResult retained, bool hasOwnedTarget, string resourceKey)
    {
        var input = Input(
            connectedName: externalName,
            retainedSession: retained,
            hasOwnedTarget: hasOwnedTarget);

        Assert.Equal(
            LocalizationTests.English.GetString(resourceKey),
            SessionFlyoutState.CalculateGuidance(input, LocalizationTests.English));
    }

    [Theory]
    [InlineData(true, "Confirmation declined. PodWin did not start, read, or stop anything.", false)]
    [InlineData(false, "Running", false)]
    [InlineData(false, "Stopped", false)]
    [InlineData(false, "Confirmation declined. PodWin did not start, read, or stop anything.", true)]
    [InlineData(false, "The session request finished, but PodWin has not read its state. Choose Check state to confirm whether it is running.", true)]
    public void OwnedStatusLineHidesOnlyIdleAndBareStateMessages(
        bool flowIdle, string status, bool visible)
    {
        Assert.Equal(
            visible,
            SessionFlyoutState.ShowsOwnedStatusLine(
                flowIdle, status, LocalizationTests.English));
    }

    [Fact]
    public void StoppedOwnedSessionUsesRetentionGuidanceInsteadOfTheBareStateLine()
    {
        var guidance = LocalizationTests.English.GetString("OwnedSessionStoppedGuidance");
        Assert.Equal(
            "PodWin keeps this stopped session until you close PodWin, and its disks are retained. Reopen PodWin and choose Reconnect to use it again.",
            guidance);

        Assert.Equal(
            guidance,
            SessionFlyoutState.OwnedStatusLine(
                flowIdle: false,
                SessionState.Stopped,
                LocalizationTests.English.GetString("OwnedSessionStateStopped"),
                LocalizationTests.English));
        Assert.Null(SessionFlyoutState.OwnedStatusLine(
            flowIdle: false,
            SessionState.Running,
            LocalizationTests.English.GetString("OwnedSessionStateRunning"),
            LocalizationTests.English));
        const string declined = "Confirmation declined. PodWin did not start, read, or stop anything.";
        Assert.Equal(
            declined,
            SessionFlyoutState.OwnedStatusLine(
                flowIdle: false,
                SessionState.Stopped,
                declined,
                LocalizationTests.English));
    }

    [Fact]
    public void GuidanceAndCapabilityAreLimitedToTheirApplicableConnections()
    {
        var disconnected = Input(retainedSession: RetainedSessionProbeResult.Reusable);
        var owned = Input(
            connectedName: ownedName,
            connectedIsOwned: true,
            hasOwnedTarget: true);

        Assert.Null(SessionFlyoutState.CalculateGuidance(disconnected, LocalizationTests.English));
        Assert.Null(SessionFlyoutState.CalculateGuidance(owned, LocalizationTests.English));
        var external = SessionFlyoutState.Calculate(
            Input(connectedName: externalName), LocalizationTests.English);
        Assert.Equal(
            "Connected · External QA. External · Read-only",
            external.BadgeAutomationName);
        var ownedState = SessionFlyoutState.Calculate(
            Input(
                connectedName: ownedName,
                connectedIsOwned: true,
                inventory: ContainerInventoryState.Ready),
            LocalizationTests.English);
        Assert.Equal(
            "Connected · PodWin session. PodWin-owned",
            ownedState.BadgeAutomationName);
    }

    [Fact]
    public void FlyoutDeclaresLocalizedCapabilityAndGuidanceRegions()
    {
        var shell = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml"));

        var capability = shell.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionCapabilityText");
        var guidance = shell.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionFlyoutGuidance");
        Assert.Contains(
            capability.Ancestors(), element =>
                (string?)element.Attribute("Style") == "{StaticResource PodWinPillStyle}");
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)capability.Attribute("Style"));
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)guidance.Attribute("Style"));
        Assert.Equal("Wrap", (string?)guidance.Attribute("TextWrapping"));
        Assert.Contains(
            guidance.AncestorsAndSelf(), element =>
                element.Elements().Any(child =>
                    child.Name.LocalName == "Rectangle" &&
                    (string?)child.Attribute("Fill") == "{ThemeResource DividerStrokeColorDefaultBrush}"));
    }

    [Fact]
    public void FlyoutNoLongerHostsGuideOrSetupLinks()
    {
        var shell = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml");

        Assert.DoesNotMatch(@"\bUserGuideLink\b|\bSetupLink\b", shell);
    }

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Signature not found: {signature}");
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0)
                return source[(open + 1)..i];
        }
        throw new InvalidOperationException($"Unterminated method body: {signature}");
    }

    private static string StripComments(string source) => Regex.Replace(
        Regex.Replace(source, @"//.*?$", string.Empty, RegexOptions.Multiline),
        @"/\*.*?\*/",
        string.Empty,
        RegexOptions.Singleline);

    private static string CompactSource(string source) =>
        Regex.Replace(StripComments(source), @"\s+", string.Empty);

    private static SessionStatusInput Input(
        string? connectedName = null,
        bool connectedIsOwned = false,
        ContainerInventoryState inventory = ContainerInventoryState.Unknown,
        string? selectedSessionName = null,
        bool hasOwnedTarget = false,
        SessionState ownedState = SessionState.Unknown,
        SessionStatusOperation operation = SessionStatusOperation.None,
        bool ownedOutcomeUnknown = false,
        bool ownedFlowFailed = false,
        bool discoveryInProgress = false,
        bool discoveryFailed = false,
        bool runtimeReady = true,
        bool hasSuccessfulDiscovery = true,
        bool ownedSessionsSupported = true,
        RetainedSessionProbeResult retainedSession = RetainedSessionProbeResult.None,
        bool hasPendingSessionSwitch = false,
        bool retainedSessionProbeInFlight = false,
        bool retainedSessionProbeFailed = false) =>
        new(
            connectedName,
            connectedIsOwned,
            inventory,
            selectedSessionName,
            hasOwnedTarget,
            ownedState,
            operation,
            ownedOutcomeUnknown,
            ownedFlowFailed,
            discoveryInProgress,
            discoveryFailed,
            runtimeReady,
            hasSuccessfulDiscovery,
            ownedSessionsSupported,
            retainedSession,
            hasPendingSessionSwitch,
            retainedSessionProbeInFlight,
            retainedSessionProbeFailed);

    private sealed class ProviderProbeStorage : ISessionStorage, IRetainedSessionProbeProvider
    {
        public int ProviderCalls { get; private set; }
        public int FallbackCalls { get; private set; }

        public ISessionStorageLease CreateNew(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request)
        {
            FallbackCalls++;
            return RetainedSessionProbeResult.None;
        }

        public RetainedSessionProbeOutcome ProbeRetainedSessionWithRepairPath(
            SessionCreationRequest request)
        {
            ProviderCalls++;
            return new(RetainedSessionProbeResult.Unusable, "repair.json");
        }
    }
}
