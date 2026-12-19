<#
.SYNOPSIS
    Prints the names-only wsl.exe IFEO stub log and fails when PodWin launched wsl.exe (#320).
.DESCRIPTION
    Each line is already sanitized by the stub; only lines matching the output allowlist are printed.
    Output is capped at 200 lines. Exits 1 when any allowed line has PodWinAncestor=True.
#>
[CmdletBinding()]
param([string] $LogPath = (Join-Path "$env:RUNNER_TEMP" 'wsl-ifeo.log'))

$allowedLine = '^(WslLauncher|WslIfeo); [A-Za-z0-9=;_ .:\-]*$'
if (-not (Test-Path -LiteralPath $LogPath)) { Write-Host 'WslIfeo; Launches=0'; exit 0 }

$lines = @(Get-Content -LiteralPath $LogPath -ErrorAction SilentlyContinue)
$allowed = @($lines | Where-Object { $_ -cmatch $allowedLine })
Write-Host "WslIfeo; Launches=$($lines.Count); Rejected=$($lines.Count - $allowed.Count)"
$allowed | Select-Object -First 200 | ForEach-Object { Write-Host $_ }

if (@($allowed | Where-Object { $_ -match 'PodWinAncestor=True' }).Count -gt 0) {
    Write-Host 'WslIfeo; Failed=PodWinLaunchedWsl'
    exit 1
}

exit 0
