<#
.SYNOPSIS
Measures how fast the NativeSmoke build starts, changes pages and refreshes, and writes the median and the slowest value.
.DESCRIPTION
PodWin times itself (NativeSmokeMeasurement.cs) with the fake runtime, so nothing here reads or changes WSL or WSLc. Each
repeat is a new process. One launch before them isn't counted, because it reads the files from the disk for the first time.
The times stay in OutputDirectory; nothing is sent anywhere. A run that fails is listed with its reason and gives no time.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string] $Architecture,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [ValidateRange(1, 50)][int] $Repeat = 15
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'PerformanceMeasurement.ps1')

$path = (Resolve-Path -LiteralPath $Executable).Path
& (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path (Split-Path -Parent $path) 'PodWin.dll') -Mode NativeSmoke
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName

# PodWin keeps the file to itself until it has written everything.
function Test-Finished([string] $Path) {
    try { [IO.File]::Open($Path, 'Open', 'Read', 'None').Dispose(); $true }
    catch [IO.IOException] { $false }
}
function Invoke-MeasuredRun([string] $Name) {
    $result = Join-Path $output "$Name.json"
    if (Test-Path -LiteralPath $result) { Remove-Item -LiteralPath $result -Force }
    $start = [Diagnostics.ProcessStartInfo]::new($path, '--native-smoke-large-inventory')
    $start.WorkingDirectory = Split-Path -Parent $path
    $start.UseShellExecute = $false
    $start.Environment['PODWIN_SMOKE_MEASUREMENT'] = $result
    $process = [Diagnostics.Process]::Start($start)
    try {
        # PodWin gives up after 60 seconds, so this limit is only for a process that hangs.
        $deadline = [DateTime]::UtcNow.AddSeconds(90)
        while (-not (Test-Finished $result)) {
            if ($process.HasExited) { return Read-PerformanceRun '' "PodWin exited with code $($process.ExitCode)." }
            if ([DateTime]::UtcNow -gt $deadline) { return Read-PerformanceRun '' 'PodWin wrote no result in 90 seconds.' }
            Start-Sleep -Milliseconds 100
        }
        Read-PerformanceRun $result ''
    }
    finally {
        if (-not $process.HasExited) { $process.Kill($true) }
        $process.WaitForExit()
        $process.Dispose()
    }
}

$null = Invoke-MeasuredRun 'warm-up'
$runs = @(foreach ($number in 1..$Repeat) {
    $run = Invoke-MeasuredRun ('run-{0:00}' -f $number)
    Write-Host ("Run ${number}: " + $(if ($run.error) { "failed. $($run.error)" } else {
        "start $([int] $run.startMilliseconds) ms, page $([int] $run.pageChangeMilliseconds) ms, refresh $([int] $run.refreshMilliseconds) ms"
    }))
    $run
})
$summary = Get-PerformanceSummary $runs
[ordered]@{
    architecture = $Architecture
    version = [Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion
    measuredAt = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [cultureinfo]::InvariantCulture)
    processors = [Environment]::ProcessorCount
    summary = $summary
    runs = $runs
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output "performance-$Architecture.json") -Encoding utf8
$table = @(Format-PerformanceSummary $summary "PodWin performance on $Architecture")
$table | Write-Output
if ($env:GITHUB_STEP_SUMMARY) { $table >> $env:GITHUB_STEP_SUMMARY }
if (-not $summary.measured) { throw "Fewer than half of the $Repeat runs succeeded, so there is no result for $Architecture." }
