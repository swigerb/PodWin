# Fails when the .NET that PodWin ships lacks a security update that Microsoft released more than 30 days ago.
# PodWin carries its own copy of .NET, so Windows Update can't fix it. A list that can't be read also fails.
[CmdletBinding()]
param(
    [string]$SdkVersion = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\global.json') -Raw | ConvertFrom-Json).sdk.version,
    # Tests pass a saved answer and a day.
    [string]$ReleaseListPath,
    [datetime]$Today = [datetime]::UtcNow.Date,
    [int]$MaximumDays = 30
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($SdkVersion -notmatch '^(\d+\.\d+)\.\d+$') { throw "The pinned .NET SDK is not a stable version: $SdkVersion" }
$channel = $Matches[1]
$source = if ($ReleaseListPath) { $ReleaseListPath }
else { "https://builds.dotnet.microsoft.com/dotnet/release-metadata/$channel/releases.json" }
try {
    $answer = if ($ReleaseListPath) { Get-Content -LiteralPath $ReleaseListPath -Raw }
    else { (Invoke-WebRequest -Uri $source -TimeoutSec 60 -MaximumRetryCount 3 -RetryIntervalSec 10).Content }
    $list = $answer | ConvertFrom-Json
    if ($list.'channel-version' -cne $channel) { throw "It is not the list of .NET $channel." }
    # Previews come before every stable version, so they are never a missing update.
    $releases = @(foreach ($release in $list.releases) {
        if ($release.'release-version' -notmatch '^\d+\.\d+\.\d+$') { continue }
        if ($release.security -isnot [bool]) { throw "Release $($release.'release-version') doesn't say whether it fixes security problems." }
        [pscustomobject]@{
            Version = [version]$release.'release-version'
            Date = ([datetime]$release.'release-date').Date
            Security = $release.security
            Sdks = @($release.sdks.version)
        }
    })
    $pinned = @($releases | Where-Object { $_.Sdks -ccontains $SdkVersion })
    if ($pinned.Count -ne 1) { throw "It doesn't name the pinned SDK $SdkVersion exactly once." }
}
catch {
    throw "The .NET release list can't be used, so it is unknown whether .NET is up to date. $($_.Exception.Message) Source: $source"
}

$missing = @($releases | Where-Object { $_.Security -and $_.Version -gt $pinned[0].Version } | Sort-Object Version)
$named = @($missing | ForEach-Object { '{0} ({1:yyyy-MM-dd})' -f $_.Version, $_.Date }) -join ', '
$shipped = "PodWin ships .NET $($pinned[0].Version) (SDK $SdkVersion)"
if (@($missing | Where-Object { ($Today - $_.Date).TotalDays -gt $MaximumDays })) {
    throw "$shipped and lacks a security update that is more than $MaximumDays days old. Missing: $named. Update global.json."
}
if ($missing) { Write-Warning "$shipped. Newer security updates: $named. Update global.json soon." }
else { Write-Output "$shipped, which has every security update of .NET $channel." }
