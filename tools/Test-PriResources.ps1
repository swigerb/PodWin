[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName = 'Pri')][string]$Pri,
    [Parameter(Mandatory, ParameterSetName = 'Package')][string]$Package,
    [string]$Resw = (Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw'),
    [string]$StringsRoot = (Join-Path $PSScriptRoot '..\src\PodWin.App\Strings'),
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

$scratch = Join-Path ([IO.Path]::GetTempPath()) "PodWin-PriCheck-$([guid]::NewGuid())"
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

    $resourceRoot = $StringsRoot
    $resourceSets = [ordered]@{}
    $defaultReswPath = (Resolve-Path -LiteralPath $Resw).Path
    $defaultResw = [xml](Get-Content -LiteralPath $defaultReswPath -Raw)
    $resourceSets['EN-US'] = $defaultResw
    foreach ($resource in Get-ChildItem -LiteralPath $resourceRoot -Directory) {
        if ($resource.Name -ieq 'en-US' -or $resource.Name -ieq 'qps-ploc') { continue }
        $resourcePath = Join-Path $resource.FullName 'Resources.resw'
        if (-not (Test-Path -LiteralPath $resourcePath)) {
            throw "Locale folder '$($resource.FullName)' does not contain Resources.resw."
        }
        $resourceSets[$resource.Name.ToUpperInvariant()] =
            [xml](Get-Content -LiteralPath $resourcePath -Raw -Encoding UTF8)
    }

    if ($Package) {
        $packageZip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
        try {
            $manifestEntry = $packageZip.GetEntry('AppxManifest.xml')
            if (-not $manifestEntry) { throw "Missing AppxManifest.xml in package: $Package" }
            $manifestStream = $manifestEntry.Open()
            try {
                $manifest = [xml]::new()
                $manifest.Load($manifestStream)
            }
            finally { $manifestStream.Dispose() }
            $declared = @($manifest.SelectNodes(
                '/*[local-name()="Package"]/*[local-name()="Resources"]/*[local-name()="Resource"]') |
                ForEach-Object { $_.GetAttribute('Language').ToUpperInvariant() } |
                Sort-Object)
            $checkedIn = @($resourceSets.Keys | Sort-Object)
            if (Compare-Object $declared $checkedIn) {
                throw "Package manifest languages '$($declared -join ', ')' differ from checked-in languages " +
                    "'$($checkedIn -join ', ')'."
            }
        }
        finally { $packageZip.Dispose() }
    }

    $data = @($defaultResw.SelectNodes('root/data'))
    foreach ($language in $resourceSets.Keys) {
        $localizedData = @{}
        foreach ($localizedItem in $resourceSets[$language].SelectNodes('root/data')) {
            $localizedData[$localizedItem.GetAttribute('name')] = $localizedItem
        }
        foreach ($item in $data) {
            $key = $item.GetAttribute('name')
            if (-not $localizedData.ContainsKey($key)) {
                throw "Localized resource '$key' is missing for $language."
            }
            $path = $key -replace '\.', '/'
            if (-not $map.ContainsKey($path)) { throw "PRI is missing resource: $key" }
            $candidates = @($map[$path].SelectNodes(
                "Candidate[QualifierSet/Qualifier[@name='Language' and translate(@value, 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz')='$($language.ToLowerInvariant())']]"))
            $expected = $localizedData[$key].SelectSingleNode('value').InnerText
            if ($candidates.Count -ne 1 -or $candidates[0].SelectSingleNode('Value').InnerText -cne $expected) {
                $suffix = if ($language -eq 'EN-US') { '' } else { " ($language)" }
                throw "PRI value differs for resource: $key$suffix"
            }
        }
        if ($localizedData.Count -ne $data.Count) {
            $extra = @($localizedData.Keys | Where-Object { -not $defaultResw.SelectSingleNode("root/data[@name='$_']") })
            $missing = @($data | ForEach-Object { $_.GetAttribute('name') } |
                Where-Object { -not $localizedData.ContainsKey($_) })
            throw "Localized resource inventory differs for $language; missing keys: $($missing -join ', '); unexpected keys: $($extra -join ', ')."
        }
    }
    if ($map.Count -ne $data.Count) {
        throw "PRI has $($map.Count) app resources; Resources.resw has $($data.Count)."
    }
    foreach ($entry in $map.GetEnumerator()) {
        $known = @($resourceSets.Keys | ForEach-Object {
            "translate(@value, 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz')!='$($_.ToLowerInvariant())'"
        })
        $other = @($entry.Value.SelectNodes(
            "Candidate/QualifierSet/Qualifier[@name='Language' and $($known -join ' and ')]"))
        if ($other.Count -gt 0) {
            $language = $other[0].GetAttribute('value').ToUpperInvariant()
            throw "PRI has candidate for unchecked-in language $language for resource: $($entry.Key -replace '/', '.')"
        }
    }
    Write-Output "PRI resources passed: $($data.Count) strings in $($resourceSets.Keys -join ', ') ($source)"
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
