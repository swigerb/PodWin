[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SmokeAssembly,
    [Parameter(Mandatory)][string]$ProductionAssembly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Reflection.Metadata
$gate = Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1'
& $gate -Assembly $SmokeAssembly -Mode NativeSmoke
& $gate -Assembly $ProductionAssembly -Mode Production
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
    )
    $requiredAdapters = 'CommandRunner', 'SdkSessionOwnerFactory', 'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController',
        'SdkSandboxOwnerFactory', 'SdkRelayProcess', 'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore'
    $independentRequiredAdapters = 'CommandRunner', 'SdkSessionOwnerFactory', 'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController',
        'SdkSandboxOwnerFactory', 'SdkRelayProcess', 'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore'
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
    foreach ($case in $cases) {
        $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $case.Source).Path)
        if ($case.Old) { Replace-TypeName $bytes $case.Old $case.New }
        [IO.File]::WriteAllBytes($scratch, $bytes)
        $failure = $null
        try { & $gate -Assembly $scratch -Mode $case.Mode } catch { $failure = $_.Exception.Message }
        if (-not $failure -or -not $failure.Contains($case.Expected)) {
            throw "Smoke boundary missed regression: $($case.Expected)"
        }
        Write-Output "DETECTED (killed): $($case.Expected)"
    }
}
finally { Remove-Item -LiteralPath $scratch -Force }
