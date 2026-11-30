<#
.SYNOPSIS
Reads lifecycle-<Step>.json files and prints a PASS / FAIL / MISSING / NOTE table (#74).
.DESCRIPTION
Read-only. Exit code is 1 if any assertion is FAIL or MISSING. NOTE rows (unsigned build,
not-exercised retention, and Store removal state) are informational and are never counted as a pass.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [ValidateSet('Direct', 'Store')][string]$Channel = 'Direct',
    [ValidateSet('VelopackUpdate', 'SetupOverSetup')][string]$UpdateMethod,
    [string]$DocPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $DocPath) {
    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $DocPath = [IO.Path]::GetFullPath((Join-Path $scriptDir '..\docs\distribution\installer-lifecycle.rst'))
}

$steps = @{}
foreach ($name in 'BeforeInstall', 'AfterInstall', 'AfterFirstRun', 'AfterUpdate', 'AfterReinstall', 'AfterUninstall', 'AfterReset') {
    $file = Join-Path $EvidenceDirectory "lifecycle-$name.json"
    if (Test-Path -LiteralPath $file -PathType Leaf) { $steps[$name] = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json }
}

$rows = [Collections.Generic.List[object]]::new()
function Add-Row([string]$Step, [string]$Assertion, $Value, [string]$Detail = '') {
    # $Value: $true = PASS, $false = FAIL, $null = MISSING, string = literal result.
    $result = if ($Value -is [string]) { $Value } elseif ($null -eq $Value) { 'MISSING' } elseif ($Value) { 'PASS' } else { 'FAIL' }
    $rows.Add([pscustomobject]@{ Step = $Step; Assertion = $Assertion; Result = $result; Detail = $Detail })
}
function Test-Step([string]$Name, [scriptblock]$Check) {
    # Returns $null (MISSING) when the step file is absent, else the boolean check result.
    if (-not $steps.ContainsKey($Name)) { return $null }
    [bool](& $Check $steps[$Name])
}
function Get-EvidenceProperty($Object, [string]$Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    $property.Value
}
function Test-IdentityKept($Before, $After) {
    if ($null -eq $Before -or $null -eq $After) { return $null }
    if (-not (Get-EvidenceProperty $Before 'Exists')) { return $null }
    if (-not (Get-EvidenceProperty $After 'Exists')) { return $false }
    foreach ($name in 'VolumeSerialNumber', 'FileId', 'Length', 'Sha256') {
        $beforeValue = Get-EvidenceProperty $Before $name
        $afterValue = Get-EvidenceProperty $After $name
        if ($null -eq $beforeValue -or $null -eq $afterValue -or $beforeValue -ne $afterValue) {
            return $false
        }
    }
    $true
}
function Get-OwnedIdentityBaseline([string]$IdentityProperty) {
    foreach ($stepName in 'BeforeInstall', 'AfterInstall', 'AfterFirstRun') {
        if (-not $steps.ContainsKey($stepName)) { continue }
        $owned = Get-EvidenceProperty $steps[$stepName] 'OwnedSession'
        $identity = Get-EvidenceProperty $owned $IdentityProperty
        if (Get-EvidenceProperty $identity 'Exists') { return $identity }
    }
    $null
}
function Get-SandboxIdentityBaselines([string]$IdentityProperty) {
    $baselines = [ordered]@{}
    foreach ($stepName in 'BeforeInstall', 'AfterInstall', 'AfterFirstRun') {
        if (-not $steps.ContainsKey($stepName)) { continue }
        $sandboxes = Get-EvidenceProperty $steps[$stepName] 'RetainedSandboxes'
        foreach ($folder in @(Get-EvidenceProperty $sandboxes 'Folders')) {
            $name = [string](Get-EvidenceProperty $folder 'Name')
            if (-not $name -or $baselines.Contains($name)) { continue }
            $identity = Get-EvidenceProperty $folder $IdentityProperty
            if (Get-EvidenceProperty $identity 'Exists') { $baselines[$name] = $identity }
        }
    }
    $baselines
}
function Test-SandboxIdentityBaselinesKept($Baselines, $After, [string]$IdentityProperty) {
    if ($Baselines.Count -eq 0) { return $null }
    $afterFolders = @(Get-EvidenceProperty $After 'Folders')
    foreach ($name in $Baselines.Keys) {
        $afterFolder = @($afterFolders | Where-Object {
            (Get-EvidenceProperty $_ 'Name') -eq $name
        })
        if ($afterFolder.Count -ne 1) { return $false }
        $kept = Test-IdentityKept `
            $Baselines[$name] `
            (Get-EvidenceProperty $afterFolder[0] $IdentityProperty)
        if ($kept -ne $true) { return [bool]$kept }
    }
    $true
}
function Get-PresenceText([bool]$Present) {
    if ($Present) { 'Present' } else { 'Removed' }
}

