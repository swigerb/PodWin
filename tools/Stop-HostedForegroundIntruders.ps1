[CmdletBinding(DefaultParameterSetName = 'Once')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Once')]
    [switch] $Once,

    [Parameter(Mandatory, ParameterSetName = 'Watch')]
    [ValidateRange(1, 86400)]
    [int] $WatchSeconds,

    [scriptblock] $ProcessSource = {
        Get-Process -Name 'WWAHost','SearchHost','StartMenuExperienceHost' -ErrorAction SilentlyContinue
    },

    [scriptblock] $ProcessFilter = {
        param($Process)
        $Process.ProcessName -ceq 'WWAHost' -or
            $Process.ProcessName -ceq 'SearchHost' -or
            $Process.ProcessName -ceq 'StartMenuExperienceHost'
    },

    [scriptblock] $StopAction = {
        param($Process)
        Stop-Process -Id $Process.Id -Force
    }
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-IntruderLog {
    param([Parameter(Mandatory)] [string] $Message)

    $utc = [DateTime]::UtcNow.ToString(
        'yyyy-MM-ddTHH:mm:ss.fffZ',
        [Globalization.CultureInfo]::InvariantCulture)
    Write-Output "HostedForegroundIntruder; Utc=$utc; $Message"
}

if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_ACTIONS -ne 'true') {
    Write-IntruderLog 'Skipped=not a GitHub-hosted runner'
    exit 0
}

function Invoke-Sweep {
    try {
        $processes = @(& $ProcessSource)
    }
    catch {
        Write-IntruderLog "ProcessSourceFailed; Reason=$($_.Exception.GetType().Name)"
        return
    }

    foreach ($process in $processes) {
        try {
            if (-not (& $ProcessFilter $process)) {
                continue
            }

            $processName = $process.ProcessName
            $processId = $process.Id
            $mainWindow = if ([int64] $process.MainWindowHandle -eq 0) { 'None' } else { 'Present' }
            $title = [string] $process.MainWindowTitle
            $title = $title -replace "[`r`n]", ' '
        }
        catch {
            Write-IntruderLog "InspectFailed; Pid=$($process.Id); Reason=$($_.Exception.GetType().Name)"
            continue
        }

        Write-IntruderLog "Process=$processName; Pid=$processId; MainWindow=$mainWindow; Title=$title"
        try {
            & $StopAction $process
        }
        catch {
            Write-IntruderLog "StopFailed; Pid=$($process.Id); Reason=$($_.Exception.GetType().Name)"
            try {
                $recheckProcess = Get-Process -Id $processId -ErrorAction SilentlyContinue
                $alive = if ($null -ne $recheckProcess) { 'True' } else { 'False' }
                Write-IntruderLog "StopRecheck; Pid=$processId; Alive=$alive"
            }
            catch {
                Write-IntruderLog "StopRecheck; Pid=$processId; Alive=Unknown"
            }
        }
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
