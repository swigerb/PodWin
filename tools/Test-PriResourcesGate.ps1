[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Pri,
    [string]$LocalizedPri
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$checker = Join-Path $PSScriptRoot 'Test-PriResources.ps1'
$project = Join-Path $PSScriptRoot '..\src\PodWin.App\PodWin.App.csproj'
$strings = Resolve-Path (Join-Path $PSScriptRoot '..\src\PodWin.App\Strings')
$resw = Join-Path $strings 'en-US\Resources.resw'
$scratch = Join-Path $PSScriptRoot "..\artifacts\pri-gate-$(([guid]::NewGuid()).ToString('N'))"
New-Item $scratch -ItemType Directory | Out-Null

$makePri = $null
$programFilesX86 = ${env:ProgramFiles(x86)}
if ($programFilesX86) {
    $kits = Join-Path $programFilesX86 'Windows Kits\10\bin'
    foreach ($candidate in Get-ChildItem -LiteralPath $kits -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending) {
        $found = Join-Path $candidate.FullName 'x64\makepri.exe'
        if (Test-Path -LiteralPath $found) { $makePri = $found; break }
    }
}
if (-not $makePri) { throw 'makepri.exe was not found; install the Windows SDK.' }

function Invoke-Failure([scriptblock]$Probe) {
    try { & $Probe } catch { return $_.Exception.Message }
    return $null
}

function Assert-Rejected([string]$Name, [scriptblock]$Probe, [string]$Pattern) {
    $failure = Invoke-Failure $Probe
    if (-not $failure -or $failure -notmatch $Pattern) {
        throw "Gate failed mutation $Name`: $failure"
    }
    Write-Output "Rejected mutation: $Name"
}

function New-SyntheticProject([string]$Name, [string]$ApprovedLocales, [xml]$EnResw, [xml]$EsResw) {
    $root = Join-Path $script:scratch $Name
    New-Item (Join-Path $root 'Strings\en-US') -ItemType Directory -Force | Out-Null
    New-Item (Join-Path $root 'Strings\es-ES') -ItemType Directory -Force | Out-Null
    $EnResw.Save((Join-Path $root 'Strings\en-US\Resources.resw'))
    $EsResw.Save((Join-Path $root 'Strings\es-ES\Resources.resw'))
    [xml]$project = '<Project><PropertyGroup><PodWinApprovedLocales>' +
        [Net.WebUtility]::HtmlEncode($ApprovedLocales) +
        '</PodWinApprovedLocales></PropertyGroup></Project>'
    $project.Save((Join-Path $root 'PodWin.App.csproj'))
    $projectPath = Join-Path $root 'PodWin.App.csproj'
    $config = Join-Path $root 'priconfig.xml'
    $null = & $script:makePri createconfig /cf $config /dq 'en-US_es-ES' /pv '10.0.0' /o
    if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed with exit code $LASTEXITCODE" }
    $pri = Join-Path $root "$Name.pri"
    $null = & $script:makePri new /pr $root /cf $config /in 'PodWin' /of $pri /o
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $pri)) {
        throw "makepri PRI creation failed with exit code $LASTEXITCODE"
    }
    return @{ Pri = $pri; Project = $projectPath }
}

