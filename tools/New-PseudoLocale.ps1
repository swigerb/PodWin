<#
.SYNOPSIS
Deterministically generates the qps-ploc pseudo-localized Resources.resw for NativeSmoke layout checks.
.DESCRIPTION
Every value except AccessKey keys is accented, grown by about 40 percent with trailing tildes, and wrapped in
brackets so a pseudo string is recognizable on screen and through UIA. Format placeholders such as {0} and
{1:X8} are copied byte for byte. The output has no timestamp, so equal input yields equal bytes.
-Text writes the pseudo form of one string instead of a file, so a harness can compute an expected name.
This works under Windows PowerShell 5.1 and PowerShell 7; it never touches the network or any runtime.
#>
[CmdletBinding(DefaultParameterSetName = 'File')]
param(
    [Parameter(ParameterSetName = 'File')]
    [string] $Source,
    [Parameter(ParameterSetName = 'File', Mandatory)]
    [string] $Output,
    [Parameter(ParameterSetName = 'Text', Mandatory)]
    [AllowEmptyString()]
    [string] $Text
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Accents are built from code points so the script is encoding-independent.
$accents = @{}
$pairs = @(
    @('a', 0xE1), @('c', 0xE7), @('e', 0xE9), @('i', 0xED), @('n', 0xF1), @('o', 0xF3), @('u', 0xFA), @('y', 0xFD),
    @('A', 0xC5), @('E', 0xC9), @('I', 0xCE), @('O', 0xD6), @('U', 0xDB))
foreach ($pair in $pairs) { $accents[[char] $pair[0]] = [char] $pair[1] }

function ConvertTo-PseudoText([string] $Value) {
    if ($Value.Length -eq 0) { return $Value }
    $builder = [System.Text.StringBuilder]::new()
    $letters = 0
    foreach ($part in [regex]::Split($Value, '(\{[^{}]*\})')) {
        if ($part -match '^\{[^{}]*\}$') { [void] $builder.Append($part); continue }
        foreach ($character in $part.ToCharArray()) {
            if ($accents.ContainsKey($character)) { [void] $builder.Append($accents[$character]) }
            else { [void] $builder.Append($character) }
            $letters++
        }
    }
    $padding = '~' * [Math]::Max(1, [int] [Math]::Ceiling($letters * 0.4))
    return '[' + $builder.ToString() + $padding + ']'
}

if ($PSCmdlet.ParameterSetName -eq 'Text') { ConvertTo-PseudoText $Text; return }

if (-not $Source) { $Source = Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw' }
$document = [xml]::new()
$document.PreserveWhitespace = $true
$document.Load((Resolve-Path -LiteralPath $Source).Path)
foreach ($data in $document.SelectNodes('/root/data')) {
    if ($data.GetAttribute('name').EndsWith('.AccessKey', [StringComparison]::Ordinal)) { continue }
    $value = $data.SelectSingleNode('value')
    $value.InnerText = ConvertTo-PseudoText $value.InnerText
}
$directory = Split-Path -Parent $Output
if ($directory -and -not (Test-Path -LiteralPath $directory)) { $null = New-Item -ItemType Directory -Path $directory }
$settings = [System.Xml.XmlWriterSettings]::new()
$settings.Encoding = [System.Text.UTF8Encoding]::new($false)
$settings.Indent = $false
$settings.NewLineHandling = [System.Xml.NewLineHandling]::None
$writer = [System.Xml.XmlWriter]::Create(
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output), $settings)
try { $document.Save($writer) } finally { $writer.Dispose() }
