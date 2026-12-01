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
}
finally { $pe.Dispose(); $stream.Dispose() }
$fake = $types -ccontains 'NativeSmokeRuntime'
if ($Mode -eq 'Production') {
    if ($fake) { throw 'Test-only runtime found in production payload.' }
    foreach ($type in 'NativeSmokeSandboxServices', 'NativeSmokeStartup', 'NativeSmokeCrashPreview') {
        if ($types -ccontains $type) { throw "Test-only smoke type found in production payload: $type" }
    }
}
else {
    if (-not $fake) { throw 'Refusing native launch: test-only runtime is absent.' }
    foreach ($type in 'CommandRunner', 'SdkSessionOwnerFactory', 'PrivateSessionStorage', 'JsonSettingsStore', 'VelopackUpdateBackend', 'VerifiedUpdateSource', 'VerifiedUpdateManager', 'VelopackApp',
        'SdkPrerequisiteProbe', 'RuntimePrerequisites', 'WslcService',
        'AgentMcpHost', 'AgentMcpController', 'WinUiSandboxConsent', 'WinUiSandboxDispatcher',
        'SdkSandboxOwnerFactory', 'SdkRelayProcess', 'SystemEgressResolver', 'SocketEgressConnector',
        'SystemLocalAddressSource', 'NetworkPolicyEnforcer', 'VhdxReclaimer', 'RetainedSandboxStore') {
        if ($types -ccontains $type) { throw "Production adapter found in native smoke: $type" }
    }
}
Write-Output "PASS: $Mode compiled runtime boundary."
