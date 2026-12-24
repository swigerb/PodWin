[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SmokeAssembly,
    [Parameter(Mandatory)][string]$ProductionAssembly,
    [string]$StoreSmokeAssembly,
    [string]$StoreProductionAssembly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([bool]$StoreSmokeAssembly -ne [bool]$StoreProductionAssembly) {
    throw 'Pass both -StoreSmokeAssembly and -StoreProductionAssembly, or neither.'
}
$checkStore = [bool]$StoreSmokeAssembly
Add-Type -AssemblyName System.Reflection.Metadata
$gate = Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1'
# -SmokeAssembly and -ProductionAssembly are the Direct pair; the Store pair is checked the same way against its own
# smoke and production builds. A smoke build must compile the channel it is named for.
function Assert-SmokeBuild([string] $Assembly, [string] $Channel) {
    $report = @(& $gate -Assembly $Assembly -Mode NativeSmoke)
    $report | ForEach-Object { Write-Output $_ }
    if ($report -cnotcontains "NativeSmokeChannel=$Channel") {
        throw "The smoke assembly $Assembly must compile the $Channel channel."
    }
}
Assert-SmokeBuild $SmokeAssembly 'Direct'
& $gate -Assembly $ProductionAssembly -Mode Production
if ($checkStore) {
    Assert-SmokeBuild $StoreSmokeAssembly 'Store'
    & $gate -Assembly $StoreProductionAssembly -Mode Production
}
# The gate must never change the assemblies it checks; verified again before it reports.
$inputHashes = [ordered]@{}
foreach ($inputPath in $SmokeAssembly, $ProductionAssembly) {
    $inputHashes[$inputPath] = (Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash
}
if ($checkStore) {
    foreach ($inputPath in $StoreSmokeAssembly, $StoreProductionAssembly) {
        $inputHashes[$inputPath] = (Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash
    }
}
$repo = Split-Path -Parent $PSScriptRoot
$scratchRoot = Join-Path $repo 'artifacts\ui-smoke-payload-gate'
[IO.Directory]::CreateDirectory($scratchRoot) | Out-Null
$scratch = Join-Path $scratchRoot "PodWin-SmokeGate-$([guid]::NewGuid()).dll"
function Replace-TypeName([byte[]] $Bytes, [string] $OldName, [string] $NewName) {
    if ($NewName.Length -gt $OldName.Length) { throw 'Mutation exceeds metadata string slot.' }
    $stream = [IO.MemoryStream]::new($Bytes)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $names = @(
            foreach ($handle in $reader.TypeDefinitions) { $reader.GetTypeDefinition($handle).Name }
            foreach ($handle in $reader.TypeReferences) { $reader.GetTypeReference($handle).Name }
        )
        $name = $names | Where-Object { $reader.GetString($_) -ceq $OldName } | Select-Object -First 1
        if (-not $name) { throw "Missing compiled mutation fixture: $OldName" }
        $offset = $pe.PEHeaders.MetadataStartOffset +
            [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapMetadataOffset(
                $reader, [System.Reflection.Metadata.Ecma335.HeapIndex]::String) +
            [System.Reflection.Metadata.Ecma335.MetadataTokens]::GetHeapOffset($name)
        [Text.Encoding]::UTF8.GetBytes("$NewName`0").CopyTo($Bytes, $offset)
    }
    finally { $pe.Dispose(); $stream.Dispose() }
}
# Overwrites the start of the first #US user string that is long enough, so a production build appears to carry a launch argument.
function Replace-UserString([byte[]] $Bytes, [string] $NewText) {
    $replacement = [Text.Encoding]::Unicode.GetBytes($NewText)
    $stream = [IO.MemoryStream]::new($Bytes)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $heapOffset = $pe.PEHeaders.MetadataStartOffset +
            [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapMetadataOffset(
                $reader, [System.Reflection.Metadata.Ecma335.HeapIndex]::UserString)
        $heapSize = [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapSize(
            $reader, [System.Reflection.Metadata.Ecma335.HeapIndex]::UserString)
        $offset = 1
        while ($offset -lt $heapSize) {
            $first = $Bytes[$heapOffset + $offset]
            $offset++
            if ($first -eq 0) { break }
            if (($first -band 0x80) -eq 0) { $length = [int] $first }
            elseif (($first -band 0xC0) -eq 0x80) {
                $length = (($first -band 0x3F) -shl 8) -bor $Bytes[$heapOffset + $offset]
                $offset++
            }
            else { throw 'The compiled mutation does not walk #US strings longer than 16 KB.' }
            # The last byte of each #US blob is a flag, not text.
            if ($length - 1 -ge $replacement.Length) {
                [Array]::Copy($replacement, 0, $Bytes, $heapOffset + $offset, $replacement.Length)
                return
            }
            $offset += $length
        }
        throw 'No #US user string is long enough for the compiled mutation.'
    }
    finally { $pe.Dispose(); $stream.Dispose() }
}
$outerPrimaryFailure = $null
$outerCleanupFailure = $null
try {
    $cases = @(
        @{ Source = $ProductionAssembly; Mode = 'NativeSmoke'; Old = ''; New = ''; Expected = 'test-only runtime is absent' }
        @{ Source = $SmokeAssembly; Mode = 'Production'; Old = ''; New = ''; Expected = 'Test-only runtime found' }
        @{ Source = $ProductionAssembly; Mode = 'Production'; Old = 'PrivateSessionStorage'; New = 'NativeSmokeRuntime'; Expected = 'Test-only runtime found' }
        # The real production reference shares a string-heap suffix with ICommandRunner.
        @{ Source = $ProductionAssembly; Mode = 'NativeSmoke'; Old = 'PrivateSessionStorage'; New = 'NativeSmokeRuntime'; Expected = 'Production adapter found in native smoke: CommandRunner' }
        @{ Source = $ProductionAssembly; Mode = 'Production'; Old = 'DirectStartupRegistrationFacade'; New = 'NativeSmokeSandboxServices'; Expected = 'Test-only smoke type found in production payload: NativeSmokeSandboxServices' }
        @{ Source = $ProductionAssembly; Mode = 'Production'; Old = 'PrivateSessionStorage'; New = 'NativeSmokeStartup'; Expected = 'Test-only smoke type found in production payload: NativeSmokeStartup' }
        @{ Source = $ProductionAssembly; Mode = 'Production'; Old = 'DirectStartupRegistrationFacade'; New = 'NativeSmokeCrashPreview'; Expected = 'Test-only smoke type found in production payload: NativeSmokeCrashPreview' }
        @{ Source = $ProductionAssembly; Mode = 'Production'; UserString = '--native-smoke-consent-preview'; Expected = 'Production payload contains a NativeSmoke launch argument in a #US user string.' }
    )
    if ($checkStore) {
        # The Store smoke and Store production assemblies are separate compilations, so each boundary is proven on its own pair.
        # DispatcherQueueSynchronizationContext is referenced by every configuration and is long enough to carry each fake's name.
        $cases += @(
            @{ Source = $StoreProductionAssembly; Mode = 'NativeSmoke'; Old = ''; New = ''; Expected = 'test-only runtime is absent' }
            @{ Source = $StoreSmokeAssembly; Mode = 'Production'; Old = ''; New = ''; Expected = 'Test-only runtime found' }
            @{ Source = $StoreProductionAssembly; Mode = 'Production'; Old = 'DispatcherQueueSynchronizationContext'; New = 'NativeSmokeRuntime'; Expected = 'Test-only runtime found' }
            @{ Source = $StoreProductionAssembly; Mode = 'Production'; Old = 'DispatcherQueueSynchronizationContext'; New = 'NativeSmokeStartupTaskSource'; Expected = 'Test-only smoke type found in production payload: NativeSmokeStartupTaskSource' }
            @{ Source = $StoreProductionAssembly; Mode = 'Production'; Old = 'DispatcherQueueSynchronizationContext'; New = 'NativeSmokeStartupTask'; Expected = 'Test-only smoke type found in production payload: NativeSmokeStartupTask' }
            @{ Source = $StoreProductionAssembly; Mode = 'Production'; UserString = '--native-smoke-consent-preview'; Expected = 'Production payload contains a NativeSmoke launch argument in a #US user string.' }
            @{ Source = $StoreSmokeAssembly; Mode = 'NativeSmoke'; Old = 'DispatcherQueueSynchronizationContext'; New = 'WindowsStartupTaskSource'; Expected = 'Package-identity adapter found in native smoke: WindowsStartupTaskSource' }
            @{ Source = $StoreSmokeAssembly; Mode = 'NativeSmoke'; Old = 'DispatcherQueueSynchronizationContext'; New = 'UpdatesSection'; Expected = 'must compile exactly one channel' }
            @{ Source = $StoreSmokeAssembly; Mode = 'NativeSmoke'; Old = 'NativeSmokeStartupTaskSource'; New = 'NativeSmokeStartupTaskSourc'; Expected = 'lacks its in-memory startup task' }
        )
    }
    $requiredAdapters = 'CommandRunner', 'SdkSessionOwnerFactory', 'SdkOrdinaryRunNativeSession', 'SdkOrdinaryRunNativeContainer',
        'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController',
        'WslcSandboxManager', 'SdkSandboxOwnerFactory', 'SdkRelayProcess',
        'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore', 'SessionFolderSizeReader',
        'VirtualDiskCompactor', 'DiskCompactionSource',
        'JsonImageShortListsStore', 'WindowsPolicyRegistry', 'RegistryLookups', 'WindowsContainerShellLauncher'
    $independentRequiredAdapters = 'CommandRunner', 'SdkSessionOwnerFactory', 'SdkOrdinaryRunNativeSession', 'SdkOrdinaryRunNativeContainer',
        'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController',
        'WslcSandboxManager', 'SdkSandboxOwnerFactory', 'SdkRelayProcess',
        'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore', 'SessionFolderSizeReader',
        'VirtualDiskCompactor', 'DiskCompactionSource',
        'JsonImageShortListsStore', 'WindowsPolicyRegistry', 'RegistryLookups', 'WindowsContainerShellLauncher'
    $adapters = $requiredAdapters
    # WinUiSandboxConsent and WinUiSandboxDispatcher are intentionally compiled into NativeSmoke
    # since aa41975; NativeSmoke wires the real presentation consent dialog.
    # Every denied name must be a real Direct production type, so a misspelled entry cannot pass silently.
    $stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $ProductionAssembly).Path)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $production = @(
            foreach ($handle in $reader.TypeDefinitions) { $reader.GetString($reader.GetTypeDefinition($handle).Name) }
            foreach ($handle in $reader.TypeReferences) { $reader.GetString($reader.GetTypeReference($handle).Name) }
        )
    }
    finally { $pe.Dispose(); $stream.Dispose() }
    foreach ($type in $adapters) {
        if (-not ($production -ccontains $type)) { throw "Denied adapter is absent from production: $type" }
    }
    foreach ($type in $independentRequiredAdapters) {
        if (-not ($requiredAdapters -ccontains $type)) {
            throw "Forbidden-adapter inventory is incomplete: required minimum missing $type"
        }
        if (-not ($adapters -ccontains $type)) {
            throw "Mutation denylist is incomplete: required minimum missing $type"
        }
    }
    foreach ($type in $adapters) {
        $cases += @{ Source = $SmokeAssembly; Mode = 'NativeSmoke'; Old = 'DispatcherQueueSynchronizationContext'; New = $type; Expected = "Production adapter found in native smoke: $type" }
    }
    # Mutants build from a private copy so the caller's source, bin and obj output are never written.
function Copy-MutationTree([string]$Destination) {
    foreach ($project in 'PodWin.App', 'PodWin.Core', 'PodWin.McpServer', 'PodWin.Presentation') {
        $from = Join-Path $repo "src\$project"
        $to = Join-Path $Destination "src\$project"
        $restoreOutput = Join-Path $from 'obj\project.assets.json'
        if (-not (Test-Path -LiteralPath $restoreOutput -PathType Leaf)) {
            throw "Missing restore output for the compiled mutation: $restoreOutput"
        }
        & robocopy $from $to /E /XD bin obj /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Could not copy $project for the compiled mutation: $LASTEXITCODE" }
        [IO.Directory]::CreateDirectory((Join-Path $to 'obj')) | Out-Null
        Get-ChildItem -LiteralPath (Join-Path $from 'obj') -File |
            Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name -like '*.nuget.*' } |
            Copy-Item -Destination (Join-Path $to 'obj')
    }
    foreach ($relative in 'Directory.Build.props', 'Directory.Packages.props', 'global.json', 'NuGet.Config',
        '.editorconfig', 'LICENSE', 'NOTICE', 'docs\user-guide.rst', 'tools\New-PseudoLocale.ps1') {
        $target = Join-Path $Destination $relative
        [IO.Directory]::CreateDirectory((Split-Path -Parent $target)) | Out-Null
        Copy-Item -LiteralPath (Join-Path $repo $relative) -Destination $target
    }
    & robocopy (Join-Path $repo 'assets\branding\msix') (Join-Path $Destination 'assets\branding\msix') /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Could not copy branding assets for the compiled mutation: $LASTEXITCODE" }
    $global:LASTEXITCODE = 0
}
function Invoke-CompiledMutation(
        [string]$RelativePath,
        [string]$OldText,
        [string]$NewText,
        [string]$Expected,
        [string]$Configuration = 'NativeSmoke',
        [string]$Mode = 'NativeSmoke',
        [switch]$ReportFailure
    ) {
        $mutationRoot = Join-Path $scratchRoot "compiled-mutant-$([guid]::NewGuid())"
        $sourcePath = Join-Path $mutationRoot $RelativePath
        $sourceBytes = [IO.File]::ReadAllBytes((Join-Path $repo $RelativePath))
        $mutationOutput = Join-Path $mutationRoot 'publish'
        $primaryFailure = $null
        $cleanupFailures = @()
        try {
            Copy-MutationTree $mutationRoot
            $sourceText = [Text.Encoding]::UTF8.GetString($sourceBytes)
            $markerOffset = $sourceText.IndexOf($OldText, [StringComparison]::Ordinal)
            if ($markerOffset -lt 0) {
                throw "Missing compiled mutation anchor: $OldText"
            }
            if ($sourceText.IndexOf(
                    $OldText,
                    $markerOffset + $OldText.Length,
                    [StringComparison]::Ordinal) -ge 0) {
                throw "Compiled mutation anchor is ambiguous: $OldText"
            }
            $mutatedText = $sourceText.Remove($markerOffset, $OldText.Length).Insert(
                $markerOffset,
                $NewText)
            [IO.File]::WriteAllText(
                $sourcePath,
                $mutatedText,
                [Text.UTF8Encoding]::new($false))

            $rid = switch ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()) {
                'X64' { 'win-x64' }
                'Arm64' { 'win-arm64' }
                default { throw "Unsupported native-smoke architecture: $_" }
            }
            & dotnet publish (Join-Path $mutationRoot 'src\PodWin.App\PodWin.App.csproj') -c $Configuration -r $rid `
                --no-restore -warnaserror -o $mutationOutput
            if ($LASTEXITCODE -ne 0) {
                throw "Compiled mutation did not compile: $LASTEXITCODE"
            }
            $failure = $null
            try {
                & $gate -Assembly (Join-Path $mutationOutput 'PodWin.dll') -Mode $Mode
            }
            catch { $failure = $_.Exception.Message }
            if (-not $failure -or -not $failure.Contains($Expected)) {
                throw "Smoke boundary missed compiled regression: $Expected"
            }
            $evidence = if ($ReportFailure) { " Failure: $failure" } else { '' }
            Write-Output "DETECTED (killed): $Expected$evidence"
        }
        catch {
            $primaryFailure = $_
        }
        finally {
            try {
                if (Test-Path -LiteralPath $mutationRoot) {
                    Remove-Item -LiteralPath $mutationRoot -Recurse -Force -ErrorAction Stop
                    if (Test-Path -LiteralPath $mutationRoot) {
                        throw "Cleanup failed; path still exists: $mutationRoot"
                    }
                }
            }
            catch {
                $cleanupFailures += $_
            }
        }
        if ($primaryFailure) {
            if ($cleanupFailures.Count -gt 0) {
                $cleanupMessages = ($cleanupFailures | ForEach-Object { $_.Exception.Message }) -join "`n"
                throw "$($primaryFailure.Exception.Message)`nCleanup also failed:`n$cleanupMessages"
            }
            throw $primaryFailure
        }
        if ($cleanupFailures.Count -gt 0) {
            $cleanupMessages = ($cleanupFailures | ForEach-Object { $_.Exception.Message }) -join "`n"
            throw "Cleanup failed:`n$cleanupMessages"
        }
    }

    # The #251 mutant is inserted after the #endif that closes the guarded NativeSmoke block, so only
    # the compiled-assembly detector (not the source guard) can catch it.
    $appServicesText = [IO.File]::ReadAllText((Join-Path $repo 'src\PodWin.App\AppServices.cs'))
    $lineEnding = if ($appServicesText.Contains("`r`n")) { "`r`n" } else { "`n" }
    $dispatchBoundary = @(
        'services.AddSingleton<AgentSandboxesViewModel>();',
        '#endif'
    ) -join $lineEnding
    $dispatchAnchor = $dispatchBoundary + $lineEnding + '        services.AddSingleton<INetworkReader, OwnedNetworkReader>();'
    $dispatchReplacement = @(
        $dispatchBoundary,
        '#if PODWIN_UI_SMOKE',
        '        services.AddSingleton<Core.Contracts.ISandboxManager>(p => ActivatorUtilities.CreateInstance<PodWin.Core.WslcSandboxManager>(p));',
        '#endif',
        '        services.AddSingleton<INetworkReader, OwnedNetworkReader>();'
    ) -join $lineEnding
    Invoke-CompiledMutation `
        -RelativePath 'src\PodWin.App\AppServices.cs' `
        -OldText $dispatchAnchor `
        -NewText $dispatchReplacement `
        -Expected 'Production adapter found in native smoke: WslcSandboxManager'
    Invoke-CompiledMutation `
        -RelativePath 'src\PodWin.App\PodWin.App.csproj' `
        -OldText '<Compile Remove="SdkOrdinaryContainerRunner.cs;SdkOrdinaryContainerSettings.cs;SdkOrdinaryContainerObservation.cs" />' `
        -NewText '' `
        -Expected 'Production adapter found in native smoke: SdkOrdinaryRunNativeSession'
    Invoke-CompiledMutation `
        -RelativePath 'src\PodWin.App\Program.cs' `
        -OldText "internal static class Program$lineEnding{" `
        -NewText @"
internal static class Program$lineEnding{$lineEnding    private static string PayloadGateUserStringMutation() => "NativeSmokeStartupFailure";$lineEnding
"@ `
        -Expected 'Production payload contains NativeSmoke startup marker in a #US user string.' `
        -Configuration 'Release' `
        -Mode 'Production' `
        -ReportFailure
    foreach ($case in $cases) {
        $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $case.Source).Path)
        if ($case.ContainsKey('Old') -and $case.Old) { Replace-TypeName $bytes $case.Old $case.New }
        if ($case.ContainsKey('UserString')) { Replace-UserString $bytes $case.UserString }
        [IO.File]::WriteAllBytes($scratch, $bytes)
        $failure = $null
        try { & $gate -Assembly $scratch -Mode $case.Mode } catch { $failure = $_.Exception.Message }
        if (-not $failure -or -not $failure.Contains($case.Expected)) {
            throw "Smoke boundary missed regression: $($case.Expected)"
        }
        Write-Output "DETECTED (killed): $($case.Expected)"
    }
}
catch {
    $outerPrimaryFailure = $_
}
finally {
    try {
        if (Test-Path -LiteralPath $scratch) {
            Remove-Item -LiteralPath $scratch -Force -ErrorAction Stop
            if (Test-Path -LiteralPath $scratch) {
                throw "Cleanup failed; path still exists: $scratch"
            }
        }
    }
    catch {
        $outerCleanupFailure = $_
    }
}
foreach ($inputPath in $inputHashes.Keys) {
    if ((Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash -ne $inputHashes[$inputPath]) {
        throw "Gate changed its input assembly: $inputPath"
    }
}
if ($outerPrimaryFailure) {
    if ($outerCleanupFailure) {
        throw "$($outerPrimaryFailure.Exception.Message)`nCleanup also failed: $($outerCleanupFailure.Exception.Message)"
    }
    throw $outerPrimaryFailure
}
if ($outerCleanupFailure) {
    throw "Cleanup failed: $($outerCleanupFailure.Exception.Message)"
}
