[CmdletBinding(DefaultParameterSetName = 'Once')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Once')]
    [switch] $Once,

    [Parameter(Mandatory, ParameterSetName = 'Watch')]
    [ValidateRange(1, 86400)]
    [int] $WatchSeconds,

    [scriptblock] $ProcessSource = {
        Get-Process -Name 'WWAHost' -ErrorAction SilentlyContinue
    },

    [scriptblock] $ProcessFilter = {
        param($Process)
        $Process.ProcessName -ceq 'WWAHost'
    },

    [scriptblock] $StopAction = {
        param($Process)
        Stop-Process -Id $Process.Id -Force
    }
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_ACTIONS -ne 'true') {
    Write-Output 'HostedForegroundIntruder; Skipped=not a GitHub-hosted runner'
    exit 0
}

function Invoke-Sweep {
    foreach ($process in @(& $ProcessSource)) {
        if (-not (& $ProcessFilter $process) -or
            [int64] $process.MainWindowHandle -eq 0) {
            continue
        }

        $title = [string] $process.MainWindowTitle
        $title = $title -replace "[`r`n]", ' '
        Write-Output "HostedForegroundIntruder; Process=WWAHost; Pid=$($process.Id); Title=$title"
        & $StopAction $process
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Once') {
    Invoke-Sweep
    exit 0
}

$deadline = [DateTime]::UtcNow.AddSeconds($WatchSeconds)
do {
    Invoke-Sweep
    if ([DateTime]::UtcNow -ge $deadline) {
        break
    }

    Start-Sleep -Milliseconds 2000
} while ([DateTime]::UtcNow -lt $deadline)
