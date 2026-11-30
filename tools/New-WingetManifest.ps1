[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [uri]$X64InstallerUrl,
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [uri]$Arm64InstallerUrl,
    [Parameter(Mandatory)]
    [string]$X64InstallerPath,
    [Parameter(Mandatory)]
    [string]$Arm64InstallerPath,
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) "winget\manifests\m\MightyB\PodWin\$Version")
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

foreach ($url in @($X64InstallerUrl, $Arm64InstallerUrl)) {
    if ($url.Scheme -ne 'https') { throw 'Installer URLs must use HTTPS.' }
}
$paths = @{
    'X64' = (Resolve-Path -LiteralPath $X64InstallerPath -ErrorAction Stop).Path
    'Arm64' = (Resolve-Path -LiteralPath $Arm64InstallerPath -ErrorAction Stop).Path
}
foreach ($entry in $paths.GetEnumerator()) {
    if (([IO.Path]::GetExtension($entry.Value) -ne '.exe')) {
        throw "$($entry.Key) installer path must name an .exe file."
    }
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$tokens = @{
    '{{VERSION}}' = $Version
    '{{X64_INSTALLER_URL}}' = $X64InstallerUrl.AbsoluteUri
    '{{X64_INSTALLER_SHA256}}' = (Get-FileHash -LiteralPath $paths.X64 -Algorithm SHA256).Hash
    '{{ARM64_INSTALLER_URL}}' = $Arm64InstallerUrl.AbsoluteUri
    '{{ARM64_INSTALLER_SHA256}}' = (Get-FileHash -LiteralPath $paths.Arm64 -Algorithm SHA256).Hash
}
$manifests = @{
    'MightyB.PodWin.yaml' = @'
# yaml-language-server: $schema=https://aka.ms/winget-manifest.version.1.28.0.schema.json

PackageIdentifier: MightyB.PodWin
PackageVersion: {{VERSION}}
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.28.0
'@
    'MightyB.PodWin.locale.en-US.yaml' = @'
# yaml-language-server: $schema=https://aka.ms/winget-manifest.defaultLocale.1.28.0.schema.json

PackageIdentifier: MightyB.PodWin
PackageVersion: {{VERSION}}
PackageLocale: en-US
Publisher: MightyB
PublisherUrl: https://mightybs.com
PublisherSupportUrl: https://podwin.app
PrivacyUrl: https://podwin.app/privacy
PackageName: PodWin
PackageUrl: https://podwin.app
License: Apache-2.0
LicenseUrl: https://github.com/swigerb/podwin/blob/main/LICENSE
ShortDescription: Native Windows 11 desktop app for WSLc container management and local AI sandboxes
Description: PodWin manages isolated WSLc Linux container sessions and consent-gated local AI sandboxes from a native Windows 11 desktop application.
Moniker: podwin
Tags: [wsl, wslc, containers, winui3, fluent, mcp, ai-sandbox]
ManifestType: defaultLocale
ManifestVersion: 1.28.0
'@
    'MightyB.PodWin.installer.yaml' = @'
# yaml-language-server: $schema=https://aka.ms/winget-manifest.installer.1.28.0.schema.json

PackageIdentifier: MightyB.PodWin
PackageVersion: {{VERSION}}
InstallerType: exe
Scope: user
InstallModes:
- silent
- silentWithProgress
InstallerSwitches:
  Silent: --silent
  SilentWithProgress: --silent
Installers:
- Architecture: x64
  InstallerUrl: {{X64_INSTALLER_URL}}
  InstallerSha256: {{X64_INSTALLER_SHA256}}
  ProductCode: PodWin
  AppsAndFeaturesEntries:
  - DisplayName: PodWin
    DisplayVersion: {{VERSION}}
    Publisher: Brian Swiger
    ProductCode: PodWin
- Architecture: arm64
  InstallerUrl: {{ARM64_INSTALLER_URL}}
  InstallerSha256: {{ARM64_INSTALLER_SHA256}}
  ProductCode: PodWin
  AppsAndFeaturesEntries:
  - DisplayName: PodWin
    DisplayVersion: {{VERSION}}
    Publisher: Brian Swiger
    ProductCode: PodWin
ManifestType: installer
ManifestVersion: 1.28.0
'@
}
foreach ($entry in $manifests.GetEnumerator()) {
    $content = $entry.Value
    foreach ($token in $tokens.GetEnumerator()) {
        $content = $content.Replace($token.Key, $token.Value)
    }
    [IO.File]::WriteAllText(
        (Join-Path $OutputDirectory $entry.Key),
        $content,
        [Text.UTF8Encoding]::new($false))
}

& winget validate --manifest $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'winget validate failed.' }
Write-Output "Validated WinGet manifests for MightyB.PodWin $Version in $OutputDirectory."
