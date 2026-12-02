[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$collector = Join-Path $PSScriptRoot 'Get-InstallLifecycleEvidence.ps1'
$compare = Join-Path $PSScriptRoot 'Compare-InstallLifecycleEvidence.ps1'
$docPath = Join-Path $PSScriptRoot '..\docs\distribution\installer-lifecycle.rst'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$user = if ($env:USERNAME) { $env:USERNAME } else { 'user' }
$base = Join-Path $tempRoot "PodWin-LifecycleGate-$([guid]::NewGuid())"
$script:failures = 0
$probeState = @{ Value = $null }
$runProbe = { $probeState.Value }.GetNewClosure()

function Report([string]$Name, [bool]$Pass, [string]$Detail = '') {
    if ($Pass) { Write-Output "PASS $Name" }
    else {
        $script:failures++
        Write-Output "FAIL $Name$(if ($Detail) { ": $Detail" })"
    }
}
function Invoke-Case([string]$Name, [scriptblock]$Body) {
    try { & $Body }
    catch { Report $Name $false $_.Exception.Message }
}
function Get-ThrownMessage([scriptblock]$Action) {
    try { & $Action | Out-Null; return '' }
    catch { return $_.Exception.Message }
}
function Write-Fixture([string]$Path, [string]$Text) {
    New-Item (Split-Path $Path -Parent) -ItemType Directory -Force | Out-Null
    Set-Content -LiteralPath $Path -Value $Text -Encoding utf8
}
function Invoke-Collector([string]$Step, [string]$Ev, [string]$Lad, [string]$Sm, [string]$Dt) {
    & $collector -Step $Step -OutputDirectory $Ev -LocalAppDataRoot $Lad -StartMenuRoot $Sm -DesktopRoot $Dt -RunValueProbe $runProbe | Out-Null
}
function Invoke-Compare([string]$Ev, [string]$UpdateMethod = '', [string]$Channel = 'Direct') {
    $params = @{ EvidenceDirectory = $Ev; DocPath = $docPath; Channel = $Channel }
    if ($UpdateMethod) { $params.UpdateMethod = $UpdateMethod }
    $text = (& $compare @params *>&1 | Out-String)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text }
}
function Invoke-StoreCollector(
    [string]$Step,
    [string]$Ev,
    [string]$Lad,
    [string]$Profile,
    [string]$Family,
    [scriptblock]$PackageProbe
) {
    & $collector -Channel Store -Step $Step -OutputDirectory $Ev -LocalAppDataRoot $Lad `
        -UserProfileRoot $Profile -StorePackageFamilyName $Family -StorePackageProbe $PackageProbe | Out-Null
}
function Invoke-RunbookCompare([string]$Shell, [string]$Ev) {
    # Documented runbook invocation: no -DocPath, run from outside the repo so the doc must come from the script.
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        Push-Location -LiteralPath $base
        try {
            $text = (& $Shell -NoProfile -File ([IO.Path]::GetFullPath($compare)) -EvidenceDirectory $Ev -UpdateMethod VelopackUpdate *>&1 | Out-String)
            [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text }
        }
        finally { Pop-Location }
    }
    finally { $ErrorActionPreference = $prev }
}
function Get-RowResult([string]$Text, [string]$Assertion) {
    $line = $Text -split "`r?`n" | Where-Object { $_.Contains($Assertion) } | Select-Object -First 1
    if (-not $line) { return $null }
    $m = [regex]::Match($line.Substring($line.IndexOf($Assertion) + $Assertion.Length), 'PASS|FAIL|MISSING|NOTE')
    if ($m.Success) { $m.Value } else { $null }
}
function Get-StepRowResult([string]$Text, [string]$Step, [string]$Assertion) {
    $line = $Text -split "`r?`n" | Where-Object {
        $_.Contains($Step) -and $_.Contains($Assertion)
    } | Select-Object -First 1
    if (-not $line) { return $null }
    $m = [regex]::Match($line.Substring($line.IndexOf($Assertion) + $Assertion.Length), 'PASS|FAIL|MISSING|NOTE')
    if ($m.Success) { $m.Value } else { $null }
}
function Get-StoreIdentity($Evidence, [string]$Target) {
    if ($Target -eq 'OwnedRecord') { return $Evidence.OwnedSession.OwnershipRecord }
    if ($Target -eq 'OwnedVhdx') { return $Evidence.OwnedSession.Vhdx }
    $folder = @($Evidence.RetainedSandboxes.Folders) | Select-Object -First 1
    if ($null -eq $folder) { return $null }
    if ($Target -eq 'SandboxRecord') { return $folder.OwnershipRecord }
    if ($Target -eq 'SandboxVhdx') { return $folder.Vhdx }
    throw "Unknown Store identity target: $Target"
}
function Test-StoreIdentityEqual($Left, $Right) {
    if ($null -eq $Left -or $null -eq $Right) { return $false }
    foreach ($property in 'VolumeSerialNumber', 'FileId', 'Length', 'Sha256') {
        if ($Left.$property -ne $Right.$property) { return $false }
    }
    $true
}
function New-PeFixture([string]$Path, [string]$Version) {
    $src = [IO.Path]::ChangeExtension($Path, '.cs')
    Write-Fixture $src "[assembly: System.Reflection.AssemblyFileVersion(""$Version"")] class P { static void Main() { } }"
    $csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo /target:exe "/out:$Path" $src | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "csc failed building $Path" }
}
function Copy-PeFixture([string]$Source, [string]$Destination) {
    New-Item (Split-Path $Destination -Parent) -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}
function Get-Listing([string]$Path) {
    # Files only: NTFS directory LastWriteTime values are not stable between reads.
    $items = @(Get-ChildItem -LiteralPath $Path -Recurse -Force -File | ForEach-Object {
        '{0}|{1:o}|{2}' -f $_.FullName, $_.LastWriteTimeUtc, $_.Length
    })
    @($items | Sort-Object)
}

function New-Lifecycle([string]$Dir, [string]$Mutation = '') {
    $lad = Join-Path $Dir "LocalAppData-$user"
    $sm = Join-Path $Dir 'StartMenu'
    $dt = Join-Path $Dir 'Desktop'
    $ev = Join-Path $Dir 'evidence'
    $root = Join-Path $lad 'PodWin'
    $cur = Join-Path $root 'current'
    $settingsDir = Join-Path $lad 'PodWin.Settings.Direct'
    $settings = Join-Path $settingsDir 'settings.json'
    $sessionDir = Join-Path $lad 'PodWin.Sessions.Direct'
    $shortcut = Join-Path $sm 'PodWin.lnk'
    foreach ($d in $sm, $dt, $ev) { New-Item $d -ItemType Directory -Force | Out-Null }
    $probeState.Value = $null

    Invoke-Collector BeforeInstall $ev $lad $sm $dt

    Copy-PeFixture $exeV1 (Join-Path $root 'PodWin.exe')
    Write-Fixture (Join-Path $root 'Update.exe') 'dummy-update'
    Copy-PeFixture $exeV1 (Join-Path $cur 'PodWin.exe')
    Write-Fixture $shortcut 'dummy-shortcut'
    if ($Mutation -notin 'RunValueNeverSet', 'RunValueOnlyAfterReinstall') { $probeState.Value = "`"$root\PodWin.exe`" --background" }
    Invoke-Collector AfterInstall $ev $lad $sm $dt

    Write-Fixture $settings '{"SchemaVersion":2,"Host":"secret-host.example"}'
    if ($Mutation -notin 'SessionDirNeverWritten', 'SessionDirOnlyAfterReinstall') { Write-Fixture (Join-Path $sessionDir 'session-1.json') 'session-data' }
    Invoke-Collector AfterFirstRun $ev $lad $sm $dt

    Copy-PeFixture $exeV2 (Join-Path $root 'PodWin.exe')
    Copy-PeFixture $exeV2 (Join-Path $cur 'PodWin.exe')
    if ($Mutation -eq 'SettingsChangedAfterUpdate') { Write-Fixture $settings '{"SchemaVersion":2,"Host":"other.example"}' }
    Invoke-Collector AfterUpdate $ev $lad $sm $dt

    if ($Mutation -ne 'InstallRootKept') { Remove-Item -LiteralPath $root -Recurse -Force }
    Remove-Item -LiteralPath $shortcut -Force
    if ($Mutation -ne 'RunValueKept') { $probeState.Value = $null }
    if ($Mutation -eq 'SettingsDeletedAtUninstall') { Remove-Item -LiteralPath $settingsDir -Recurse -Force }
    if ($Mutation -eq 'SessionDirGoneAtUninstall') { Remove-Item -LiteralPath $sessionDir -Recurse -Force }
    Invoke-Collector AfterUninstall $ev $lad $sm $dt

    # Reinstall runs after uninstall, so anything it creates must not count as "before uninstall".
    Copy-PeFixture $exeV2 (Join-Path $root 'PodWin.exe')
    Copy-PeFixture $exeV2 (Join-Path $cur 'PodWin.exe')
    Write-Fixture $shortcut 'dummy-shortcut'
    if ($Mutation -eq 'RunValueOnlyAfterReinstall') { $probeState.Value = "`"$root\PodWin.exe`" --background" }
    if ($Mutation -eq 'SessionDirOnlyAfterReinstall') { Write-Fixture (Join-Path $sessionDir 'session-1.json') 'session-data' }
    Invoke-Collector AfterReinstall $ev $lad $sm $dt

    if ($Mutation -eq 'MissingStep') { Remove-Item -LiteralPath (Join-Path $ev 'lifecycle-AfterUpdate.json') -Force }

    [pscustomobject]@{ Lad = $lad; Sm = $sm; Dt = $dt; Ev = $ev }
}
function New-StoreLifecycle([string]$Dir, [string]$Mutation = '') {
    $lad = Join-Path $Dir 'LocalAppData'
    $profile = Join-Path $Dir 'UserProfile'
    $ev = Join-Path $Dir 'evidence'
    $family = 'MightyB.PodWin_fixture'
    $localState = Join-Path (Join-Path (Join-Path $lad 'Packages') $family) 'LocalState'
    $privateRoot = Join-Path $profile '.podwin'
    $sessionRoot = Join-Path $privateRoot 'PodWin.Sessions.Store'
    $sessionStorage = Join-Path $sessionRoot 'storage'
    $sandboxRoot = Join-Path $privateRoot 'PodWin.Sandboxes.Store'
    $sandboxName = '00000000000000000000000000000074'
    $sandbox = Join-Path $sandboxRoot $sandboxName
    $sandboxStorage = Join-Path $sandbox 'storage'
    $firstRunOwnedVhdx = $Mutation -in @('OwnedVhdxFirstRunChanged', 'OwnedVhdxFirstRunKept')
    $firstRunSandboxVhdx = $Mutation -in @('SandboxVhdxFirstRunChanged', 'SandboxVhdxFirstRunKept')
    $firstRunOwnedRecord = $Mutation -in @('OwnedRecordFirstRunChanged', 'OwnedRecordFirstRunKept')
    $deferRetained = $firstRunOwnedVhdx -or $firstRunSandboxVhdx -or $firstRunOwnedRecord -or
        $Mutation -in @('RetainedNeverPresent', 'RetainedOnlyAfterUpdate', 'RetainedOnlyAfterReinstall')
    foreach ($d in $ev, $localState) {
        New-Item $d -ItemType Directory -Force | Out-Null
    }
    Write-Fixture (Join-Path $localState 'settings.json') '{"SchemaVersion":2,"Host":"store-secret.example"}'
    if (-not $deferRetained) {
        foreach ($d in $sessionStorage, $sandboxStorage) {
            New-Item $d -ItemType Directory -Force | Out-Null
        }
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"owned-store"}'
        Write-Fixture (Join-Path $sessionStorage 'storage.vhdx') 'owned-store-vhdx-v1'
        Write-Fixture (Join-Path $sandbox 'owner-v2.json') '{"SchemaVersion":2,"Sandbox":"retained"}'
        Write-Fixture (Join-Path $sandboxStorage 'storage.vhdx') 'sandbox-store-vhdx-v1'
    }

    $packageState = @{ Present = $true; Version = '1.0.0.0'; Family = $family }
    $packageProbe = {
        if ($packageState.Present) {
            [pscustomobject]@{
                Name = 'MightyB.PodWin'
                Version = [version]$packageState.Version
                Architecture = 'X64'
                PackageFullName = "MightyB.PodWin_$($packageState.Version)_x64__fixture"
                PackageFamilyName = $packageState.Family
            }
        }
    }.GetNewClosure()

    Invoke-StoreCollector AfterInstall $ev $lad $profile $family $packageProbe
    if ($firstRunOwnedVhdx) {
        New-Item $sessionStorage -ItemType Directory -Force | Out-Null
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"owned-store"}'
        Write-Fixture (Join-Path $sessionStorage 'storage.vhdx') 'owned-store-vhdx-v1'
    }
    if ($firstRunOwnedRecord) {
        New-Item $sessionRoot -ItemType Directory -Force | Out-Null
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"owned-store"}'
    }
    if ($firstRunSandboxVhdx) {
        New-Item $sandboxStorage -ItemType Directory -Force | Out-Null
        Write-Fixture (Join-Path $sandboxStorage 'storage.vhdx') 'sandbox-store-vhdx-v1'
    }
    Invoke-StoreCollector AfterFirstRun $ev $lad $profile $family $packageProbe

    if ($Mutation -eq 'VersionUnchanged') { $packageState.Version = '1.0.0.0' }
    else { $packageState.Version = '1.2.1.0' }
    if ($Mutation -eq 'RetainedOnlyAfterUpdate') {
        foreach ($d in $sessionStorage, $sandboxStorage) {
            New-Item $d -ItemType Directory -Force | Out-Null
        }
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"owned-store"}'
        Write-Fixture (Join-Path $sessionStorage 'storage.vhdx') 'owned-store-vhdx-v1'
        Write-Fixture (Join-Path $sandbox 'owner-v2.json') '{"SchemaVersion":2,"Sandbox":"retained"}'
        Write-Fixture (Join-Path $sandboxStorage 'storage.vhdx') 'sandbox-store-vhdx-v1'
    }
    if ($Mutation -eq 'OwnedRecordChangedAfterUpdate') {
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"changed"}'
    }
    if ($Mutation -eq 'OwnedRecordFirstRunChanged') {
        Remove-Item -LiteralPath (Join-Path $sessionRoot 'owner-v2.json') -Force
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"changed"}'
    }
    if ($Mutation -in 'OwnedVhdxChangedAfterUpdate', 'OwnedVhdxFirstRunChanged') {
        $disk = Join-Path $sessionStorage 'storage.vhdx'
        Remove-Item -LiteralPath $disk -Force
        Write-Fixture $disk 'owned-store-vhdx-v1'
    }
    if ($Mutation -in 'SandboxVhdxChangedAfterUpdate', 'SandboxVhdxFirstRunChanged') {
        $disk = Join-Path $sandboxStorage 'storage.vhdx'
        Remove-Item -LiteralPath $disk -Force
        Write-Fixture $disk 'sandbox-store-vhdx-v1'
    }
    Invoke-StoreCollector AfterUpdate $ev $lad $profile $family $packageProbe

    $packageState.Present = $false
    Remove-Item -LiteralPath (Join-Path $lad 'Packages') -Recurse -Force
    Invoke-StoreCollector AfterUninstall $ev $lad $profile $family $packageProbe
    $packageState.Present = $true
    Invoke-StoreCollector AfterReset $ev $lad $profile $family $packageProbe

    New-Item $localState -ItemType Directory -Force | Out-Null
    Write-Fixture (Join-Path $localState 'settings.json') '{"SchemaVersion":2,"Host":"store-secret-after-reinstall.example"}'
    if ($Mutation -eq 'RetainedOnlyAfterReinstall') {
        foreach ($d in $sessionStorage, $sandboxStorage) {
            New-Item $d -ItemType Directory -Force | Out-Null
        }
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"SchemaVersion":2,"Session":"owned-store"}'
        Write-Fixture (Join-Path $sessionStorage 'storage.vhdx') 'owned-store-vhdx-v1'
        Write-Fixture (Join-Path $sandbox 'owner-v2.json') '{"SchemaVersion":2,"Sandbox":"retained"}'
        Write-Fixture (Join-Path $sandboxStorage 'storage.vhdx') 'sandbox-store-vhdx-v1'
    }
    Invoke-StoreCollector AfterReinstall $ev $lad $profile $family $packageProbe

    [pscustomobject]@{
        Lad = $lad
        Profile = $profile
        Ev = $ev
        Family = $family
        PackageProbe = $packageProbe
        SessionStorage = $sessionStorage
        SandboxStorage = $sandboxStorage
    }
}

try {
    New-Item $base -ItemType Directory | Out-Null
    $exeV1 = Join-Path $base 'build\v1\PodWin.exe'
    $exeV2 = Join-Path $base 'build\v2\PodWin.exe'
    New-PeFixture $exeV1 '1.0.0.0'
    New-PeFixture $exeV2 '1.2.1.0'

    $good = New-Lifecycle (Join-Path $base 'good')
    $goodRun = Invoke-Compare $good.Ev 'VelopackUpdate'

    Invoke-Case 'Good lifecycle compare exits 0 with -UpdateMethod VelopackUpdate' {
        Report 'Good lifecycle compare exits 0 with -UpdateMethod VelopackUpdate' ($goodRun.Code -eq 0) "exit $($goodRun.Code)"
    }
    Invoke-Case 'Unsigned dummy PodWin.exe reports Authenticode NOTE, not FAIL' {
        $row = Get-RowResult $goodRun.Text 'Authenticode Valid'
        Report 'Unsigned dummy PodWin.exe reports Authenticode NOTE, not FAIL' ($row -eq 'NOTE') "row=$row"
    }
    Invoke-Case 'Unparseable dummy version does not block Version increased' {
        $row = Get-RowResult $goodRun.Text 'Version increased'
        Report 'Unparseable dummy version does not block Version increased' ($row -eq 'PASS') "row=$row"
    }
    Invoke-Case 'Good lifecycle rows fixtures can satisfy PASS' {
        $names = 'Install root exists', 'Shortcut exists', 'Settings created in PodWin.Settings.Direct',
            'Settings hash unchanged', 'Settings retained, not reset', 'Install root removed',
            'Shortcuts removed', 'Run value removed', 'Settings retained, same hash', 'Update method supplied'
        $bad = foreach ($n in $names) {
            $row = Get-RowResult $goodRun.Text $n
            if ($row -ne 'PASS' -and $row -ne 'NOTE') { "$n=$row" }
        }
        Report 'Good lifecycle rows fixtures can satisfy PASS' (-not $bad) ($bad -join '; ')
    }

    Invoke-Case 'Good lifecycle Run value and session sibling rows are PASS, not NOTE' {
        $runRow = Get-RowResult $goodRun.Text 'Run value removed'
        $sessionRow = Get-RowResult $goodRun.Text 'Session sibling retained (as documented)'
        Report 'Good lifecycle Run value and session sibling rows are PASS, not NOTE' ($runRow -eq 'PASS' -and $sessionRow -eq 'PASS') "run=$runRow session=$sessionRow"
    }

    $storeGood = New-StoreLifecycle (Join-Path $base 'store-good')
    $storeGoodRun = Invoke-Compare $storeGood.Ev '' 'Store'
    Invoke-Case 'Good Store upgrade compare exits 0 and proves retained identities' {
        $assertions = 'Store package present', 'Package LocalFolder present',
            'Store package present after update', 'Store package version increased',
            'Owned-session ownership record unchanged', 'Owned-session VHDX identity unchanged',
            'Retained sandbox ownership records unchanged', 'Retained sandbox VHDX identities unchanged'
        $bad = foreach ($name in $assertions) {
            $row = Get-RowResult $storeGoodRun.Text $name
            if ($row -ne 'PASS') { "$name=$row" }
        }
        Report 'Good Store upgrade compare exits 0 and proves retained identities' (
            $storeGoodRun.Code -eq 0 -and -not $bad
        ) "exit $($storeGoodRun.Code), $($bad -join '; ')"
    }
    Invoke-Case 'Store collector records injected package and retention evidence' {
        $evidence = Get-Content (Join-Path $storeGood.Ev 'lifecycle-AfterInstall.json') -Raw | ConvertFrom-Json
        $owned = $evidence.OwnedSession
        $sandbox = @($evidence.RetainedSandboxes.Folders)[0]
        $ok = $evidence.Channel -eq 'Store' -and $evidence.Package.Present -and
            $evidence.Package.Version -eq '1.0.0.0' -and $evidence.Package.Architecture -eq 'X64' -and
            $evidence.Package.PackageFullName -like 'MightyB.PodWin_1.0.0.0_x64__fixture' -and
            $evidence.LocalFolder.Exists -and $evidence.LocalFolder.SettingsFileExists -and
            $owned.OwnershipRecord.Exists -and $owned.OwnershipRecord.VolumeSerialNumber -and
            $owned.OwnershipRecord.FileId -and $owned.Vhdx.Length -gt 0 -and $owned.Vhdx.Sha256 -and
            $sandbox.Name -eq '00000000000000000000000000000074' -and
            $sandbox.OwnershipRecord.Exists -and $sandbox.Vhdx.FileId -and $sandbox.Vhdx.Sha256
        Report 'Store collector records injected package and retention evidence' $ok
    }
    Invoke-Case 'Store uninstall and Reset removal states are reported as NOTE' {
        $stateRows = 'Package removal state', 'LocalFolder removal state',
            'Owned-session removal state', 'Retained sandbox removal state'
        $bad = foreach ($name in $stateRows) {
            foreach ($step in 'AfterUninstall', 'AfterReset') {
                $row = Get-StepRowResult $storeGoodRun.Text $step $name
                if ($row -ne 'NOTE') { "$step/$name=$row" }
            }
        }
        $uninstall = Get-Content (Join-Path $storeGood.Ev 'lifecycle-AfterUninstall.json') -Raw |
            ConvertFrom-Json
        $reset = Get-Content (Join-Path $storeGood.Ev 'lifecycle-AfterReset.json') -Raw |
            ConvertFrom-Json
        Report 'Store uninstall and Reset removal states are reported as NOTE' (
            $storeGoodRun.Code -eq 0 -and -not $bad -and
            -not $uninstall.Package.Present -and -not $uninstall.LocalFolder.Exists -and
            $reset.Package.Present -and -not $reset.LocalFolder.Exists
        ) ($bad -join '; ')
    }

    $storeFirstRunCases = @(
        @{ Name = 'Store owned-session VHDX created at first run then replaced by upgrade fails'; Mutation = 'OwnedVhdxFirstRunChanged'; Target = 'OwnedVhdx'; Assertion = 'Owned-session VHDX identity unchanged'; Expected = 'FAIL' },
        @{ Name = 'Store owned-session VHDX created at first run then retained by upgrade passes'; Mutation = 'OwnedVhdxFirstRunKept'; Target = 'OwnedVhdx'; Assertion = 'Owned-session VHDX identity unchanged'; Expected = 'PASS' },
        @{ Name = 'Store sandbox VHDX created at first run then replaced by upgrade fails'; Mutation = 'SandboxVhdxFirstRunChanged'; Target = 'SandboxVhdx'; Assertion = 'Retained sandbox VHDX identities unchanged'; Expected = 'FAIL' },
        @{ Name = 'Store sandbox VHDX created at first run then retained by upgrade passes'; Mutation = 'SandboxVhdxFirstRunKept'; Target = 'SandboxVhdx'; Assertion = 'Retained sandbox VHDX identities unchanged'; Expected = 'PASS' },
        @{ Name = 'Store owned-session record created at first run then replaced by upgrade fails'; Mutation = 'OwnedRecordFirstRunChanged'; Target = 'OwnedRecord'; Assertion = 'Owned-session ownership record unchanged'; Expected = 'FAIL' },
        @{ Name = 'Store owned-session record created at first run then retained by upgrade passes'; Mutation = 'OwnedRecordFirstRunKept'; Target = 'OwnedRecord'; Assertion = 'Owned-session ownership record unchanged'; Expected = 'PASS' }
    )
    foreach ($case in $storeFirstRunCases) {
        Invoke-Case $case.Name {
            $lc = New-StoreLifecycle (Join-Path $base "store-$($case.Mutation)") $case.Mutation
            $install = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterInstall.json') -Raw |
                ConvertFrom-Json
            $firstRun = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterFirstRun.json') -Raw |
                ConvertFrom-Json
            $after = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterUpdate.json') -Raw |
                ConvertFrom-Json
            $installIdentity = Get-StoreIdentity $install $case.Target
            $baselineIdentity = Get-StoreIdentity $firstRun $case.Target
            $afterIdentity = Get-StoreIdentity $after $case.Target
            $appearedAtFirstRun = ($null -eq $installIdentity -or -not $installIdentity.Exists) -and
                $null -ne $baselineIdentity -and $baselineIdentity.Exists
            $identityMatches = Test-StoreIdentityEqual $baselineIdentity $afterIdentity
            $run = Invoke-Compare $lc.Ev '' 'Store'
            $row = Get-RowResult $run.Text $case.Assertion
            $codeMatches = if ($case.Expected -eq 'FAIL') { $run.Code -ne 0 } else { $run.Code -eq 0 }
            $identityMatchesExpected = if ($case.Expected -eq 'FAIL') {
                -not $identityMatches
            } else {
                $identityMatches
            }
            Report $case.Name (
                $appearedAtFirstRun -and $identityMatchesExpected -and $codeMatches -and
                $row -eq $case.Expected
            ) "exit $($run.Code), row=$row, firstRunBaseline=$appearedAtFirstRun, identityMatches=$identityMatches"
        }
    }

    foreach ($mutation in 'RetainedNeverPresent', 'RetainedOnlyAfterUpdate', 'RetainedOnlyAfterReinstall') {
        $noteName = "Store retained identities first absent or created after upgrade remain NOTE: $mutation"
        Invoke-Case $noteName {
            $lc = New-StoreLifecycle (Join-Path $base "store-$mutation") $mutation
            $run = Invoke-Compare $lc.Ev '' 'Store'
            $assertions = 'Owned-session ownership record unchanged',
                'Owned-session VHDX identity unchanged',
                'Retained sandbox ownership records unchanged',
                'Retained sandbox VHDX identities unchanged'
            $bad = foreach ($assertion in $assertions) {
                $row = Get-RowResult $run.Text $assertion
                if ($row -ne 'NOTE') { "$assertion=$row" }
            }
            Report $noteName ($run.Code -eq 0 -and -not $bad) "exit $($run.Code), $($bad -join '; ')"
        }
    }

    $runbookShells = @('powershell.exe')
    if (Get-Command pwsh -ErrorAction SilentlyContinue) { $runbookShells += 'pwsh' }
    else { Write-Output 'NOTE pwsh not found; PowerShell 7 runbook invocation not run' }
    foreach ($shell in $runbookShells) {
        Invoke-Case "Runbook invocation without -DocPath resolves doc under $shell" {
            $run = Invoke-RunbookCompare $shell $good.Ev
            $row = Get-RowResult $run.Text 'Session sibling retained (as documented)'
            $bindError = $run.Text -match 'Cannot bind|PSScriptRoot|Cannot validate'
            Report "Runbook invocation without -DocPath resolves doc under $shell" ($run.Code -eq 0 -and -not $bindError -and $row -eq 'PASS') "exit $($run.Code), bindError=$bindError, row=$row"
        }
    }

    $negatives = @(
        @{ Name = 'Settings deleted at uninstall'; Mutation = 'SettingsDeletedAtUninstall'; Method = 'VelopackUpdate'; Assertion = 'Settings retained, same hash'; Expected = 'FAIL' },
        @{ Name = 'Settings hash changed after update'; Mutation = 'SettingsChangedAfterUpdate'; Method = 'VelopackUpdate'; Assertion = 'Settings hash unchanged'; Expected = 'FAIL' },
        @{ Name = 'Install root still present after uninstall'; Mutation = 'InstallRootKept'; Method = 'VelopackUpdate'; Assertion = 'Install root removed'; Expected = 'FAIL' },
        @{ Name = 'Run value still present after uninstall'; Mutation = 'RunValueKept'; Method = 'VelopackUpdate'; Assertion = 'Run value removed'; Expected = 'FAIL' },
        @{ Name = 'Missing step file'; Mutation = 'MissingStep'; Method = 'VelopackUpdate'; Assertion = 'Settings hash unchanged'; Expected = 'MISSING' },
        @{ Name = '-UpdateMethod omitted'; Mutation = ''; Method = ''; Assertion = 'Update method supplied'; Expected = 'MISSING' }
    )
    foreach ($case in $negatives) {
        Invoke-Case "Compare rejects: $($case.Name)" {
            $lc = if ($case.Mutation) { New-Lifecycle (Join-Path $base $case.Mutation) $case.Mutation } else { $good }
            $run = Invoke-Compare $lc.Ev $case.Method
            $row = Get-RowResult $run.Text $case.Assertion
            Report "Compare rejects: $($case.Name)" ($run.Code -ne 0 -and $row -eq $case.Expected) "exit $($run.Code), '$($case.Assertion)'=$row"
        }
    }

    $storeNegatives = @(
        @{ Name = 'Store package version unchanged'; Mutation = 'VersionUnchanged'; Assertion = 'Store package version increased' },
        @{ Name = 'Store owned-session record identity changed'; Mutation = 'OwnedRecordChangedAfterUpdate'; Assertion = 'Owned-session ownership record unchanged' },
        @{ Name = 'Store owned-session VHDX identity changed'; Mutation = 'OwnedVhdxChangedAfterUpdate'; Assertion = 'Owned-session VHDX identity unchanged' },
        @{ Name = 'Store sandbox VHDX identity changed'; Mutation = 'SandboxVhdxChangedAfterUpdate'; Assertion = 'Retained sandbox VHDX identities unchanged' }
    )
    foreach ($case in $storeNegatives) {
        Invoke-Case "Store compare rejects: $($case.Name)" {
            $lc = New-StoreLifecycle (Join-Path $base "store-$($case.Mutation)") $case.Mutation
            $run = Invoke-Compare $lc.Ev '' 'Store'
            $row = Get-RowResult $run.Text $case.Assertion
            $beforeIdentity = $null
            $afterIdentity = $null
            if ($case.Mutation -eq 'OwnedVhdxChangedAfterUpdate') {
                $beforeEvidence = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterInstall.json') -Raw |
                    ConvertFrom-Json
                $afterEvidence = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterUpdate.json') -Raw |
                    ConvertFrom-Json
                $beforeIdentity = $beforeEvidence.OwnedSession.Vhdx
                $afterIdentity = $afterEvidence.OwnedSession.Vhdx
            }
            elseif ($case.Mutation -eq 'SandboxVhdxChangedAfterUpdate') {
                $beforeEvidence = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterInstall.json') -Raw |
                    ConvertFrom-Json
                $afterEvidence = Get-Content (Join-Path $lc.Ev 'lifecycle-AfterUpdate.json') -Raw |
                    ConvertFrom-Json
                $beforeIdentity = @($beforeEvidence.RetainedSandboxes.Folders)[0].Vhdx
                $afterIdentity = @($afterEvidence.RetainedSandboxes.Folders)[0].Vhdx
            }
            $identityProof = if ($beforeIdentity) {
                $beforeIdentity.FileId -ne $afterIdentity.FileId -and
                    $beforeIdentity.VolumeSerialNumber -eq $afterIdentity.VolumeSerialNumber -and
                    $beforeIdentity.Length -eq $afterIdentity.Length -and
                    $beforeIdentity.Sha256 -eq $afterIdentity.Sha256
            } else { $true }
            Report "Store compare rejects: $($case.Name)" (
                $run.Code -ne 0 -and $row -eq 'FAIL' -and $identityProof
            ) "exit $($run.Code), '$($case.Assertion)'=$row, identityProof=$identityProof"
        }
    }

    Invoke-Case 'Run value never set reports NOTE, not FAIL' {
        $lc = New-Lifecycle (Join-Path $base 'RunValueNeverSet') 'RunValueNeverSet'
        $run = Invoke-Compare $lc.Ev 'VelopackUpdate'
        $row = Get-RowResult $run.Text 'Run value removed'
        Report 'Run value never set reports NOTE, not FAIL' ($run.Code -eq 0 -and $row -eq 'NOTE') "exit $($run.Code), row=$row"
    }
    Invoke-Case 'Session dir never written reports NOTE, not FAIL' {
        $lc = New-Lifecycle (Join-Path $base 'SessionDirNeverWritten') 'SessionDirNeverWritten'
        $run = Invoke-Compare $lc.Ev 'VelopackUpdate'
        $row = Get-RowResult $run.Text 'Session sibling retained (as documented)'
        Report 'Session dir never written reports NOTE, not FAIL' ($run.Code -eq 0 -and $row -eq 'NOTE') "exit $($run.Code), row=$row"
    }
    Invoke-Case 'Run value first set at reinstall reports NOTE, not PASS' {
        $lc = New-Lifecycle (Join-Path $base 'RunValueOnlyAfterReinstall') 'RunValueOnlyAfterReinstall'
        $run = Invoke-Compare $lc.Ev 'VelopackUpdate'
        $row = Get-RowResult $run.Text 'Run value removed'
        Report 'Run value first set at reinstall reports NOTE, not PASS' ($run.Code -eq 0 -and $row -eq 'NOTE') "exit $($run.Code), row=$row"
    }
    Invoke-Case 'Session dir first created at reinstall reports NOTE, not FAIL' {
        $lc = New-Lifecycle (Join-Path $base 'SessionDirOnlyAfterReinstall') 'SessionDirOnlyAfterReinstall'
        $run = Invoke-Compare $lc.Ev 'VelopackUpdate'
        $row = Get-RowResult $run.Text 'Session sibling retained (as documented)'
        Report 'Session dir first created at reinstall reports NOTE, not FAIL' ($run.Code -eq 0 -and $row -eq 'NOTE') "exit $($run.Code), row=$row"
    }
    Invoke-Case 'Session dir gone at uninstall after existing at first run fails' {
        $lc = New-Lifecycle (Join-Path $base 'SessionDirGoneAtUninstall') 'SessionDirGoneAtUninstall'
        $run = Invoke-Compare $lc.Ev 'VelopackUpdate'
        $row = Get-RowResult $run.Text 'Session sibling retained (as documented)'
        Report 'Session dir gone at uninstall after existing at first run fails' ($run.Code -ne 0 -and $row -eq 'FAIL') "exit $($run.Code), row=$row"
    }

    Invoke-Case 'Collector output contains no temp root, user, computer, or host name' {
        $tokens = @($base, $good.Lad, $user, $env:COMPUTERNAME, 'secret-host.example') | Where-Object { $_ }
        $hits = foreach ($f in Get-ChildItem -LiteralPath $good.Ev -Filter 'lifecycle-*.json') {
            $raw = Get-Content -LiteralPath $f.FullName -Raw
            foreach ($t in $tokens) {
                if ($raw.IndexOf($t, [StringComparison]::OrdinalIgnoreCase) -ge 0) { "$($f.Name):$t" }
            }
        }
        Report 'Collector output contains no temp root, user, computer, or host name' (-not $hits) ($hits -join '; ')
    }

    Invoke-Case 'Store collector output contains no temp root, user, computer, or host name' {
        $tokens = @($base, $storeGood.Lad, $storeGood.Profile, $user, $env:COMPUTERNAME,
            'store-secret.example', 'store-secret-after-reinstall.example') | Where-Object { $_ }
        $hits = foreach ($f in Get-ChildItem -LiteralPath $storeGood.Ev -Filter 'lifecycle-*.json') {
            $raw = Get-Content -LiteralPath $f.FullName -Raw
            foreach ($t in $tokens) {
                if ($raw.IndexOf($t, [StringComparison]::OrdinalIgnoreCase) -ge 0) { "$($f.Name):$t" }
            }
        }
        Report 'Store collector output contains no temp root, user, computer, or host name' (-not $hits) ($hits -join '; ')
    }

    Invoke-Case 'Collector refuses OutputDirectory inside LocalAppData PodWin' {
        $inside = Join-Path $good.Lad 'PodWin\evidence-probe'
        $msg = Get-ThrownMessage { Invoke-Collector AfterInstall $inside $good.Lad $good.Sm $good.Dt }
        Report 'Collector refuses OutputDirectory inside LocalAppData PodWin' ($msg -like '*must not be inside*' -and -not (Test-Path -LiteralPath $inside)) "message='$msg'"
    }

    Invoke-Case 'Collector rejects an invalid Step' {
        $bogusEv = Join-Path $base 'bogus-evidence'
        $msg = Get-ThrownMessage { & $collector -Step 'Bogus' -OutputDirectory $bogusEv -LocalAppDataRoot $good.Lad -StartMenuRoot $good.Sm -DesktopRoot $good.Dt -RunValueProbe $runProbe }
        Report 'Collector rejects an invalid Step' ($msg -match "Cannot validate argument.*'Step'" -and -not (Test-Path -LiteralPath $bogusEv)) "message='$msg'"
    }

    Invoke-Case 'Store collector refuses a reparse point without following it' {
        $reparseDir = Join-Path $base 'store-reparse'
        $lad = Join-Path $reparseDir 'LocalAppData'
        $profile = Join-Path $reparseDir 'UserProfile'
        $family = 'MightyB.PodWin_fixture'
        $localState = Join-Path (Join-Path (Join-Path $lad 'Packages') $family) 'LocalState'
        $sessionRoot = Join-Path (Join-Path $profile '.podwin') 'PodWin.Sessions.Store'
        $target = Join-Path $reparseDir 'outside-storage-target'
        $sessionStorage = Join-Path $sessionRoot 'storage'
        foreach ($d in $localState, $sessionRoot, $target) {
            New-Item $d -ItemType Directory -Force | Out-Null
        }
        Write-Fixture (Join-Path $localState 'settings.json') '{}'
        Write-Fixture (Join-Path $sessionRoot 'owner-v2.json') '{"record":"safe"}'
        Write-Fixture (Join-Path $target 'storage.vhdx') 'must-not-be-read'
        New-Item -ItemType Junction -Path $sessionStorage -Target $target | Out-Null
        $state = @{ Present = $true; Family = $family }
        $probe = {
            if ($state.Present) {
                [pscustomobject]@{
                    Name = 'MightyB.PodWin'
                    Version = [version]'1.0.0.0'
                    Architecture = 'X64'
                    PackageFullName = 'MightyB.PodWin_1.0.0.0_x64__fixture'
                    PackageFamilyName = $state.Family
                }
            }
        }.GetNewClosure()
        $evidence = Join-Path $reparseDir 'evidence'
        $before = Get-Listing $target
        $msg = Get-ThrownMessage {
            Invoke-StoreCollector AfterInstall $evidence $lad $profile $family $probe
        }
        $after = Get-Listing $target
        [IO.Directory]::Delete($sessionStorage)
        Report 'Store collector refuses a reparse point without following it' (
            $msg -like '*reparse point*' -and -not (Test-Path -LiteralPath $evidence) -and
            ($before -join "`n") -eq ($after -join "`n")
        ) "message='$msg'"
    }

    Invoke-Case 'Collector writes nothing under fake LocalAppDataRoot' {
        $before = Get-Listing $good.Lad
        foreach ($step in 'BeforeInstall', 'AfterInstall', 'AfterFirstRun', 'AfterUpdate', 'AfterUninstall', 'AfterReinstall') {
            Invoke-Collector $step (Join-Path $base 'readonly-evidence') $good.Lad $good.Sm $good.Dt
        }
        $after = Get-Listing $good.Lad
        Report 'Collector writes nothing under fake LocalAppDataRoot' (($before -join "`n") -eq ($after -join "`n")) 'listing changed'
    }

    Invoke-Case 'Store collector writes nothing under fake Store roots' {
        $before = @(
            Get-Listing $storeGood.Lad
            Get-Listing $storeGood.Profile
        )
        foreach ($step in 'AfterInstall', 'AfterUpdate', 'AfterUninstall', 'AfterReset', 'AfterReinstall') {
            Invoke-StoreCollector $step (Join-Path $base 'store-readonly-evidence') `
                $storeGood.Lad $storeGood.Profile $storeGood.Family $storeGood.PackageProbe
        }
        $after = @(
            Get-Listing $storeGood.Lad
            Get-Listing $storeGood.Profile
        )
        Report 'Store collector writes nothing under fake Store roots' (
            ($before -join "`n") -eq ($after -join "`n")
        ) 'listing changed'
    }
}
finally {
    if ($base.StartsWith($tempRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($script:failures -eq 0) { exit 0 }
exit 1
