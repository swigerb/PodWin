<#
.SYNOPSIS
Validates final Store package WACK evidence and writes release evidence notes.

.DESCRIPTION
Checks the WACK summary, package hashes, and final Store package evidence.
Run this script with PowerShell 7 (pwsh).

.NOTES
PowerShell 7 or later is required. The script uses PowerShell 7 syntax and is
run by the WACK workflow with the `pwsh` shell.
#>
#Requires -Version 7.0

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][string]$UploadPath,
    [Parameter(Mandatory)][string]$StorePackageDirectory,
    [Parameter(Mandatory)][string]$RunUrl,
    [Parameter(Mandatory)][string]$InputNotesFile,
    [Parameter(Mandatory)][string]$OutputNotesFile
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not (Test-Path -LiteralPath $EvidenceDirectory -PathType Container)) {
    throw "WACK evidence directory was not found at '$EvidenceDirectory'."
}
if (-not (Test-Path -LiteralPath $UploadPath -PathType Leaf)) {
    throw "Release upload was not found at '$UploadPath'."
}
if (-not (Test-Path -LiteralPath $StorePackageDirectory -PathType Container)) {
    throw "Store package directory was not found at '$StorePackageDirectory'."
}
if (-not (Test-Path -LiteralPath $InputNotesFile -PathType Leaf)) {
    throw "Input release notes were not found at '$InputNotesFile'."
}
if ([string]::IsNullOrWhiteSpace($RunUrl)) {
    throw 'The WACK run URL is required.'
}

$summaryPath = Join-Path $EvidenceDirectory 'wack-summary.json'
if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) {
    throw 'Missing WACK summary for the release upload.'
}
$summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
if ($summary.result -cne 'PASS' -or @($summary.packages).Count -ne 2) {
    throw 'WACK did not pass both Store package architectures.'
}
if (@($summary.cleanupErrors).Count -ne 0) {
    throw 'WACK summary contains cleanup errors.'
}

$uploadHash = (Get-FileHash -LiteralPath $UploadPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ([string]$summary.upload.sha256 -cne $uploadHash) {
    throw 'WACK summary upload SHA-256 does not match the release upload.'
}

$storePackages = @(
    Get-ChildItem -LiteralPath $StorePackageDirectory -File |
        Where-Object Extension -In '.msix', '.appx'
)
if ($storePackages.Count -ne 2) {
    throw "Expected x64 and ARM64 Store packages in the release; found $($storePackages.Count)."
}

$validationRows = foreach ($architecture in 'x64', 'arm64') {
    $packageResult = @($summary.packages | Where-Object architecture -ceq $architecture)
    if ($packageResult.Count -ne 1 -or $packageResult[0].result -cne 'PASS') {
        throw "WACK did not pass exactly one $architecture package."
    }
    if ([string]$packageResult[0].overallResult -cne 'PASS') {
        throw "WACK package overallResult did not pass for $architecture."
    }
    if (@($packageResult[0].failedTestNames).Count -ne 0) {
        throw "WACK package has failed test names for $architecture."
    }
    $expectedReportName = "$architecture-wack.xml"
    $reportName = [IO.Path]::GetFileName([string]$packageResult[0].report)
    if ($reportName -cne $expectedReportName) {
        throw "WACK summary report does not name $expectedReportName."
    }
    $reportPath = Join-Path $EvidenceDirectory $reportName
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Missing WACK report in evidence directory: $expectedReportName."
    }
    $releaseMatches = @($storePackages | Where-Object Name -CLike "*_$architecture.msix")
    if ($releaseMatches.Count -ne 1) {
        throw "Expected exactly one release package named for $architecture; found $($releaseMatches.Count)."
    }
    $releaseHash = (Get-FileHash -LiteralPath $releaseMatches[0].FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if ([string]$packageResult[0].sha256 -cne $releaseHash) {
        throw "WACK summary package SHA-256 does not match the release package: $architecture."
    }
    [pscustomobject]@{
        Architecture = $architecture
        Result = $packageResult[0].result
        Sha256 = $releaseHash
        ChecksRan = @($packageResult[0].checksRan).Count
        Execution = [string]$packageResult[0].execution
    }
}

$outputParent = Split-Path -Parent $OutputNotesFile
if ($outputParent) {
    New-Item -ItemType Directory -Path $outputParent -Force | Out-Null
}
$body = @(Get-Content -LiteralPath $InputNotesFile)
$body += @(
    '',
    '## Store package validation',
    '',
    "PodWin.msixupload SHA-256: ``$uploadHash``",
    '',
    '| Architecture | WACK result | Package SHA-256 | Checks reported |',
    '| --- | --- | --- | --- |'
)
foreach ($row in $validationRows) {
    $body += "| $($row.Architecture) | $($row.Result) | ``$($row.Sha256)`` | $($row.ChecksRan) |"
}
$arm64 = $validationRows | Where-Object Architecture -eq 'arm64' | Select-Object -First 1
$body += @(
    '',
    "ARM64 WACK execution: $($arm64.Execution)",
    "WACK run: $RunUrl",
    '',
    'Passing WACK is not Microsoft Store certification assurance and does not replace physical x64 or ARM64 validation.'
)
$body | Set-Content -LiteralPath $OutputNotesFile -Encoding utf8NoBOM
