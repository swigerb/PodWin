function Write-StartupLaunchDiagnostics([System.Diagnostics.ProcessStartInfo] $StartInfo, [Exception] $Failure) {
    # Never emit exception prose, identities, or arbitrary path segments.
    [Console]::Error.WriteLine('Launch diagnostics (read-only; paths redacted):')
    $nativeCode = 'unavailable'
    $exception = $Failure
    for ($depth = 0; $exception -and $depth -lt 8; $depth++) {
        if ($exception -is [System.ComponentModel.Win32Exception]) {
            $nativeCode = [string]$exception.NativeErrorCode
            break
        }
        $exception = $exception.InnerException
    }
    [Console]::Error.WriteLine("NativeErrorCode=$nativeCode")

    $probes = [ordered]@{
        Paths = {
            $resolved = (Resolve-Path -LiteralPath $StartInfo.FileName -ErrorAction Stop).ProviderPath
            $cwd = (Resolve-Path -LiteralPath $StartInfo.WorkingDirectory -ErrorAction Stop).ProviderPath
            $sameDirectory = [string]::Equals((Split-Path -Parent $resolved), $cwd, [StringComparison]::OrdinalIgnoreCase)
            "Executable=<resolved-executable>; CWD=<resolved-directory>; CWDIsExecutableDirectory=$sameDirectory"
        }
        SHA256 = { (Get-FileHash -LiteralPath $StartInfo.FileName -Algorithm SHA256 -ErrorAction Stop).Hash }
        PEArchitecture = {
            $stream = [IO.File]::Open($StartInfo.FileName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $reader = [IO.BinaryReader]::new($stream)
            try {
                if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) { throw 'Invalid DOS header.' }
                $stream.Position = 0x3C
                $offset = $reader.ReadInt32()
                if ($offset -lt 64 -or $offset -gt $stream.Length - 6) { throw 'Invalid PE offset.' }
                $stream.Position = $offset
                if ($reader.ReadUInt32() -ne 0x4550) { throw 'Invalid PE signature.' }
                switch ($reader.ReadUInt16()) {
                    0x8664 { 'x64' }
                    0xAA64 { 'arm64' }
                    0x014C { 'x86' }
                    default { 'unknown-machine' }
                }
            }
            finally { $reader.Dispose() }
        }
        SignatureStatus = {
            [string](Get-AuthenticodeSignature -LiteralPath $StartInfo.FileName -ErrorAction Stop).Status
        }
        FileAttributes = {
            [string](Get-Item -LiteralPath $StartInfo.FileName -Force -ErrorAction Stop).Attributes
        }
        FileAccessSummary = {
            $acl = Get-Acl -LiteralPath $StartInfo.FileName -ErrorAction Stop
            # Request SID-based rules to avoid account-name resolution; never print identities.
            $rules = @($acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]))
            $allow = @($rules | Where-Object AccessControlType -eq Allow).Count
            $deny = @($rules | Where-Object AccessControlType -eq Deny).Count
            $inherited = @($rules | Where-Object IsInherited).Count
            "Protected=$($acl.AreAccessRulesProtected); AllowRules=$allow; DenyRules=$deny; InheritedRules=$inherited; EffectiveAccess=not-evaluated"
        }
        Elevation = {
            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
            try {
                $principal = [Security.Principal.WindowsPrincipal]::new($identity)
                "AdministratorToken=$($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))"
            }
            finally { $identity.Dispose() }
        }
    }
    foreach ($probe in $probes.GetEnumerator()) {
        try {
            $value = & $probe.Value
            [Console]::Error.WriteLine("$($probe.Key)=$value")
        }
        catch {
            [Console]::Error.WriteLine("$($probe.Key)=unavailable; DiagnosticHResult=$($_.Exception.HResult)")
        }
    }
}

