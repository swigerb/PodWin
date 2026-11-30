[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    throw "Core test evidence is missing: $Path"
}

$document = [xml]::new()
$settings = [Xml.XmlReaderSettings]::new()
$settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
$settings.XmlResolver = $null
try {
    $reader = [Xml.XmlReader]::Create((Resolve-Path -LiteralPath $Path).Path, $settings)
    try { $document.Load($reader) }
    finally { $reader.Dispose() }
}
catch [Xml.XmlException] { throw "Core test evidence is malformed XML: $Path" }

$namespaces = [Xml.XmlNamespaceManager]::new($document.NameTable)
$namespaces.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$summary = $document.SelectNodes('/t:TestRun/t:ResultSummary', $namespaces)
if ($summary.Count -ne 1 -or $summary[0].GetAttribute('outcome') -cnotin @('Completed', 'Passed')) {
    throw "Core test evidence must contain one successful ResultSummary: $Path"
}
$counters = $summary[0].SelectNodes('t:Counters', $namespaces)
if ($counters.Count -ne 1) { throw "Core test evidence must contain one Counters element: $Path" }
$counts = @{}
$unsuccessful = 'failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted',
    'notRunnable', 'disconnected', 'warning', 'completed', 'inProgress', 'pending'
foreach ($name in (@('total', 'executed', 'passed', 'notExecuted') + $unsuccessful)) {
    $number = 0
    if (-not [int]::TryParse($counters[0].GetAttribute($name), [Globalization.NumberStyles]::None,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) {
        throw "Core test evidence counter '$name' must be a nonnegative integer: $Path"
    }
    $counts[$name] = $number
}
if ($counts.executed -le 0) { throw "Core test evidence must have a positive executed count: $Path" }
if ($counts.passed -ne $counts.executed -or $counts.total -lt $counts.executed -or
    @($unsuccessful | Where-Object { $counts[$_] -ne 0 }).Count -ne 0) {
    throw "Core test evidence counters do not substantiate a successful run: $Path"
}
$results = @($document.SelectNodes('/t:TestRun/t:Results/t:UnitTestResult', $namespaces))
$passedRows = @($results | Where-Object { $_.GetAttribute('outcome') -ceq 'Passed' }).Count
$skippedRows = @($results | Where-Object { $_.GetAttribute('outcome') -ceq 'NotExecuted' }).Count
# The pinned runner counts an explicit skip in total but leaves notExecuted at 0, so result rows
# are the evidence: a nonzero notExecuted must equal them and can never stand in for them.
if ($results.Count -ne $counts.total -or $results.Count -ne ($passedRows + $skippedRows) -or
    $passedRows -ne $counts.passed -or $counts.notExecuted -notin @(0, $skippedRows)) {
    throw "Core test evidence results disagree with its counters: $Path"
}
Write-Output "Core TRX verified: total=$($counts.total), executed=$($counts.executed), passed=$($counts.passed), failed=$($counts.failed), notExecuted=$($counts.notExecuted), skipped=$skippedRows."
