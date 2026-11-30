[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version = '1.1.0',
    [string]$NuGetSource = 'https://api.nuget.org/v3/index.json',
    [switch]$AllowUnsignedPreview
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $AllowUnsignedPreview) {
    throw 'Signing is not configured. Only local preview packages can currently be produced; pass -AllowUnsignedPreview explicitly.'
}
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "artifacts\publish\$Runtime"
$release = Join-Path $root "artifacts\releases\$Runtime"
if (Test-Path $publish) {
    throw "Publish directory already exists: $publish. Move or remove that generated directory explicitly before packaging to prevent stale payloads."
}
Push-Location $root
try {
    dotnet tool restore --add-source $NuGetSource
    if ($LASTEXITCODE -ne 0) { throw 'Velopack tool restore failed.' }
    dotnet restore src\PodWin.App\PodWin.App.csproj -r $Runtime --source $NuGetSource
    if ($LASTEXITCODE -ne 0) { throw 'Native app restore failed.' }
    dotnet publish src\PodWin.App\PodWin.App.csproj -c Release -r $Runtime --self-contained true --no-restore "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Native app publishing failed.' }
    & (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path $publish 'PodWin.dll') -Mode Production
    $veloRuntime = $Runtime.Replace('win-', 'win11-')
    dotnet tool run vpk -- pack --packId PodWin --packVersion $Version --packDir $publish --mainExe PodWin.exe --packTitle PodWin --icon (Join-Path $publish 'Assets\PodWin.ico') --runtime $veloRuntime --channel $Runtime --delta None --outputDir $release
    if ($LASTEXITCODE -ne 0) { throw 'Velopack packaging failed.' }
    Write-Output "Unsigned local preview packages: $release. Not approved for public distribution."
}
finally {
    Pop-Location
}
