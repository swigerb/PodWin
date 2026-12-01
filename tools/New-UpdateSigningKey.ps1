[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repositoryDirectory = Split-Path $PSScriptRoot -Parent
Push-Location $repositoryDirectory
try {
    $repositoryRoot = git rev-parse --show-toplevel
}
finally {
    Pop-Location
}
if ($LASTEXITCODE -ne 0 -or -not $repositoryRoot) { throw 'Could not locate the PodWin git repository.' }
$repositoryPath = [IO.Path]::GetFullPath($repositoryRoot).TrimEnd('\', '/')
$outputPath = [IO.Path]::GetFullPath($OutFile)
if ($outputPath.Equals($repositoryPath, [StringComparison]::OrdinalIgnoreCase) -or
    $outputPath.StartsWith($repositoryPath + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The signing key output must be outside the git repository.'
}

$key = [Security.Cryptography.ECDsa]::Create(
    [Security.Cryptography.ECCurve]::NamedCurves.nistP256)
try {
    $publicBytes = $key.ExportSubjectPublicKeyInfo()
    $privateBytes = $key.ExportPkcs8PrivateKey()
    try {
        $parent = Split-Path -Parent $outputPath
        if ($parent) { [IO.Directory]::CreateDirectory($parent) | Out-Null }
        [IO.File]::WriteAllText(
            $outputPath,
            [Convert]::ToBase64String($privateBytes),
            [Text.UTF8Encoding]::new($false))
    }
    finally {
        [Array]::Clear($privateBytes, 0, $privateBytes.Length)
    }
    $keyId = [Convert]::ToHexString(
        [Security.Cryptography.SHA256]::HashData($publicBytes)).ToLowerInvariant()
    Write-Output "SPKI base64: $([Convert]::ToBase64String($publicBytes))"
    Write-Output "Key ID: $keyId"
    Write-Output "Signing key saved outside the repository: $outputPath"
}
finally {
    $key.Dispose()
}
