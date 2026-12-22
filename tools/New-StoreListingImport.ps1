[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ExportPath,

    [Parameter(Mandatory)]
    [string]$SubmissionDirectory,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [string[]]$RequiredLocales
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-StrictUtf8Text {
    param(
        [Parameter(Mandatory)]
        [byte[]]$Bytes,

        [int]$Offset = 0
    )

    $encoding = [Text.UTF8Encoding]::new($false, $true)
    return $encoding.GetString($Bytes, $Offset, $Bytes.Length - $Offset)
}

function Read-StoreCsv {
    param([Parameter(Mandatory)][string]$Text)

    $records = [Collections.Generic.List[object]]::new()
    $position = 0

    while ($true) {
        $fields = [Collections.Generic.List[object]]::new()

        do {
            $start = $position
            $value = [Text.StringBuilder]::new()
            $quoted = $false

            if ($position -lt $Text.Length -and $Text[$position] -eq '"') {
                $quoted = $true
                $position++
                $closed = $false
                while ($position -lt $Text.Length) {
                    $character = $Text[$position]
                    if ($character -eq '"') {
                        if ($position + 1 -lt $Text.Length -and $Text[$position + 1] -eq '"') {
                            [void]$value.Append('"')
                            $position += 2
                            continue
                        }

                        $position++
                        $closed = $true
                        break
                    }

                    if ($character -eq "`r") {
                        throw "The Store listing CSV contains a carriage return inside a CSV value at character $position."
                    }

                    [void]$value.Append($character)
                    $position++
                }

                if (-not $closed) {
                    throw 'The Store listing CSV contains an unterminated quoted value.'
                }

                if ($position -lt $Text.Length -and
                    $Text[$position] -ne ',' -and
                    $Text[$position] -ne "`r" -and
                    $Text[$position] -ne "`n") {
                    throw "The Store listing CSV has an unexpected character after a quoted value at character $position."
                }
            }
            else {
                while ($position -lt $Text.Length -and
                    $Text[$position] -ne ',' -and
                    $Text[$position] -ne "`r" -and
                    $Text[$position] -ne "`n") {
                    if ($Text[$position] -eq '"') {
                        throw "The Store listing CSV contains a quote in an unquoted value at character $position."
                    }

                    [void]$value.Append($Text[$position])
                    $position++
                }
            }

            $fields.Add([pscustomobject]@{
                Start = $start
                Length = $position - $start
                Raw = $Text.Substring($start, $position - $start)
                Value = $value.ToString()
                Quoted = $quoted
            })

            if ($position -lt $Text.Length -and $Text[$position] -eq ',') {
                $position++
                continue
            }

            break
        } while ($true)

        $records.Add([pscustomobject]@{ Fields = $fields.ToArray() })
        if ($position -ge $Text.Length) {
            break
        }

        if ($Text[$position] -eq "`r") {
            if ($position + 1 -ge $Text.Length -or $Text[$position + 1] -ne "`n") {
                throw "The Store listing CSV contains a bare carriage return at character $position."
            }

            $position += 2
        }
        elseif ($Text[$position] -eq "`n") {
            $position++
        }
        else {
            throw "The Store listing CSV has an unexpected record separator at character $position."
        }

        if ($position -eq $Text.Length) {
            break
        }
    }

    return $records.ToArray()
}

function Get-TextBlock {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Heading
    )

    $bytes = [IO.File]::ReadAllBytes($Path)
    $textOffset = 0
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $textOffset = 3
    }
    $text = Get-StrictUtf8Text -Bytes $bytes -Offset $textOffset
    $pattern = '(?ms)^## ' + [regex]::Escape($Heading) +
        '[ \t]*\r?\n(?:[ \t]*\r?\n)*```text\r?\n(?<value>.*?)(?:\r?\n)```[ \t]*(?:\r?\n|$)'
    $matches = [regex]::Matches($text, $pattern)
    if ($matches.Count -ne 1) {
        throw "Expected exactly one '$Heading' text block in $Path; found $($matches.Count)."
    }

    $value = $matches[0].Groups['value'].Value.Replace("`r`n", "`n")
    if ($value.Contains("`r")) {
        throw "The '$Heading' value in $Path contains a carriage return."
    }

    return $value
}

function Assert-ValueLimit {
    param(
        [Parameter(Mandatory)][string]$Label,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Value,
        [Parameter(Mandatory)][int]$Maximum
    )

    if ($Value.Length -gt $Maximum) {
        throw "$Label exceeds the $Maximum-character limit."
    }
}

function ConvertTo-CsvField {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Value)

    if ($Value.IndexOfAny([char[]]@(',', '"', "`r", "`n")) -lt 0) {
        return $Value
    }

    return '"' + $Value.Replace('"', '""') + '"'
}

function Get-LanguageContent {
    param([Parameter(Mandatory)][string]$Path)

    $description = Get-TextBlock -Path $Path -Heading 'Description'
    $releaseNotes = Get-TextBlock -Path $Path -Heading "What's new"
    $featureBlock = Get-TextBlock -Path $Path -Heading 'Feature bullets'
    $features = $featureBlock.Split("`n")

    Assert-ValueLimit -Label 'Description' -Value $description -Maximum 10000
    Assert-ValueLimit -Label 'ReleaseNotes' -Value $releaseNotes -Maximum 1500
    if ($features.Count -ne 20) {
        throw "Expected exactly 20 Feature bullets in $Path; found $($features.Count)."
    }
    for ($index = 0; $index -lt $features.Count; $index++) {
        Assert-ValueLimit -Label "Feature $($index + 1)" -Value $features[$index] -Maximum 200
    }

    return [pscustomobject]@{
        Description = $description
        ReleaseNotes = $releaseNotes
        Features = $features
    }
}