function Invoke-StartupProcess([System.Diagnostics.ProcessStartInfo] $StartInfo) {
    try { [System.Diagnostics.Process]::Start($StartInfo) }
    catch {
        $launchFailure = $_
        try { Write-StartupLaunchDiagnostics $StartInfo $launchFailure.Exception }
        catch {
            [Console]::Error.WriteLine("LaunchDiagnostics=unavailable; DiagnosticHResult=$($_.Exception.HResult)")
        }
        finally {
            # Even an output/probe failure must not replace the original launch error.
            throw $launchFailure
        }
    }
}
function Assert-NativeSmokeExit {
    param(
        [bool] $HasExited,
        [Nullable[int]] $ExitCode,
        [int] $RemainingWindows
    )
    if ($RemainingWindows -ne 0) { throw 'Native smoke left a top-level window or crash dialog after close.' }
    if (-not $HasExited) { throw 'Native smoke timed out waiting for normal exit.' }
    if ($null -eq $ExitCode -or $ExitCode -ne 0) { throw 'Native smoke did not exit with code zero.' }
}

# What the harness says when the normal close does not end cleanly. The exit code is the app's own, so a crash shows here
# and nowhere else: 0xC000027B is a stowed exception from a callback that ran after the window closed. The reason is
# repeated only for this script's own checks. Any other failure names its type.
function Get-NativeSmokeExitFailureText($Failure, $Process) {
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $hasExited = $false
    $code = 'none'
    try {
        $hasExited = [bool] $Process.HasExited
        if ($hasExited) {
            $exitCode = [int] $Process.ExitCode
            $code = '{0} (0x{1})' -f $exitCode.ToString($invariant), $exitCode.ToString('X8', $invariant)
        }
    }
    catch { }
    $reason = [string] $Failure.Exception.Message
    if (-not $reason.StartsWith('Native smoke ', [StringComparison]::Ordinal)) { $reason = $Failure.Exception.GetType().Name }
    $text = "NativeSmokeExitFailure; Reason=$reason; HasExited=$hasExited; ExitCode=$code"
    # A crash at close leaves its record too. The line names the exception type and its HRESULT, and nothing else of it.
    if (Get-Command Get-PodWinCrashRecord -CommandType Function -ErrorAction SilentlyContinue) {
        $crash = [regex]::Match([string] (Get-PodWinCrashRecord), 'Type=(?<type>[^;\r\n]+); HResult=(?<hresult>0x[0-9A-Fa-f]{8})')
        if ($crash.Success) { $text += "; PodWinCrash=$($crash.Groups['type'].Value)/$($crash.Groups['hresult'].Value)" }
    }
    $text
}

# The reveal of a result runs for 1.5 seconds after the result appears. A close in that time is the worst moment for a
# timer or a queued callback of the result: it runs on a window that is gone, and the process ends with an error. Every
# run says how long after its last result it closed, and a clean one says whether it was inside that time.
function Get-CloseAfterResultText($ElapsedMilliseconds, [bool] $Clean) {
    if ($null -eq $ElapsedMilliseconds) { return '' }
    $ms = [long] $ElapsedMilliseconds
    if (-not $Clean) {
        return "MEASURED: the close was requested $ms ms after the last result appeared (its reveal runs 1500 ms)."
    }
    if ($ms -lt 1500) {
        return "PASS: PodWin exited cleanly although it was closed $ms ms after a result appeared, while the reveal of that result still ran."
    }
    "NOTE: PodWin was closed $ms ms after the last result appeared, after its reveal ended, so this run doesn't test a close during the reveal."
}

# A status line that screen readers hear waits 400 ms after its text changes before it says it, and it has a timer and queued
# callbacks of its own for that time. A close in that time is the worst moment for them, as it is for the reveal of a result.
# Every run that marked a status line says how long after the last change of one it closed, and a clean one says whether that
# was inside the wait.
function Get-CloseAfterStatusLineText($ElapsedMilliseconds, [bool] $Clean) {
    if ($null -eq $ElapsedMilliseconds) { return '' }
    $ms = [long] $ElapsedMilliseconds
    if (-not $Clean) {
        return "MEASURED: the close was requested $ms ms after a status line last changed (its wait is 400 ms)."
    }
    if ($ms -lt 400) {
        return "PASS: PodWin exited cleanly although it was closed $ms ms after a status line changed, while that line still waited to be read."
    }
    "NOTE: PodWin was closed $ms ms after the last status line changed, after its wait ended, so this run doesn't test a close during the wait."
}
