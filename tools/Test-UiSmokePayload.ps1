[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Assembly,
    [Parameter(Mandatory)][ValidateSet('NativeSmoke', 'Production')][string]$Mode
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# Windows PowerShell drives UIA; PowerShell 7 supplies the metadata-only reader.
if ($PSVersionTable.PSVersion.Major -lt 7) {
    & pwsh -NoProfile -NonInteractive -File $PSCommandPath -Assembly $Assembly -Mode $Mode
    if ($LASTEXITCODE -ne 0) { throw 'Compiled runtime preflight failed.' }
    return
}
Add-Type -AssemblyName System.Reflection.Metadata
$stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Assembly).Path)
$pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
$userStringMarkerFound = $false
try {
    $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $types = @(
        foreach ($handle in $reader.TypeDefinitions) {
            $reader.GetString($reader.GetTypeDefinition($handle).Name)
        }
        foreach ($handle in $reader.TypeReferences) {
            $reader.GetString($reader.GetTypeReference($handle).Name)
        }
    )
    $heapSize = [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapSize(
        $reader, [System.Reflection.Metadata.Ecma335.HeapIndex]::UserString)
    $heapOffset = $pe.PEHeaders.MetadataStartOffset +
        [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapMetadataOffset(
            $reader, [System.Reflection.Metadata.Ecma335.HeapIndex]::UserString)
    $heapBytes = [byte[]]::new($heapSize)
    [void] $stream.Seek($heapOffset, [IO.SeekOrigin]::Begin)
    $readOffset = 0
    while ($readOffset -lt $heapBytes.Length) {
        $read = $stream.Read($heapBytes, $readOffset, $heapBytes.Length - $readOffset)
        if ($read -eq 0) { throw 'Could not read the #US user-string heap.' }
        $readOffset += $read
    }
    # #US offset zero is reserved. Walk each compressed blob length so only valid
    # user-string handles are decoded through MetadataReader.GetUserString.
    $offset = 1
    while ($offset -lt $heapBytes.Length) {
        $handleOffset = $offset
        $first = $heapBytes[$offset]
        $offset++
        if ($first -eq 0) {
            $onlyPadding = $true
            for ($paddingOffset = $offset; $paddingOffset -lt $heapBytes.Length; $paddingOffset++) {
                if ($heapBytes[$paddingOffset] -ne 0) {
                    $onlyPadding = $false
                    break
                }
            }
            if ($onlyPadding) { break }
            throw 'Malformed #US user string.'
        }
        if (($first -band 0x80) -eq 0) {
            $length = [int] $first
        }
        elseif (($first -band 0xC0) -eq 0x80) {
            if ($offset -ge $heapBytes.Length) { throw 'Malformed #US compressed length.' }
            $length = (($first -band 0x3F) -shl 8) -bor $heapBytes[$offset]
            $offset++
        }
        elseif (($first -band 0xE0) -eq 0xC0) {
            if ($offset + 2 -ge $heapBytes.Length) { throw 'Malformed #US compressed length.' }
            $length = (($first -band 0x1F) -shl 24) -bor
                ($heapBytes[$offset] -shl 16) -bor
                ($heapBytes[$offset + 1] -shl 8) -bor
                $heapBytes[$offset + 2]
            $offset += 3
        }
        else {
            throw 'Malformed #US compressed length.'
        }
        if ($length -le 0 -or $offset + $length -gt $heapBytes.Length) {
            throw 'Malformed #US user string.'
        }
        $handle = [System.Reflection.Metadata.Ecma335.MetadataTokens]::UserStringHandle($handleOffset)
        if ($reader.GetUserString($handle).Contains(
                'NativeSmokeStartupFailure', [StringComparison]::Ordinal)) {
            $userStringMarkerFound = $true
            break
        }
        $offset += $length
    }
}
finally { $pe.Dispose(); $stream.Dispose() }
$fake = $types -ccontains 'NativeSmokeRuntime'
if ($Mode -eq 'Production') {
    if ($fake) { throw 'Test-only runtime found in production payload.' }
    foreach ($type in 'NativeSmokeSandboxServices', 'NativeSmokeStartup', 'NativeSmokeCrashPreview') {
        if ($types -ccontains $type) { throw "Test-only smoke type found in production payload: $type" }
    }
    if ($userStringMarkerFound) {
        throw 'Production payload contains NativeSmoke startup marker in a #US user string.'
    }
}
else {
    if (-not $fake) { throw 'Refusing native launch: test-only runtime is absent.' }
    $repo = Split-Path -Parent $PSScriptRoot
    $appServices = Join-Path $repo 'src\PodWin.App\AppServices.cs'
    if (Test-Path -LiteralPath $appServices -PathType Leaf) {
        $appServicesText = [IO.File]::ReadAllText($appServices)
        $smokeBlock = [regex]::Match(
            $appServicesText,
            '(?s)#if\s+!PODWIN_UI_SMOKE.*?#else(?<block>.*?)#endif')
        if (-not $smokeBlock.Success) {
            throw 'NativeSmoke registration block is missing from src\PodWin.App\AppServices.cs.'
        }
        $block = $smokeBlock.Groups['block'].Value
        foreach ($realType in 'WslcSandboxManager', 'WslcClient', 'SdkSandboxOwnerFactory',
            'SdkNativeSandbox') {
            if ($block -cmatch [regex]::Escape($realType)) {
                throw "NativeSmoke sandbox dispatch mutation: real or presentation dispatch adapter is wired in the NativeSmoke registration block: $realType. Restore the NativeSmokeSandboxServices registrations; do not wire WSLc/runtime or presentation dispatch into NativeSmoke."
            }
        }
        $requiredRegistrations = @(
            'services.AddSingleton<Core.Contracts.ISandboxManager>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IAgentMcpController>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IAgentSandboxDispatcher>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IRetainedSandboxStore>(p => p.GetRequiredService<NativeSmokeSandboxServices>());'
        )
        foreach ($registration in $requiredRegistrations) {
            if (-not $block.Contains($registration, [StringComparison]::Ordinal)) {
                throw "NativeSmoke sandbox dispatch mutation: required fake registration is missing: $registration"
            }
        }
    }
    foreach ($type in 'CommandRunner', 'SdkSessionOwnerFactory', 'SdkOrdinaryRunNativeSession', 'SdkOrdinaryRunNativeContainer',
        'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController',
        'WslcSandboxManager', 'SdkSandboxOwnerFactory', 'SdkRelayProcess',
        'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore') {
        if ($types -ccontains $type) { throw "Production adapter found in native smoke: $type" }
    }
    if (-not $userStringMarkerFound) {
        throw 'Refusing native launch: NativeSmoke startup marker is absent from the #US user-string heap.'
    }
}
Write-Output "PASS: $Mode compiled runtime boundary."
