<#
.SYNOPSIS
    Identifies and disables WSL launchers on the hosted ARM64 runner before NativeSmoke (#320).
.DESCRIPTION
    The hosted ARM64 image starts a wsl.exe console and a default-terminal WindowsTerminal about every
    30 s, which steals the foreground from the smoke app. NativeSmoke is fake-only and never needs WSL.
    Logs names only: never command lines, arguments, working directories, paths or environment values.
    Every failure is logged and swallowed, so the smoke result decides the job. -DryRun only lists.
    Without -DryRun it prints one Skipped line and changes nothing unless GITHUB_ACTIONS=true,
    RUNNER_ENVIRONMENT=github-hosted, RUNNER_ARCH=ARM64 and the process architecture is ARM64, so a
    developer PC or self-hosted runner keeps its WSL services, tasks and processes.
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

$ErrorActionPreference = 'Stop'
$watched = @('wsl', 'WindowsTerminal')

# Output allowlist (#320 N1): fixed keys and bounded values; a line that does not match is replaced, never printed.
# Errors stop into Step, which prints only the exception type name.
$allowedLine = '^(?!.*(gh[pousr]_|github_pat_))(WslLauncher|WslIfeo)(; (DryRun|SampleSeconds|PostSampleSeconds|HostedArm64|Step|Failed|Service|State|StartMode|Task|RunKey|Value|Start|Parent|Grandparent|SvchostGroup|WouldDisableService|WouldDisableTask|WouldStop|WouldCompile|WouldRegisterDebugger|DisabledService|DisabledTask|Stopped|StopFailed|Dropped|Skipped|Registered|PostMitigation|Seconds|WslStarts|StubLaunches|Utc|PodWinAncestor|Launches|Rejected)(=[A-Za-z0-9_.:\-]{1,64})?)+$'

function Emit([string] $Line) {
    if ($Line -cmatch $allowedLine) { Write-Host $Line } else { Write-Host 'WslLauncher; Dropped=NonAllowlisted' }
}

function Safe($Value) {
    $s = "$Value" -replace '[^A-Za-z0-9_.\-]', '_'
    if ($s.Length -gt 64) { $s = $s.Substring(0, 64) }
    if ($s -eq '') { return 'unknown' }
    return $s
}

function Test-HostedArm64 {
    $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    return ($env:GITHUB_ACTIONS -ceq 'true') -and ($env:RUNNER_ENVIRONMENT -ceq 'github-hosted') -and
        ($env:RUNNER_ARCH -ceq 'ARM64') -and ($arch -ceq 'ARM64')
}

function Step([string] $Name, [scriptblock] $Body) {
    try { & $Body } catch { Emit "WslLauncher; Step=$(Safe $Name); Failed=$(Safe $_.Exception.GetType().Name)" }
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

$hosted = $false
try { $hosted = Test-HostedArm64 } catch { $hosted = $false }
if (-not $DryRun -and -not $hosted) {
    Emit 'WslLauncher; Skipped=NotHostedArm64'
    exit 0
}

Emit "WslLauncher; DryRun=$($DryRun.IsPresent); SampleSeconds=$SampleSeconds; HostedArm64=$hosted"

Step 'Services' {
    foreach ($s in @(Get-WslServices)) { Emit "WslLauncher; Service=$(Safe $s.Name); State=$(Safe $s.State); StartMode=$(Safe $s.StartMode)" }
}
Step 'Tasks' {
    foreach ($t in @(Get-WslTasks)) { Emit "WslLauncher; Task=$(Safe $t.TaskName); State=$(Safe $t.State)" }
}
Step 'RunKeys' {
    foreach ($r in @(Get-WslRunValues)) { Emit "WslLauncher; RunKey=$(Safe $r.Key); Value=$(Safe $r.Name)" }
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
            Emit "WslLauncher; Start=$(Safe $base); Parent=$(Safe $pn); Grandparent=$(Safe $gn); SvchostGroup=$(Safe $group)"
        }
        Start-Sleep -Milliseconds 500
    }
}

Step 'Mitigate' {
    foreach ($s in @(Get-WslServices)) {
        if ($DryRun) { Emit "WslLauncher; DryRun; WouldDisableService=$(Safe $s.Name)"; continue }
        Step "StopService-$($s.Name)" { Stop-Service -Name $s.Name -Force -ErrorAction Stop }
        Step "DisableService-$($s.Name)" {
            Set-Service -Name $s.Name -StartupType Disabled -ErrorAction Stop
            Emit "WslLauncher; DisabledService=$(Safe $s.Name)"
        }
    }
    foreach ($t in @(Get-WslTasks)) {
        if ($DryRun) { Emit "WslLauncher; DryRun; WouldDisableTask=$(Safe $t.TaskName)"; continue }
        Step "DisableTask-$($t.TaskName)" {
            Disable-ScheduledTask -TaskPath $t.TaskPath -TaskName $t.TaskName -ErrorAction Stop | Out-Null
            Emit "WslLauncher; DisabledTask=$(Safe $t.TaskName)"
        }
    }
    $procs = @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue) +
        @(Get-Process -Name 'WindowsTerminal' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match 'wsl' })
    foreach ($p in $procs) {
        if ($DryRun) { Emit "WslLauncher; DryRun; WouldStop=$(Safe $p.ProcessName)"; continue }
        Step "StopProcess-$($p.ProcessName)" {
            Stop-Process -Id $p.Id -Force -ErrorAction Stop
            Emit "WslLauncher; Stopped=$(Safe $p.ProcessName)"
        }
    }
}

exit 0
