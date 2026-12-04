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
    $source = if ($Pri) { $Pri } else { $Package }
    $priPath = $Pri
    if ($Package) {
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

    [xml]$projectXml = Get-Content -LiteralPath (Resolve-Path -LiteralPath $Project).Path -Raw
    $approvedLocales = @(
        ($projectXml.SelectNodes('/Project/PropertyGroup/PodWinApprovedLocales') |
            ForEach-Object InnerText) -join ';' -split ';' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
    if ($approvedLocales.Count -eq 0) { throw 'PodWinApprovedLocales is empty.' }

    $approvedSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($locale in $approvedLocales) { $null = $approvedSet.Add($locale) }
    $projectDirectory = Split-Path -Parent (Resolve-Path -LiteralPath $Project).Path
    $stringsDirectory = Join-Path $projectDirectory 'Strings'
    $defaultReswPath = if ($Resw) {
        (Resolve-Path -LiteralPath $Resw).Path
    }
    else {
        Join-Path $stringsDirectory 'en-US\Resources.resw'
    }
    [xml]$defaultResw = Get-Content -LiteralPath $defaultReswPath -Raw -Encoding UTF8
    $defaultData = @($defaultResw.SelectNodes('root/data'))

    $approvedData = [ordered]@{}
    foreach ($locale in $approvedLocales) {
        $localeResw = if ($locale -ieq 'en-US') {
            $defaultReswPath
        }
        else {
            Join-Path $stringsDirectory "$locale\Resources.resw"
        }
        if (-not (Test-Path -LiteralPath $localeResw)) {
            throw "Approved locale '$locale' does not contain Resources.resw at '$localeResw'."
        }
        [xml]$localizedResw = Get-Content -LiteralPath $localeResw -Raw -Encoding UTF8
        $localizedData = @($localizedResw.SelectNodes('root/data'))

        $localizedByName = @{}
        foreach ($localizedItem in $localizedData) {
            $localizedByName[$localizedItem.GetAttribute('name')] = $localizedItem
        }

        foreach ($item in $defaultData) {
            $key = $item.GetAttribute('name')
            if (-not $localizedByName.ContainsKey($key)) {
                throw "Localized resource '$key' is missing for approved locale $locale."
            }
            $path = $key -replace '\.', '/'
            if (-not $map.ContainsKey($path)) { throw "PRI is missing resource: $key" }
            $candidates = @($map[$path].SelectNodes('Candidate') | Where-Object {
                @($_.SelectNodes("QualifierSet/Qualifier[@name='Language']") |
                    Where-Object { $_.GetAttribute('value') -ieq $locale }).Count -eq 1
            })
            $expected = $localizedByName[$key].SelectSingleNode('value').InnerText
            if ($candidates.Count -ne 1 -or $candidates[0].SelectSingleNode('Value').InnerText -cne $expected) {
                throw "PRI value differs for $locale resource: $key"
            }
        }

        $extra = @($localizedByName.Keys | Where-Object {
            -not $defaultResw.SelectSingleNode("root/data[@name='$_']")
        })
        $missing = @($defaultData | ForEach-Object { $_.GetAttribute('name') } |
            Where-Object { -not $localizedByName.ContainsKey($_) })
        if ($extra.Count -gt 0 -or $missing.Count -gt 0) {
            throw "Localized resource inventory differs for $locale; missing keys: $($missing -join ', '); unexpected keys: $($extra -join ', ')."
        }
        $approvedData[$locale] = $localizedData
    }

    if ($map.Count -ne $defaultData.Count) {
        throw "PRI has $($map.Count) app resources; en-US Resources.resw has $($defaultData.Count)."
    }

    foreach ($entry in $map.GetEnumerator()) {
        $unapproved = @($entry.Value.SelectNodes("Candidate/QualifierSet/Qualifier[@name='Language']") |
            Where-Object { -not $approvedSet.Contains($_.GetAttribute('value')) })
        if ($unapproved.Count -gt 0) {
            $language = $unapproved[0].GetAttribute('value').ToUpperInvariant()
            throw "PRI has unapproved candidate for language $language in resource: $($entry.Key -replace '/', '.')"
        }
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
            $approved = @($approvedLocales | ForEach-Object { $_.ToUpperInvariant() } | Sort-Object)
            if (Compare-Object $declared $approved) {
                throw "Package manifest languages '$($declared -join ', ')' differ from approved locales '$($approved -join ', ')'."
            }
        }
        finally { $packageZip.Dispose() }
    }

    Write-Output "PRI resources passed: $($defaultData.Count) strings in $($approvedLocales -join ', ') ($source)"
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
