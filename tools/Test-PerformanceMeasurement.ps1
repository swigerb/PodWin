# Checks the calculation of Measure-Performance.ps1 on made-up results. Nothing is launched.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'PerformanceMeasurement.ps1')

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
$file = Join-Path ([IO.Path]::GetTempPath()) "podwin-performance-$([guid]::NewGuid()).json"
function Read-Text([string] $Text) {
    [IO.File]::WriteAllText($file, $Text)
    Read-PerformanceRun $file ''
}
function New-Result($Start, $Page = 20, $Refresh = 30) {
    Read-Text (@{ startMilliseconds = $Start; pageChangeMilliseconds = $Page; refreshMilliseconds = $Refresh } | ConvertTo-Json)
}
try {
    $odd = Get-PerformanceSummary @((New-Result 900.5), (New-Result 700), (New-Result 5000))
    Assert ($odd.measured -and $odd.failed -eq 0) 'Three good runs must count.'
    Assert ($odd.metrics.startMilliseconds.median -eq 900.5) 'The median of an odd number of runs is the middle one.'
    Assert ($odd.metrics.startMilliseconds.slowest -eq 5000) 'The slowest value must stay visible.'
    $even = Get-PerformanceSummary @((New-Result 1000), (New-Result 100), (New-Result 300), (New-Result 200))
    Assert ($even.metrics.startMilliseconds.median -eq 250) 'The median of an even number of runs is between the middle two, by value.'

    $broken = [ordered]@{
        'a missing time' = '{"startMilliseconds":1,"pageChangeMilliseconds":2}'
        'a zero' = '{"startMilliseconds":0,"pageChangeMilliseconds":2,"refreshMilliseconds":3}'
        'a negative time' = '{"startMilliseconds":-5,"pageChangeMilliseconds":2,"refreshMilliseconds":3}'
        'a text' = '{"startMilliseconds":"1","pageChangeMilliseconds":2,"refreshMilliseconds":3}'
        'a null' = '{"startMilliseconds":null,"pageChangeMilliseconds":2,"refreshMilliseconds":3}'
        'a cut-off file' = '{"startMilliseconds":1,'
        'an empty file' = ''
        'a reported failure' = '{"error":"no window","startMilliseconds":1,"pageChangeMilliseconds":1,"refreshMilliseconds":1}'
    }
    foreach ($case in $broken.Keys) {
        $run = Read-Text $broken[$case]
        Assert ([bool] $run.error) "A run with $case must fail."
        Assert ($null -eq $run.startMilliseconds -and $null -eq $run.refreshMilliseconds) "A run with $case must give no time."
    }
    $crashed = Read-PerformanceRun '' 'PodWin exited with code 1.'
    Assert ($crashed.error -ceq 'PodWin exited with code 1.') 'A crash must keep its reason.'
    Assert ([bool] (Read-PerformanceRun "$file.missing" '').error) 'A result that was never written is a failure.'

    $mixed = Get-PerformanceSummary @($crashed, (New-Result 800), (New-Result 600))
    Assert ($mixed.failed -eq 1 -and $mixed.metrics.startMilliseconds.median -eq 700) 'A failed run must be counted as failed and leave the median alone.'
    Assert ($mixed.metrics.startMilliseconds.fastest -eq 600) 'A failed run must never be the fastest.'
    foreach ($runs in @(, @($crashed)), @(, @($crashed, $crashed, (New-Result 1)))) {
        $none = Get-PerformanceSummary $runs[0]
        Assert (-not $none.measured -and $null -eq $none.metrics.startMilliseconds.median) 'Mostly failed runs must give no number.'
        Assert ((Format-PerformanceSummary $none 'x') -join "`n" -match 'not measured') 'The table must say that nothing was measured.'
    }
    Write-Output 'PASS: performance calculation.'
}
finally { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force } }
