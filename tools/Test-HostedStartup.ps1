[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string] $Architecture,
    [ValidateRange(5, 30)][int] $StayAliveSeconds = 10
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

Write-Output "PROCESSOR_ARCHITECTURE=$env:PROCESSOR_ARCHITECTURE"
$path = (Resolve-Path -LiteralPath $Executable).Path
$stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
$reader = [IO.BinaryReader]::new($stream)
try {
    if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) { throw 'The startup executable is not a valid PE file.' }
    $stream.Position = 0x3C
    $offset = $reader.ReadInt32()
    if ($offset -lt 64 -or $offset -gt $stream.Length - 6) { throw 'The startup executable has an invalid PE offset.' }
    $stream.Position = $offset
    if ($reader.ReadUInt32() -ne 0x4550) { throw 'The startup executable has an invalid PE signature.' }
    $machine = $reader.ReadUInt16()
}
finally {
    $reader.Dispose()
}

$expected = if ($Architecture -eq 'x64') { 0x8664 } else { 0xAA64 }
if ($machine -ne $expected) {
    throw "Startup executable architecture mismatch: expected $Architecture (0x$($expected.ToString('X4'))), found 0x$($machine.ToString('X4'))."
}
Write-Output "PE machine type passed: $Architecture (0x$($machine.ToString('X4')))."

$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $path
$start.WorkingDirectory = Split-Path -Parent $path
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$process = [Diagnostics.Process]::Start($start)
if (-not $process) { throw 'PodWin did not start.' }
try {
    $deadline = [DateTime]::UtcNow.AddSeconds($StayAliveSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) {
            throw "PodWin exited during headless startup/prerequisite smoke with code $($process.ExitCode)."
        }
    }
    Write-Output "Headless startup/prerequisite smoke passed: PodWin remained alive for $StayAliveSeconds seconds."
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        $process.Kill()
        $process.WaitForExit()
    }
    $process.Dispose()
}
