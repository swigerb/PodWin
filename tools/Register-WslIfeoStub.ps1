<#
.SYNOPSIS
    Replaces wsl.exe launches on the hosted ARM64 runner with a windowless logging stub (#320).
.DESCRIPTION
    Something launches wsl.exe about every 30 s and its console is handed to WindowsTerminal, which steals
    the foreground from NativeSmoke. This compiles a WinExe stub (never creates a console), registers it as
    the Image File Execution Options Debugger for wsl.exe, and stops any wsl or wsl-titled terminal once.
    The stub logs one names-only line per launch and exits 1; it records no command lines, arguments,
    paths, environment values or user names. Run with Windows PowerShell 5.1 (Add-Type -OutputType).
    Failures are logged and swallowed. -DryRun prints what would happen and changes nothing.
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

$ErrorActionPreference = 'Continue'
$allowedLine = '^(WslLauncher|WslIfeo); [A-Za-z0-9=;_ .:\-]*$'
$ifeoKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'

function Emit([string] $Line) {
    if ($Line -cmatch $allowedLine) { Write-Host $Line } else { Write-Host 'WslIfeo; Dropped=NonAllowlisted' }
}

$stubSource = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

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
        try
        {
            var parents = new Dictionary<uint, uint>();
            var names = new Dictionary<uint, string>();
            var snap = CreateToolhelp32Snapshot(2, 0);
            var e = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
            for (var ok = First(snap, ref e); ok; ok = Next(snap, ref e)) { parents[e.Pid] = e.ParentPid; names[e.Pid] = e.Exe; }
            CloseHandle(snap);

            var chain = new List<string>();
            var cur = (uint)Process.GetCurrentProcess().Id;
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

            var line = "WslIfeo; Utc=" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") +
                "; Parent=" + (chain.Count > 0 ? chain[0] : "unknown") +
                "; Grandparent=" + (chain.Count > 1 ? chain[1] : "unknown") +
                "; PodWinAncestor=" + (podwin ? "True" : "False");
            File.AppendAllText(@"__LOG__", line + "\r\n");
        }
        catch { }
        return 1;
    }
}
'@

$stubPath = Join-Path "$StubDirectory" 'wsl-ifeo-stub.exe'
$logPath = Join-Path "$StubDirectory" 'wsl-ifeo.log'
Emit "WslIfeo; DryRun=$($DryRun.IsPresent); PostSampleSeconds=$PostSampleSeconds"

if ($DryRun) {
    Emit 'WslIfeo; DryRun; WouldCompile=WindowsApplication'
    Emit 'WslIfeo; DryRun; WouldRegisterDebugger=wsl.exe'
    Emit 'WslIfeo; DryRun; WouldStop=wsl'
    exit 0
}

try {
    if (-not $StubDirectory) { throw 'RUNNER_TEMP is not set.' }
    Add-Type -TypeDefinition $stubSource.Replace('__LOG__', $logPath) -OutputAssembly $stubPath -OutputType WindowsApplication -Language CSharp
    New-Item -Path $ifeoKey -Force | Out-Null
    New-ItemProperty -Path $ifeoKey -Name Debugger -Value "`"$stubPath`"" -PropertyType String -Force | Out-Null
    Emit 'WslIfeo; Registered=True'
}
catch {
    Emit "WslIfeo; Registered=False; Failed=$($_.Exception.GetType().Name -replace '[^A-Za-z0-9_.\-]', '_')"
    exit 0
}

try {
    foreach ($p in @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue) +
            @(Get-Process -Name 'WindowsTerminal' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match 'wsl' })) {
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        Emit "WslIfeo; Stopped=$($p.ProcessName -replace '[^A-Za-z0-9_.\-]', '_')"
    }

    $seen = @{}
    $deadline = (Get-Date).AddSeconds($PostSampleSeconds)
    while ((Get-Date) -lt $deadline) {
        foreach ($p in @(Get-Process -Name 'wsl' -ErrorAction SilentlyContinue)) { $seen["$($p.Id):$($p.StartTime.Ticks)"] = $true }
        Start-Sleep -Milliseconds 500
    }
    $stubLaunches = if (Test-Path -LiteralPath $logPath) { @(Get-Content -LiteralPath $logPath).Count } else { 0 }
    Emit "WslIfeo; PostMitigation; Seconds=$PostSampleSeconds; WslStarts=$($seen.Count); StubLaunches=$stubLaunches"
}
catch {
    Emit "WslIfeo; PostMitigation; Failed=$($_.Exception.GetType().Name -replace '[^A-Za-z0-9_.\-]', '_')"
}

exit 0