function New-SyntheticPackage([string]$Name, [string]$PriPath, [string[]]$ManifestLocales) {
    $root = Join-Path $script:scratch $Name
    New-Item $root -ItemType Directory | Out-Null
    $manifest = '<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Resources>'
    foreach ($locale in $ManifestLocales) {
        $manifest += "<Resource Language=`"$($locale.ToLowerInvariant())`" />"
    }
    $manifest += '</Resources></Package>'
    [xml]$manifestXml = $manifest
    $manifestXml.Save((Join-Path $root 'AppxManifest.xml'))
    Copy-Item -LiteralPath $PriPath -Destination (Join-Path $root 'resources.pri')
    $package = Join-Path $root "$Name.msix"
    Compress-Archive -LiteralPath @((Join-Path $root 'AppxManifest.xml'), (Join-Path $root 'resources.pri')) -DestinationPath $package
    return $package
}

try {
    & $checker -Pri $Pri -Project $project -Resw $resw -MakePri $makePri

    [xml]$enXml = Get-Content -LiteralPath $resw -Raw -Encoding UTF8
    $firstKey = $enXml.SelectNodes('root/data')[0].GetAttribute('name')
    [xml]$projectXml = Get-Content -LiteralPath $project -Raw
    $approvedLocales = @(
        ($projectXml.SelectNodes('/Project/PropertyGroup/PodWinApprovedLocales') |
            ForEach-Object InnerText) -join ';' -split ';' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
    $firstNonDefaultLocale = $approvedLocales |
        Where-Object { $_ -ine 'en-US' } |
        Select-Object -First 1

    $changedEn = [xml]$enXml.Clone()
    $changedEnValue = $changedEn.SelectNodes('root/data')[0].SelectSingleNode('value')
    $changedEnValue.InnerText = "$($changedEnValue.InnerText) (changed)"
    $changedEnPath = Join-Path $scratch 'ChangedEnResources.resw'
    $changedEn.Save($changedEnPath)
    Assert-Rejected 'ChangedValue' {
        & $checker -Pri $Pri -Project $project -Resw $changedEnPath -MakePri $makePri
    } "^PRI value differs for en-US resource: $([regex]::Escape($firstKey))$"

    $removedEn = [xml]$enXml.Clone()
    $removedEnItem = $removedEn.SelectNodes('root/data')[0]
    $null = $removedEn.DocumentElement.RemoveChild($removedEnItem)
    $removedEnPath = Join-Path $scratch 'RemovedEnResources.resw'
    $removedEn.Save($removedEnPath)
    $removedKeyPattern = if ($firstNonDefaultLocale) {
        '^' + [regex]::Escape(
            "Localized resource inventory differs for $firstNonDefaultLocale; missing keys: ; unexpected keys: $firstKey.") + '$'
    }
    else {
        '^PRI has \d+ app resources; en-US Resources\.resw has \d+\.$'
    }
    Assert-Rejected 'RemovedKey' {
        & $checker -Pri $Pri -Project $project -Resw $removedEnPath -MakePri $makePri
    } $removedKeyPattern

    $countOnly = New-SyntheticProject 'CountOnly' 'en-US' $removedEn $removedEn
    $fullEnOnly = New-SyntheticProject 'FullEnOnly' 'en-US' $enXml $enXml
    Assert-Rejected 'ExtraPriResource' {
        & $checker -Pri $fullEnOnly.Pri -Project $countOnly.Project -Resw $removedEnPath -MakePri $makePri
    } '^PRI has \d+ app resources; en-US Resources\.resw has \d+\.$'

    $approvedEs = New-SyntheticProject 'ApprovedEs' 'en-US;es-ES' $enXml $enXml
    $approvedEsOutput = & pwsh -NoProfile -File $checker -Pri $approvedEs.Pri -Project $approvedEs.Project -Resw $resw -MakePri $makePri 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Approved es-ES baseline failed: $($approvedEsOutput|Out-String)" }
    Write-Output 'Approved locale baseline: ES-ES passed'

    $missingEs = [xml]$enXml.Clone()
    $missingItem = $missingEs.SelectNodes('root/data')[0]
    $null = $missingEs.DocumentElement.RemoveChild($missingItem)
    $missing = New-SyntheticProject 'MissingKey' 'en-US;es-ES' $enXml $missingEs
    Assert-Rejected 'MissingKey' {
        & $checker -Pri $missing.Pri -Project $missing.Project -Resw $resw -MakePri $makePri
    } "Localized resource '$([regex]::Escape($firstKey))' is missing for approved locale ES-ES"

    $extraEs = [xml]$enXml.Clone()
    $extraData = $extraEs.CreateElement('data')
    $null = $extraData.SetAttribute('name', 'PodWinGateMissingKey')
    $extraValue = $extraEs.CreateElement('value')
    $extraValue.InnerText = 'Gate'
    $null = $extraData.AppendChild($extraValue)
    $null = $extraEs.DocumentElement.AppendChild($extraData)
    $extra = New-SyntheticProject 'ExtraKey' 'en-US;es-ES' $enXml $extraEs
    Assert-Rejected 'ExtraKey' {
        & $checker -Pri $extra.Pri -Project $extra.Project -Resw $resw -MakePri $makePri
    } 'Localized resource inventory differs for ES-ES; missing keys: ; unexpected keys: PodWinGateMissingKey'

    $changedEs = [xml]$enXml.Clone()
    $changedValue = $changedEs.SelectNodes('root/data')[0].SelectSingleNode('value')
    $changedValue.InnerText = "$($changedValue.InnerText) (changed)"
    $changed = New-SyntheticProject 'ChangedValue' 'en-US;es-ES' $enXml $changedEs
    Assert-Rejected 'LocalizedChangedValue' {
        & $checker -Pri $approvedEs.Pri -Project $changed.Project -Resw $resw -MakePri $makePri
    } "PRI value differs for ES-ES resource: $([regex]::Escape($firstKey))"

    $unapproved = New-SyntheticProject 'StaleLanguage' 'en-US' $enXml $enXml
    Assert-Rejected 'StaleLanguage' {
        & $checker -Pri $unapproved.Pri -Project $unapproved.Project -Resw $resw -MakePri $makePri
    } 'PRI has unapproved candidate for language ES-ES in resource:'

    $missingLocale = New-SyntheticProject 'MissingApprovedLocale' 'en-US;xx-XX' $enXml $enXml
    Remove-Item -LiteralPath (Join-Path (Split-Path -Parent $missingLocale.Project) 'Strings\es-ES') -Recurse -Force
    Assert-Rejected 'MissingApprovedLocale' {
        & $checker -Pri $missingLocale.Pri -Project $missingLocale.Project -Resw $resw -MakePri $makePri
    } '^Approved locale ''xx-XX'' does not contain Resources\.resw at ''.+[\\/]Strings[\\/]xx-XX[\\/]Resources\.resw''\.$'

    $folderOnly = New-SyntheticPackage 'FolderWithoutManifestEntry' $approvedEs.Pri @('en-US')
    Assert-Rejected 'ManifestFolderWithoutEntry' {
        & $checker -Package $folderOnly -Project $approvedEs.Project -Resw $resw -MakePri $makePri
    } "^Package manifest languages 'EN-US' differ from approved locales 'EN-US, ES-ES'\.$"

    $manifestOnlyLocales = @($approvedLocales) + 'xx-XX'
    $manifestOnly = New-SyntheticPackage 'ManifestEntryWithoutFolder' $Pri $manifestOnlyLocales
    $declaredManifestLocales = @($manifestOnlyLocales |
        ForEach-Object { $_.ToUpperInvariant() } | Sort-Object)
    $expectedApprovedLocales = @($approvedLocales |
        ForEach-Object { $_.ToUpperInvariant() } | Sort-Object)
    Assert-Rejected 'ManifestEntryWithoutFolder' {
        & $checker -Package $manifestOnly -Project $project -Resw $resw -MakePri $makePri
    } ('^' + [regex]::Escape(
        "Package manifest languages '$($declaredManifestLocales -join ', ')' differ from approved locales '$($expectedApprovedLocales -join ', ')'.") + '$')

    if ($LocalizedPri) {
        Assert-Rejected 'LocalizedPri' {
            & $checker -Pri $LocalizedPri -Project $project -Resw $resw -MakePri $makePri
        } '^PRI has unapproved candidate for language QPS-PLOC in resource:'
    }

    $corrupt = Join-Path $scratch 'CorruptPri.pri'
    [IO.File]::WriteAllBytes($corrupt, [Text.Encoding]::Unicode.GetBytes('not a resource index'))
    Assert-Rejected 'CorruptPri' {
        & $checker -Pri $corrupt -Project $project -Resw $resw -MakePri $makePri
    } 'makepri dump failed with exit code'

    $global:LASTEXITCODE = 0
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