$export = [IO.FileInfo]::new($ExportPath)
$output = [IO.FileInfo]::new($OutputPath)
if ([string]::Equals($export.FullName, $output.FullName, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'ExportPath and OutputPath must be different files.'
}
if (-not $export.Exists) {
    throw "Store listing export not found: $ExportPath"
}
if (-not (Test-Path -LiteralPath $SubmissionDirectory -PathType Container)) {
    throw "Store submission directory not found: $SubmissionDirectory"
}

$bytes = [IO.File]::ReadAllBytes($export.FullName)
$textOffset = 0
if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
    $textOffset = 3
}
$csvText = Get-StrictUtf8Text -Bytes $bytes -Offset $textOffset
if ($csvText.Length -eq 0) {
    throw 'The Store listing export is empty.'
}
$records = @(Read-StoreCsv -Text $csvText)
$header = $records[0].Fields
$expectedHeader = @('Field', 'ID', 'Type (Type)', 'default')
if ($header.Count -lt 5 -or
    -not [Linq.Enumerable]::SequenceEqual(
        [string[]]($header[0..3].Value),
        [string[]]$expectedHeader)) {
    throw "Unexpected Store listing CSV header. Expected 'Field,ID,Type (Type),default,<language...>'."
}
if (@($header.Value | Sort-Object -Unique).Count -ne $header.Count) {
    throw 'Unexpected Store listing CSV header: duplicate column names.'
}
for ($recordIndex = 1; $recordIndex -lt $records.Count; $recordIndex++) {
    if ($records[$recordIndex].Fields.Count -ne $header.Count) {
        throw "Store listing CSV row $($recordIndex + 1) has $($records[$recordIndex].Fields.Count) columns; expected $($header.Count)."
    }
}

$localeFiles = @(Get-ChildItem -LiteralPath $SubmissionDirectory -File -Filter '*.md')
$columnContent = @{}
$resolvedLocales = @()
for ($columnIndex = 4; $columnIndex -lt $header.Count; $columnIndex++) {
    $column = $header[$columnIndex].Value
    $normalized = $column.ToLowerInvariant()
    $matches = @($localeFiles | Where-Object {
        $stem = $_.BaseName.ToLowerInvariant()
        $language = $stem.Split('-')[0]
        $normalized -eq $stem -or $normalized -eq $language
    })
    if ($matches.Count -ne 1) {
        throw "Store listing language column '$column' must match exactly one file in $SubmissionDirectory; found $($matches.Count). Add the language in Partner Center before exporting."
    }

    $resolvedLocales += $matches[0].BaseName
    $columnContent[$columnIndex] = Get-LanguageContent -Path $matches[0].FullName
}
if ($RequiredLocales -and (Compare-Object $RequiredLocales $resolvedLocales)) {
    throw "Export exactly one column for each Store listing: $($RequiredLocales -join ', ')."
}

$expectedRows = @(
    [pscustomobject]@{ Id = '2'; Field = 'Description'; FeatureIndex = -1 },
    [pscustomobject]@{ Id = '3'; Field = 'ReleaseNotes'; FeatureIndex = -1 }
)
for ($index = 0; $index -lt 20; $index++) {
    $expectedRows += [pscustomobject]@{
        Id = (700 + $index).ToString([Globalization.CultureInfo]::InvariantCulture)
        Field = "Feature$($index + 1)"
        FeatureIndex = $index
    }
}

$rowById = @{}
foreach ($expected in $expectedRows) {
    $matches = @($records | Where-Object { $_.Fields[1].Value -ceq $expected.Id })
    if ($matches.Count -eq 0) {
        throw "Missing Store listing row for ID $($expected.Id) ($($expected.Field))."
    }
    if ($matches.Count -ne 1) {
        throw "Duplicate Store listing row for ID $($expected.Id) ($($expected.Field)); found $($matches.Count)."
    }
    if ($matches[0].Fields[0].Value -cne $expected.Field) {
        throw "Store listing row ID $($expected.Id) has field '$($matches[0].Fields[0].Value)'; expected '$($expected.Field)'."
    }

    $rowById[$expected.Id] = $matches[0]
}

$replacements = [Collections.Generic.List[object]]::new()
foreach ($columnIndex in $columnContent.Keys) {
    $content = $columnContent[$columnIndex]
    foreach ($expected in $expectedRows) {
        $value = if ($expected.Id -eq '2') {
            $content.Description
        }
        elseif ($expected.Id -eq '3') {
            $content.ReleaseNotes
        }
        else {
            $content.Features[$expected.FeatureIndex]
        }

        $field = $rowById[$expected.Id].Fields[$columnIndex]
        if ($field.Value -cne $value) {
            $replacements.Add([pscustomobject]@{
                Start = $field.Start
                Length = $field.Length
                Value = ConvertTo-CsvField -Value $value
            })
        }
    }
}

$builder = [Text.StringBuilder]::new($csvText.Length + 1024)
$cursor = 0
foreach ($replacement in $replacements | Sort-Object Start) {
    [void]$builder.Append($csvText, $cursor, $replacement.Start - $cursor)
    [void]$builder.Append($replacement.Value)
    $cursor = $replacement.Start + $replacement.Length
}
[void]$builder.Append($csvText, $cursor, $csvText.Length - $cursor)

$outputBytes = [Text.UTF8Encoding]::new($false).GetBytes($builder.ToString())
if ($textOffset -eq 3) {
    $outputBytes = [byte[]](@(0xEF, 0xBB, 0xBF) + $outputBytes)
}
$outputDirectory = $output.Directory
if ($outputDirectory -and -not $outputDirectory.Exists) {
    [void]$outputDirectory.Create()
}
[IO.File]::WriteAllBytes($output.FullName, $outputBytes)
Write-Output "Wrote $($output.FullName)"
