[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName = 'Pri')][string]$Pri,
    [Parameter(Mandatory, ParameterSetName = 'Package')][string]$Package,
    [string]$Project = (Join-Path $PSScriptRoot '..\src\PodWin.App\PodWin.App.csproj'),
    [string]$Resw,
    [string]$MakePri
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Resolve makepri: an explicit path, or the newest x64 copy under the Windows SDK.
if (-not $MakePri) {
    $programFilesX86 = ${env:ProgramFiles(x86)}
    if ($programFilesX86) {
        $kits = Join-Path $programFilesX86 'Windows Kits\10\bin'
        $candidates = @(Get-ChildItem -LiteralPath $kits -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
            Sort-Object { [version]$_.Name } -Descending)
        foreach ($candidate in $candidates) {
            $found = Join-Path $candidate.FullName 'x64\makepri.exe'
            if (Test-Path -LiteralPath $found) { $MakePri = $found; break }
        }
    }
}
if (-not $MakePri -or -not (Test-Path -LiteralPath $MakePri)) {
    throw 'makepri.exe was not found; install the Windows SDK or pass -MakePri.'
}

$scratch = Join-Path $PSScriptRoot "..\artifacts\pri-check-$(([guid]::NewGuid()).ToString('N'))"
New-Item $scratch -ItemType Directory | Out-Null
try {
    $source = $Pri
    $priPath = $Pri
    if ($Package) {
        $source = $Package
        $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
        try {
            $entry = $zip.GetEntry('resources.pri')
            if (-not $entry -or $entry.Length -eq 0) { throw "Missing or empty resources.pri in package: $Package" }
            $priPath = Join-Path $scratch 'resources.pri'
            $stream = $entry.Open()
            $buffer = [IO.MemoryStream]::new()
            try { $stream.CopyTo($buffer); [IO.File]::WriteAllBytes($priPath, $buffer.ToArray()) }
            finally { $stream.Dispose(); $buffer.Dispose() }
        }
        finally { $zip.Dispose() }
    }

    $dump = Join-Path $scratch 'dump.xml'
    $null = & $MakePri dump /if $priPath /of $dump /dt detailed /o 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dump)) {
        throw "makepri dump failed with exit code $LASTEXITCODE for: $priPath"
    }
    [xml]$index = Get-Content -LiteralPath $dump -Raw

    $map = [System.Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($node in $index.SelectNodes('//NamedResource')) {
        $uri = $node.GetAttribute('uri')
        if ($uri -match '^ms-resource://[^/]+/Resources/(.+)$') {
            $map[$Matches[1]] = $node
        }
    }

    [xml]$project = Get-Content -LiteralPath (Resolve-Path -LiteralPath $Project).Path -Raw
    $approvedLocales = @(
        ($project.SelectNodes('/Project/PropertyGroup/PodWinApprovedLocales') |
            ForEach-Object InnerText) -join ';' -split ';' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
    if ($approvedLocales.Count -eq 0) { throw 'PodWinApprovedLocales is empty.' }
    $approvedSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($locale in $approvedLocales) { $null = $approvedSet.Add($locale) }

    $resourceCount = 0
    foreach ($locale in $approvedLocales) {
        $reswPath = if ($Resw -and $locale -ieq 'en-US') {
            Resolve-Path -LiteralPath $Resw
        }
        else {
            Join-Path $PSScriptRoot "..\src\PodWin.App\Strings\$locale\Resources.resw"
        }
        [xml]$resw = Get-Content -LiteralPath $reswPath -Raw
        $data = @($resw.SelectNodes('root/data'))
        foreach ($item in $data) {
            $key = $item.GetAttribute('name')
            $path = $key -replace '\.', '/'
            if (-not $map.ContainsKey($path)) { throw "PRI is missing resource: $key" }
            $candidates = @($map[$path].SelectNodes('Candidate') | Where-Object {
                @($_.SelectNodes("QualifierSet/Qualifier[@name='Language']") |
                    Where-Object { $_.GetAttribute('value') -ieq $locale.ToUpperInvariant() }).Count -eq 1
            })
            $expected = $item.SelectSingleNode('value').InnerText
            if ($candidates.Count -ne 1 -or $candidates[0].SelectSingleNode('Value').InnerText -cne $expected) {
                throw "PRI value differs for $locale resource: $key"
            }
        }
        if ($map.Count -ne $data.Count) {
            throw "PRI has $($map.Count) app resources; $locale Resources.resw has $($data.Count)."
        }
        $resourceCount = $data.Count
    }

    foreach ($entry in $map.GetEnumerator()) {
        $other = @($entry.Value.SelectNodes("Candidate/QualifierSet/Qualifier[@name='Language']") |
            Where-Object { -not $approvedSet.Contains($_.GetAttribute('value')) })
        if ($other.Count -gt 0) { throw "PRI has unapproved candidate for resource: $($entry.Key -replace '/', '.')" }
    }
    Write-Output "PRI resources passed: $resourceCount approved strings in $($approvedLocales -join ', ') ($source)"
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
