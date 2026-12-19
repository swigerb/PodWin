<#
.SYNOPSIS
    Replaces wsl.exe launches on the hosted ARM64 runner with a windowless logging stub (#320).
.DESCRIPTION
    Something launches wsl.exe about every 30 s and its console is handed to WindowsTerminal, which steals
    the foreground from NativeSmoke. This compiles a WinExe stub (never creates a console), registers it as
    the Image File Execution Options Debugger for wsl.exe, and stops any wsl or wsl-titled terminal once.
    The stub logs one names-only line per launch and exits 1; it records no command lines, arguments,
    paths, environment values or user names. Run with Windows PowerShell 5.1 (Add-Type -OutputType).
    It changes nothing unless GITHUB_ACTIONS=true, RUNNER_ENVIRONMENT=github-hosted, RUNNER_ARCH=ARM64
    and the process architecture is ARM64, so a developer PC or self-hosted runner keeps a working
    wsl.exe. Every line passes the output allowlist; failures print only the exception type name and
    are swallowed. -DryRun prints what would happen and changes nothing.
.PARAMETER PostSampleSeconds
    Window that counts new wsl starts and stub launches after registration. 0 skips it.
#>
[CmdletBinding()]
param(
    [ValidateRange(0, 300)]
    [int] $PostSampleSeconds = 30,

    [string] $StubDirectory = $env:RUNNER_TEMP,

    [switch] $DryRun
)

$ErrorActionPreference = 'Stop'
$allowedLine = '^(?!.*(gh[pousr]_|github_pat_))(WslLauncher|WslIfeo)(; (DryRun|SampleSeconds|PostSampleSeconds|HostedArm64|Step|Failed|Service|State|StartMode|Task|RunKey|Value|Start|Parent|Grandparent|SvchostGroup|WouldDisableService|WouldDisableTask|WouldStop|WouldCompile|WouldRegisterDebugger|DisabledService|DisabledTask|Stopped|StopFailed|Dropped|Skipped|Registered|PostMitigation|Seconds|WslStarts|StubLaunches|Utc|PodWinAncestor|Launches|Rejected)(=[A-Za-z0-9_.:\-]{1,64})?)+$'
$ifeoKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'

function Emit([string] $Line) {
    if ($Line -cmatch $allowedLine) { Write-Host $Line } else { Write-Host 'WslIfeo; Dropped=NonAllowlisted' }
}

function TypeName($ErrorRecord) {
    return ($ErrorRecord.Exception.GetType().Name -replace '[^A-Za-z0-9_.\-]', '_')
}

function Test-HostedArm64 {
    $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    return ($env:GITHUB_ACTIONS -ceq 'true') -and ($env:RUNNER_ENVIRONMENT -ceq 'github-hosted') -and
        ($env:RUNNER_ARCH -ceq 'ARM64') -and ($arch -ceq 'ARM64')
}

$stubSource = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class WslIfeoStub
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public IntPtr Heap;
        public uint Module, Threads, ParentPid;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool First(IntPtr s, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Next(IntPtr s, ref ProcessEntry e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static string Clean(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name ?? "")
        {
            if (sb.Length >= 64) break;
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '.' || c == '-') sb.Append(c);
        }
        return sb.Length == 0 ? "unknown" : sb.ToString();
    }

    public static int Main()
    {
        var state = "Unknown";
        var chain = new List<string>();
        try
        {
            var parents = new Dictionary<uint, uint>();
            var names = new Dictionary<uint, string>();
            var snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) throw new InvalidOperationException();
            try
            {
                var e = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                for (var ok = First(snap, ref e); ok; ok = Next(snap, ref e)) { parents[e.Pid] = e.ParentPid; names[e.Pid] = e.Exe; }
            }
            finally { CloseHandle(snap); }

            var cur = (uint)Process.GetCurrentProcess().Id;
            if (!parents.ContainsKey(cur)) throw new InvalidOperationException();
            var podwin = false;
            for (var i = 0; i < 8; i++)
            {
                uint parent;
                string name;
                if (!parents.TryGetValue(cur, out parent) || !names.TryGetValue(parent, out name)) break;
                var clean = Clean(name);
                chain.Add(clean);
                if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(0, clean.Length - 4);
                if (string.Equals(clean, "PodWin", StringComparison.OrdinalIgnoreCase)) podwin = true;
                cur = parent;
            }

            state = podwin ? "True" : "False";
        }
        catch { state = "Unknown"; }

        var line = "WslIfeo; Utc=" + DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture) +
            "; Parent=" + (chain.Count > 0 ? chain[0] : "unknown") +
            "; Grandparent=" + (chain.Count > 1 ? chain[1] : "unknown") +
            "; PodWinAncestor=" + state;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            try { File.AppendAllText(@"__LOG__", line + "\r\n"); break; }
            catch { Thread.Sleep(50); }
        }

        return 1;
    }
}
'@

