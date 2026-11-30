#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$workflowDirectory = Join-Path $root '.github/workflows'
$expectedRunner = 'ubuntu-latest'

foreach ($file in 'squad-heartbeat.yml', 'squad-triage.yml', 'squad-issue-assign.yml', 'sync-squad-labels.yml') {
    $source = Get-Content -LiteralPath (Join-Path $workflowDirectory $file) -Raw
    $runners = [regex]::Matches($source, '(?m)^    runs-on: (.+)\r?$')
    if ($runners.Count -ne 1 -or $runners[0].Groups[1].Value.Trim() -cne $expectedRunner) {
        throw "$file must use GitHub-hosted ubuntu-latest without a runner override."
    }
}

$heartbeat = Get-Content -LiteralPath (Join-Path $workflowDirectory 'squad-heartbeat.yml') -Raw
$steps = [regex]::Matches($heartbeat, '(?ms)^      - .*?(?=^      - |\z)')
$nodeSetups = @($steps | Where-Object { $_.Value -match '(?m)^(?:      - |        )uses: actions/setup-node@' })
if ($nodeSetups.Count -ne 1) {
    throw 'squad-heartbeat.yml must have exactly one explicit actions/setup-node step.'
}
$nodeSetup = $nodeSetups[0]
if ($nodeSetup.Value -notmatch '(?m)^(?:      - |        )uses: actions/setup-node@[0-9a-f]{40}(?: #[^\r\n]*)?\r?$') {
    throw 'Heartbeat Node setup must be pinned to a full action commit SHA.'
}
if ($nodeSetup.Value -notmatch "(?m)^        with:\r?`n          node-version: '24'\r?`n          package-manager-cache: false\r?$") {
    throw 'Heartbeat Node setup must explicitly select Node 24 and disable automatic package-manager caching.'
}
if ($nodeSetup.Value -match '(?m)^        (?:if|continue-on-error):' -or
    $nodeSetup.Value -match '(?m)^          cache(?:-dependency-path)?:') {
    throw 'Heartbeat Node setup must be unconditional, required, and free of package-manager caches.'
}
$nodeCommands = [regex]::Matches($heartbeat, '(?m)^          node\s+')
if ($nodeCommands.Count -eq 0 -or $nodeSetup.Index -ge $nodeCommands[0].Index) {
    throw 'Heartbeat Node setup must precede the first Node command.'
}
# Extract the actual run blocks rather than maintaining copies of their commands.
$runBlocks = [regex]::Matches($heartbeat, '(?m)^        run: \|\r?\n((?:          .*(?:\r?\n|$))+)')
if ($runBlocks.Count -ne 2 -or [regex]::Matches($heartbeat, '(?m)^        shell: pwsh\r?$').Count -ne 2) {
    throw 'Heartbeat must have two explicit PowerShell run steps.'
}
$scripts = @($runBlocks | ForEach-Object {
    [scriptblock]::Create([regex]::Replace($_.Groups[1].Value, '(?m)^          ', ''))
})

$fixture = Join-Path ([IO.Path]::GetTempPath()) "podwin-maintenance-$([Guid]::NewGuid().ToString('N'))"
$previousOutput = $env:GITHUB_OUTPUT
New-Item -ItemType Directory -Path $fixture | Out-Null
Push-Location $fixture
try {
    $env:GITHUB_OUTPUT = Join-Path $fixture 'github-output.txt'
    Set-Content -LiteralPath $env:GITHUB_OUTPUT -Value 'existing=value' -Encoding utf8
    & $scripts[0]
    if (((Get-Content -LiteralPath $env:GITHUB_OUTPUT) -join "`n") -cne "existing=value`nhas_script=false") {
        throw 'Missing triage script must append has_script=false without overwriting existing outputs.'
    }

    New-Item -ItemType Directory -Path '.squad/templates/ralph-triage.js' -Force | Out-Null
    & $scripts[0]
    if ((Get-Content -LiteralPath $env:GITHUB_OUTPUT)[-1] -cne 'has_script=false') {
        throw 'A directory must not be accepted as the triage script.'
    }
    Remove-Item -LiteralPath '.squad/templates/ralph-triage.js'
    Set-Content -LiteralPath '.squad/templates/ralph-triage.js' -Value '// Fixture only; never executed.'
    & $scripts[0]
    if ((Get-Content -LiteralPath $env:GITHUB_OUTPUT)[-1] -cne 'has_script=true') {
        throw 'Existing triage script must append has_script=true.'
    }

    function node {
        $expected = @('.squad/templates/ralph-triage.js', '--squad-dir', '.squad', '--output', 'triage-results.json')
        if (($args -join "`n") -cne ($expected -join "`n")) {
            throw "Heartbeat passed unexpected Node arguments: $($args -join ', ')"
        }
        Set-Content -LiteralPath 'triage-results.json' -Value '[]'
    }
    & $scripts[1]
    if ((Get-Content -LiteralPath 'triage-results.json' -Raw).Trim() -cne '[]') {
        throw 'Heartbeat must invoke the mocked Node command with the expected output path.'
    }
    Write-Output 'PASS: four hosted runner labels; pinned Node 24 setup before use without package-manager caching; heartbeat missing/directory/present output and exact Node argv.'
} finally {
    Pop-Location
    $env:GITHUB_OUTPUT = $previousOutput
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
