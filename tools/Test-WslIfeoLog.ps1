<#
.SYNOPSIS
    Prints the names-only wsl.exe IFEO stub log and fails when PodWin launched wsl.exe (#320).
.DESCRIPTION
    Each line is already sanitized by the stub; only lines matching the output allowlist are printed.
    Output is capped at 200 lines. Fails closed: exits 1 when any allowed line has PodWinAncestor=True
    or PodWinAncestor=Unknown, when any line is rejected by the allowlist, or when the log cannot be
    read. A missing log (no launch, or no RUNNER_TEMP) passes, because the smoke watcher still guards.
#>
[CmdletBinding()]
param([string] $LogPath = '')

$ErrorActionPreference = 'Stop'
$allowedLine = '^(?!.*(gh[pousr]_|github_pat_))(WslLauncher|WslIfeo)(; (DryRun|SampleSeconds|PostSampleSeconds|HostedArm64|Step|Failed|Service|State|StartMode|Task|RunKey|Value|Start|Parent|Grandparent|SvchostGroup|WouldDisableService|WouldDisableTask|WouldStop|WouldCompile|WouldRegisterDebugger|DisabledService|DisabledTask|Stopped|StopFailed|Dropped|Skipped|Registered|PostMitigation|Seconds|WslStarts|StubLaunches|Utc|PodWinAncestor|Launches|Rejected)(=[A-Za-z0-9_.:\-]{1,64})?)+$'

function Emit([string] $Line) {
    if ($Line -cmatch $allowedLine) { Write-Host $Line } else { Write-Host 'WslIfeo; Dropped=NonAllowlisted' }
}

try {
    if ([string]::IsNullOrWhiteSpace($LogPath) -and -not [string]::IsNullOrWhiteSpace($env:RUNNER_TEMP)) {
        $LogPath = [IO.Path]::Combine($env:RUNNER_TEMP, 'wsl-ifeo.log')
    }
    if ([string]::IsNullOrWhiteSpace($LogPath) -or -not (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
        Emit 'WslIfeo; Launches=0'
        exit 0
    }

    $lines = @(Get-Content -LiteralPath $LogPath -ErrorAction Stop)
}
catch {
    Emit "WslIfeo; Failed=LogUnreadable"
    exit 1
}

$allowed = @($lines | Where-Object { $_ -cmatch $allowedLine })
$rejected = $lines.Count - $allowed.Count
Emit "WslIfeo; Launches=$($lines.Count); Rejected=$rejected"
$allowed | Select-Object -First 200 | ForEach-Object { Emit $_ }

$failed = $false
if (@($allowed | Where-Object { $_ -cmatch '; PodWinAncestor=True$' }).Count -gt 0) {
    Emit 'WslIfeo; Failed=PodWinLaunchedWsl'
    $failed = $true
}
if (@($allowed | Where-Object { $_ -cmatch '; PodWinAncestor=Unknown$' }).Count -gt 0) {
    Emit 'WslIfeo; Failed=PodWinAncestorUnknown'
    $failed = $true
}
if ($rejected -gt 0) {
    Emit 'WslIfeo; Failed=RejectedLines'
    $failed = $true
}

if ($failed) { exit 1 }
exit 0