$hosted = $false
try { $hosted = Test-HostedArm64 } catch { $hosted = $false }
Emit "WslIfeo; DryRun=$($DryRun.IsPresent); PostSampleSeconds=$PostSampleSeconds; HostedArm64=$hosted"

if ($DryRun) {
    Emit 'WslIfeo; DryRun; WouldCompile=WindowsApplication'
    Emit 'WslIfeo; DryRun; WouldRegisterDebugger=wsl.exe'
    Emit 'WslIfeo; DryRun; WouldStop=wsl'
    exit 0
}

if (-not $hosted) {
    Emit 'WslIfeo; Skipped=NotHostedArm64'
    exit 0
}

try {
    if ([string]::IsNullOrWhiteSpace($StubDirectory) -or -not (Test-Path -LiteralPath $StubDirectory -PathType Container)) {
        Emit 'WslIfeo; Registered=False; Failed=NoStubDirectory'
        exit 0
    }

    $stubPath = [IO.Path]::Combine($StubDirectory, 'wsl-ifeo-stub.exe')
    $logPath = [IO.Path]::Combine($StubDirectory, 'wsl-ifeo.log')
    $debugger = "`"$stubPath`""
    Add-Type -TypeDefinition $stubSource.Replace('__LOG__', $logPath) -OutputAssembly $stubPath -OutputType WindowsApplication -Language CSharp -ErrorAction Stop -WarningAction SilentlyContinue
    if (-not (Test-Path -LiteralPath $stubPath -PathType Leaf)) {
        Emit 'WslIfeo; Registered=False; Failed=NoStub'
        exit 0
    }

    if (-not (Test-Path -LiteralPath $ifeoKey)) { New-Item -Path $ifeoKey -ErrorAction Stop | Out-Null }
    New-ItemProperty -LiteralPath $ifeoKey -Name Debugger -Value $debugger -PropertyType String -Force -ErrorAction Stop | Out-Null
    $readBack = (Get-ItemProperty -LiteralPath $ifeoKey -Name Debugger -ErrorAction Stop).Debugger
    if ($readBack -cne $debugger) {
        Emit 'WslIfeo; Registered=False; Failed=ReadBackMismatch'
        exit 0
    }

    Emit 'WslIfeo; Registered=True'
}
catch {
    Emit "WslIfeo; Registered=False; Failed=$(TypeName $_)"
    exit 0
}

try {
    foreach ($p in @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue) +
            @(Get-Process -Name 'WindowsTerminal' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match 'wsl' })) {
        $name = $p.ProcessName -replace '[^A-Za-z0-9_.\-]', '_'
        try {
            Stop-Process -Id $p.Id -Force -ErrorAction Stop
            Emit "WslIfeo; Stopped=$name"
        }
        catch { Emit "WslIfeo; StopFailed=$name; Failed=$(TypeName $_)" }
    }

    $seen = @{}
    $deadline = (Get-Date).AddSeconds($PostSampleSeconds)
    while ((Get-Date) -lt $deadline) {
        foreach ($p in @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue)) {
            try { $seen["$($p.Id):$($p.StartTime.Ticks)"] = $true } catch { $seen["$($p.Id)"] = $true }
        }
        Start-Sleep -Milliseconds 500
    }
    $stubLaunches = if (Test-Path -LiteralPath $logPath) { @(Get-Content -LiteralPath $logPath -ErrorAction Stop).Count } else { 0 }
    Emit "WslIfeo; PostMitigation; Seconds=$PostSampleSeconds; WslStarts=$($seen.Count); StubLaunches=$stubLaunches"
}
catch {
    Emit "WslIfeo; PostMitigation; Failed=$(TypeName $_)"
}

exit 0
