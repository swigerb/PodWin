[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Pri,
    [string]$LocalizedPri
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$checker=Join-Path $PSScriptRoot 'Test-PriResources.ps1'
$strings=(Resolve-Path (Join-Path $PSScriptRoot '..\src\PodWin.App\Strings')).Path
$resw=Join-Path $strings 'en-US\Resources.resw'
$scratch=Join-Path ([IO.Path]::GetTempPath()) "PodWin-PriGate-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory|Out-Null
$makePri=$null
foreach($c in Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin') -Directory -Filter '10.*' -ErrorAction SilentlyContinue|Sort-Object {[version]$_.Name}-Descending){
$f=Join-Path $c.FullName 'x64\makepri.exe';if(Test-Path $f){$makePri=$f;break}
}
if(-not $makePri){throw 'makepri.exe was not found'}

function Invoke-Checker([string[]]$Args){
    $map = @{}
    for ($i = 0; $i -lt $Args.Count; $i += 2) { $map[$Args[$i].TrimStart('-')] = $Args[$i+1] }
    try {
        if ($map.ContainsKey('Package')) { & $script:checker -Package $map['Package'] -Resw $map['Resw'] -MakePri $map['MakePri'] }
        elseif ($map.ContainsKey('StringsRoot')) { & $script:checker -Pri $map['Pri'] -Resw $map['Resw'] -StringsRoot $map['StringsRoot'] -MakePri $map['MakePri'] }
        else { & $script:checker -Pri $map['Pri'] -Resw $map['Resw'] -MakePri $map['MakePri'] }
        return ''
    } catch { return $_.Exception.Message }
}
function Assert-Rejected($Name,$Args,$Pattern){
$f=Invoke-Checker $Args;if($f-notmatch$Pattern){throw "Gate failed mutation $Name`: $f"};Write-Output "Rejected mutation: $Name"
}
function Make-Pri($Name,$En,$Es){
$r=Join-Path $script:scratch $Name
New-Item (Join-Path $r 'Strings\en-US') -ItemType Directory -Force|Out-Null
New-Item (Join-Path $r 'Strings\es-ES') -ItemType Directory -Force|Out-Null
$En.Save((Join-Path $r 'Strings\en-US\Resources.resw'));$Es.Save((Join-Path $r 'Strings\es-ES\Resources.resw'))
$c=Join-Path $r 'pri.xml';$null=& $script:makePri createconfig /cf $c /dq 'en-US_es-ES' /pv '10.0.0' /o
$p=Join-Path $r "$Name.pri";$null=& $script:makePri new /pr $r /cf $c /in 'PodWin' /of $p /o
if($LASTEXITCODE-ne0-or-not(Test-Path $p)){throw "makepri failed"}
return $p
}
try{
[xml]$en=Get-Content $resw -Raw -Encoding UTF8;$first=$en.SelectNodes('root/data')[0].GetAttribute('name')
$tryBase=$null
try { & $script:checker -Pri $Pri -MakePri $makePri } catch { $tryBase=$_.Exception.Message }
if($tryBase){throw "Baseline failed: $tryBase"}

# B1: a temporary es-ES copy passes, then the folder is removed and passes.
$es=Join-Path $strings 'es-ES'
if(Test-Path $es){throw "B1 proof requires es-ES to be absent"}
New-Item $es -ItemType Directory -Force|Out-Null;$en.Save((Join-Path $es 'Resources.resw'))
$b1With=$null
try{& $script:checker -Pri artifacts\gate-probe\probe.pri -Resw $resw -MakePri $makePri}catch{$b1With=$_.Exception.Message}
if($b1With){throw "B1 gate with es-ES failed: $b1With"}
Remove-Item $es -Recurse -Force
$b1Strings=Join-Path $scratch 'B1Strings';New-Item (Join-Path $b1Strings 'en-US') -ItemType Directory -Force|Out-Null;$en.Save((Join-Path $b1Strings 'en-US\Resources.resw'))
$b1Without=$null
try{& $script:checker -Pri $Pri -Resw $resw -StringsRoot $b1Strings -MakePri $makePri}catch{$b1Without=$_.Exception.Message}
if($b1Without){throw "B1 gate without es-ES failed: $b1Without"}

$tempStrings=Join-Path $scratch 'Strings';New-Item (Join-Path $tempStrings 'en-US') -ItemType Directory -Force|Out-Null;$en.Save((Join-Path $tempStrings 'en-US\Resources.resw'))
$removed=[xml]$en.Clone();$last=@($removed.SelectNodes('root/data'))|Select-Object -Last 1;$null=$removed.DocumentElement.RemoveChild($last);$rp=Join-Path $scratch 'Removed.resw';$removed.Save($rp)
$removedFailure=$null
try { & $script:checker -Pri $Pri -Resw $rp -StringsRoot $tempStrings -MakePri $makePri } catch { $removedFailure=$_.Exception.Message }
if(-not $removedFailure-or$removedFailure-notmatch'PRI has \d+ app resources; Resources\.resw has \d+\.$'){throw "Gate failed mutation RemovedKey: $removedFailure"}
Write-Output 'Rejected mutation: RemovedKey'

$missing=[xml]$en.Clone();$node=$missing.SelectNodes('root/data')[0];$null=$missing.DocumentElement.RemoveChild($node)
$es=Join-Path $strings 'es-ES';New-Item $es -ItemType Directory -Force|Out-Null;$missing.Save((Join-Path $es 'Resources.resw'))
$missingStrings=Join-Path $scratch 'MissingStrings'
New-Item (Join-Path $missingStrings 'en-US') -ItemType Directory -Force|Out-Null
New-Item (Join-Path $missingStrings 'es-ES') -ItemType Directory -Force|Out-Null
$en.Save((Join-Path $missingStrings 'en-US\Resources.resw'))
$missing.Save((Join-Path $missingStrings 'es-ES\Resources.resw'))
$missingPri=Make-Pri MissingKey $en $missing
$missingFailure=$null;try{& $script:checker -Pri $missingPri -Resw $resw -StringsRoot $missingStrings -MakePri $makePri}catch{$missingFailure=$_.Exception.Message}
if(-not $missingFailure-or$missingFailure-notmatch"Localized resource '$([regex]::Escape($first))' is missing for ES-ES"){throw "Gate failed mutation MissingKey: $missingFailure"};Write-Output 'Rejected mutation: MissingKey'
Remove-Item $es -Recurse -Force

$extra=[xml]$en.Clone();$d=$extra.CreateElement('data');$null=$d.SetAttribute('name','PodWinGateMissingKey');$v=$extra.CreateElement('value');$v.InnerText='Gate';$null=$d.AppendChild($v);$null=$extra.DocumentElement.AppendChild($d);$extraPri=Make-Pri ExtraKey $en $extra
New-Item $es -ItemType Directory -Force|Out-Null;$extra.Save((Join-Path $es 'Resources.resw'))
$extraFailure=$null;try{& $script:checker -Pri $extraPri -Resw $resw -MakePri $makePri}catch{$extraFailure=$_.Exception.Message}
if(-not $extraFailure-or$extraFailure-notmatch'Localized resource inventory differs for ES-ES;'){throw "Gate failed mutation ExtraKey: $extraFailure"};Write-Output 'Rejected mutation: ExtraKey'
Remove-Item $es -Recurse -Force

$changed=[xml]$en.Clone();$v=$changed.SelectNodes('root/data')[0].SelectSingleNode('value');$v.InnerText="$($v.InnerText) (changed)";$changedPri=Make-Pri ChangedValue $en $changed
New-Item $es -ItemType Directory -Force|Out-Null;$changed.Save((Join-Path $es 'Resources.resw'))
$changedFailure=$null;try{& $script:checker -Pri artifacts\gate-probe\probe.pri -Resw $resw -MakePri $makePri}catch{$changedFailure=$_.Exception.Message}
if(-not $changedFailure-or$changedFailure-notmatch"PRI value differs for resource: $([regex]::Escape($first)) \(ES-ES\)"){throw "Gate failed mutation ChangedValue: $changedFailure"};Write-Output 'Rejected mutation: ChangedValue'
Remove-Item $es -Recurse -Force

$stale=[xml]$en.Clone();foreach($item in $stale.SelectNodes('root/data')){$item.SelectSingleNode('value').InnerText="ES $($item.SelectSingleNode('value').InnerText)"}
$stalePri=Make-Pri StaleLanguage $en $stale
$staleFailure=$null;try{& $script:checker -Pri $stalePri -Resw $resw -StringsRoot $tempStrings -MakePri $makePri}catch{$staleFailure=$_.Exception.Message}
if(-not $staleFailure-or$staleFailure-notmatch'PRI has candidate for unchecked-in language ES-ES for resource:'){throw "Gate failed mutation StaleLanguage: $staleFailure"};Write-Output 'Rejected mutation: StaleLanguage'

$manifestRoot=Join-Path $scratch 'ManifestMismatch'
New-Item $manifestRoot -ItemType Directory|Out-Null
$manifest1=Join-Path $manifestRoot 'FolderWithoutManifest.msix'
[xml]$m1='<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Resources><Resource Language="en-US" /></Resources></Package>'
$m1.Save((Join-Path $manifestRoot 'AppxManifest.xml'))
Copy-Item artifacts\gate-probe\probe.pri (Join-Path $manifestRoot 'resources.pri')
Compress-Archive -LiteralPath @((Join-Path $manifestRoot 'AppxManifest.xml'),(Join-Path $manifestRoot 'resources.pri')) -DestinationPath $manifest1
New-Item (Join-Path $strings 'es-ES') -ItemType Directory -Force|Out-Null;$en.Save((Join-Path $strings 'es-ES\Resources.resw'))
$manifest1Failure=$null;try{& $script:checker -Package $manifest1 -Resw $resw -MakePri $makePri}catch{$manifest1Failure=$_.Exception.Message}
if(-not $manifest1Failure-or$manifest1Failure-notmatch'Package manifest languages .* differ from checked-in languages .*'){throw "Gate failed mutation ManifestFolderWithoutEntry: $manifest1Failure"};Write-Output 'Rejected mutation: ManifestFolderWithoutEntry'
Remove-Item (Join-Path $strings 'es-ES') -Recurse -Force

$manifest2=Join-Path $manifestRoot 'ManifestWithoutFolder.msix'
[xml]$m2='<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Resources><Resource Language="en-US" /><Resource Language="es-ES" /></Resources></Package>'
$m2.Save((Join-Path $manifestRoot 'AppxManifest.xml'))
Copy-Item artifacts\gate-probe\probe.pri (Join-Path $manifestRoot 'resources.pri')
Compress-Archive -LiteralPath @((Join-Path $manifestRoot 'AppxManifest.xml'),(Join-Path $manifestRoot 'resources.pri')) -DestinationPath $manifest2
$manifest2Failure=$null;try{& $script:checker -Package $manifest2 -Resw $resw -StringsRoot $tempStrings -MakePri $makePri}catch{$manifest2Failure=$_.Exception.Message}
if(-not $manifest2Failure-or$manifest2Failure-notmatch'Package manifest languages .* differ from checked-in languages .*'){throw "Gate failed mutation ManifestEntryWithoutFolder: $manifest2Failure"};Write-Output 'Rejected mutation: ManifestEntryWithoutFolder'

$global:LASTEXITCODE=0
}finally{if(Test-Path (Join-Path $strings 'es-ES')){Remove-Item (Join-Path $strings 'es-ES') -Recurse -Force};Remove-Item $scratch -Recurse -Force}
