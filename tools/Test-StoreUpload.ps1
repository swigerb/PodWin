[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Upload,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SourceRoot,
    [string]$ReleaseAssetsDirectory,
    [string]$ChecksumsFile
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-Verification {
    [CmdletBinding()]
    param([string]$Path, [Collections.Specialized.OrderedDictionary]$Result)

    $Result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding utf8
}

if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw 'Version must be Major.Minor.Build.Revision.'
}

$verificationPath = Join-Path $OutputDirectory 'upload-verification.json'
if (-not $SourceRoot) {
    $SourceRoot = Join-Path $PSScriptRoot '..'
}
$payloadValidator = Join-Path $SourceRoot 'tools\Test-StorePayload.ps1'
$sourceUserGuide = Join-Path $SourceRoot 'docs\user-guide.rst'
if (-not (Test-Path -LiteralPath $payloadValidator -PathType Leaf)) {
    throw "Store payload validator was not found at '$payloadValidator'."
}
if (-not (Test-Path -LiteralPath $sourceUserGuide -PathType Leaf)) {
    throw "Store source user guide was not found at '$sourceUserGuide'."
}
$result = [ordered]@{
    schemaVersion = 1
    version = $Version
    verdict = 'FAIL'
    upload = $null
    bundle = $null
    packages = @()
    checksum = $null
    errors = @()
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
if (@(Get-ChildItem -LiteralPath $OutputDirectory -Force | Where-Object Name -ne 'upload-verification.json').Count -ne 0) {
    throw 'OutputDirectory must be empty before Store upload verification.'
}

$temporaryBundle = $null
try {
    $uploadFile = Get-Item -LiteralPath $Upload
    if ($uploadFile.Extension -cne '.msixupload') {
        throw 'Upload must end in .msixupload.'
    }
    $result.upload = [ordered]@{
        path = $uploadFile.FullName
        size = $uploadFile.Length
        sha256 = Get-Sha256 $uploadFile.FullName
        entryCount = 0
    }

    $uploadArchive = [IO.Compression.ZipFile]::OpenRead($uploadFile.FullName)
    $bundleArchive = $null
    try {
        $uploadEntries = @($uploadArchive.Entries)
        $result.upload.entryCount = $uploadEntries.Count
        if ($uploadEntries.Count -ne 1 -or $uploadEntries[0].FullName -cne 'PodWin-unsigned.msixbundle') {
            throw 'PodWin.msixupload must contain exactly one entry named PodWin-unsigned.msixbundle.'
        }

        $temporaryBundle = Join-Path $env:TEMP "podwin-store-bundle-$([guid]::NewGuid().ToString('N')).msixbundle"
        $source = $uploadEntries[0].Open()
        $destination = [IO.File]::Open($temporaryBundle, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
        try { $source.CopyTo($destination) }
        finally {
            $destination.Dispose()
            $source.Dispose()
        }

        $bundleArchive = [IO.Compression.ZipFile]::OpenRead($temporaryBundle)
        if ($bundleArchive.GetEntry('AppxSignature.p7x')) {
            throw 'PodWin-unsigned.msixbundle must be unsigned.'
        }
        $manifestEntry = $bundleArchive.GetEntry('AppxMetadata/AppxBundleManifest.xml')
        if (-not $manifestEntry) {
            throw 'Bundle manifest is missing.'
        }
        $reader = [IO.StreamReader]::new($manifestEntry.Open())
        try { [xml]$manifest = $reader.ReadToEnd() }
        finally { $reader.Dispose() }

        $identity = $manifest.Bundle.Identity
        $publisher = 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166'
        if ($identity.Name -cne 'MightyB.PodWin' -or $identity.Publisher -cne $publisher) {
            throw 'Store bundle identity or publisher does not match the reserved Partner Center identity.'
        }
        if ($identity.Version -cne $Version) {
            throw "Store bundle version does not match the supplied version '$Version'."
        }

        $packages = @($manifest.Bundle.Packages.Package)
        $applications = @($packages | Where-Object Type -eq 'application')
        if ($packages.Count -ne 2 -or $applications.Count -ne 2) {
            throw "Store bundle must contain exactly two application packages and no other package types; found $($packages.Count) total packages and $($applications.Count) applications."
        }
        $architectures = @($applications | ForEach-Object Architecture | Sort-Object)
        if (($architectures -join ',') -cne 'arm64,x64') {
            throw "Store bundle must contain exactly x64 and arm64 applications; found '$($architectures -join ',')'."
        }

        $result.bundle = [ordered]@{
            entry = 'PodWin-unsigned.msixbundle'
            size = (Get-Item -LiteralPath $temporaryBundle).Length
            sha256 = Get-Sha256 $temporaryBundle
            signed = $false
            identity = [ordered]@{
                name = [string]$identity.Name
                publisher = [string]$identity.Publisher
                version = [string]$identity.Version
            }
            packageCount = $packages.Count
            applicationCount = $applications.Count
        }

        foreach ($package in $applications | Sort-Object Architecture) {
            $architecture = [string]$package.Architecture
            $packageEntry = $bundleArchive.GetEntry([string]$package.FileName)
            if (-not $packageEntry) {
                throw "Store bundle is missing the $architecture package entry '$($package.FileName)'."
            }
            $extracted = Join-Path $OutputDirectory "$architecture.msix"
            $packageSource = $packageEntry.Open()
            $packageDestination = [IO.File]::Open(
                $extracted,
                [IO.FileMode]::CreateNew,
                [IO.FileAccess]::Write)
            try { $packageSource.CopyTo($packageDestination) }
            finally {
                $packageDestination.Dispose()
                $packageSource.Dispose()
            }

            $packageResult = [ordered]@{
                architecture = $architecture
                bundleEntry = [string]$package.FileName
                path = $extracted
                size = (Get-Item -LiteralPath $extracted).Length
                sha256 = Get-Sha256 $extracted
                payloadValidation = 'PASS'
                releaseAsset = $null
            }
            & $payloadValidator -Package $extracted -Architecture $architecture

            if ($ReleaseAssetsDirectory) {
                $assetMatches = @(
                    Get-ChildItem -LiteralPath $ReleaseAssetsDirectory -File -Filter "*_$architecture.msix"
                )
                if ($assetMatches.Count -ne 1) {
                    throw "Expected exactly one release .msix asset for $architecture; found $($assetMatches.Count)."
                }
                $actualReleaseHash = Get-Sha256 $assetMatches[0].FullName
                $packageResult.releaseAsset = [ordered]@{
                    path = $assetMatches[0].FullName
                    size = $assetMatches[0].Length
                    sha256 = $actualReleaseHash
                }
                if ($actualReleaseHash -cne $packageResult.sha256) {
                    throw "Release asset SHA-256 mismatch for $architecture."
                }
            }
            $result.packages += $packageResult
        }
    }
    finally {
        if ($bundleArchive) { $bundleArchive.Dispose() }
        $uploadArchive.Dispose()
    }

    if ($ChecksumsFile) {
        $checksumLines = @(
            Get-Content -LiteralPath $ChecksumsFile |
                Where-Object { $_ -cmatch '^[0-9a-fA-F]{64}  PodWin\.msixupload$' }
        )
        if ($checksumLines.Count -ne 1) {
            throw 'Checksums file must contain exactly one PodWin.msixupload SHA-256 line.'
        }
        $expectedChecksum = $checksumLines[0].Substring(0, 64).ToLowerInvariant()
        $result.checksum = [ordered]@{
            path = (Resolve-Path -LiteralPath $ChecksumsFile).Path
            expected = $expectedChecksum
            actual = $result.upload.sha256
        }
        if ($expectedChecksum -cne $result.upload.sha256) {
            throw 'PodWin.msixupload checksum mismatch.'
        }
    }

    $result.verdict = 'PASS'
    Write-Verification -Path $verificationPath -Result $result
    Write-Output "Store upload verification passed: $Version ($($result.upload.sha256))."
}
catch {
    $result.errors += $_.Exception.Message
    Write-Verification -Path $verificationPath -Result $result
    throw
}
finally {
    if ($temporaryBundle -and (Test-Path -LiteralPath $temporaryBundle)) {
        Remove-Item -LiteralPath $temporaryBundle -Force
    }
}
