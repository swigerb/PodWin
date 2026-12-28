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
$userStringArgumentFound = $false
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
    $referencedTypes = @(
        foreach ($handle in $reader.TypeReferences) {
            $reference = $reader.GetTypeReference($handle)
            '{0}.{1}' -f $reader.GetString($reference.Namespace), $reader.GetString($reference.Name)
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
        $userString = $reader.GetUserString($handle)
        if ($userString.Contains('NativeSmokeStartupFailure', [StringComparison]::Ordinal)) {
            $userStringMarkerFound = $true
        }
        # The launch arguments that select a fake scenario exist only in the NativeSmoke build.
        if ($userString.Contains('--native-smoke', [StringComparison]::Ordinal)) {
            $userStringArgumentFound = $true
        }
        if ($userStringMarkerFound -and $userStringArgumentFound) { break }
        $offset += $length
    }
}
finally { $pe.Dispose(); $stream.Dispose() }
$fake = $types -ccontains 'NativeSmokeRuntime'
if ($Mode -eq 'Production') {
    if ($fake) { throw 'Test-only runtime found in production payload.' }
    foreach ($type in 'NativeSmokeSandboxServices', 'NativeSmokeStartup', 'NativeSmokeStartupTaskSource',
        'NativeSmokeStartupTask', 'NativeSmokeCrashPreview', 'NativeSmokeCrashRecord', 'NativeSmokeMeasurement', 'NativeSmokeShellLauncher', 'NativeSmokeImagePicker',
        'NativeSmokeRegistries', 'NativeSmokeSearchRegistry', 'NativeSmokeDockerHub', 'NativeSmokePolicy', 'NativeSmokePolicyRegistry',
        'NativeSmokeManagedPolicyRegistry', 'NativeSmokeContainersRefusingRunner', 'NativeSmokePolicyClipboard') {
        if ($types -ccontains $type) { throw "Test-only smoke type found in production payload: $type" }
    }
    if ($userStringMarkerFound) {
        throw 'Production payload contains NativeSmoke startup marker in a #US user string.'
    }
    if ($userStringArgumentFound) {
        throw 'Production payload contains a NativeSmoke launch argument in a #US user string.'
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
        # A name counts only where it starts: the fake answers for IVirtualDiskCompactor, which ends with the name of the real one.
        foreach ($realType in 'WslcSandboxManager', 'WslcClient', 'SdkSandboxOwnerFactory',
            'SdkNativeSandbox', 'VirtualDiskCompactor', 'DiskCompactionSource') {
            if ($block -cmatch ('(?<![A-Za-z0-9_])' + [regex]::Escape($realType))) {
                throw "NativeSmoke sandbox dispatch mutation: real or presentation dispatch adapter is wired in the NativeSmoke registration block: $realType. Restore the NativeSmokeSandboxServices registrations; do not wire WSLc/runtime or presentation dispatch into NativeSmoke."
            }
        }
        $requiredRegistrations = @(
            'services.AddSingleton<Core.Contracts.ISandboxManager>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IAgentMcpController>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IAgentSandboxDispatcher>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IRetainedSandboxStore>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IVirtualDiskCompactor>(p => p.GetRequiredService<NativeSmokeSandboxServices>());',
            'services.AddSingleton<IDiskCompactionSource>(p => p.GetRequiredService<NativeSmokeSandboxServices>());'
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
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore', 'SessionFolderSizeReader',
        'VirtualDiskCompactor', 'DiskCompactionSource',
        'JsonImageShortListsStore', 'WindowsPolicyRegistry', 'RegistryLookups', 'WindowsContainerShellLauncher') {
        if ($types -ccontains $type) { throw "Production adapter found in native smoke: $type" }
    }
    # A smoke build compiles exactly one channel's settings UI, so the harness knows which screens it drives.
    $directUi = 'UpdatesSection', 'UpdateViewModel', 'StartupViewModel'
    $storeUi = 'StoreUpdatesCard', 'LaunchAtSignInViewModel', 'LaunchAtSignInSection'
    $directFound = @($directUi | Where-Object { $types -ccontains $_ })
    $storeFound = @($storeUi | Where-Object { $types -ccontains $_ })
    $smokeChannel = if ($directFound.Count -eq $directUi.Count -and $storeFound.Count -eq 0) { 'Direct' }
    elseif ($storeFound.Count -eq $storeUi.Count -and $directFound.Count -eq 0) { 'Store' }
    else {
        throw ('The native smoke payload must compile exactly one channel''s settings UI; found Direct [{0}] and Store [{1}].' -f
            ($directFound -join ', '), ($storeFound -join ', '))
    }
    # Neither smoke build runs packaged, so none may ask Windows about its package, data folder, or startup task.
    foreach ($type in 'WindowsStartupTaskSource', 'WindowsStartupTask') {
        if ($types -ccontains $type) { throw "Package-identity adapter found in native smoke: $type" }
    }
    foreach ($api in 'Windows.ApplicationModel.Package', 'Windows.ApplicationModel.StartupTask',
        'Windows.Storage.ApplicationData') {
        if ($referencedTypes -ccontains $api) { throw "Package-identity API found in native smoke: $api" }
    }
    if ($smokeChannel -eq 'Store' -and -not ($types -ccontains 'NativeSmokeStartupTaskSource')) {
        throw 'Refusing native launch: the Store smoke build lacks its in-memory startup task.'
    }
    if (-not $userStringMarkerFound) {
        throw 'Refusing native launch: NativeSmoke startup marker is absent from the #US user-string heap.'
    }
    if (-not $userStringArgumentFound) {
        throw 'Refusing native launch: NativeSmoke launch arguments are absent from the #US user-string heap.'
    }
    Write-Output "NativeSmokeChannel=$smokeChannel"
}
Write-Output "PASS: $Mode compiled runtime boundary."
