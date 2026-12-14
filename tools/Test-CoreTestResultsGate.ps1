[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$gate = Join-Path $PSScriptRoot 'Test-CoreTestResults.ps1'
$root = Split-Path $PSScriptRoot -Parent
$scratch = Join-Path ([IO.Path]::GetTempPath()) "PodWin-CoreEvidence-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory | Out-Null
function Assert([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
function Expect-Failure([scriptblock]$Action, [string]$Expected) {
    $failure = $null
    try { & $Action | Out-Null }
    catch { $failure = $_.Exception.Message }
    Assert ($failure -and $failure.Contains($Expected)) "Expected rejection '$Expected'; got '$failure'."
}
$valid = @'
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results><UnitTestResult outcome="Passed" /><UnitTestResult outcome="Passed" /></Results>
  <ResultSummary outcome="Completed">
    <Counters total="2" executed="2" passed="2" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
  </ResultSummary>
</TestRun>
'@
# Mirrors the pinned xunit 2.9.3 / runner 4.0.1 TRX with machine, user, path, time, and GUID details
# removed: an explicit skip is a NotExecuted row that total counts but executed and notExecuted do not.
function New-Trx([int]$Total, [int]$Executed, [int]$Passed, [int]$NotExecuted, [string[]]$Outcomes) {
    $rows = foreach ($outcome in $Outcomes) {
        if ($outcome -ceq 'NotExecuted') {
            '<UnitTestResult outcome="NotExecuted"><Output><ErrorInfo><Message>Explicit xUnit skip.</Message></ErrorInfo></Output></UnitTestResult>'
        }
        else { "<UnitTestResult outcome=""$outcome"" />" }
    }
    $warning = if ($Outcomes -ccontains 'NotExecuted') {
        '<RunInfos><RunInfo outcome="Warning"><Text>Explicit xUnit skip [SKIP]</Text></RunInfo></RunInfos>'
    }
    @"
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>$($rows -join '')</Results>
  <ResultSummary outcome="Completed">
    <Counters total="$Total" executed="$Executed" passed="$Passed" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="$NotExecuted" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
    $warning
  </ResultSummary>
</TestRun>
"@
}
$realMixed = New-Trx 2 1 1 0 'NotExecuted', 'Passed'
$realSkippedOnly = New-Trx 1 0 0 0 'NotExecuted'
try {
    $path = Join-Path $scratch 'core-x64.trx'
    Expect-Failure { & $gate -Path $path } 'evidence is missing'
    Set-Content -LiteralPath $path -Value $valid
    $output = & $gate -Path $path
    Assert ($output -ceq 'Core TRX verified: total=2, executed=2, passed=2, failed=0, notExecuted=0, skipped=0.') 'Valid counters were not reported.'
    $accepted = @(
        @{ Name = 'real pass with explicit skip'; Xml = $realMixed; Expected = 'Core TRX verified: total=2, executed=1, passed=1, failed=0, notExecuted=0, skipped=1.' }
        @{ Name = 'several explicit skips'; Xml = (New-Trx 4 1 1 0 'NotExecuted', 'Passed', 'NotExecuted', 'NotExecuted'); Expected = 'Core TRX verified: total=4, executed=1, passed=1, failed=0, notExecuted=0, skipped=3.' }
        @{ Name = 'counted skip'; Xml = (New-Trx 3 2 2 1 'Passed', 'Passed', 'NotExecuted'); Expected = 'Core TRX verified: total=3, executed=2, passed=2, failed=0, notExecuted=1, skipped=1.' }
    )
    foreach ($case in $accepted) {
        Set-Content -LiteralPath $path -Value $case.Xml
        Assert ((& $gate -Path $path) -ceq $case.Expected) "Unexpected evidence report: $($case.Name)."
        Write-Output "Accepted: $($case.Name)"
    }

    $zero = $valid.Replace('total="2" executed="2" passed="2"', 'total="0" executed="0" passed="0"').
        Replace('<UnitTestResult outcome="Passed" /><UnitTestResult outcome="Passed" />', '')
    $cases = @(
        @{ Name = 'malformed XML'; Xml = '<TestRun>'; Expected = 'malformed XML' }
        @{ Name = 'wrong namespace'; Xml = $valid.Replace('/TeamTest/2010', '/TeamTest/invalid'); Expected = 'one successful ResultSummary' }
        @{ Name = 'missing summary'; Xml = '<TestRun />'; Expected = 'one successful ResultSummary' }
        @{ Name = 'failed summary'; Xml = $valid.Replace('outcome="Completed"', 'outcome="Failed"'); Expected = 'one successful ResultSummary' }
        @{ Name = 'duplicate summary'; Xml = $valid.Replace('</TestRun>', '<ResultSummary outcome="Completed" /></TestRun>'); Expected = 'one successful ResultSummary' }
        @{ Name = 'missing counters'; Xml = [regex]::Replace($valid, '<Counters[^>]*/>', ''); Expected = 'one Counters element' }
        @{ Name = 'duplicate counters'; Xml = $valid.Replace('</ResultSummary>', '<Counters /></ResultSummary>'); Expected = 'one Counters element' }
        @{ Name = 'zero execution'; Xml = $zero; Expected = 'positive executed count' }
        @{ Name = 'unpassed execution'; Xml = $valid.Replace('passed="2"', 'passed="1"'); Expected = 'successful run' }
        @{ Name = 'inconsistent totals'; Xml = $valid.Replace('total="2"', 'total="3"'); Expected = 'results disagree' }
        @{ Name = 'missing results'; Xml = [regex]::Replace($valid, '<Results>.*</Results>', ''); Expected = 'results disagree' }
        @{ Name = 'failed result'; Xml = $valid.Replace('outcome="Passed"', 'outcome="Failed"'); Expected = 'results disagree' }
        @{ Name = 'DTD entity'; Xml = ('<!DOCTYPE TestRun [<!ENTITY x "y">]>' + $valid); Expected = 'malformed XML' }
        @{ Name = 'real skipped-only'; Xml = $realSkippedOnly; Expected = 'positive executed count' }
        @{ Name = 'counted skipped-only'; Xml = (New-Trx 1 0 0 1 'NotExecuted'); Expected = 'positive executed count' }
        @{ Name = 'total below executed'; Xml = (New-Trx 1 2 2 0 'Passed', 'Passed'); Expected = 'successful run' }
        @{ Name = 'total above result rows'; Xml = (New-Trx 3 1 1 0 'NotExecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'total below result rows'; Xml = (New-Trx 1 1 1 0 'NotExecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'notExecuted above skipped rows'; Xml = (New-Trx 2 1 1 2 'NotExecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'notExecuted below skipped rows'; Xml = (New-Trx 3 1 1 1 'NotExecuted', 'NotExecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'notExecuted without skipped rows'; Xml = (New-Trx 2 2 2 1 'Passed', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'skip substitutes for pass'; Xml = (New-Trx 2 1 1 0 'NotExecuted', 'NotExecuted'); Expected = 'results disagree' }
        @{ Name = 'skips replace executed passes'; Xml = (New-Trx 3 2 2 0 'NotExecuted', 'NotExecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'failed row beside passing counters'; Xml = (New-Trx 2 1 1 0 'Failed', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'unknown outcome row'; Xml = (New-Trx 2 1 1 0 'Inconclusive', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'outcome case'; Xml = (New-Trx 2 1 1 0 'notexecuted', 'Passed'); Expected = 'results disagree' }
        @{ Name = 'failed counter beside skip'; Xml = $realMixed.Replace('failed="0"', 'failed="1"'); Expected = 'successful run' }
        @{ Name = 'negative total'; Xml = $realMixed.Replace('total="2"', 'total="-1"'); Expected = "counter 'total'" }
        @{ Name = 'negative passed'; Xml = $realMixed.Replace('passed="1"', 'passed="-1"'); Expected = "counter 'passed'" }
        @{ Name = 'negative notExecuted'; Xml = $realMixed.Replace('notExecuted="0"', 'notExecuted="-1"'); Expected = "counter 'notExecuted'" }
    )
    foreach ($value in '', '-1', '1.5', 'NaN', '1e2', '+2', ' 2', '2147483648') {
        $cases += @{ Name = "invalid executed '$value'"; Xml = $valid.Replace('executed="2"', "executed=`"$value`""); Expected = "counter 'executed'" }
    }
    foreach ($name in 'failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted',
        'notRunnable', 'disconnected', 'warning', 'completed', 'inProgress', 'pending') {
        $cases += @{ Name = "unsuccessful $name"; Xml = $valid.Replace("$name=`"0`"", "$name=`"1`""); Expected = 'successful run' }
    }
    $cases += @{ Name = 'missing executed'; Xml = $valid.Replace(' executed="2"', ''); Expected = "counter 'executed'" }
    foreach ($case in $cases) {
        Set-Content -LiteralPath $path -Value $case.Xml
        Expect-Failure { & $gate -Path $path } $case.Expected
        Write-Output "Rejected: $($case.Name)"
    }

    # Execute the production run block with a fake dotnet, never a runtime or test process.
    $workflow = Get-Content -LiteralPath "$root\.github\workflows\build-and-test.yml" -Raw
    $match = [regex]::Match($workflow, '(?m)^      - name: Core and presentation contracts and bounded process behavior\r?\n        run: \|\r?\n(?<body>(?:          .*(?:\r?\n|$))+?)(?=^      - )')
    Assert $match.Success 'Core test workflow must expose its matrix run block.'
    $body = $match.Groups['body'].Value.Replace('${{ matrix.architecture }}', 'x64')
    $run = [scriptblock]::Create([regex]::Replace($body, '(?m)^          ', ''))
    Assert ($workflow.Contains('run: .\tools\Test-CoreTestResultsGate.ps1')) 'CI must run evidence regressions.'
    $project = [xml](Get-Content -LiteralPath "$root\tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj" -Raw)
    Assert ($project.Project.PropertyGroup.IsTestProject -ceq 'true') 'Core tests must be explicitly identified before restore.'
    New-Item "$scratch\tools", "$scratch\artifacts\test-results\x64" -ItemType Directory | Out-Null
    Copy-Item -LiteralPath $gate -Destination "$scratch\tools\Test-CoreTestResults.ps1"
    $script:reportXml = $null
    $script:testExitCode = 0
    function dotnet {
        $expected = @('test', 'tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj', '-c', 'Release', '--no-restore',
            '--blame-hang', '--blame-hang-timeout', '15m', '--blame-hang-dump-type', 'none',
            '--logger', 'trx;LogFileName=core-x64.trx', '--results-directory', 'artifacts\test-results\x64')
        Assert (($args -join '|') -ceq ($expected -join '|')) 'Production dotnet test arguments changed.'
        Assert (-not (Test-Path -LiteralPath 'artifacts\test-results\x64\core-x64.trx')) 'Previous Core TRX was not invalidated before dotnet.'
        if ($null -ne $script:reportXml) { Set-Content -LiteralPath 'artifacts\test-results\x64\core-x64.trx' -Value $script:reportXml }
        $global:LASTEXITCODE = $script:testExitCode
    }
    Push-Location $scratch
    try {
        $report = 'artifacts\test-results\x64\core-x64.trx'
        Set-Content -LiteralPath $report -Value $valid
        (Get-Item -LiteralPath $report).LastWriteTimeUtc = [datetime]::UtcNow.AddDays(-1)
        Set-Content -LiteralPath 'artifacts\test-results\x64\unrelated.trx' -Value 'preserve'
        Expect-Failure { & $run } 'evidence is missing'
        Assert (-not (Test-Path -LiteralPath $report)) 'Stale passing evidence survived a no-output run.'
        Assert ((Get-Content -LiteralPath 'artifacts\test-results\x64\unrelated.trx') -ceq 'preserve') 'Invalidation touched another report.'
        $script:reportXml = $valid
        & $run
        Assert ((Get-Content -LiteralPath $report -Raw).Trim() -ceq $valid.Trim()) 'Fresh report was not validated.'
        $script:testExitCode = 7
        Expect-Failure { & $run } 'Core tests failed with exit code 7'
        $script:testExitCode = 0
        $script:reportXml = $zero
        Expect-Failure { & $run } 'positive executed count'
        $script:reportXml = $realMixed
        & $run
        $script:reportXml = $realSkippedOnly
        Expect-Failure { & $run } 'positive executed count'
        Write-Output 'PASS: production caller rejects stale/absent/zero/skipped-only evidence and nonzero test exit; accepts fresh passing and pass-plus-skip results.'
    }
    finally { Pop-Location; $global:LASTEXITCODE = 0 }
    Write-Output 'PASS: Core test evidence gate and workflow contracts.'
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
