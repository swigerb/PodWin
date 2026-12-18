<#
.PARAMETER ProcessFilter
    Replaces the default intruder rules, including WslTerminalIntruder, so a custom filter bypasses
    that rule's stop decision. The wsl ancestry pass is independent of the filter and still runs.
    Only tests supply this parameter.
.PARAMETER ParentChainSource
    Returns a process's ancestors, nearest first, as objects with Name and Id.
.NOTES
    Exits 1 when a wsl.exe has PodWin ancestry (PodWinLaunchedWsl=True) or its ancestry cannot be
    traced (ChainFailed; Process=wsl). A WindowsTerminal is stopped only when every wsl in the
    snapshot has a clean chain.
    Known limits: a wsl-titled terminal with no wsl process at all is stopped, because the terminal is
    not an ancestor of its client under default-terminal handoff and PodWin runs wsl continuously;
    the ancestry pass traces every process named wsl, whatever its path; and the watcher can miss a
    a wsl.exe that starts and exits between two polls, which the caller's final -Once narrows. A wsl whose
    parent already exited (or whose PID was reused) has an untraceable chain and is treated as clean,
    so a PodWin-launched wsl that outlives PodWin is only caught while PodWin is still running.
#>
[CmdletBinding(DefaultParameterSetName = 'Once')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Once')]
    [switch] $Once,

    [Parameter(Mandatory, ParameterSetName = 'Watch')]
    [ValidateRange(1, 86400)]
    [int] $WatchSeconds,

    [scriptblock] $ProcessSource = {
        Get-Process -Name 'WWAHost','SearchHost','StartMenuExperienceHost' -ErrorAction SilentlyContinue
        Get-Process -Name 'WindowsTerminal','wsl' -ErrorAction SilentlyContinue
    },

    [scriptblock] $ProcessFilter = {
        param($Process)
        $Process.ProcessName -ceq 'WWAHost' -or
            $Process.ProcessName -ceq 'SearchHost' -or
            $Process.ProcessName -ceq 'StartMenuExperienceHost' -or
            (Test-WslTerminalIntruder $Process)
    },

    [scriptblock] $StopAction = {
        param($Process)
        Stop-Process -Id $Process.Id -Force
    },

    # Returns the ancestors of a process (nearest first) as objects with Name and Id.
    [scriptblock] $ParentChainSource = {
        param($Process)
        $chain = [System.Collections.Generic.List[object]]::new()
        $seen = [System.Collections.Generic.HashSet[int]]::new()
        $currentId = [int] $Process.Id
        [void] $seen.Add($currentId)
        $current = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$currentId" -ErrorAction Stop
        for ($depth = 0; $depth -lt 8 -and $null -ne $current; $depth++) {
            $parentId = [int] $current.ParentProcessId
            if ($parentId -eq 0 -or -not $seen.Add($parentId)) {
                break
            }

            $parent = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$parentId" -ErrorAction Stop
            if ($null -eq $parent -or $parent.CreationDate -gt $current.CreationDate) {
                break
            }

            $chain.Add([pscustomobject]@{ Name = [string] $parent.Name; Id = $parentId })
            $current = $parent
        }

        , $chain.ToArray()
    },

    [int[]] $PodWinProcessIds = @()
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

$script:SweepFailed = $false

function Test-WslTerminalIntruder {
    param($Process)

    $wslPath = [IO.Path]::Combine($env:SystemRoot, 'System32', 'wsl.exe')
    if ($Process.ProcessName -ceq 'wsl') {
        return [string]::Equals([string] $Process.Path, $wslPath, [StringComparison]::OrdinalIgnoreCase)
    }

    if ($Process.ProcessName -ceq 'WindowsTerminal') {
        return [string]::Equals([string] $Process.MainWindowTitle, $wslPath, [StringComparison]::OrdinalIgnoreCase)
    }

    return $false
}

function Get-ProcessAncestry {
    param($Process)

    try {
        $chain = @(& $ParentChainSource $Process | ForEach-Object { $_ })
    }
    catch {
        return [pscustomobject]@{ Failed = $true; Reason = $_.Exception.GetType().Name; PodWin = $false; Chain = 'unavailable'; Ids = @() }
    }

    $podWin = $false
    foreach ($ancestor in $chain) {
        if ($ancestor.Name -ieq 'PodWin.exe' -or $ancestor.Name -ieq 'PodWin' -or [int] $ancestor.Id -in $PodWinProcessIds) {
            $podWin = $true
        }
    }

    $text = if ($chain.Count -eq 0) {
        'none'
    }
    else {
        (@($chain | ForEach-Object { "$(([string] $_.Name) -replace '[\r\n;,:]', ' '):$($_.Id)" })) -join ','
    }

    [pscustomobject]@{ Failed = $false; Reason = ''; PodWin = $podWin; Chain = $text; Ids = @($chain | ForEach-Object { [int] $_.Id }) }
}

function Invoke-Sweep {
    try {
        $processes = @(& $ProcessSource)
    }
    catch {
        Write-IntruderLog "ProcessSourceFailed; Reason=$($_.Exception.GetType().Name)"
        return
    }

    # Every wsl process is traced before anything is stopped, so a PodWin-launched wsl.exe is reported
    # even if its console host or the wsl client disappears when a sibling is stopped.
    $wslAncestry = @{}
    $terminalBlockReason = ''
    foreach ($candidate in $processes) {
        try {
            if ($candidate.ProcessName -cne 'wsl') {
                continue
            }

            $wslId = [int] $candidate.Id
            $ancestry = Get-ProcessAncestry $candidate
            $wslAncestry[$wslId] = $ancestry
            if ($ancestry.PodWin) {
                $script:SweepFailed = $true
                $terminalBlockReason = 'PodWinWslPresent'
                Write-IntruderLog "Process=wsl; Pid=$wslId; PodWinLaunchedWsl=True; Chain=$($ancestry.Chain)"
            }
            elseif ($ancestry.Failed) {
                $script:SweepFailed = $true
                if ($terminalBlockReason -eq '') {
                    $terminalBlockReason = 'ChainFailed'
                }

                Write-IntruderLog "ChainFailed; Process=wsl; Pid=$wslId; Reason=$($ancestry.Reason)"
            }
        }
        catch {
            $script:SweepFailed = $true
            if ($terminalBlockReason -eq '') {
                $terminalBlockReason = 'ChainFailed'
            }

            Write-IntruderLog "ChainFailed; Process=wsl; Reason=$($_.Exception.GetType().Name)"
        }
    }

    foreach ($process in $processes) {
        $wslDetail = ''
        try {
            if (-not (& $ProcessFilter $process)) {
                continue
            }

            $processName = $process.ProcessName
            $processId = $process.Id
            $mainWindow = if ([int64] $process.MainWindowHandle -eq 0) { 'None' } else { 'Present' }
            $title = [string] $process.MainWindowTitle
            $title = $title -replace "[`r`n]", ' '
            if (Test-WslTerminalIntruder $process) {
                if ($processName -ceq 'wsl') {
                    $ancestry = $wslAncestry[[int] $processId]
                    if ($null -eq $ancestry) {
                        $ancestry = Get-ProcessAncestry $process
                    }

                    if ($ancestry.PodWin -or $ancestry.Failed) {
                        continue
                    }

                    $wslDetail = $ancestry.Chain
                }
                else {
                    # Under default-terminal handoff the terminal is not an ancestor of its wsl client, so the
                    # terminal is kept whenever any wsl in the snapshot is PodWin-launched or untraceable.
                    if ($terminalBlockReason -ne '') {
                        Write-IntruderLog "Skipped; Process=$processName; Pid=$processId; Reason=$terminalBlockReason"
                        continue
                    }

                    $ancestry = Get-ProcessAncestry $process
                    if ($ancestry.PodWin) {
                        $script:SweepFailed = $true
                        Write-IntruderLog "Skipped; Process=$processName; Pid=$processId; Reason=PodWinWslPresent; PodWinLaunchedWsl=True; Chain=$($ancestry.Chain)"
                        continue
                    }

                    if ($ancestry.Failed) {
                        Write-IntruderLog "ChainFailed; Process=$processName; Pid=$processId; Reason=$($ancestry.Reason)"
                        continue
                    }

                    $wslDetail = $ancestry.Chain
                }
            }
        }
        catch {
            Write-IntruderLog "InspectFailed; Pid=$($process.Id); Reason=$($_.Exception.GetType().Name)"
            continue
        }

        if ($wslDetail -ne '') {
            Write-IntruderLog "Process=$processName; Pid=$processId; MainWindow=$mainWindow; Title=$title; Chain=$wslDetail"
        }
        else {
            Write-IntruderLog "Process=$processName; Pid=$processId; MainWindow=$mainWindow; Title=$title"
        }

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
    exit $(if ($script:SweepFailed) { 1 } else { 0 })
}

$deadline = [DateTime]::UtcNow.AddSeconds($WatchSeconds)
do {
    Invoke-Sweep
    if ([DateTime]::UtcNow -ge $deadline) {
        break
    }

    Start-Sleep -Milliseconds 2000
} while ([DateTime]::UtcNow -lt $deadline)

exit $(if ($script:SweepFailed) { 1 } else { 0 })
