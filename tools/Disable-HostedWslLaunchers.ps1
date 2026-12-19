<#
.SYNOPSIS
    Identifies and disables WSL launchers on the hosted ARM64 runner before NativeSmoke (#320).
.DESCRIPTION
    The hosted ARM64 image starts a wsl.exe console and a default-terminal WindowsTerminal about every
    30 s, which steals the foreground from the smoke app. NativeSmoke is fake-only and never needs WSL.
    Logs names only: never command lines, arguments, working directories, paths or environment values.
    Every failure is logged and swallowed, so the smoke result decides the job. -DryRun only lists.
.PARAMETER SampleSeconds
    Bounded window that logs each new wsl or WindowsTerminal start (process, parent, grandparent names
    and, for an svchost parent, its -k group token). 0 skips sampling.
#>
[CmdletBinding()]
param(
    [ValidateRange(0, 300)]
    [int] $SampleSeconds = 75,

    [switch] $DryRun
)

$ErrorActionPreference = 'Continue'
$watched = @('wsl', 'WindowsTerminal')

function Step([string] $Name, [scriptblock] $Body) {
    try { & $Body } catch { Write-Host "WslLauncher; Step=$Name; Failed=$($_.Exception.GetType().Name)" }
}

function Get-ServiceGroup([int] $ProcessId) {
    # The command line is parsed in memory and only the -k group token is returned.
    $p = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessId" -ErrorAction SilentlyContinue
    if ($p -and $p.CommandLine -match '-k\s+"?([A-Za-z0-9_.\-]+)') { return $Matches[1] }
    return 'none'
}

function Get-WslServices {
    Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'Wsl*' -or $_.PathName -match 'wslservice\.exe' }
}

function Get-WslTasks {
    Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
        $hit = $false
        foreach ($a in $_.Actions) { if ($a.Execute -match 'wsl\.exe|wslservice') { $hit = $true } }
        $hit
    }
}

function Get-WslRunValues {
    foreach ($key in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce',
                     'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce') {
        $item = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue
        if (-not $item) { continue }
        foreach ($v in $item.PSObject.Properties) {
            if ($v.Name -notlike 'PS*' -and "$($v.Value)" -match 'wsl') { [pscustomobject]@{ Key = ($key -replace ':.*$', ''); Name = $v.Name } }
        }
    }
}

Write-Host "WslLauncher; DryRun=$($DryRun.IsPresent); SampleSeconds=$SampleSeconds"

Step 'Services' {
    foreach ($s in @(Get-WslServices)) { Write-Host "WslLauncher; Service=$($s.Name); State=$($s.State); StartMode=$($s.StartMode)" }
}
Step 'Tasks' {
    foreach ($t in @(Get-WslTasks)) { Write-Host "WslLauncher; Task=$($t.TaskPath)$($t.TaskName); State=$($t.State)" }
}
Step 'RunKeys' {
    foreach ($r in @(Get-WslRunValues)) { Write-Host "WslLauncher; RunKey=$($r.Key); Value=$($r.Name)" }
}

Step 'Sample' {
    $deadline = (Get-Date).AddSeconds($SampleSeconds)
    $seen = @{}
    while ((Get-Date) -lt $deadline) {
        $all = @{}
        foreach ($p in Get-CimInstance Win32_Process -ErrorAction SilentlyContinue) { $all[[int] $p.ProcessId] = $p }
        foreach ($p in $all.Values) {
            $base = [IO.Path]::GetFileNameWithoutExtension($p.Name)
            $key = "$($p.ProcessId):$($p.CreationDate.Ticks)"
            if ($watched -notcontains $base -or $seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $parent = $all[[int] $p.ParentProcessId]
            $grand = if ($parent) { $all[[int] $parent.ParentProcessId] } else { $null }
            $group = if ($parent -and $parent.Name -eq 'svchost.exe') { Get-ServiceGroup $parent.ProcessId } else { 'n/a' }
            $pn = if ($parent) { $parent.Name } else { 'unknown' }
            $gn = if ($grand) { $grand.Name } else { 'unknown' }
            Write-Host "WslLauncher; Start=$base; Parent=$pn; Grandparent=$gn; SvchostGroup=$group"
        }
        Start-Sleep -Milliseconds 500
    }
}

Step 'Mitigate' {
    foreach ($s in @(Get-WslServices)) {
        if ($DryRun) { Write-Host "WslLauncher; DryRun; WouldDisableService=$($s.Name)"; continue }
        Step "StopService-$($s.Name)" { Stop-Service -Name $s.Name -Force -ErrorAction Stop }
        Step "DisableService-$($s.Name)" { Set-Service -Name $s.Name -StartupType Disabled -ErrorAction Stop }
        Write-Host "WslLauncher; Disabled service=$($s.Name)"
    }
    foreach ($t in @(Get-WslTasks)) {
        if ($DryRun) { Write-Host "WslLauncher; DryRun; WouldDisableTask=$($t.TaskPath)$($t.TaskName)"; continue }
        Step "DisableTask-$($t.TaskName)" {
            Disable-ScheduledTask -TaskPath $t.TaskPath -TaskName $t.TaskName -ErrorAction Stop | Out-Null
            Write-Host "WslLauncher; Disabled task=$($t.TaskPath)$($t.TaskName)"
        }
    }
    $procs = @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue) +
        @(Get-Process -Name 'WindowsTerminal' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match 'wsl' })
    foreach ($p in $procs) {
        if ($DryRun) { Write-Host "WslLauncher; DryRun; WouldStop=$($p.ProcessName)"; continue }
        Step "StopProcess-$($p.ProcessName)" { Stop-Process -Id $p.Id -Force -ErrorAction Stop }
        Write-Host "WslLauncher; Stopped=$($p.ProcessName)"
    }
}

exit 0
