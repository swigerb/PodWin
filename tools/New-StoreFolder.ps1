#Requires -Version 7.4
<#
.SYNOPSIS
Builds the folder that the owner uploads to Partner Center, from the files of this checkout.
.DESCRIPTION
PodWin-<version>-store-listing is for Import listings > Import folder. Its CSV has only the
fields that PodWin sets. Partner Center keeps every field whose row is missing, so no export
is needed first. The import can't carry the two texts for certification, so they are files to
paste. STEPS.txt has the order. The release check adds the verified PodWin.msixupload.
Nothing is uploaded.
.PARAMETER Destination
The folder to build, for example PodWin-<version>.0-store beside the checkout. Running again
replaces what this script made there and leaves everything else alone.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [Parameter(Mandatory)][string]$Destination
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$source = Split-Path -Parent $PSScriptRoot
$locales = 'en-US', 'de-DE', 'es-ES', 'fr-FR', 'ja-JP'
$product = 'https://partner.microsoft.com/en-us/dashboard/products/9P48Q1CXZ8KH'
$folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$name = "PodWin-$Version-store-listing"
$listing = Join-Path $folder $name
$csvName = "PodWin-$Version-listing-import.csv"

function Read-Source([string]$File) {
    [IO.File]::ReadAllText((Join-Path $source $File), [Text.UTF8Encoding]::new($false, $true)).ReplaceLineEndings("`n")
}

# Partner Center cuts off what is too long and doesn't say so. Nothing is written before every text has passed.
function Assert-Length([string]$Text, [string]$What, [int]$Limit) {
    if ($Text.Length -lt 1 -or $Text.Length -gt $Limit) {
        throw "$What has $($Text.Length) characters. Partner Center takes 1 to $Limit."
    }
}

function Get-TextBlock([string]$File, [string]$Heading, [int]$Limit) {
    $pattern = '(?ms)^#{2,3} ' + [regex]::Escape($Heading) + '\n+```text\n(.*?)\n```$'
    $found = [regex]::Matches((Read-Source $File), $pattern)
    if ($found.Count -ne 1) { throw "Expected one text block under '$Heading' in $File, found $($found.Count)." }
    $text = $found[0].Groups[1].Value
    Assert-Length $text "'$Heading' in $File" $Limit
    $text
}

# The names, numbers and types of the fields are those of an export from Partner Center.
$rows = [ordered]@{}
function Set-Field([string]$Field, [int]$Id, [string]$Column, [string]$Value, [string]$Type = 'Text') {
    if (!$rows.Contains($Field)) {
        $rows[$Field] = [ordered]@{ Field = $Field; ID = $Id; 'Type (Type)' = $Type; default = '' }
    }
    $rows[$Field][$Column] = $Value
}

$pictures = [ordered]@{}
foreach ($locale in $locales) {
    $column = $locale.ToLowerInvariant()
    $file = "store-submission\$locale.md"
    Set-Field 'Description' 2 $column (Get-TextBlock $file 'Description' 10000)
    Set-Field 'ReleaseNotes' 3 $column (Get-TextBlock $file "What's new" 1500)
    Set-Field 'Title' 4 $column 'PodWin'
    Set-Field 'ShortDescription' 8 $column (Get-TextBlock $file 'Short description' 1000)

    # A caption file has the name of each picture and its caption, in the order of the listing.
    $file = "store-submission\screenshot-captions\$locale.txt"
    $lines = @((Read-Source $file).Split("`n").Trim() | Where-Object { $_ })
    if ($lines.Count -ne 12) { throw "Expected six picture names with a caption each in $file." }
    foreach ($slot in 1..6) {
        $picture = $lines[2 * $slot - 2]
        $path = Join-Path $source "store-submission\screenshots\$locale\$picture"
        if ($picture -cnotlike "0$slot-*.png" -or !(Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Picture $slot of $locale is missing or out of order: $picture"
        }
        $image = [Drawing.Image]::FromFile($path)
        try {
            if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                $image.Width -lt 1366 -or $image.Height -lt 768) {
                throw "Partner Center takes a PNG of at least 1366 x 768: $path"
            }
        }
        finally { $image.Dispose() }
        $pictures["screenshots\$locale-$picture"] = $path
        Set-Field "DesktopScreenshot$slot" (99 + $slot) $column "$name/screenshots/$locale-$picture" `
            'Relative path (or URL to file in Partner Center)'
    }
    foreach ($slot in 1..6) {
        $caption = $lines[2 * $slot - 1]
        Assert-Length $caption "Caption $slot in $file" 200
        Set-Field "DesktopScreenshotCaption$slot" (149 + $slot) $column $caption
    }

    $features = (Get-TextBlock "store-submission\$locale.md" 'Feature bullets' 4019).Split("`n")
    if ($features.Count -ne 20) { throw "Expected 20 feature bullets for $locale, found $($features.Count)." }
    foreach ($slot in 1..20) {
        Assert-Length $features[$slot - 1] "Feature bullet $slot of $locale" 200
        Set-Field "Feature$slot" (699 + $slot) $column $features[$slot - 1]
    }
}

$guide = 'docs\distribution\store-listing.md'
$pasted = @{
    'runFullTrust.txt' = Get-TextBlock $guide 'Restricted capability justification (runFullTrust)' 500
    'notes-for-certification.txt' = Get-TextBlock $guide 'Notes for certification' 4000
}
$steps = @"
PodWin $Version for the Microsoft Store

Start here:
$product/overview

1. Choose "Start update".

2. Packages
   Upload this file and remove the older version:
   $folder\PodWin.msixupload
   Check that the page shows $Version.0 for x64 and Arm64.

3. Store listings > Import listings > Import folder
   Select this folder:
   $listing
   It replaces the texts, the short description, the six pictures and
   their captions in all five languages. It changes nothing else.

4. Submission options
   Restricted capabilities: replace the text with runFullTrust.txt from
   this folder.
   Publishing hold options: if a check on a real PC is still open (Phase A),
   choose "Don't publish this submission until I select Publish now".

5. Additional Testing Information
   $product/suppinfo/additionaltestinginfo
   Replace the text with notes-for-certification.txt from this folder. Check
   that the end isn't cut off, then choose "Save description".

6. Submit for certification.

When the Store offers this version, check it on both PCs (Phase B).
"@

# Partner Center gets every file in the listing folder. One that isn't from here is neither sent along nor deleted.
if (Test-Path -LiteralPath $listing) {
    foreach ($file in Get-ChildItem -LiteralPath $listing -Recurse -File -Force) {
        if ([IO.Path]::GetRelativePath($listing, $file.FullName) -cnotin @($csvName) + $pictures.Keys) {
            throw "Move this file out of the listing folder, or Partner Center gets it too: $($file.FullName)"
        }
    }
}
[void][IO.Directory]::CreateDirectory((Join-Path $listing 'screenshots'))
foreach ($picture in $pictures.Keys) { [IO.File]::Copy($pictures[$picture], (Join-Path $listing $picture), $true) }
$csv = @($rows.Values | ForEach-Object { [pscustomobject]$_ } | ConvertTo-Csv -UseQuotes AsNeeded) -join "`r`n"
[IO.File]::WriteAllText((Join-Path $listing $csvName), "$csv`r`n", [Text.UTF8Encoding]::new($true))
foreach ($file in $pasted.Keys) { [IO.File]::WriteAllText((Join-Path $folder $file), $pasted[$file]) }
[IO.File]::WriteAllText((Join-Path $folder 'STEPS.txt'), $steps.ReplaceLineEndings("`r`n") + "`r`n")
$folder