if ($Channel -eq 'Store') {
    $install = if ($steps.ContainsKey('AfterInstall')) { $steps['AfterInstall'] } else { $null }
    $update = if ($steps.ContainsKey('AfterUpdate')) { $steps['AfterUpdate'] } else { $null }

    $installPackagePresent = $null
    $installLocalFolderPresent = $null
    $updatePackagePresent = $null
    if ($null -ne $install) {
        $installPackagePresent = [bool](Get-EvidenceProperty (Get-EvidenceProperty $install 'Package') 'Present')
        $installLocalFolderPresent = [bool](Get-EvidenceProperty (Get-EvidenceProperty $install 'LocalFolder') 'Exists')
    }
    if ($null -ne $update) {
        $updatePackagePresent = [bool](Get-EvidenceProperty (Get-EvidenceProperty $update 'Package') 'Present')
    }
    Add-Row AfterInstall 'Store package present' $installPackagePresent
    Add-Row AfterInstall 'Package LocalFolder present' $installLocalFolderPresent
    Add-Row AfterUpdate 'Store package present after update' $updatePackagePresent

    $versionIncreased = $null
    if ($null -ne $install -and $null -ne $update) {
        try {
            $beforeVersion = [version](Get-EvidenceProperty (Get-EvidenceProperty $install 'Package') 'Version')
            $afterVersion = [version](Get-EvidenceProperty (Get-EvidenceProperty $update 'Package') 'Version')
            $versionIncreased = [bool]($afterVersion -gt $beforeVersion)
        }
        catch { $versionIncreased = $false }
    }
    Add-Row AfterUpdate 'Store package version increased' $versionIncreased

    $ownedAfter = Get-EvidenceProperty $update 'OwnedSession'
    $ownedRecordBefore = Get-OwnedIdentityBaseline 'OwnershipRecord'
    $ownedVhdxBefore = Get-OwnedIdentityBaseline 'Vhdx'
    $recordKept = Test-IdentityKept `
        $ownedRecordBefore `
        (Get-EvidenceProperty $ownedAfter 'OwnershipRecord')
    $vhdxKept = Test-IdentityKept `
        $ownedVhdxBefore `
        (Get-EvidenceProperty $ownedAfter 'Vhdx')
    $recordResult = if ($null -eq $recordKept) { 'NOTE' } else { $recordKept }
    $vhdxResult = if ($null -eq $vhdxKept) { 'NOTE' } else { $vhdxKept }
    $recordDetail = if ($recordResult -eq 'NOTE') { 'No retained record was observed before the update' } else { '' }
    $vhdxDetail = if ($vhdxResult -eq 'NOTE') { 'No retained VHDX was observed before the update' } else { '' }
    Add-Row AfterUpdate 'Owned-session ownership record unchanged' $recordResult `
        $recordDetail
    Add-Row AfterUpdate 'Owned-session VHDX identity unchanged' $vhdxResult `
        $vhdxDetail

    $sandboxesAfter = Get-EvidenceProperty $update 'RetainedSandboxes'
    $sandboxRecordBaselines = Get-SandboxIdentityBaselines 'OwnershipRecord'
    $sandboxVhdxBaselines = Get-SandboxIdentityBaselines 'Vhdx'
    $sandboxRecordsKept = Test-SandboxIdentityBaselinesKept `
        $sandboxRecordBaselines $sandboxesAfter 'OwnershipRecord'
    $sandboxVhdxKept = Test-SandboxIdentityBaselinesKept `
        $sandboxVhdxBaselines $sandboxesAfter 'Vhdx'
    $sandboxRecordResult = if ($null -eq $sandboxRecordsKept) { 'NOTE' } else { $sandboxRecordsKept }
    $sandboxVhdxResult = if ($null -eq $sandboxVhdxKept) { 'NOTE' } else { $sandboxVhdxKept }
    $sandboxRecordDetail = if ($sandboxRecordResult -eq 'NOTE') { 'No retained sandbox was observed before the update' } else { '' }
    $sandboxVhdxDetail = if ($sandboxVhdxResult -eq 'NOTE') { 'No retained sandbox was observed before the update' } else { '' }
    Add-Row AfterUpdate 'Retained sandbox ownership records unchanged' $sandboxRecordResult `
        $sandboxRecordDetail
    Add-Row AfterUpdate 'Retained sandbox VHDX identities unchanged' $sandboxVhdxResult `
        $sandboxVhdxDetail

    foreach ($stateStep in 'AfterUninstall', 'AfterReset', 'AfterReinstall') {
        if (-not $steps.ContainsKey($stateStep)) { continue }
        $state = $steps[$stateStep]
        $packageState = Get-EvidenceProperty $state 'Package'
        $localFolderState = Get-EvidenceProperty $state 'LocalFolder'
        $ownedSessionState = Get-EvidenceProperty $state 'OwnedSession'
        $sandboxState = Get-EvidenceProperty $state 'RetainedSandboxes'
        $packagePresent = [bool](Get-EvidenceProperty $packageState 'Present')
        $localFolderPresent = [bool](Get-EvidenceProperty $localFolderState 'Exists')
        $sessionPresent = [bool](Get-EvidenceProperty $ownedSessionState 'Exists')
        $sessionRecordPresent = [bool](Get-EvidenceProperty `
            (Get-EvidenceProperty $ownedSessionState 'OwnershipRecord') 'Exists')
        $sessionVhdxPresent = [bool](Get-EvidenceProperty `
            (Get-EvidenceProperty $ownedSessionState 'Vhdx') 'Exists')
        $sandboxRootPresent = [bool](Get-EvidenceProperty $sandboxState 'RootExists')
        $sandboxStates = @(@(Get-EvidenceProperty $sandboxState 'Folders') |
            ForEach-Object {
                $name = Get-EvidenceProperty $_ 'Name'
                $recordPresent = [bool](Get-EvidenceProperty `
                    (Get-EvidenceProperty $_ 'OwnershipRecord') 'Exists')
                $vhdxPresent = [bool](Get-EvidenceProperty (Get-EvidenceProperty $_ 'Vhdx') 'Exists')
                "$name(record=$(Get-PresenceText $recordPresent);VHDX=$(Get-PresenceText $vhdxPresent))"
            }) -join ','
        $packageVersion = Get-EvidenceProperty $packageState 'Version'
        Add-Row $stateStep 'Package removal state' 'NOTE' `
            "Package=$(Get-PresenceText $packagePresent);version=$packageVersion"
        Add-Row $stateStep 'LocalFolder removal state' 'NOTE' "LocalFolder=$(Get-PresenceText $localFolderPresent)"
        Add-Row $stateStep 'Owned-session removal state' 'NOTE' "Root=$(Get-PresenceText $sessionPresent); record=$(Get-PresenceText $sessionRecordPresent); VHDX=$(Get-PresenceText $sessionVhdxPresent)"
        Add-Row $stateStep 'Retained sandbox removal state' 'NOTE' `
            "Root=$(Get-PresenceText $sandboxRootPresent);folders=$sandboxStates"
    }
}
else {
$firstRunHash = if ($steps.ContainsKey('AfterFirstRun')) { $steps['AfterFirstRun'].Settings.Sha256 } else { $null }
function Test-HashKept([string]$Name) {
    if (-not $steps.ContainsKey($Name) -or -not $firstRunHash) { return $null }
    $s = $steps[$Name].Settings
    $s.Exists -and $s.Sha256 -eq $firstRunHash
}

Add-Row AfterInstall 'Install root exists' (Test-Step AfterInstall { param($e) $e.InstallRoot.Exists -and $e.InstallRoot.CurrentDirectory })
Add-Row AfterInstall 'Shortcut exists' (Test-Step AfterInstall { param($e) @($e.Shortcuts.StartMenu).Count + @($e.Shortcuts.Desktop).Count -gt 0 })
if ($steps.ContainsKey('AfterInstall') -and $steps['AfterInstall'].Authenticode.Status -ne 'Valid') {
    $status = $steps['AfterInstall'].Authenticode.Status
    $sigResult = if ($status -in 'NotSigned', 'NotPresent') { 'NOTE' } else { 'FAIL' }
    Add-Row AfterInstall 'Authenticode Valid' $sigResult "Status=$status (unsigned build is not a pass)"
}
else {
    $signed = if ($steps.ContainsKey('AfterInstall')) { $true } else { $null }
    Add-Row AfterInstall 'Authenticode Valid' $signed
}

Add-Row AfterFirstRun 'Settings created in PodWin.Settings.Direct' (Test-Step AfterFirstRun { param($e) $e.Settings.Exists })

$updateVersionOk = $null
if ($steps.ContainsKey('AfterInstall') -and $steps.ContainsKey('AfterUpdate')) {
    $before = $steps['AfterInstall'].InstallRoot.FileVersion; $after = $steps['AfterUpdate'].InstallRoot.FileVersion
    $updateVersionOk = [bool]($before -and $after -and ([version]$after -gt [version]$before))
}
Add-Row AfterUpdate 'Version increased' $updateVersionOk
Add-Row AfterUpdate 'Settings hash unchanged' (Test-HashKept AfterUpdate)
if ($UpdateMethod) { Add-Row AfterUpdate 'Update method supplied' 'NOTE' "Owner-supplied: $UpdateMethod" }
else { Add-Row AfterUpdate 'Update method supplied' $null 'Pass -UpdateMethod' }

Add-Row AfterReinstall 'Settings retained, not reset' (Test-HashKept AfterReinstall)

Add-Row AfterUninstall 'Install root removed' (Test-Step AfterUninstall { param($e) -not $e.InstallRoot.Exists })
Add-Row AfterUninstall 'Shortcuts removed' (Test-Step AfterUninstall { param($e) @($e.Shortcuts.StartMenu).Count + @($e.Shortcuts.Desktop).Count -eq 0 })
function Test-SeenBeforeUninstall([string]$Property) {
    # $true when any step that precedes uninstall observed $Property.Exists = $true.
    # AfterReinstall is excluded: reinstall happens after uninstall.
    foreach ($key in @('BeforeInstall', 'AfterInstall', 'AfterFirstRun', 'AfterUpdate')) {
        if ($steps.ContainsKey($key) -and $steps[$key].$Property.Exists) { return $true }
    }
    $false
}
if (Test-SeenBeforeUninstall 'RunValue') {
    Add-Row AfterUninstall 'Run value removed' (Test-Step AfterUninstall { param($e) -not $e.RunValue.Exists })
}
else { Add-Row AfterUninstall 'Run value removed' 'NOTE' 'Not exercised: no PodWin Run value was observed before uninstall' }
Add-Row AfterUninstall 'Settings retained, same hash' (Test-HashKept AfterUninstall)

$expectRetained = $null
if (Test-Path -LiteralPath $DocPath -PathType Leaf) {
    $doc = Get-Content -LiteralPath $DocPath -Raw
    if ($doc -match 'Sessions\.Direct``\s+directory\s+is\s+also\s+outside\s+the\s+root\s+and\s+is\s+retained') { $expectRetained = $true }
}
$sessionResult = if ($null -eq $expectRetained -or -not $steps.ContainsKey('AfterUninstall')) { $null }
else { $steps['AfterUninstall'].SessionSibling.Exists -eq $expectRetained }
if (Test-SeenBeforeUninstall 'SessionSibling') {
    Add-Row AfterUninstall 'Session sibling retained (as documented)' $sessionResult 'Informational; asserted per installer-lifecycle.rst'
}
else { Add-Row AfterUninstall 'Session sibling retained (as documented)' 'NOTE' 'Not exercised: no PodWin.Sessions.Direct directory existed before uninstall' }
Add-Row AfterUninstall 'Store LocalFolder' 'NOTE' 'Use -Channel Store for Store lifecycle evidence'
}

$rows | Format-Table -AutoSize -Wrap | Out-String | Write-Host
if ($rows.Where({ $_.Result -in 'FAIL', 'MISSING' }).Count -gt 0) { exit 1 }
exit 0
