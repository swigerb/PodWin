[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
$helper = Join-Path $PSScriptRoot 'StartupDiagnostics.ps1'
. $helper

# Exercise the exact exit classifier used before the native harness's cleanup kill.
Assert-NativeSmokeExit -HasExited $true -ExitCode 0 -RemainingWindows 0
foreach ($case in @(
    @{ HasExited = $true; ExitCode = 1; RemainingWindows = 0 },
    @{ HasExited = $false; ExitCode = $null; RemainingWindows = 0 },
    @{ HasExited = $false; ExitCode = $null; RemainingWindows = 1 },
    @{ HasExited = $true; ExitCode = 0; RemainingWindows = 1 },
    @{ HasExited = $true; ExitCode = $null; RemainingWindows = 0 }
)) {
    $rejected = $false
    try { Assert-NativeSmokeExit @case }
    catch { $rejected = $true }
    if (-not $rejected) { throw 'FAIL: native smoke accepted a non-clean exit.' }
}
Write-Output 'PASS: native smoke exit classifier rejects nonzero, timeout, missing exit code, and remaining windows.'

function Assert([bool] $Condition, [string] $Description) {
    if (-not $Condition) { throw "FAIL: $Description" }
}

# A close that does not end cleanly reports the app's own exit code: the crash of a callback that ran after the window
# closed is 0xC000027B, and the cleanup kill leaves no other trace of it. The messages of other failures are not repeated.
$crashed = [pscustomobject]@{ HasExited = $true; ExitCode = -1073741189 }
$ownCheck = [pscustomobject]@{ Exception = [InvalidOperationException]::new('Native smoke did not exit with code zero.') }
Assert ((Get-NativeSmokeExitFailureText $ownCheck $crashed) -ceq
    'NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=True; ExitCode=-1073741189 (0xC000027B)') `
    'A crash at close reports its exit code in decimal and in hex'
$foreign = [pscustomobject]@{ Exception = [TimeoutException]::new('a private path: C:\Users\someone') }
$running = [pscustomobject]@{ HasExited = $false; ExitCode = $null }
Assert ((Get-NativeSmokeExitFailureText $foreign $running) -ceq
    'NativeSmokeExitFailure; Reason=TimeoutException; HasExited=False; ExitCode=none') `
    'A process that is still up has no exit code, and a foreign message is not repeated'
Assert ((Get-NativeSmokeExitFailureText $ownCheck ([pscustomobject]@{ HasExited = $true; ExitCode = 1 })) -ceq
    'NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=True; ExitCode=1 (0x00000001)') `
    'An ordinary exit code is reported in both forms'
Assert ((Get-NativeSmokeExitFailureText $ownCheck $null) -ceq
    'NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=False; ExitCode=none') `
    'A process that cannot be read is not an error of its own'
# A crash at close leaves its record, which the harness reads from the file that it named (Test-Startup.ps1). The exit failure
# names the exception type and its HRESULT, and nothing else of it: the rest is in the failure record.
function Get-PodWinCrashRecord {
    'NativeSmokeCrash; Event=UiCrash; Type=System.Runtime.InteropServices.COMException; HResult=0x802B0014; Message=a private path: C:\Users\someone; Stack=at A'
}
Assert ((Get-NativeSmokeExitFailureText $ownCheck $crashed) -ceq
    'NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=True; ExitCode=-1073741189 (0xC000027B); PodWinCrash=System.Runtime.InteropServices.COMException/0x802B0014') `
    'A crash at close names the type and HRESULT of the exception, and not its message'
function Get-PodWinCrashRecord { $null }
Assert ((Get-NativeSmokeExitFailureText $ownCheck $crashed) -ceq
    'NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=True; ExitCode=-1073741189 (0xC000027B)') `
    'A run without a record has the exit failure of before'
Remove-Item Function:\Get-PodWinCrashRecord
# How long after its last result the run closed: nothing without a result, a pass inside the 1.5 s of the reveal, a note after.
Assert ((Get-CloseAfterResultText $null $true) -ceq '') 'A run without a result says nothing about it'
Assert ((Get-CloseAfterResultText 400 $true) -ceq
    'PASS: PodWin exited cleanly although it was closed 400 ms after a result appeared, while the reveal of that result still ran.') `
    'A clean close inside the reveal is a pass'
Assert ((Get-CloseAfterResultText 1499 $true).StartsWith('PASS: ', [StringComparison]::Ordinal)) 'The reveal runs up to 1500 ms'
Assert ((Get-CloseAfterResultText 1500 $true).StartsWith('NOTE: ', [StringComparison]::Ordinal)) 'A close after the reveal is no test of it'
Assert ((Get-CloseAfterResultText 400 $false) -ceq
    'MEASURED: the close was requested 400 ms after the last result appeared (its reveal runs 1500 ms).') `
    'A close that failed says when it came, and never passes'
Write-Output 'PASS: a close that does not end cleanly reports the app exit code and how long after its last result it came.'

# The same for a status line: its wait is 400 ms. Nothing without a mark, a pass inside the wait, a note after.
Assert ((Get-CloseAfterStatusLineText $null $true) -ceq '') 'A run that marked no status line says nothing about it'
Assert ((Get-CloseAfterStatusLineText 120 $true) -ceq
    'PASS: PodWin exited cleanly although it was closed 120 ms after a status line changed, while that line still waited to be read.') `
    'A clean close inside the wait is a pass'
Assert ((Get-CloseAfterStatusLineText 399 $true).StartsWith('PASS: ', [StringComparison]::Ordinal)) 'The wait runs up to 400 ms'
Assert ((Get-CloseAfterStatusLineText 400 $true).StartsWith('NOTE: ', [StringComparison]::Ordinal)) 'A close after the wait is no test of it'
Assert ((Get-CloseAfterStatusLineText 120 $false) -ceq
    'MEASURED: the close was requested 120 ms after a status line last changed (its wait is 400 ms).') `
    'A close that failed says when it came, and never passes'
Write-Output 'PASS: a close reports how long after the last change of a status line it came, and whether that was inside its wait.'

function Capture-Diagnostics($Info, $Failure) {
    $writer = [IO.StringWriter]::new()
    $previous = [Console]::Error
    try {
        [Console]::SetError($writer)
        Write-StartupLaunchDiagnostics $Info $Failure
        $writer.ToString()
    }
    finally { [Console]::SetError($previous); $writer.Dispose() }
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ".startup-diagnostics-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory | Out-Null
try {
    $file = Join-Path $scratch 'private-name.bin'
    $bytes = [byte[]]::new(134)
    $bytes[0] = 0x4D; $bytes[1] = 0x5A; $bytes[0x3C] = 128
    $bytes[128] = 0x50; $bytes[129] = 0x45
    $bytes[132] = 0x64; $bytes[133] = 0x86
    [IO.File]::WriteAllBytes($file, $bytes)
    $info = [Diagnostics.ProcessStartInfo]::new($file)
    $info.WorkingDirectory = $scratch
    $failure = [InvalidOperationException]::new('private failure text', [ComponentModel.Win32Exception]::new(5))
    $output = Capture-Diagnostics $info $failure
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    foreach ($expected in @('NativeErrorCode=5', "SHA256=$hash", 'PEArchitecture=x64',
        'CWDIsExecutableDirectory=True', 'SignatureStatus=', 'FileAttributes=',
        'FileAccessSummary=Protected=', 'EffectiveAccess=not-evaluated', 'Elevation=AdministratorToken=')) {
        Assert ($output.Contains($expected)) "Missing diagnostic: $expected"
    }
    foreach ($private in @($scratch, $file, 'private-name', 'private failure text', 'S-1-')) {
        Assert (-not $output.Contains($private)) 'Diagnostics leaked private data'
    }
    foreach ($machine in @(@(0x64, 0xAA, 'arm64'), @(0x4C, 0x01, 'x86'), @(0, 0, 'unknown-machine'))) {
        $bytes[132] = $machine[0]; $bytes[133] = $machine[1]
        [IO.File]::WriteAllBytes($file, $bytes)
        Assert ((Capture-Diagnostics $info $failure).Contains("PEArchitecture=$($machine[2])")) 'PE machine decoding'
    }
    foreach ($offset in @(0, [int]::MaxValue)) {
        [BitConverter]::GetBytes($offset).CopyTo($bytes, 0x3C)
        [IO.File]::WriteAllBytes($file, $bytes)
        Assert ((Capture-Diagnostics $info $failure).Contains('PEArchitecture=unavailable; DiagnosticHResult=')) 'Invalid PE offset'
    }
    [IO.File]::WriteAllBytes($file, [byte[]]@(1, 2))
    Assert ((Capture-Diagnostics $info $failure).Contains('PEArchitecture=unavailable; DiagnosticHResult=')) 'Truncated PE'
    $info.FileName = Join-Path $scratch 'missing.bin'
    $output = Capture-Diagnostics $info ([Exception]::new('private'))
    foreach ($probe in @('Paths', 'SHA256', 'PEArchitecture', 'SignatureStatus', 'FileAttributes', 'FileAccessSummary')) {
        Assert ($output.Contains("${probe}=unavailable; DiagnosticHResult=")) "Explicit failure for $probe"
    }
    Assert ($output.Contains('NativeErrorCode=unavailable')) 'No invented native error code'
    Assert (-not $output.Contains($scratch)) 'Failed probes leaked a path'

    # Replace only the real start expression in memory: no executable is launched.
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($helper, [ref]$tokens, [ref]$errors)
    Assert ($errors.Count -eq 0) 'Helper parses'
    $start = @($ast.FindAll({
        param($node)
        $node -is [Management.Automation.Language.InvokeMemberExpressionAst] -and
        $node.Extent.Text -eq '[System.Diagnostics.Process]::Start($StartInfo)'
    }, $true))
    Assert ($start.Count -eq 1) 'Exactly one start call; no retry'
    $source = [IO.File]::ReadAllText($helper)
    $fakeSource = $source.Remove($start[0].Extent.StartOffset, $start[0].Extent.Text.Length).
        Insert($start[0].Extent.StartOffset, 'Invoke-FakeStart')
    . ([scriptblock]::Create($fakeSource))
    $script:calls = 0
    $script:launchFailure = [ComponentModel.Win32Exception]::new(5)
    function Invoke-FakeStart { $script:calls++; throw $script:launchFailure }
    function Write-StartupLaunchDiagnostics { throw 'diagnostic writer failed' }
    $caught = $null
    $writer = [IO.StringWriter]::new()
    $previous = [Console]::Error
    try {
        [Console]::SetError($writer)
        try { Invoke-StartupProcess $info } catch { $caught = $_.Exception }
        Assert ($writer.ToString().Contains('LaunchDiagnostics=unavailable; DiagnosticHResult=')) 'Writer failure is explicit'
    }
    finally { [Console]::SetError($previous); $writer.Dispose() }
    Assert ([object]::ReferenceEquals($caught, $script:launchFailure)) 'Original exception survives diagnostic failure'
    Assert ($script:calls -eq 1) 'Failure never retries'
    function Invoke-FakeStart { $script:calls++; $info }
    Assert ([object]::ReferenceEquals((Invoke-StartupProcess $info), $info)) 'Success returns unchanged without diagnostics'

    $smokeRoot = Join-Path $PSScriptRoot 'Test-Startup.ps1'
    $smokeRootText = [IO.File]::ReadAllText($smokeRoot)
    $includePattern = '(?m)^\. \(Join-Path \$PSScriptRoot ''(?<part>Test-Startup\.[A-Za-z0-9]+\.ps1)''\)\r?\n'
    $smokeParts = @()
    $smokeBuilder = [Text.StringBuilder]::new($smokeRootText.Length)
    $smokePosition = 0
    foreach ($includeMatch in [regex]::Matches($smokeRootText, $includePattern)) {
        [void]$smokeBuilder.Append($smokeRootText, $smokePosition, $includeMatch.Index - $smokePosition)
        $partName = $includeMatch.Groups['part'].Value
        $partPath = Join-Path $PSScriptRoot $partName
        if (-not (Test-Path -LiteralPath $partPath -PathType Leaf)) {
            throw "Harness include part is missing: $partName"
        }
        $partText = [IO.File]::ReadAllText($partPath)
        if (-not $partText.EndsWith("`n")) {
            throw "Harness include part lacks a final newline: $partName"
        }
        [void]$smokeBuilder.Append($partText)
        $smokePosition = $includeMatch.Index + $includeMatch.Length
        $smokeParts += $partPath
    }
    [void]$smokeBuilder.Append($smokeRootText, $smokePosition, $smokeRootText.Length - $smokePosition)
    $smoke = $smokeBuilder.ToString()
    Assert ($smoke.Contains('$process = Invoke-StartupProcess $startInfo')) 'Smoke uses diagnostic launch wrapper'
    Assert ($smoke.Contains('exit 1')) 'Smoke preserves failure exit'
    Assert ($smoke.Contains("Environment = 'EnvironmentPageReady'")) 'Environment destination waits for its readiness AutomationId'
    Assert (-not $smoke.Contains('Environment management is not yet available')) 'Removed Environment placeholder is not expected'
    Assert (-not $smoke.Contains('Volume management is not yet available')) 'Removed Volumes notice is not expected'
    Assert (-not $smoke.Contains('Assert-NetworksSubtitle')) 'Removed Networks subtitle oracle is not invoked'
    Assert ([regex]::IsMatch($smoke, "elseif\s*\(\`$destination\s+-eq\s+'Environment'\)\s*\{\s*Assert-EnvironmentContent\s*\}")) `
        'Environment navigation invokes its content oracle'

    Add-Type -AssemblyName WindowsBase
    $smokeAst = [Management.Automation.Language.Parser]::ParseInput(
        $smoke, [ref]$tokens, [ref]$errors)
    Assert ($errors.Count -eq 0) 'Native oracle script parses'
    # Execute only the real finalizer with fake process/UIA boundaries; never launch the app.
    $finalizer = @($smokeAst.EndBlock.Statements | Where-Object {
        $_ -is [Management.Automation.Language.TryStatementAst]
    })[-1].Finally
    $windowQuery = @($finalizer.FindAll({
        param($node)
        $node -is [Management.Automation.Language.AssignmentStatementAst] -and
            $node.Left.Extent.Text -eq '$remainingWindows'
    }, $true))
    Assert ($windowQuery.Count -eq 1) 'Finalizer has one top-level-window query'
    $finalizerSource = $finalizer.Extent.Text
    $fakeFinalizer = $finalizerSource.Substring(1, $finalizerSource.Length - 2).
        Replace($windowQuery[0].Extent.Text, '$remainingWindows = $script:exitWindowCount').
        Replace('Stop-Process -Id $process.Id -Force -ErrorAction Stop', 'Invoke-FakeCleanup').
        Replace('exit 1', "throw 'Expected non-clean native exit'")
    Assert (-not $fakeFinalizer.Contains('Stop-Process') -and
        -not $fakeFinalizer.Contains('AutomationElement') -and
        -not $fakeFinalizer.Contains('exit 1')) 'Finalizer process/UIA/exit boundaries replaced'
    function Invoke-FakeCleanup {
        Assert $failed 'Failure must be recorded before cleanup kill'
        $script:exitKills++
        $process.HasExited = $true
    }
    # The run removes the file that its crash record was written to, whatever its result.
    function Remove-PodWinCrashRecord { $script:crashRecordRemovals++ }
    $exitCases = @(
        @{ Exits = $true; Code = 0; Windows = 0; Fails = $false; Kills = 0; Exited = $false; Owned = $false },
        @{ Exits = $true; Code = 42; Windows = 0; Fails = $true; Kills = 0; Exited = $false; Owned = $false },
        @{ Exits = $false; Code = 0; Windows = 0; Fails = $true; Kills = 1; Exited = $false; Owned = $false },
        @{ Exits = $false; Code = 0; Windows = 1; Fails = $true; Kills = 1; Exited = $false; Owned = $false },
        @{ Exits = $true; Code = 0; Windows = 1; Fails = $true; Kills = 0; Exited = $false; Owned = $false },
        @{ Exits = $true; Code = 42; Windows = 0; Fails = $true; Kills = 0; Exited = $true; Owned = $true },
        @{ Exits = $true; Code = 0; Windows = 0; Fails = $false; Kills = 0; Exited = $true; Owned = $true }
    )
    $exitErrors = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    try {
        [Console]::SetError($exitErrors)
        foreach ($case in $exitCases) {
            $script:exitWindowCount = $case.Windows
            $script:exitKills = 0
            $script:crashRecordRemovals = 0
            $script:secondProcess = $null
            $process = [pscustomobject]@{
                HasExited = [bool]$case.Exited; ExitCode = $case.Code; ExitsNormally = $case.Exits
                Id = 253; Disposals = 0; CloseCalls = 0
            }
            $process | Add-Member ScriptMethod CloseMainWindow { $this.CloseCalls++; return $true }
            $process | Add-Member ScriptMethod WaitForExit {
                param($Milliseconds)
                $this.HasExited = $this.HasExited -or $this.ExitsNormally
                return $this.HasExited
            }
            $process | Add-Member ScriptMethod Dispose { $this.Disposals++ }
            $failed = $false; $stderr = $null; $TimeoutSeconds = 1; $caught = $null
            $OwnedSession = $false; $ImagePull = $false; $ImagePicker = $false; $ImageTag = $false; $Events = $false; $ContainerRun = $false; $ContainerCopy = $false; $ContainerShell = $false; $PullAndRun = $false; $Volumes = $false;
            $resolvedScenario = 'Startup'
            $OwnedStartFailure = $case.Owned;
            $LateTermination = $false; $CrashPreview = $null
            $crashPreviewOwned = $false; $crashPreviewDirectory = $null
            $missingGuideOwned = $false; $missingGuideDirectory = $null
            $containerCopyOwned = $false
            try { & ([scriptblock]::Create($fakeFinalizer)) } catch { $caught = $_ }
            Assert ([bool]$caught -eq $case.Fails) 'Finalizer must preserve the expected exit result'
            if ($caught) {
                Assert ($caught.Exception.Message -ceq 'Expected non-clean native exit') 'Non-clean exit fails explicitly'
            }
            Assert ($script:exitKills -eq $case.Kills) 'Only a still-running fake process requires cleanup'
            Assert ($script:crashRecordRemovals -eq 1) 'The finalizer removes the crash record file exactly once'
            $expectedCloses = if ($case.Exited) { 0 } else { 1 }
            Assert ($process.CloseCalls -eq $expectedCloses -and $process.Disposals -eq 1) 'Normal close and process disposal occur exactly once'
        }
        # The failures say what the app exited with, which the cleanup kill would otherwise erase.
        $exitText = $exitErrors.ToString()
        Assert ($exitText.Contains('NativeSmokeExitFailure; Reason=Native smoke did not exit with code zero.; HasExited=True; ExitCode=42 (0x0000002A)')) `
            'A nonzero exit reports its exit code'
        Assert ($exitText.Contains('NativeSmokeExitFailure; Reason=Native smoke timed out waiting for normal exit.; HasExited=False; ExitCode=none')) `
            'A process that never exited reports no exit code'
        Assert ($exitText.Contains('Reason=Native smoke left a top-level window or crash dialog after close.')) `
            'A window that was left behind is reported'
    }
    finally { [Console]::SetError($previousError); $exitErrors.Dispose() }
    Write-Output 'PASS: actual native finalizer rejects non-clean exits before fake cleanup; seven cases, no app launch.'

    $fixtureFunctions = @($smokeAst.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Acquire-CrashPreviewFixture', 'Remove-OwnedCrashPreviewFixture')
    }, $true))
    Assert ($fixtureFunctions.Count -eq 2) 'Crash preview fixture helpers are present exactly once'
    . ([scriptblock]::Create(($fixtureFunctions.Extent.Text -join "`n")))
    $fixtureRoots = [System.Collections.Generic.List[string]]::new()
    function New-FixtureRoot {
        $dir = Join-Path ([IO.Path]::GetTempPath()) ('podwin-fixture-' + [Guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($dir)
        $fixtureRoots.Add($dir)
        $dir
    }
    try {
        # (a) A pre-existing directory is never deleted.
        $root = New-FixtureRoot
        $existing = Join-Path $root 'NativeSmokeCrashPreview'
        [void][IO.Directory]::CreateDirectory($existing)
        $sentinel = Join-Path $existing 'sentinel.txt'
        [IO.File]::WriteAllText($sentinel, 'keep')
        $threw = $false
        try { [void](Acquire-CrashPreviewFixture $existing) } catch { $threw = $true }
        Assert $threw 'Pre-existing fixture path must fail closed'
        Assert ([IO.File]::ReadAllText($sentinel) -ceq 'keep') 'Pre-existing sentinel survives untouched'
        Assert (@(Get-ChildItem -LiteralPath $root -Force).Count -eq 1) 'Failed acquisition leaves no acquire directory'
        $fresh = Join-Path $root 'NativeSmokeCrashPreview2'
        Assert ((Acquire-CrashPreviewFixture $fresh) -eq $true) 'Absent path is acquired'
        Assert ((Test-Path -LiteralPath $fresh -PathType Container) -and @(Get-ChildItem -LiteralPath $fresh -Force).Count -eq 0) 'Acquired fixture is an empty directory'
        Assert (@(Get-ChildItem -LiteralPath $root -Force -Filter '*.acquire-*').Count -eq 0) 'Successful acquisition leaves no acquire directory'

        # (b) An owned directory with only the expected files is removed.
        $owned = Join-Path (New-FixtureRoot) 'NativeSmokeCrashPreview'
        [void][IO.Directory]::CreateDirectory($owned)
        [IO.File]::WriteAllText((Join-Path $owned 'diagnostics.log'), 'x')
        [IO.File]::WriteAllText((Join-Path $owned '.writer.lock'), '')
        [IO.File]::WriteAllText((Join-Path $owned 'settings.json'), '{}')
        Remove-OwnedCrashPreviewFixture $owned
        Assert (-not (Test-Path -LiteralPath $owned)) 'Owned expected fixture is removed'

        # (c) An unexpected file blocks all deletion.
        $owned = Join-Path (New-FixtureRoot) 'NativeSmokeCrashPreview'
        [void][IO.Directory]::CreateDirectory($owned)
        [IO.File]::WriteAllText((Join-Path $owned 'diagnostics.log'), 'x')
        $extra = Join-Path $owned 'extra.txt'
        [IO.File]::WriteAllText($extra, 'keep')
        Remove-OwnedCrashPreviewFixture $owned 3>$null
        Assert ([IO.File]::ReadAllText($extra) -ceq 'keep') 'Unexpected file survives'
        Assert (Test-Path -LiteralPath (Join-Path $owned 'diagnostics.log')) 'Fixture left intact when shape mismatches'

        # (d) A junction is refused and its target is untouched.
        $root = New-FixtureRoot
        $target = Join-Path $root 'target'
        [void][IO.Directory]::CreateDirectory($target)
        $targetSentinel = Join-Path $target 'diagnostics.log'
        [IO.File]::WriteAllText($targetSentinel, 'keep')
        $junction = Join-Path $root 'NativeSmokeCrashPreview'
        $null = & cmd.exe /c mklink /J "$junction" "$target"
        Assert (Test-Path -LiteralPath $junction) 'Junction created for the test'
        try {
            Remove-OwnedCrashPreviewFixture $junction 3>$null
            Assert ([IO.File]::ReadAllText($targetSentinel) -ceq 'keep') 'Junction target survives'
            Assert (Test-Path -LiteralPath $junction) 'Junction left in place'
            $threw = $false
            try { [void](Acquire-CrashPreviewFixture $junction) } catch { $threw = $true }
            Assert $threw 'Junction counts as pre-existing'
            Assert ([IO.File]::ReadAllText($targetSentinel) -ceq 'keep') 'Junction target survives failed acquisition'
            Assert (@(Get-ChildItem -LiteralPath $root -Force -Filter '*.acquire-*').Count -eq 0) 'Junction failure leaves no acquire directory'
        }
        finally { [IO.Directory]::Delete($junction) }

        # Both preview modes must acquire isolated settings; only Saved reports to diagnostics.log.
        $acquireCalls = @($smokeAst.FindAll({
            param($node)
            $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Acquire-CrashPreviewFixture'
        }, $true))
        Assert ($acquireCalls.Count -eq 1) 'Exactly one acquisition call'
        $guard = $acquireCalls[0].Parent
        while ($guard -and -not ($guard -is [Management.Automation.Language.IfStatementAst] -and
                $guard.Clauses[0].Item1.Extent.Text -ceq '$CrashPreview')) { $guard = $guard.Parent }
        Assert ([bool]$guard) 'Acquisition is guarded by a CrashPreview selection'
        $ownedSets = @($smokeAst.FindAll({
            param($node)
            $node -is [Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left.Extent.Text -eq '$crashPreviewOwned' -and $node.Right.Extent.Text -eq '$true'
        }, $true))
        Assert ([bool]($ownedSets.Count -eq 1 -and $ownedSets[0].Extent.StartOffset -gt $guard.Extent.StartOffset -and
            $ownedSets[0].Extent.EndOffset -lt $guard.Extent.EndOffset)) 'Ownership is only set inside the preview guard'
        $removeCalls = @($smokeAst.FindAll({
            param($node)
            $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Remove-OwnedCrashPreviewFixture'
        }, $true))
        Assert ($removeCalls.Count -eq 1) 'Exactly one cleanup call'
        $cleanupGuard = $removeCalls[0].Parent
        while ($cleanupGuard -and -not ($cleanupGuard -is [Management.Automation.Language.IfStatementAst])) { $cleanupGuard = $cleanupGuard.Parent }
        Assert ([bool]($cleanupGuard -and $cleanupGuard.Clauses[0].Item1.Extent.Text -ceq '$crashPreviewOwned')) 'Cleanup is guarded by acquired ownership only'
    }
    finally {
        foreach ($dir in $fixtureRoots) {
            if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
        }
    }
    Write-Output 'PASS: crash preview fixture is never deleted when pre-existing; owned cleanup is allowlisted, non-recursive, and refuses junctions.'

    $oracleFunctions = @($smokeAst.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Test-VisibleBounds', 'Test-BoundsInViewport', 'Test-RectInside', 'Assert-VisibleBounds',
            'Get-InventoryViewport', 'Assert-EnvironmentContent',
            'Wait-ForUi', 'Assert-DisabledButton', 'Assert-ButtonAbsentOrDisabled', 'Assert-PrerequisiteRetry')
    }, $true))
    Assert ($oracleFunctions.Count -eq 10) 'Native oracle helpers are present exactly once'
    # The production helpers bind real AutomationElement values. These geometry-only probes use
    # structural PSCustomObject fixtures, so strip only the element type in the extracted copies.
    $elementConstraint =
        '[System.Windows.Automation.AutomationElement] $Element'
    $oracleSource = ($oracleFunctions.Extent.Text -join "`n").Replace(
        $elementConstraint, '$Element')
    . ([scriptblock]::Create($oracleSource))

    $visibleBoundsFunction = $oracleFunctions | Where-Object Name -eq 'Test-VisibleBounds'
    $boundsFunction = $oracleFunctions | Where-Object Name -eq 'Test-BoundsInViewport'
    $boundsSource = $boundsFunction.Extent.Text
    $zeroDimensionMutation = $boundsSource.Replace(
        '$Bounds.Width -gt 0 -and $Bounds.Height -gt 0',
        '$Bounds.Width -ge 0 -and $Bounds.Height -ge 0')
    Assert ($zeroDimensionMutation -ne $boundsSource) 'Zero-dimension mutation target exists'
    $zeroDimensionMutation = $zeroDimensionMutation.Replace(
        'function Test-BoundsInViewport(', 'function Test-BoundsInViewportWeak(')
    . ([scriptblock]::Create($zeroDimensionMutation))
    $zeroDimensionVisibleMutation = $visibleBoundsFunction.Extent.Text.Replace(
        $elementConstraint, '$Element').Replace(
        'Test-BoundsInViewport', 'Test-BoundsInViewportWeak').Replace(
        'function Test-VisibleBounds(', 'function Test-VisibleBoundsWeak(')
    . ([scriptblock]::Create($zeroDimensionVisibleMutation))

    $containmentMutation = [regex]::Replace(
        $boundsSource,
        '\$Bounds\.Left -ge \$Viewport\.Left -and \$Bounds\.Top -ge \$Viewport\.Top -and\s+\$Bounds\.Right -le \$Viewport\.Right -and \$Bounds\.Bottom -le \$Viewport\.Bottom',
        '$true')
    Assert ($containmentMutation -ne $boundsSource) 'Containment mutation target exists'
    $containmentMutation = $containmentMutation.Replace(
        'function Test-BoundsInViewport(', 'function Test-BoundsInViewportContainmentWeak(')
    . ([scriptblock]::Create($containmentMutation))
    $containmentVisibleMutation = $visibleBoundsFunction.Extent.Text.Replace(
        $elementConstraint, '$Element').Replace(
        'Test-BoundsInViewport', 'Test-BoundsInViewportContainmentWeak').Replace(
        'function Test-VisibleBounds(', 'function Test-VisibleBoundsContainmentWeak(')
    . ([scriptblock]::Create($containmentVisibleMutation))

    $windowBounds = [System.Windows.Rect]::new(10, 20, 100, 80)
    function New-TestElement([System.Windows.Rect] $Bounds, [bool] $Offscreen = $false) {
        [pscustomobject]@{
            Current = [pscustomobject]@{
                IsOffscreen = $Offscreen
                BoundingRectangle = $Bounds
            }
        }
    }
    function Assert-OracleRejected($Element, [System.Windows.Rect] $Viewport, [string] $Description) {
        $rejected = $false
        try { Assert-VisibleBounds $Element $Viewport $Description } catch { $rejected = $true }
        Assert $rejected $Description
    }
    $diagnosticsWriter = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    try {
        [Console]::SetError($diagnosticsWriter)
        Assert (Test-VisibleBounds (New-TestElement ([System.Windows.Rect]::new(20, 30, 40, 20))) $windowBounds) 'Contained bounds accepted'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 30, 0, 20))) $windowBounds 'Zero-width bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 30, 40, 0))) $windowBounds 'Zero-height bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::Empty)) $windowBounds 'Empty bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 30, 40, 20)) $true) $windowBounds 'Offscreen bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(5, 30, 40, 20))) $windowBounds 'Clipped bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 30, 100, 20))) $windowBounds 'Outside bounds rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 95, 40, 10))) $windowBounds 'Clipped row text rejected'
        Assert-OracleRejected (New-TestElement ([System.Windows.Rect]::new(20, 30, 40, 20))) ([System.Windows.Rect]::Empty) 'Empty viewport rejected'
    }
    finally { [Console]::SetError($previousError); $diagnosticsWriter.Dispose() }
    Assert (-not $diagnosticsWriter.ToString().Contains('private')) 'Bounds diagnostics contain no element text'
    Assert (Test-VisibleBoundsWeak (New-TestElement ([System.Windows.Rect]::new(20, 30, 0, 20))) $windowBounds) 'Zero-width negative case catches weakened dimension check'
    Assert (Test-VisibleBoundsContainmentWeak (New-TestElement ([System.Windows.Rect]::new(5, 30, 40, 20))) $windowBounds) 'Clipped negative case catches weakened containment check'

    # Run the actual Retry call sites and wait loop with fake lookups, never UIA.
    $retryFunction = $oracleFunctions | Where-Object Name -eq 'Assert-PrerequisiteRetry'
    $prerequisiteChecks = @($retryFunction.Body.EndBlock.Statements | Where-Object {
        $helpers = @($_.FindAll({
            param($node)
            $node -is [Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -in @('Assert-DisabledButton', 'Assert-ButtonAbsentOrDisabled')
        }, $true))
        $helpers.Count -gt 0 -or $_.Extent.Text -match "By-Id 'RefreshButton'"
    })
    Assert ($prerequisiteChecks.Count -eq 6) 'Retry checks collapsed launch actions and absent Refresh states'
    $absentChecks = @($prerequisiteChecks | Where-Object { $_.Extent.Text -match 'Assert-ButtonAbsentOrDisabled' })
    Assert ($absentChecks.Count -eq 4) 'First-run retry, Connect, Create and Reconnect are checked with the absent-or-disabled helper'
    $firstRunCheckAgainCheck = @($absentChecks | Where-Object { $_.Extent.Text -match "'FirstRunCheckAgain'" })[0]
    $connectCheck = @($absentChecks | Where-Object { $_.Extent.Text -match "'ConnectButton'" })[0]
    $createCheck = @($absentChecks | Where-Object { $_.Extent.Text -match "'CreateOwnedSessionButton'" })[0]
    $reconnectCheck = @($absentChecks | Where-Object { $_.Extent.Text -match "'ReconnectOwnedSessionButton'" })[0]
    $absentRefreshChecks = @($prerequisiteChecks | Where-Object {
        $_.Extent.Text -match "By-Id 'RefreshButton'"
    })
    Assert ($absentRefreshChecks.Count -eq 2) 'Retry checks blocked and recovered Refresh are absent'
    $retryCases = @(
        @{ Source = $firstRunCheckAgainCheck.Extent.Text; Id = 'FirstRunCheckAgain'; Mode = 'absent-or-disabled'; Failure = 'The prerequisite panel left the step-1 Check again action enabled.' },
        @{ Source = $connectCheck.Extent.Text; Id = 'ConnectButton'; Mode = 'absent-or-disabled'; Failure = 'Blocked prerequisites enabled ConnectButton.' },
        @{ Source = $createCheck.Extent.Text; Id = 'CreateOwnedSessionButton'; Mode = 'absent-or-disabled'; Failure = 'Blocked prerequisites enabled CreateOwnedSessionButton.' },
        @{ Source = $reconnectCheck.Extent.Text; Id = 'ReconnectOwnedSessionButton'; Mode = 'absent-or-disabled'; Failure = 'Blocked prerequisites enabled ReconnectOwnedSessionButton.' },
        @{ Source = $absentRefreshChecks[0].Extent.Text; Id = 'RefreshButton'; Mode = 'absent'; Failure = 'Blocked prerequisites exposed RefreshButton.' },
        @{ Source = $absentRefreshChecks[1].Extent.Text; Id = 'RefreshButton'; Mode = 'absent'; Failure = 'Discovery recovery exposed the disconnected Containers RefreshButton.' }
    )
    $TimeoutSeconds = 1
    $phase = 'harmless prerequisite retry regression'
    function Assert-Running {}
    function By-Id([string] $Id) {
        Assert ($Id -in 'FirstRunCheckAgain', 'ConnectButton', 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton', 'RefreshButton') "Unexpected fake control lookup: $Id"
        if ($Id -eq $script:retryTarget) {
            $script:retryLookups++
            if ($script:retryState -eq 'absent' -or
                ($script:retryState -eq 'delayed-disabled' -and $script:retryLookups -eq 1)) { return }
        }
        [pscustomobject]@{
            Current = [pscustomobject]@{ IsEnabled = $Id -eq $script:retryTarget -and $script:retryState -eq 'enabled' }
        }
    }
    function Assert-RetryCase($Case, [string] $State) {
        $script:retryTarget = $Case.Id
        $script:retryState = $State
        $script:retryLookups = 0
        $caught = $null
        try { & ([scriptblock]::Create($Case.Source)) } catch { $caught = $_ }
        Assert ($script:retryLookups -gt 0) "$($Case.Id) must actually be looked up"
        if ($Case.Mode -eq 'absent') {
            if ($State -eq 'absent') {
                Assert (-not $caught) "Absent $($Case.Id) must be accepted: $caught"
            }
            else {
                Assert ($caught -and $caught.Exception.Message -ceq $Case.Failure) `
                    "$State $($Case.Id) must fail with the scenario assertion"
            }
            return
        }
        if ($Case.Mode -eq 'absent-or-disabled') {
            if ($State -eq 'enabled') {
                Assert ($caught -and $caught.Exception.Message -ceq $Case.Failure) `
                    "Enabled $($Case.Id) must fail with the scenario assertion"
            }
            else { Assert (-not $caught) "$($State) $($Case.Id) must be accepted: $caught" }
            return
        }
        switch ($State) {
            absent {
                Assert ($caught -and $caught.Exception.Message -eq 'Native UI assertion timed out.') `
                    "Absent $($Case.Id) must time out, not pass or dereference null"
            }
            enabled {
                Assert ($caught -and $caught.Exception.Message -ceq $Case.Failure) `
                    "Enabled $($Case.Id) must fail with the scenario assertion"
            }
            default {
                Assert (-not $caught) "Disabled $($Case.Id) must be accepted: $caught"
                if ($State -eq 'delayed-disabled') {
                    Assert ($script:retryLookups -ge 2) 'Transient absence must be awaited'
                }
            }
        }
    }
    $retryDiagnostics = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    $availabilityCases = 0
    try {
        [Console]::SetError($retryDiagnostics)
        foreach ($case in $retryCases) {
            $states = if ($case.Mode -in 'absent-or-disabled', 'absent') {
                'absent', 'disabled', 'enabled'
            }
            else { 'absent', 'disabled', 'enabled', 'delayed-disabled' }
            foreach ($state in $states) {
                Assert-RetryCase $case $state
                $availabilityCases++
            }
        }
        Assert (-not $retryDiagnostics.ToString().Contains("Timed out waiting for RefreshButton")) `
            'Refresh absence does not use the old disabled-state wait'
    }
    finally { [Console]::SetError($previousError); $retryDiagnostics.Dispose() }

    $connectWaits = @($retryFunction.Body.FindAll({
        param($node)
        $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Wait-ForUi' -and
            $node.CommandElements[-1].Extent.Text -in @(
                "'startup session selected without connecting'", "'recovered session available to connect'")
    }, $true))
    Assert ($connectWaits.Count -eq 2) 'Both Retry scenario Connect readiness waits are covered'
    $readinessCases = 0
    foreach ($wait in $connectWaits) {
        foreach ($state in 'absent', 'disabled', 'enabled') {
            $script:retryTarget = 'ConnectButton'; $script:retryState = $state; $script:retryLookups = 0
            $ready = & ($wait.CommandElements[1].ScriptBlock.GetScriptBlock())
            Assert ($script:retryLookups -eq 1 -and [bool]$ready -eq ($state -eq 'enabled')) `
                "Connect readiness must require a present, enabled control: $state"
            $readinessCases++
        }
    }

    $absentOrDisabledSource = ($oracleFunctions | Where-Object Name -eq 'Assert-ButtonAbsentOrDisabled').Extent.Text
    $absentOrDisabledDefinition = (Get-Command Assert-ButtonAbsentOrDisabled).Definition
    $disabledSource = ($oracleFunctions | Where-Object Name -eq 'Assert-DisabledButton').Extent.Text
    $enabledMutation = $disabledSource.Replace('if ($button.Current.IsEnabled)', 'if ($false)')
    $absentOrDisabledMutation = $absentOrDisabledSource.Replace('if ($button -and $button.Current.IsEnabled)', 'if ($false)')
    Assert ($enabledMutation -ne $disabledSource) 'Disabled-helper mutation target exists'
    Assert ($absentOrDisabledMutation -ne $absentOrDisabledSource) 'Absent-or-disabled mutation target exists'
    try {
        . ([scriptblock]::Create($enabledMutation))
        . ([scriptblock]::Create($absentOrDisabledMutation))
        foreach ($case in $retryCases) {
            $mutatedCase = $case.Clone()
            if ($case.Mode -eq 'absent') {
                $mutatedCase.Source = $case.Source.Replace(
                    "if (By-Id 'RefreshButton')", 'if ($false)')
                Assert ($mutatedCase.Source -ne $case.Source) 'Refresh absence mutation target exists'
            }
            $caught = $null
            try { Assert-RetryCase $mutatedCase 'enabled' } catch { $caught = $_ }
            Assert ($null -ne $caught) `
                "Enabled-control regression detects removal of the real rejection ($($case.Mode), $($case.Id), $($case.Failure))"
        }
    }
    finally {
        . ([scriptblock]::Create($disabledSource))
        . ([scriptblock]::Create($absentOrDisabledSource))
    }
    Assert ((Get-Command Assert-ButtonAbsentOrDisabled).Definition -ceq $absentOrDisabledDefinition) 'Absent-or-disabled helper restored exactly'
    foreach ($case in $retryCases) { Assert-RetryCase $case 'enabled' }
    Write-Output "PASS: prerequisite retry: $availabilityCases availability cases, $readinessCases readiness cases, prior null failure, $($retryCases.Count) enabled-guard mutation detections; original helpers restored."

    $retryStatements = @($retryFunction.Body.EndBlock.Statements)
    $accentAssignments = @()
    $accentGuards = @()
    $emptyStateGuards = @()
    $accentAssignmentIndex = -1
    $accentGuardIndex = -1
    $emptyStateGuardIndex = -1
    for ($statementIndex = 0; $statementIndex -lt $retryStatements.Count; $statementIndex++) {
        $statement = $retryStatements[$statementIndex]
        if ($statement -is [Management.Automation.Language.AssignmentStatementAst] -and
            $statement.Left.Extent.Text -eq '$accentRetryActions') {
            $accentAssignments += $statement
            $accentAssignmentIndex = $statementIndex
        }
        if ($statement -is [Management.Automation.Language.IfStatementAst] -and
            $statement.Clauses.Count -eq 1 -and
            $statement.Clauses[0].Item1.Extent.Text -match '\$accentRetryActions\.Count\s+-ne\s+1') {
            $accentGuards += $statement
            $accentGuardIndex = $statementIndex
        }
        if ($statement -is [Management.Automation.Language.IfStatementAst] -and
            $statement.Clauses.Count -eq 1 -and
            $statement.Clauses[0].Item1.Extent.Text -ceq "By-Id 'ContainersEmptyStateTitle'") {
            $emptyStateGuards += $statement
            $emptyStateGuardIndex = $statementIndex
        }
    }
    Assert ($accentAssignments.Count -eq 1) 'Exactly one top-level accent retry action assignment is present'
    Assert ($accentGuards.Count -eq 1) 'Exactly one top-level accent retry action count guard is present'
    Assert ($emptyStateGuards.Count -eq 1) 'Exactly one top-level blocked Containers empty-state guard is present'
    Assert ($accentAssignmentIndex -lt $accentGuardIndex -and $accentGuardIndex -lt $emptyStateGuardIndex) `
        'Top-level accent assignment must precede the guard, and the guard must precede the blocked empty-state guard'

    $deepAccentAssignments = @($retryFunction.Body.FindAll({
        param($node)
        if ($node -is [Management.Automation.Language.AssignmentStatementAst]) {
            $left = $node.Left
            while ($left -is [Management.Automation.Language.ConvertExpressionAst]) {
                $left = $left.Child
            }
            $left -is [Management.Automation.Language.VariableExpressionAst] -and
                $left.VariablePath.UserPath -ieq 'accentRetryActions'
        }
        else {
            $false
        }
    }, $true))
    $deepAssignmentDescriptions = @($deepAccentAssignments | ForEach-Object {
        $assignmentLine = $_.Extent.StartLineNumber
        $assignmentText = [string]$_.Extent.Text
        $assignmentText = $assignmentText -replace "`r?`n", ' '
        "${assignmentLine}: ${assignmentText}"
    })
    $deepAssignmentCountDescription = if ($deepAssignmentDescriptions.Count -gt 0) {
        $deepAssignmentDescriptions -join '; '
    }
    else {
        'none'
    }
    Assert ($deepAccentAssignments.Count -eq 1) `
        "Exactly one deep accent retry action assignment is required in the whole function; found $($deepAccentAssignments.Count): $deepAssignmentCountDescription"
    Assert ([object]::ReferenceEquals($deepAccentAssignments[0], $accentAssignments[0])) `
        'The deep accent retry action assignment must be the selected top-level assignment'

    $trapNodes = @($retryFunction.FindAll({
        param($node)
        $node -is [Management.Automation.Language.TrapStatementAst]
    }, $true))
    Assert ($trapNodes.Count -eq 0) `
        'Assert-PrerequisiteRetry contains a trap that may swallow check failures'

    $assertPredecessorsLive = {
        param([object[]] $Statements, [int] $BeforeIndex, [string] $CheckName)
        for ($predecessorIndex = 0; $predecessorIndex -lt $BeforeIndex; $predecessorIndex++) {
            $predecessor = $Statements[$predecessorIndex]
            $terminators = @($predecessor.FindAll({
                param($node)
                $node -is [Management.Automation.Language.ReturnStatementAst] -or
                $node -is [Management.Automation.Language.ExitStatementAst] -or
                $node -is [Management.Automation.Language.BreakStatementAst] -or
                $node -is [Management.Automation.Language.ContinueStatementAst] -or
                $node -is [Management.Automation.Language.ThrowStatementAst]
            }, $true))
            foreach ($terminator in $terminators) {
                $allowed = $false
                if ($terminator -is [Management.Automation.Language.ThrowStatementAst]) {
                    if ($terminator.Extent.Text.Trim() -ceq 'throw') {
                        $allowed = $true
                    }
                    else {
                        $nearestBlock = $terminator.Parent
                        while ($nearestBlock -and
                            -not ($nearestBlock -is [Management.Automation.Language.StatementBlockAst])) {
                            $nearestBlock = $nearestBlock.Parent
                        }
                        if ($nearestBlock -and
                            $nearestBlock.Parent -is [Management.Automation.Language.IfStatementAst]) {
                            $ifParent = $nearestBlock.Parent
                            foreach ($clause in $ifParent.Clauses) {
                                if ([object]::ReferenceEquals($clause.Item2, $nearestBlock)) {
                                    $allowed = $true
                                }
                            }
                        }
                    }
                }
                elseif ($terminator -is [Management.Automation.Language.ReturnStatementAst]) {
                    $ancestor = $terminator.Parent
                    while ($ancestor) {
                        if ($ancestor -is [Management.Automation.Language.ScriptBlockExpressionAst]) {
                            $allowed = $true
                            break
                        }
                        $ancestor = $ancestor.Parent
                    }
                }
                if (-not $allowed) {
                    Assert $false `
                        "Live-liveness for $CheckName rejects $($terminator.GetType().Name) in predecessor statement: $($predecessor.Extent.Text)"
                }
            }
        }
    }

    & $assertPredecessorsLive $retryStatements $accentAssignmentIndex 'accent retry action assignment'
    & $assertPredecessorsLive $retryStatements $accentGuardIndex 'accent retry action count guard'
    & $assertPredecessorsLive $retryStatements $emptyStateGuardIndex 'blocked Containers empty-state guard'

    $firstRunCheckIndex = -1
    for ($statementIndex = 0; $statementIndex -lt $retryStatements.Count; $statementIndex++) {
        $statementHasFirstRunCheck = @($retryStatements[$statementIndex].FindAll({
            param($node)
            $node -is [Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -eq 'Assert-ButtonAbsentOrDisabled' -and
                $node.Extent.Text -match "'FirstRunCheckAgain'"
        }, $true))
        if ($statementHasFirstRunCheck.Count -gt 0) {
            $firstRunCheckIndex = $statementIndex
            break
        }
    }
    Assert ($firstRunCheckIndex -ge 0) 'Exactly one top-level statement containing the FirstRunCheckAgain assertion is present'
    & $assertPredecessorsLive $retryStatements $firstRunCheckIndex "r1 step-1 Assert-ButtonAbsentOrDisabled 'FirstRunCheckAgain'"

    $accentAssignment = $accentAssignments[0]
    $accentGuard = $accentGuards[0]
    $accentBlockSource = $accentAssignment.Extent.Text + "`n" + $accentGuard.Extent.Text
    function By-Id([string] $Id) {
        Assert ($Id -in 'PrerequisiteCheckAgain', 'FirstRunCheckAgain') "Unexpected accent retry lookup: $Id"
        if ($script:accentPresent -gt 0 -and $Id -eq 'PrerequisiteCheckAgain') {
            return [pscustomobject]@{
                Current = [pscustomobject]@{ IsEnabled = $true; IsOffscreen = $false }
            }
        }
        if ($script:accentPresent -gt 1 -and $Id -eq 'FirstRunCheckAgain') {
            return [pscustomobject]@{
                Current = [pscustomobject]@{ IsEnabled = $true; IsOffscreen = $false }
            }
        }
    }
    $accentCases = 0
    foreach ($present in 0, 1, 2) {
        $script:accentPresent = $present
        $caught = $null
        try { & ([scriptblock]::Create($accentBlockSource)) } catch { $caught = $_ }
        if ($present -eq 1) {
            Assert (-not $caught) 'One present, enabled, onscreen accent retry action passes'
        }
        else {
            Assert ($caught -and $caught.Exception.Message -ceq
                "PrerequisiteRetry exposed $present Check again accent actions; expected exactly one.") `
                "Accent retry count $present must throw the exact single-action failure"
        }
        $accentCases++
    }

    $emptyStateGuard = $emptyStateGuards[0]
    $emptyStateSource = $emptyStateGuard.Extent.Text
    Assert ($emptyStateSource.Contains(
        "throw 'The prerequisite panel left the redundant Containers blocked empty-state block visible.'")) `
        'Blocked Containers empty-state throw text is present'
    function By-Id([string] $Id) {
        Assert ($Id -eq 'ContainersEmptyStateTitle') "Unexpected empty-state lookup: $Id"
        if ($script:emptyStatePresent) {
            [pscustomobject]@{
                Current = [pscustomobject]@{}
            }
        }
    }
    foreach ($present in $false, $true) {
        $script:emptyStatePresent = $present
        $caught = $null
        try { & ([scriptblock]::Create($emptyStateSource)) } catch { $caught = $_ }
        if ($present) {
            Assert ($caught -and $caught.Exception.Message -ceq
                'The prerequisite panel left the redundant Containers blocked empty-state block visible.') `
                'Present blocked Containers empty state throws the exact failure'
        }
        else {
            Assert (-not $caught) 'Absent blocked Containers empty state passes'
        }
    }
    Write-Output "PASS: prerequisite harness: $accentCases accent count cases; 0/1/2 reject exact guard behavior, and blocked empty-state absent/present behavior is pinned."

    $script:environmentContentNames = @(
        'Inventory connection',
        'External WSLc sessions',
        'Session manager version',
        'WSL version',
        'Not reported',
        'WSLc version',
        '3.0.4'
    )
    $script:environmentUiNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($name in $script:environmentContentNames) { $null = $script:environmentUiNames.Add($name) }
    function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
        $result = & $Condition
        if (-not $result) { throw "Missing fake UIA content: $Description" }
        $result
    }
    function By-Name([string] $Name) {
        if ($script:environmentUiNames.Contains($Name)) { [pscustomobject]@{ Name = $Name } }
    }
    function Wait-InViewport([scriptblock] $Find, [string] $Description) {
        $result = & $Find
        if (-not $result) { throw "Missing fake UIA content in viewport: $Description" }
        $result
    }
    Assert-EnvironmentContent
    Assert ($script:environmentUiNames.Contains('Inventory connection')) `
        'Synthetic Environment tiles remain present in the content fixture'
    $null = $script:environmentUiNames.Remove('WSLc version')
    $missingContentRejected = $false
    try { Assert-EnvironmentContent } catch { $missingContentRejected = $true }
    Assert $missingContentRejected 'Missing Environment content fails despite healthy synthetic status'
    $null = $script:environmentUiNames.Add('WSLc version')
    $null = $script:environmentUiNames.Remove('3.0.4')
    $null = $script:environmentUiNames.Add('9.9.9')
    $wrongContentRejected = $false
    try { Assert-EnvironmentContent } catch { $wrongContentRejected = $true }
    Assert $wrongContentRejected 'Wrong synthetic Environment version fails the content oracle'
    $null = $script:environmentUiNames.Remove('9.9.9')
    $null = $script:environmentUiNames.Add('3.0.4')
    $environmentFunction = $oracleFunctions | Where-Object Name -eq 'Assert-EnvironmentContent'
    $wrongExpectationMutation = $environmentFunction.Extent.Text.Replace("'3.0.4'", "'9.9.9'")
    Assert ($wrongExpectationMutation -ne $environmentFunction.Extent.Text) 'Environment version mutation target exists'
    $wrongExpectationMutation = $wrongExpectationMutation.Replace(
        'function Assert-EnvironmentContent', 'function Assert-EnvironmentContentWrong')
    . ([scriptblock]::Create($wrongExpectationMutation))
    $wrongExpectationRejected = $false
    try { Assert-EnvironmentContentWrong } catch { $wrongExpectationRejected = $true }
    Assert $wrongExpectationRejected 'Wrong source expectation fails against the actual synthetic version'

    # The status beside the Agent connection heading is measured after the page was scrolled to something below it, such as the
    # client configuration after MCP turned on. UI Automation gives an element that is scrolled out of view an empty rectangle,
    # and its width of -Infinity failed the hosted run. The real check, the real wait for the viewport and the real comparison
    # of the text layout probe run here against a fake badge that stays out of view until it is scrolled to. No UIA.
    $badgeFunctions = @($smokeAst.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Assert-AgentMcpBadgeWhole', 'Assert-NativeSmokeTextElementFits',
            'Assert-NativeSmokeTextLayoutProbe', 'Wait-InViewport', 'Wait-ForUi')
    }, $true))
    Assert ($badgeFunctions.Count -eq 5) 'Agent MCP badge oracle helpers are present exactly once'
    . ([scriptblock]::Create(($badgeFunctions.Extent.Text -join "`n")))
    $badgeCheck = $badgeFunctions | Where-Object Name -eq 'Assert-AgentMcpBadgeWhole'
    $scrollCall = 'Wait-InViewport $find "$Label in view" -PreserveFocus'
    Assert ($badgeCheck.Extent.Text.Contains($scrollCall)) 'Badge scroll mutation target exists'
    $unscrolledCheck = $badgeCheck.Extent.Text.Replace($scrollCall, 'Wait-ForUi $find "$Label with its text layout"').Replace(
        'function Assert-AgentMcpBadgeWhole(', 'function Assert-AgentMcpBadgeWholeUnscrolled(')
    $focusingCheck = $badgeCheck.Extent.Text.Replace($scrollCall, 'Wait-InViewport $find "$Label in view"').Replace(
        'function Assert-AgentMcpBadgeWhole(', 'function Assert-AgentMcpBadgeWholeFocusing(')
    . ([scriptblock]::Create($unscrolledCheck))
    . ([scriptblock]::Create($focusingCheck))

    $script:badgeStatus = 'NativeSmokeTextLayout;AutomationId=AgentMcpBadge;ProbeInstance=4508;NaturalWidth=83;NaturalHeight=16;RenderedWidth=82.653;RenderedHeight=16;ParentSlotWidth=83;IsTextTrimmed=False;RasterizationScale=1'
    $script:badgeOnScreen = [System.Windows.Rect]::new(40, 24, 83, 16)
    function New-BadgeElement([bool] $InView, [bool] $CanScroll) {
        $element = [pscustomobject]@{ InView = $InView; CanScroll = $CanScroll; Scrolls = 0; Focuses = 0 }
        $element | Add-Member ScriptProperty Current {
            [pscustomobject]@{
                Name = 'MCP on'; AutomationId = 'AgentMcpBadge'; ItemStatus = $script:badgeStatus
                IsKeyboardFocusable = $true; IsOffscreen = -not $this.InView
                BoundingRectangle = if ($this.InView) { $script:badgeOnScreen } else { [System.Windows.Rect]::Empty }
            }
        }
        $element | Add-Member ScriptMethod GetSupportedPatterns { [System.Windows.Automation.ScrollItemPattern]::Pattern }
        $element | Add-Member ScriptMethod GetCurrentPattern {
            param($Pattern)
            if ($Pattern -eq [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                $scroll = [pscustomobject]@{ Owner = $this }
                $scroll | Add-Member ScriptMethod ScrollIntoView {
                    $this.Owner.Scrolls++
                    if ($this.Owner.CanScroll) { $this.Owner.InView = $true }
                }
                return $scroll
            }
            Assert ($Pattern -eq [System.Windows.Automation.TextPattern]::Pattern) 'The fake badge has the scroll item and text patterns only'
            $range = [pscustomobject]@{}
            $range | Add-Member ScriptMethod GetBoundingRectangles { $script:badgeOnScreen }
            [pscustomobject]@{ DocumentRange = $range }
        }
        $element | Add-Member ScriptMethod SetFocus { $this.Focuses++ }
        $element
    }
    function By-Id([string] $Id) {
        Assert ($Id -ceq 'AgentMcpBadge') "Unexpected fake badge lookup: $Id"
        $script:badge
    }
    function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label = 'viewport chain') {
        [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::new(0, 0, 600, 400); Viewers = @() }
    }
    function Invoke-BadgeCheck([string] $Check, $Element) {
        $script:badge = $Element
        $script:badgeFailure = $null
        try { & $Check 'MCP on' 'Dark Agent MCP on badge' 6>$null } catch { $script:badgeFailure = $_ }
    }
    $TimeoutSeconds = 3
    $phase = 'harmless Agent MCP badge regression'
    function Assert-Running {}
    $badgeDiagnostics = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    try {
        [Console]::SetError($badgeDiagnostics)
        # In view: it passes, and the focus stays where it was.
        $inView = New-BadgeElement $true $true
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWhole' $inView
        Assert (-not $script:badgeFailure) "A badge in view is measured: $script:badgeFailure"
        Assert ($inView.Focuses -eq 0) 'A badge in view is measured without moving the focus'
        # Out of view, where UI Automation gives it an empty rectangle: it is scrolled to, measured there, and the focus stays.
        $outOfView = New-BadgeElement $false $true
        Assert ($outOfView.Current.IsOffscreen -and $outOfView.Current.BoundingRectangle.IsEmpty) 'The fake badge starts out of view with an empty rectangle'
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWhole' $outOfView
        Assert (-not $script:badgeFailure) "A badge out of view is scrolled to and measured: $script:badgeFailure"
        Assert ($outOfView.InView -and $outOfView.Scrolls -ge 1) 'A badge out of view is scrolled to before it is measured'
        Assert ($outOfView.Focuses -eq 0) 'A badge is scrolled to without moving the focus'
        # A badge that cannot be brought into view fails in the wait for the viewport, and not with a measurement of nothing.
        $neverInView = New-BadgeElement $false $false
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWhole' $neverInView
        Assert ($script:badgeFailure -and $script:badgeFailure.Exception.Message -ceq
            'Dark Agent MCP on badge in view must settle with positive, on-screen bounds wholly inside its viewport.') `
            'A badge that stays out of view fails in the wait for its viewport'

        # Without the scroll the check is the one that failed the hosted run: right in view, wrong out of view.
        $inView = New-BadgeElement $true $true
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWholeUnscrolled' $inView
        Assert (-not $script:badgeFailure) 'The unscrolled check passes for a badge in view'
        $outOfView = New-BadgeElement $false $true
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWholeUnscrolled' $outOfView
        Assert ($script:badgeFailure -and $script:badgeFailure.Exception.Message -ceq
            'Dark Agent MCP on badge UIA width -Infinity DIP does not match rendered width 83 DIP.') `
            'The check without the scroll reproduces the hosted failure for a badge out of view'
        # A scroll that moves the focus is caught by the focus condition above.
        $outOfView = New-BadgeElement $false $true
        Invoke-BadgeCheck 'Assert-AgentMcpBadgeWholeFocusing' $outOfView
        Assert (-not $script:badgeFailure -and $outOfView.Focuses -ge 1) 'The mutation that moves the focus is seen by the focus condition'
    }
    finally { [Console]::SetError($previousError); $badgeDiagnostics.Dispose() }
    Write-Output 'PASS: Agent MCP badge: a badge in view, out of view and never in view; the check without the scroll fails as the hosted run did; the scroll never moves the focus.'

    # The footer line shows the count of the first inventory read, and the session status says Connected before that read has
    # arrived. Until then the line is empty and UI Automation gives it no name. The hosted run read it once, while the session
    # flyout was open, and failed with Actual=<missing>. The real assertion, the real wait and the real read of the text run
    # here against a fake footer that is absent, empty, wrong and then right. No UIA.
    $footerFunctions = @($smokeAst.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Assert-FooterSnapshotText', 'Get-UiDiagnosticValue', 'Wait-ForUiOptional')
    }, $true))
    Assert ($footerFunctions.Count -eq 3) 'Footer snapshot oracle helpers are present exactly once'
    . ([scriptblock]::Create(($footerFunctions.Extent.Text -join "`n")))
    $footerCheck = $footerFunctions | Where-Object Name -eq 'Assert-FooterSnapshotText'
    $footerWait = 'Wait-ForUiOptional {'
    Assert ($footerCheck.Extent.Text.Contains($footerWait)) 'Footer wait mutation target exists'
    # The assertion as it was: the line is read once.
    function Wait-ForUiOptionalOnce([scriptblock] $Condition, [int] $Milliseconds) { & $Condition }
    . ([scriptblock]::Create($footerCheck.Extent.Text.Replace($footerWait, 'Wait-ForUiOptionalOnce {').Replace(
        'function Assert-FooterSnapshotText(', 'function Assert-FooterSnapshotTextOnce(')))

    $footerDot = [string][char]0x00B7
    $ownedFooter = "8 containers $footerDot 0 images $footerDot Read 2026-12-24 01:58"
    $defaultFooter = "1 container $footerDot 1 image $footerDot Read 2026-12-24 01:58"
    $largeFooter = "1,000 containers $footerDot 1,000 images $footerDot Read 2026-12-24 01:58"
    $script:footerReads = @()
    $script:footerLookups = 0
    function By-Id([string] $Id) {
        Assert ($Id -ceq 'SnapshotText') "Unexpected fake footer lookup: $Id"
        $found = $script:footerReads[[Math]::Min($script:footerLookups, $script:footerReads.Count - 1)]
        $script:footerLookups++
        if ($null -ne $found) { [pscustomobject]@{ Current = [pscustomobject]@{ Name = $found } } }
    }
    function Invoke-FooterCheck([string] $Check, [string] $Scenario, [object[]] $Reads, [int] $Seconds = 20) {
        $script:footerReads = $Reads
        $script:footerLookups = 0
        $script:footerFailure = $null
        $script:TimeoutSeconds = $Seconds
        $null = $footerDiagnostics.GetStringBuilder().Clear()
        try { & $Check $Scenario 6>$null } catch { $script:footerFailure = $_ }
        $script:footerError = $footerDiagnostics.ToString()
    }
    $TimeoutSeconds = 20
    $phase = 'harmless footer snapshot regression'
    function Assert-Running {}
    $footerDiagnostics = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    try {
        [Console]::SetError($footerDiagnostics)
        foreach ($scenario in @(@('Owned', $ownedFooter), @('Default', $defaultFooter), @('LargeInventory', $largeFooter))) {
            Invoke-FooterCheck 'Assert-FooterSnapshotText' $scenario[0] @($scenario[1])
            Assert (-not $script:footerFailure -and $script:footerLookups -eq 1) "The $($scenario[0]) footer is accepted at its first read: $script:footerFailure"
        }
        # The hosted failure: no footer, then a footer without a name, then the count.
        $lateReads = @($null, $null, '', $ownedFooter)
        Invoke-FooterCheck 'Assert-FooterSnapshotTextOnce' 'Owned' $lateReads
        Assert ($script:footerFailure -and $script:footerFailure.Exception.Message -ceq 'FooterSnapshotFailed; Scenario=Owned' -and
            $script:footerError.Contains('Actual=<missing>')) 'A single read of a footer that is not there yet fails as the hosted run did'
        Invoke-FooterCheck 'Assert-FooterSnapshotText' 'Owned' $lateReads
        Assert (-not $script:footerFailure -and $script:footerLookups -eq 4) "A footer that is there after three reads is accepted: $script:footerFailure"
        # The count of an earlier read can still be shown while the next one arrives.
        Invoke-FooterCheck 'Assert-FooterSnapshotText' 'Owned' @($defaultFooter, $ownedFooter)
        Assert (-not $script:footerFailure -and $script:footerLookups -eq 2) "The count of another read is waited out: $script:footerFailure"
        # A text that is wrong and stays wrong fails, with the text that was read last, after more than one read.
        Invoke-FooterCheck 'Assert-FooterSnapshotText' 'Owned' @('first wrong text', 'second wrong text') 1
        Assert ($script:footerFailure -and $script:footerFailure.Exception.Message -ceq 'FooterSnapshotFailed; Scenario=Owned') 'A footer that stays wrong fails'
        Assert ($script:footerError.Contains('Actual=second wrong text') -and -not $script:footerError.Contains('first wrong text') -and
            $script:footerError.Contains("Expected=8 containers $footerDot 0 images $footerDot Read $([char]0x2026)")) 'A footer that stays wrong names the text that was read last'
        Assert ($script:footerLookups -ge 2 -and $script:footerError -match 'FooterSnapshotWaited; Scenario=Owned; Reads=\d+; WaitedMilliseconds=\d+') 'A footer that stays wrong is waited for before it fails'
        # No footer at all fails and says so. The right count with no time is no snapshot.
        Invoke-FooterCheck 'Assert-FooterSnapshotText' 'Owned' @($null) 1
        Assert ($script:footerFailure -and $script:footerError.Contains('Actual=<missing>')) 'A footer that never appears fails and names it missing'
        Invoke-FooterCheck 'Assert-FooterSnapshotText' 'Owned' @("8 containers $footerDot 0 images $footerDot Read when I felt like it") 1
        Assert ($script:footerFailure -and $script:footerError.Contains('Actual=8 containers')) 'The right count without a time fails'
    }
    finally { [Console]::SetError($previousError); $footerDiagnostics.Dispose() }
    Write-Output 'PASS: footer snapshot: a footer that is late, empty or still an earlier count is waited for; one that stays wrong or missing fails with the text read last; the single read fails as the hosted run did.'

    # A button is scrolled to and then measured, and a result bar that has just opened can scroll it away again between two
    # looks. The hosted run failed Invoke-Button that way: its wait found the button in view, and the assertion right after it
    # found it out of view. The real Invoke-Button, the real wait for a stable place and the real scroll run here against a fake
    # button that the page scrolls away once, right after the button was seen in the window. A button that stays in place, is cut
    # off, never gets in view or is scrolled away each time run too. No UIA.
    $buttonFunctions = @($smokeAst.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -in @('Invoke-Button', 'Wait-ForStableBounds', 'Show-Element', 'Test-VisibleBounds', 'Test-BoundsInViewport',
            'Test-RectInside', 'Assert-VisibleBounds', 'Wait-ForUi', 'Test-UiElementUnavailable', 'Test-UiFocusRefused',
            'Show-ButtonThatTakesFocus')
    }, $true))
    Assert ($buttonFunctions.Count -eq 11) 'Invoke-Button oracle helpers are present exactly once'
    . ([scriptblock]::Create(($buttonFunctions.Extent.Text -join "`n").Replace($elementConstraint, '$Element')))
    $invokeText = ($buttonFunctions | Where-Object Name -eq 'Invoke-Button').Extent.Text
    $stableText = ($buttonFunctions | Where-Object Name -eq 'Wait-ForStableBounds').Extent.Text
    $stableCall = 'Wait-ForStableBounds $lookup "$Id visible after focus request"'
    $rescroll = 'Show-Element $element'
    $stayCheck = 'if ($stays) { return $element }'
    Assert ($invokeText.Contains('$button = ' + $stableCall)) 'Invoke-Button stable wait mutation target exists'
    Assert ($stableText.Contains($rescroll) -and $stableText.Contains($stayCheck)) 'Stable wait mutation targets exist'
    # Invoke-Button as it was: one look that finds the button in view, and one that asserts it.
    $twoLooks = '$button = Wait-ForUi {
                $element = & $lookup
                if ($element -and (Test-VisibleBounds $element $window.Current.BoundingRectangle)) { $element }
            } "$Id visible after focus request"
            Assert-VisibleBounds $button $window.Current.BoundingRectangle "$Id button"'
    . ([scriptblock]::Create($invokeText.Replace('$button = ' + $stableCall, $twoLooks).Replace(
        'function Invoke-Button(', 'function Invoke-ButtonTwoLooks(')))
    # The wait without its scroll, and the wait that takes one look for stable.
    foreach ($mutant in @(@('NoScroll', $rescroll, '$null = $element'), @('OneLook', $stayCheck, 'return $element'))) {
        . ([scriptblock]::Create($stableText.Replace($mutant[1], $mutant[2]).Replace(
            'function Wait-ForStableBounds(', "function Wait-ForStableBounds$($mutant[0])(")))
        . ([scriptblock]::Create($invokeText.Replace($stableCall, $stableCall.Replace(
            'Wait-ForStableBounds', "Wait-ForStableBounds$($mutant[0])")).Replace(
            'function Invoke-Button(', "function Invoke-Button$($mutant[0])(")))
    }

    $window = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 900, 640) } }
    $SessionFlyoutControlIds = @()
    # The page scrolls the button away Corrections times (-1: each time), each time at the first read after the button was read
    # in the window. A scroll to the button brings it back where the page lets it.
    function New-PageButton([bool] $InView, [int] $Corrections, [bool] $CanScroll = $true,
        [System.Windows.Rect] $OnScreen = [System.Windows.Rect]::new(40, 300, 90, 32)) {
        $page = [pscustomobject]@{
            InView = $InView; Due = $false; Corrections = $Corrections; CanScroll = $CanScroll; OnScreen = $OnScreen
            Scrolls = 0; Focuses = 0; Invokes = 0; InViewAtInvoke = $null
        }
        $page | Add-Member ScriptMethod Read { if ($this.Due) { $this.Due = $false; $this.InView = $false } }
        $page | Add-Member ScriptMethod Sighted {
            if ($this.Corrections -ne 0) {
                $this.Due = $true
                if ($this.Corrections -gt 0) { $this.Corrections-- }
            }
        }
        $page | Add-Member ScriptProperty Current {
            $current = [pscustomobject]@{
                Name = 'Prune'; IsEnabled = $true; ControlType = [System.Windows.Automation.ControlType]::Button; Page = $this
            }
            $current | Add-Member ScriptProperty IsOffscreen { $this.Page.Read(); -not $this.Page.InView }
            $current | Add-Member ScriptProperty BoundingRectangle {
                $this.Page.Read()
                if ($this.Page.InView) { $this.Page.Sighted(); $this.Page.OnScreen } else { [System.Windows.Rect]::Empty }
            }
            $current
        }
        $page | Add-Member ScriptMethod GetSupportedPatterns { [System.Windows.Automation.ScrollItemPattern]::Pattern }
        $page | Add-Member ScriptMethod GetCurrentPattern {
            param($Pattern)
            $stub = [pscustomobject]@{ Page = $this }
            if ($Pattern -eq [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                $stub | Add-Member ScriptMethod ScrollIntoView {
                    $this.Page.Scrolls++
                    if ($this.Page.CanScroll) { $this.Page.InView = $true }
                }
            }
            else {
                Assert ($Pattern -eq [System.Windows.Automation.InvokePattern]::Pattern) 'The fake button has the scroll item and invoke patterns only'
                $stub | Add-Member ScriptMethod Invoke {
                    $this.Page.Read()
                    $this.Page.Invokes++
                    $this.Page.InViewAtInvoke = $this.Page.InView
                }
            }
            $stub
        }
        $page | Add-Member ScriptMethod SetFocus { $this.Focuses++ }
        $page
    }
    function By-Id([string] $Id) {
        Assert ($Id -ceq 'ImagesPruneButton') "Unexpected fake button lookup: $Id"
        $script:pageButton
    }
    function Invoke-ButtonCheck([string] $Check, $Page, [int] $Seconds = 20) {
        $script:pageButton = $Page
        $script:buttonFailure = $null
        $script:TimeoutSeconds = $Seconds
        $null = $buttonDiagnostics.GetStringBuilder().Clear()
        try { & $Check 'ImagesPruneButton' 6>$null } catch { $script:buttonFailure = $_ }
        $script:buttonError = $buttonDiagnostics.ToString()
    }
    $TimeoutSeconds = 20
    $phase = 'harmless Invoke-Button regression'
    function Assert-Running {}
    $buttonDiagnostics = [IO.StringWriter]::new()
    $previousError = [Console]::Error
    try {
        [Console]::SetError($buttonDiagnostics)
        # A button that stays in place is pressed in view, after the one scroll that Invoke-Button always makes.
        $steady = New-PageButton $true 0
        Invoke-ButtonCheck 'Invoke-Button' $steady
        Assert (-not $script:buttonFailure -and $steady.Invokes -eq 1 -and $steady.InViewAtInvoke -and $steady.Scrolls -eq 1) "A button that stays in place is pressed after one scroll: $script:buttonFailure"
        # The hosted failure: seen in view, scrolled away by the page, and then scrolled to again and pressed in view.
        $scrolledAway = New-PageButton $true 1
        Invoke-ButtonCheck 'Invoke-Button' $scrolledAway
        Assert (-not $script:buttonFailure -and $scrolledAway.Invokes -eq 1 -and $scrolledAway.InViewAtInvoke) "A button that the page scrolled away is pressed in view: $script:buttonFailure"
        Assert ($scrolledAway.Scrolls -eq 2) 'A button that the page scrolled away is scrolled to once more'
        $scrolledAway = New-PageButton $true 1
        Invoke-ButtonCheck 'Invoke-ButtonTwoLooks' $scrolledAway
        Assert ($script:buttonFailure -and $script:buttonFailure.Exception.Message -ceq
            'ImagesPruneButton button must have positive, on-screen bounds wholly inside its viewport.' -and $scrolledAway.Invokes -eq 0 -and
            $script:buttonError.Contains('VisibleBoundsFailed; IsOffscreen=True')) 'The two looks that were there fail as the hosted run did'
        $scrolledAway = New-PageButton $true 1
        Invoke-ButtonCheck 'Invoke-ButtonNoScroll' $scrolledAway 1
        Assert ($script:buttonFailure -and $script:buttonFailure.Exception.Message -ceq 'Native UI assertion timed out.' -and
            $scrolledAway.Invokes -eq 0) 'The wait without its scroll never sees the button in place again'
        $scrolledAway = New-PageButton $true 1
        Invoke-ButtonCheck 'Invoke-ButtonOneLook' $scrolledAway
        Assert (-not $script:buttonFailure -and $scrolledAway.Invokes -eq 1 -and -not $scrolledAway.InViewAtInvoke) 'The wait that takes one look presses the button after the page scrolled it away'
        # A button that is cut off at the edge of the window fails with where it was read, and is not pressed.
        $cutOff = New-PageButton $true 0 $true ([System.Windows.Rect]::new(850, 300, 90, 32))
        Invoke-ButtonCheck 'Invoke-Button' $cutOff 1
        Assert ($script:buttonFailure -and $script:buttonFailure.Exception.Message -ceq 'Native UI assertion timed out.' -and $cutOff.Invokes -eq 0 -and
            $script:buttonError.Contains("VisibleBoundsFailed; IsOffscreen=False; Bounds=$($cutOff.OnScreen); Viewport=$($window.Current.BoundingRectangle)")) 'A button that is cut off fails and is not pressed'
        # A button that cannot be scrolled into view, and one that the page scrolls away each time, fail too.
        $hidden = New-PageButton $false 0 $false
        Invoke-ButtonCheck 'Invoke-Button' $hidden 1
        Assert ($script:buttonFailure -and $hidden.Invokes -eq 0 -and $hidden.Scrolls -ge 2 -and $script:buttonError.Contains('IsOffscreen=True')) 'A button that never gets in view fails and is not pressed'
        $always = New-PageButton $true -1
        Invoke-ButtonCheck 'Invoke-Button' $always 1
        Assert ($script:buttonFailure -and $always.Invokes -eq 0 -and $always.Scrolls -ge 2) 'A button that the page scrolls away each time fails and is not pressed'
    }
    finally { [Console]::SetError($previousError); $buttonDiagnostics.Dispose() }
    Write-Output 'PASS: Invoke-Button: a button that the page scrolls away after it was seen is scrolled to again and pressed in view; one that is cut off or never stays in place fails unpressed; the two looks that were there fail as the hosted run did.'

    $containerViewport = 'NativeSmoke;Reads=2;Trace=connected;Theme=Light;Viewport=900x600;RasterizationScale=1;TextScale=1;HighContrast=False;Frame=400x300;Scrolls=ContainerInventory/ScrollViewer:Viewport=120.5x80,Extent=300x500,Offset=0x0,Scrollable=180x420'
    $parsedViewport = Get-InventoryViewport $containerViewport 'ContainerInventory'
    Assert ($parsedViewport -and $parsedViewport.Width -eq 120.5 -and $parsedViewport.Height -eq 80) 'Inventory telemetry parses invariant dimensions'
    $rejectedTelemetry = @(
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=0x80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Zero width rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=120x0,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Zero height rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=-1x80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Negative viewport rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=badx80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Malformed viewport rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=120,5x80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Culture-ambiguous viewport rejected' },
        @{ Status = 'NativeSmoke;Scrolls=OtherInventory/ScrollViewer:Viewport=120x80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Wrong inventory rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ScrollViewer:Viewport=120x80,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Unkeyed scroll rejected' },
        @{ Status = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=320x0,Extent=1x1,Offset=0x0,Scrollable=1x1|OtherInventory/ScrollViewer:Viewport=320x240,Extent=1x1,Offset=0x0,Scrollable=1x1'; Id = 'ContainerInventory'; Name = 'Unrelated positive scroll cannot satisfy collapsed inventory' },
        @{ Status = 'NativeSmoke;Reads=0;Trace=connected;Theme=Light;Viewport=900x600'; Id = 'ContainerInventory'; Name = 'Missing viewport rejected' }
    )
    foreach ($case in $rejectedTelemetry) {
        Assert (-not (Get-InventoryViewport $case.Status $case.Id)) $case.Name
    }

    $bytes = [byte[]]::new(134)
    $bytes[0] = 0x4D; $bytes[1] = 0x5A; $bytes[0x3C] = 128
    $bytes[128] = 0x50; $bytes[129] = 0x45
    $bytes[132] = 0x64; $bytes[133] = 0x86
    [IO.File]::WriteAllBytes($file, $bytes)
    $smokePath = Join-Path $scratch 'Test-Startup.failure.ps1'
    $launchCall = '$process = Invoke-StartupProcess $startInfo'
    $fakeLaunch = @'
function Get-FileHash([string] $LiteralPath, [string] $Algorithm, [switch] $ErrorAction) {
    $bytes = [IO.File]::ReadAllBytes($LiteralPath)
    $hash = [Security.Cryptography.SHA256]::Create().ComputeHash($bytes)
    [pscustomobject]@{ Hash = [BitConverter]::ToString($hash).Replace('-', '') }
}
function Invoke-StartupProcess([System.Diagnostics.ProcessStartInfo] $StartInfo) {
    $failure = [InvalidOperationException]::new(
        "private launch failure: executable=$($StartInfo.FileName); cwd=$($StartInfo.WorkingDirectory)",
        [ComponentModel.Win32Exception]::new(5))
    Write-StartupLaunchDiagnostics $StartInfo $failure
    throw $failure
}
$process = Invoke-StartupProcess $startInfo
'@
    Assert ([regex]::Matches($smoke, [regex]::Escape($launchCall)).Count -eq 1) 'Smoke has one launch call to replace for the fake'
    [IO.File]::WriteAllText($smokePath, $smokeRootText.Replace($launchCall, $fakeLaunch))
    Copy-Item -LiteralPath $helper -Destination (Join-Path $scratch 'StartupDiagnostics.ps1')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Destination $scratch
    foreach ($smokePart in $smokeParts) {
        Copy-Item -LiteralPath $smokePart -Destination $scratch
    }
    Add-Type -TypeDefinition @'
internal class NativeSmokeRuntime
{
    public string Marker()
    {
        return "NativeSmokeStartupFailure";
    }

    public string Argument()
    {
        return "--native-smoke-consent-preview";
    }
}

internal class StoreUpdatesCard { }
internal class LaunchAtSignInViewModel { }
internal class LaunchAtSignInSection { }
internal class NativeSmokeStartupTaskSource { }
'@ -OutputAssembly (Join-Path $scratch 'PodWin.dll')

    $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $childInfo = [Diagnostics.ProcessStartInfo]::new()
    $childInfo.FileName = $powershell
    $childInfo.Arguments = '-NoProfile -NonInteractive -File "{0}" -Executable "{1}"' -f $smokePath, $file
    $childInfo.UseShellExecute = $false
    $childInfo.RedirectStandardOutput = $true
    $childInfo.RedirectStandardError = $true
    $child = [Diagnostics.Process]::Start($childInfo)
    $stdout = $child.StandardOutput.ReadToEndAsync()
    $stderr = $child.StandardError.ReadToEndAsync()
    if (-not $child.WaitForExit(120000)) {
        $child.Kill()
        $child.WaitForExit()
        throw 'Integrated smoke failure report timed out.'
    }
    $report = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
    Assert ($child.ExitCode -eq 1) 'Integrated smoke failure preserves exit code 1'
    foreach ($expected in @(
        'Startup smoke failed during launch; exception details were withheld.',
        'NativeErrorCode=5',
        'Executable=<resolved-executable>; CWD=<resolved-directory>; CWDIsExecutableDirectory=True',
        "SHA256=$((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash)",
        'PEArchitecture=x64',
        'SignatureStatus=',
        'FileAttributes=',
        'FileAccessSummary=',
        'Elevation=AdministratorToken=')) {
        Assert ($report.Contains($expected)) "Integrated smoke report omitted safe evidence: $expected"
    }
    foreach ($private in @($scratch, $file, 'private launch failure', 'S-1-')) {
        Assert (-not $report.Contains($private)) 'Integrated smoke failure report leaked private data'
    }
    Write-Output 'PASS: startup diagnostics, redaction, malformed PE, probe failures, original exception, no retry, unchanged success, Environment content negative/mutation cases, and native viewport oracle cases.'
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
