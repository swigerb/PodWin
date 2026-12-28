# Checks Test-StorePackageSize.ps1 and Test-DotNetSecurityUpdate.ps1 with made-up files. Nothing is downloaded.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
# Gives the message of the failure, or everything the check says when it passes.
function Get-Outcome([string] $Script, [hashtable] $Arguments) {
    try { "PASS: $(& (Join-Path $PSScriptRoot $Script) @Arguments 3>&1)" }
    catch { "FAIL: $($_.Exception.Message)" }
}
function Assert-Outcome([string] $Case, [string] $Actual, [string] $Expected) {
    Assert ($Actual -cmatch $Expected) "$Case must give '$Expected'; got '$Actual'."
}
$scratch = Join-Path ([IO.Path]::GetTempPath()) "podwin-limits-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory | Out-Null
try {
    $limits = Join-Path $scratch 'limits.json'
    [IO.File]::WriteAllText($limits, '{ "x64": 1000, "arm64": "1000" }')
    $package = Join-Path $scratch 'package.msix'
    function Test-Size([int] $Size, [string] $Architecture = 'x64') {
        [IO.File]::WriteAllBytes($package, [byte[]]::new($Size))
        Get-Outcome 'Test-StorePackageSize.ps1' @{ Package = $package; Architecture = $Architecture; LimitFile = $limits }
    }
    Assert-Outcome 'A package under the limit' (Test-Size 999) '^PASS: x64 Store package: 999 bytes, limit 1.000 bytes\.$'
    Assert-Outcome 'A package at the limit' (Test-Size 1000) '^PASS: '
    Assert-Outcome 'A package over the limit' (Test-Size 1001) '^FAIL: x64 Store package: 1.001 bytes, limit 1.000 bytes\. It is 1 bytes too large\.$'
    Assert-Outcome 'A limit that is no number' (Test-Size 1 'arm64') '^FAIL: No valid arm64 limit'
    Assert-Outcome 'A missing package' (Get-Outcome 'Test-StorePackageSize.ps1' @{
        Package = Join-Path $scratch 'missing.msix'; Architecture = 'x64'; LimitFile = $limits
    }) '^FAIL: Store package not found: .*missing\.msix$'
    $stored = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'store-package-limits.json') -Raw | ConvertFrom-Json
    foreach ($architecture in 'x64', 'arm64') { Assert ($stored.$architecture -is [long]) "The repository needs a limit for $architecture." }

    $answer = Join-Path $scratch 'releases.json'
    $current = @'
{ "channel-version": "11.0", "releases": [
  { "release-date": "2027-01-12", "release-version": "11.0.2", "security": false, "sdks": [ { "version": "11.0.102" } ] },
  { "release-date": "2026-12-08", "release-version": "11.0.1", "security": true, "sdks": [ { "version": "11.0.200" }, { "version": "11.0.101" } ] },
  { "release-date": "2026-11-10", "release-version": "11.0.0", "security": true, "sdks": [ { "version": "11.0.100" } ] },
  { "release-date": "2026-10-25", "release-version": "11.0.0-rc.3", "security": true, "sdks": [ { "version": "11.0.100-rc.3" } ] } ] }
'@
    function Test-Update([string] $Text, [string] $Sdk, [string] $Today) {
        [IO.File]::WriteAllText($answer, $Text)
        Get-Outcome 'Test-DotNetSecurityUpdate.ps1' @{ SdkVersion = $Sdk; ReleaseListPath = $answer; Today = [datetime]$Today }
    }
    Assert-Outcome 'The current .NET' (Test-Update $current '11.0.101' '2027-06-01') '^PASS: PodWin ships \.NET 11\.0\.1 \(SDK 11\.0\.101\), which has every security update'
    Assert-Outcome 'A security update that is 30 days old' (Test-Update $current '11.0.100' '2027-01-07') '^PASS: .*Newer security updates: 11\.0\.1 \(2026-12-08\)'
    Assert-Outcome 'A security update that is 31 days old' (Test-Update $current '11.0.100' '2027-01-08') '^FAIL: .*ships \.NET 11\.0\.0 .*more than 30 days old\. Missing: 11\.0\.1 \(2026-12-08\)'
    $newer = $current.Replace('"11.0.2", "security": false', '"11.0.2", "security": true')
    Assert-Outcome 'A new update after an old one' (Test-Update $newer '11.0.100' '2027-01-13') '^FAIL: .*Missing: 11\.0\.1 \(2026-12-08\), 11\.0\.2 \(2027-01-12\)'

    $unusable = [ordered]@{
        'A cut-off answer' = $current.Substring(0, 200)
        'An empty answer' = ''
        'An answer without releases' = '{ "channel-version": "11.0" }'
        'An empty list' = '{ "channel-version": "11.0", "releases": [] }'
        'The list of another .NET' = $current.Replace('"channel-version": "11.0"', '"channel-version": "10.0"')
        'A release without a security mark' = $current.Replace('"security": true, ', '')
        'A release without a date' = $current.Replace('"release-date": "2026-12-08", ', '')
        'A list without the pinned SDK' = $current.Replace('11.0.101', '11.0.103')
        'An error page' = '<html>Service unavailable</html>'
    }
    foreach ($case in $unusable.Keys) {
        Assert-Outcome $case (Test-Update $unusable[$case] '11.0.101' '2026-12-28') "^FAIL: The \.NET release list can't be used, so it is unknown"
    }
    Assert-Outcome 'No answer' (Get-Outcome 'Test-DotNetSecurityUpdate.ps1' @{
        SdkVersion = '11.0.101'; ReleaseListPath = Join-Path $scratch 'no-answer.json'
    }) "^FAIL: The \.NET release list can't be used, so it is unknown"
    Assert-Outcome 'A preview SDK' (Test-Update $current '11.0.100-rc.3' '2026-12-28') '^FAIL: The pinned \.NET SDK is not a stable version'
    Write-Output 'PASS: the size limit and the .NET check accept and refuse the right cases.'
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
