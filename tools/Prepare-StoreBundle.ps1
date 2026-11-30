[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$downloads = Join-Path $Root 'downloads'
$inputPath = Join-Path $Root 'input'
$outputPath = Join-Path $Root 'output'
foreach ($path in $inputPath, $outputPath) {
    if (@(Get-ChildItem -LiteralPath $path -Force).Count -ne 0) {
        throw 'Bundle staging must be empty before preparation.'
    }
}
$artifacts = @(Get-ChildItem -LiteralPath $downloads -Force)
if ($artifacts.Count -ne 2 -or
    @($artifacts | Where-Object { -not $_.PSIsContainer -or $_.Name -cnotin @('x64', 'arm64') }).Count -ne 0) {
    throw 'Expected only the gated x64 and ARM64 artifact directories.'
}
$packages = foreach ($architecture in 'x64', 'arm64') {
    $files = @(Get-ChildItem -LiteralPath (Join-Path $downloads $architecture) -Force)
    if ($files.Count -ne 1 -or $files[0].PSIsContainer -or $files[0].Extension -notin @('.msix', '.appx')) {
        throw "Expected exactly one package in the $architecture artifact."
    }
    & (Join-Path $PSScriptRoot 'Test-StorePayload.ps1') -Package $files[0].FullName -Architecture $architecture |
        Write-Host
    [pscustomobject]@{ Architecture = $architecture; File = $files[0] }
}
# Keep both files even if architecture artifacts use the same basename.
foreach ($package in $packages) {
    Copy-Item -LiteralPath $package.File.FullName -Destination (
        Join-Path $inputPath "$($package.Architecture).msix")
}
