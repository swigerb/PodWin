#Requires -Version 7.4
param([Parameter(Mandatory)][string]$FixtureRoot)

# StoreUploadVerificationTests supplies a disposable synthetic bundle and payload stub.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
. "$root\tools\Invoke-StoreReleaseCheck.ps1"
$work = (New-Item -ItemType Directory -Path (Join-Path $FixtureRoot 'release rehearsal')).FullName
$env:LOCALAPPDATA = $work
$source = Join-Path $work 'source'
$files = Join-Path $work 'downloads'
$evidence = Join-Path $work 'evidence'
foreach ($path in $files,$evidence,"$source\tools","$source\docs\distribution","$source\src\PodWin.App",
    "$source\release-notes","$source\store-submission","$source\.github\workflows") {
    [void][IO.Directory]::CreateDirectory($path)
}
Set-Location -LiteralPath $source
Copy-Item -LiteralPath "$FixtureRoot\tools\Test-StorePayload.ps1" -Destination .\tools
Copy-Item -LiteralPath "$FixtureRoot\docs\user-guide.rst" -Destination .\docs
Copy-Item -LiteralPath "$root\docs\distribution\physical-release-validation.rst" -Destination .\docs\distribution
foreach ($locale in $locales) { Copy-Item -LiteralPath "$root\store-submission\$locale.md" -Destination .\store-submission }
'<Project><PropertyGroup><Version>9.4.2</Version></PropertyGroup></Project>' | Set-Content .\Directory.Build.props
@'
<Package><Identity Name="MightyB.PodWin" Publisher="CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166" Version="9.4.2.0"/>
<Properties><PublisherDisplayName>MightyB</PublisherDisplayName></Properties></Package>
'@ | Set-Content .\src\PodWin.App\Package.appxmanifest
Copy-Item -LiteralPath "$root\.github\workflows\build-and-test.yml" -Destination .\.github\workflows
'Synthetic release' | Set-Content .\release-notes\9.4.2.md

$sha = 'a' * 40
$tagName = 'v9.4.2'
$url = "$site/actions/runs/42"
$storeNames = 'PodWin.App_9.4.2.0_x64.msix','PodWin.App_9.4.2.0_arm64.msix','PodWin.msixupload'
Copy-Item -LiteralPath "$FixtureRoot\PodWin.msixupload" -Destination $files
$upload = Join-Path $files 'PodWin.msixupload'
$summary = @{result='PASS';upload=@{sha256=(Get-Sha256 $upload)};cleanupErrors=@();packages=@()}
foreach ($architecture in 'x64','arm64') {
    $path = Join-Path $files "PodWin.App_9.4.2.0_$architecture.msix"
    [IO.File]::WriteAllText($path, "payload-$architecture")
    $report = "$architecture-wack.xml"
    '<REPORT APP_NAME="MightyB.PodWin" APP_VERSION="9.4.2.0" OVERALL_RESULT="PASS" PARTIAL_RUN="FALSE"><TEST INDEX="1" NAME="Manifest" RESULT="PASS" OPTIONAL="FALSE"/></REPORT>' |
        Set-Content -LiteralPath (Join-Path $evidence $report)
    $summary.packages += @{architecture=$architecture;sha256=(Get-Sha256 $path);report=$report;appcertExitCode=0
        result='PASS';overallResult='PASS';failedTestNames=@();checksNotRun=@();execution="Static $architecture"
        checksRan=@(@{index='1';name='Manifest';result='PASS';optional=$false;executionTime=''})}
}
$summary | ConvertTo-Json -Depth 6 | Set-Content "$evidence\wack-summary.json"
@{version='9.4.2.0';verdict='PASS';upload=$summary.upload;packages=$summary.packages} |
    ConvertTo-Json -Depth 6 | Set-Content "$evidence\upload-verification.json"
[IO.Compression.ZipFile]::CreateFromDirectory($evidence, "$work\reports.zip")
& "$root\tools\Test-WackEvidence.ps1" -EvidenceDirectory $evidence -UploadPath $upload -StorePackageDirectory $files `
    -RunUrl $url -InputNotesFile .\release-notes\9.4.2.md -OutputNotesFile "$work\notes.md"
$storeNames | ForEach-Object { "$(Get-Sha256 (Join-Path $files $_))  $_" } | Set-Content "$files\SHA256SUMS-store.txt"
'Synthetic attestation' | Set-Content "$files\provenance.sigstore.json"
"$(Get-Sha256 "$files\provenance.sigstore.json")  provenance.sigstore.json" | Set-Content "$files\SHA256SUMS-provenance.txt"
$downloads = @{}
$assets = @(foreach ($file in Get-ChildItem -LiteralPath $files -File) {
    $id = $downloads.Count + 1
    $downloads["releases/assets/$id"] = $file.FullName
    @{name=$file.Name;id=$id;digest="sha256:$(Get-Sha256 $file.FullName)";size=$file.Length;state='uploaded'}
})
$downloads['actions/artifacts/63/zip'] = "$work\reports.zip"
$downloads["$site/releases/download/$tagName/PodWin.msixupload"] = $upload
$artifact = @{id=63;name='wack-evidence';expired=$false;created_at='2020-01-01T10:01:00Z';expires_at='2020-01-15T10:01:00Z'
    workflow_run=@{id=42;head_sha=$sha;head_branch=$tagName};digest="sha256:$(Get-Sha256 "$work\reports.zip")"}
$mock = @{id=77;tag_name=$tagName;draft=$true;prerelease=$false;published_at=$null;assets=$assets
    body=(Get-Content -Raw -LiteralPath "$work\notes.md")}
$cache = Join-Path $work "PodWin-Release\$tagName-$sha-42-1"
$attested = [Collections.Generic.List[string]]::new()

function git {
    switch ($args -join ' ') {
        '--no-pager rev-parse HEAD' { $sha }
        '--no-pager rev-parse HEAD^{tree}' { 'b' * 40 }
        '--no-pager branch --show-current' { 'main' }
        '--no-pager remote get-url origin' { "$site.git" }
        '--no-pager remote get-url --push --all origin' { "$site.git" }
        '--no-pager status --porcelain' { if ($scenario -eq 'dirty') { ' M file' } }
        '--no-pager ls-files --eol docs\user-guide.rst' { if ($scenario -eq 'lf') { 'w/lf' } else { 'w/crlf' } }
        '--no-pager rev-parse HEAD:.github/workflows/release.yml' { '9bddfe9d533deae0130f6183c8f7b0a506989ab3' }
        '--no-pager rev-parse HEAD:.github/workflows/wack.yml' { '53f11292054c265e3cfc278cedb60b957532aea5' }
        '--no-pager for-each-ref --format=%(refname) refs/tags/v9.4.2' { }
        default { throw "Unexpected git command: $args" }
    }
}
function gh {
    if ($args[0] -eq 'attestation') {
        if ($args -contains '--help') { return '--hostname --bundle --source-ref --source-digest --signer-workflow --deny-self-hosted-runners' }
        if ($scenario -eq 'bad-provenance') { throw 'Attestation refused.' }
        if ($args[1] -ne 'verify' -or $args -cnotcontains "refs/tags/$tagName" -or $args -cnotcontains $sha -or
            $args -cnotcontains "$repo/.github/workflows/release.yml") { throw 'Incorrect attestation scope.' }
        $attested.Add([IO.Path]::GetFileName($args[2]))
        return
    }
    if ($args[0] -eq 'api' -and $args -contains 'GET' -and $args -contains '--paginate') {
        if ($args -match '/actions/workflows/release.yml/runs') {
            if ($scenario -eq 'aborted') { '42' }
        }
        elseif ($scenario -notin 'no-tag','aborted','dev-ahead') { '77' }
        return
    }
    throw "Unexpected GitHub command: $args"
}
function Save-Download([string]$Route, [string]$Path) {
    if ($scenario -eq 'public-mismatch' -and $Route.StartsWith('https:')) { 'wrong' | Set-Content $Path; return }
    [IO.File]::Copy($downloads[$Route], $Path)
}
function Get-Api([string]$Route) {
    switch -Wildcard ($Route) {
        'git/ref/heads/main' { return @{object=@{sha=$sha}} }
        'git/ref/heads/dev' { return @{object=@{sha='f'*40}} }
        'git/matching-refs/*' {
            if ($scenario -in 'no-tag','aborted','dev-ahead') { return ,@() }
            return ,@([pscustomobject]@{ref="refs/tags/$tagName";object=@{type='tag';sha='c'*40}})
        }
        'git/tags/*' { return @{tag=$tagName;object=@{type='commit';sha=$(if ($scenario -eq 'moved') { 'd'*40 } else { $sha })}} }
        'commits/*/pulls*' { return ,@(@{number=1;merged_at='2020-01-01';merge_commit_sha=$sha;base=@{ref='main'}
                head=@{ref='dev';sha='e'*40;repo=@{full_name=$repo}}}) }
        'git/commits/*' {
            if ($scenario -eq 'dev-ahead' -and $Route -eq "git/commits/$('f'*40)") { return @{tree=@{sha='c'*40}} }
            return @{tree=@{sha='b'*40}}
        }
        'actions/workflows/*' {
            $workflow = $Route.Split('/')[2]
            $isSmoke = $workflow -eq 'build-and-test.yml'
            $run = @{id=42;run_attempt=1;path=".github/workflows/$workflow";html_url=$url;status='completed';conclusion='success'
                head_sha=$sha;head_branch=$(if ($isSmoke) {'main'} else {$tagName});event=$(if ($isSmoke) {'workflow_dispatch'} else {'push'})}
            if (!$isSmoke -and $scenario -eq 'wrong-run') { $run.head_sha = '0'*40 }
            return @{total_count=1;workflow_runs=@($run)}
        }
        'actions/runs/42/attempts/1/jobs*' {
            $names = 'Native UI smoke (x64)','Native UI smoke (arm64)','Validate release contract','Store package (x64)',
                'Store package (arm64)','Store multi-architecture upload','Attest the WACK-validated Store files',
                'Attach guarded draft release','Certify the same-run Store upload with WACK / Validate final Store upload with WACK'
            $jobs = @($names | ForEach-Object { [pscustomobject]@{name=$_;status='completed';conclusion='success';run_id=42;run_attempt=1
                started_at='2020-01-01T10:00:00Z';completed_at='2020-01-01T10:02:00Z'} })
            if ($scenario -eq 'skipped') { $jobs[-1].conclusion = 'skipped' }
            return @{total_count=$jobs.Count;jobs=$jobs}
        }
        'actions/runs/42/artifacts*' {
            if ($scenario -eq 'gone') { return @{total_count=0;artifacts=@()} }
            return @{total_count=1;artifacts=@([pscustomobject]$artifact)}
        }
        'releases/77' { return $mock | ConvertTo-Json -Depth 6 | ConvertFrom-Json }
        default { throw "Unexpected route: $Route" }
    }
}

function Check-Stop([string]$Scenario, [string]$Reason) {
    try { Invoke-StoreReleaseCheck 6>$null }
    catch { if ($_.Exception.Message -notmatch $Reason) { throw }; return }
    throw "Expected refusal: $Scenario"
}

$scenario = 'no-tag'
$message = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
if (!$message.Contains('No tag was created') -or (Test-Path $cache)) { throw 'Premature download or missing hold.' }
$scenario = 'normal'
Check-Stop 'dirty' 'clean main'
Check-Stop 'lf' 'Windows line endings'
Check-Stop 'dev-ahead' 'different source trees'
$ci = '.\.github\workflows\build-and-test.yml'
(Get-Content $ci -Raw).Replace('PodWinChannel=Store', 'PodWinChannel=Direct') | Set-Content $ci -NoNewline
Check-Stop 'changed-ci' 'build-and-test.yml changed'
Copy-Item -LiteralPath "$root\.github\workflows\build-and-test.yml" -Destination $ci -Force
Check-Stop 'aborted' 'aborted tag'
Check-Stop 'moved' 'does not resolve'
Check-Stop 'wrong-run' 'ambiguous release.yml'
Check-Stop 'skipped' 'unsuccessful job'
$mock.assets = $assets[1..5]
Check-Stop 'incomplete' 'six public Store release assets'
$mock.assets = $assets
Check-Stop 'bad-provenance' 'Attestation refused'
$artifact.expired = $true
Check-Stop 'expired' 'WACK evidence is expired'
$artifact.expired = $false
$artifact.created_at = '2020-01-01T09:59:00Z'
Check-Stop 'earlier-attempt' 'another tag, commit, run or attempt'
$artifact.created_at = '2020-01-01T10:01:00Z'
$mock.body = 'different'
Check-Stop 'stale-notes' 'Release body differs'
$mock.body = Get-Content -Raw -LiteralPath "$work\notes.md"
$attested.Clear()
$message = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
if (!$message.Contains('DRAFT ONLY') -or !$message.Contains("$cache\Evidence") -or $message.Contains('public\PodWin.msixupload') -or
    $message.Contains('git tag -a') -or $attested.Count -ne 3 -or (Compare-Object $storeNames $attested) -or
    (Get-ChildItem -LiteralPath $cache -Recurse -Filter 'issue-317.txt')) { throw 'Incorrect draft handoff.' }
$mock.draft = $false
$mock.published_at = '2020-01-01T11:00:00Z'
Check-Stop 'public-mismatch' 'Download SHA-256 mismatch'
if (Get-ChildItem -LiteralPath $cache -Recurse -File | Where-Object Name -in 'START-HERE.txt','PARTNER-CENTER.txt','RELEASE-NOTES.md') {
    throw 'A draft or failed download must not produce submission instructions or public notes.'
}

$artifact.expired = $true
$artifact.id = 64
Check-Stop 'wrong-archive' 'local WACK record does not match'
$artifact.id = 63
$beforeExport = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
if (!$beforeExport.Contains('export.csv') -or !$beforeExport.Contains('previously verified')) {
    throw 'Missing published handoff after evidence expiration.'
}
$prior = Get-ChildItem -LiteralPath $cache -Recurse -Filter 'issue-317.txt'
if (!$prior -or (Get-Content $prior.FullName -Raw).Contains('listing CSV')) { throw 'Missing or premature receipt.' }
$lines = $beforeExport -split '\r?\n'
if ($lines -cnotcontains $prior.DirectoryName -or $prior.DirectoryName -cne $cache -or
    @($lines | Where-Object { $_.Contains($cache) }).Count -ne 1) {
    throw 'Print the stable release folder once, on its own line.'
}
if ($lines | Where-Object { $_ -cne $prior.DirectoryName -and $_.Length -gt 80 }) {
    throw 'Release instructions wrap in an 80-column command window.'
}
foreach ($path in 'public\PodWin.msixupload','START-HERE.txt','Phase-A','Phase-B') {
    if (!$beforeExport.Contains($path) -or !(Test-Path -LiteralPath (Join-Path $prior.DirectoryName $path))) {
        throw "Missing or incorrect path in the release instructions: $path"
    }
}
if ($beforeExport -notmatch '(?s)Phase-A.*[Uu]pload only.*public\\PodWin\.msixupload' -or
    $beforeExport -match 'Test MSIX|\.\.\\export|results folder') { throw 'Missing upload gate or misleading directions.' }
$first = $prior.DirectoryName
if ((Get-Sha256 "$first\public\RELEASE-NOTES.md") -cne (Get-Sha256 "$work\notes.md")) {
    throw 'Public release notes must match the verified release body, including WACK.'
}
function Read-Guide([string]$Folder) {
    $private = Get-Content -LiteralPath "$Folder\START-HERE.txt" -Raw
    $public = Get-Content -LiteralPath "$Folder\public\PARTNER-CENTER.txt" -Raw
    if ($public.Contains($work) -or [Environment]::ExpandEnvironmentVariables($public) -cne $private) {
        throw 'The public guide must resolve to the same paths without embedding the private cache path.'
    }
    $lines = $private -split '\r?\n'
    foreach ($path in "$Folder\Phase-A", "$Folder\public\PodWin.msixupload", "$Folder\export.csv", "$root\tools\Check-StoreRelease.cmd") {
        if ($lines -cnotcontains $path) { throw "Missing copyable path in START-HERE.txt: $path" }
    }
    if ($private -match '\bresults\b|test MSIX|one level|one folder up' -or
        $private -notmatch '(?s)Phase A.*Start update.*only upload the file ending in "\.msixupload" from the public folder.*9\.4\.2\.0.*Submit for certification.*Phase-B') {
        throw 'The guide must give direct upload instructions and retain the physical checks.'
    }
    $private
}
$guide = Read-Guide $first
if ($guide -notmatch '(?s)Export listing.*export\.csv.*press O.*Check-StoreRelease\.cmd.*Screenshots > Desktop' -or
    $guide.Contains('listing-import.csv')) { throw 'Missing export or launch directions before a CSV exists.' }
$report = "$first\Phase-A\scout-x64-9.4.2-report.md"
Add-Content -LiteralPath $report -Value 'Watcher notes'
$reportHash = Get-Sha256 $report
[void][IO.Directory]::CreateDirectory("$first\Screenshots\de-DE")
'Local image' | Set-Content "$first\Screenshots\de-DE\01.png"
$scenario = 'gone'
$rows = @('Field,ID,Type (Type),default,en-us,de,es-ES,fr-FR,ja'; 'Description,2,Text,,a,b,c,d,e'
    'DesktopScreenshot1,41,Image,,en.png,,,,'
    'DesktopScreenshotCaption1,42,Text,,,caption,,,'
    'ReleaseNotes,3,Text,,a,b,c,d,e'; 1..20 | ForEach-Object { "Feature$_,$(699+$_),Text,,a,b,c,d,e" })
$rows -replace 'fr-FR,ja','fr-FR,en' | Set-Content "$cache\export.csv"
Check-Stop 'locale-alias' 'exactly one column'
if ($guide -cne (Get-Content -LiteralPath "$first\START-HERE.txt" -Raw)) {
    throw 'A failed listing export changed the last successful handoff.'
}
$rows | Set-Content "$cache\export.csv"
$afterExport = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
$result = @(Get-ChildItem -LiteralPath $cache -Recurse -Filter 'issue-317.txt')
if ($result.Count -ne 1) { throw 'Keep one current issue draft.' }
$dir = $result[0].DirectoryName
$listing = Get-Item -LiteralPath "$dir\PodWin-9.4.2-listing-import.csv"
$updated = Read-Guide $dir
if ($dir -cne $first -or
    ($updated -split '\r?\n') -cnotcontains $listing.FullName -or
    $updated -notmatch '(?s)Import listings > Import \.csv.*listing-import\.csv' -or
    !$updated.Contains('No Desktop screenshots in the export: de-DE, es-ES, fr-FR, ja-JP.') -or
    ($updated -split '\r?\n') -cnotcontains "$dir\Screenshots\de-DE" -or $updated.Contains('Screenshots\en-US') -or
    $updated.Contains('Export listing')) {
    throw 'Use the same folder and show only the missing Desktop listings, ignoring captions and local PNGs.'
}
if (!$afterExport.Contains($dir) -or !$afterExport.Contains($listing.Name) -or $afterExport.Contains('export.csv')) {
    throw 'The command window must identify the generated import, not the export.'
}
if (!(Get-Content -LiteralPath $result[0].FullName -Raw).Contains((Get-Sha256 $listing.FullName)) -or
    (Get-Sha256 "$dir\public\PodWin.msixupload") -ne $summary.upload.sha256) { throw 'Wrong handoff hashes.' }
foreach ($arch in 'x64','arm64') {
    $a = Get-Content -LiteralPath "$dir\Phase-A\scout-$arch-9.4.2-report.md" -Raw
    $b = Get-Content -LiteralPath "$dir\Phase-B\scout-$arch-9.4.2-report.md" -Raw
    $digest = Get-Sha256 "$files\PodWin.App_9.4.2.0_$arch.msix"
    if (!$a.Contains($digest) -or $b.Contains($digest) -or !$b.Contains('Not run')) { throw 'Physical evidence conflated.' }
}
$priorImport = Get-Sha256 $listing.FullName
Copy-Item -LiteralPath $listing.FullName -Destination "$cache\export.csv"
Add-Content -LiteralPath "$cache\export.csv" -Value 'DesktopScreenshot2,44,Image,,,de.png,,,ja.png'
$exportHash = Get-Sha256 "$cache\export.csv"
$current = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
$currentDir = ($current -split '\r?\n') | Where-Object { $_ -ceq $first }
$currentGuide = Read-Guide $currentDir
if (!$current.Contains('No import needed') -or !$currentGuide.Contains('No import needed') -or
    !$current.Contains('No Desktop screenshots in export: es-ES, fr-FR') -or
    "$current`n$currentGuide" -match 'Import listings|listing-import\.csv' -or
    (Test-Path -LiteralPath $listing.FullName) -or
    (Get-Sha256 "$cache\History\$priorImport-$($listing.Name)") -cne $priorImport -or
    (Get-Sha256 "$currentDir\export.csv") -cne $exportHash -or
    (Get-Content -LiteralPath "$currentDir\issue-317.txt" -Raw).Contains('Prepared listing CSV')) {
    throw 'Do not suggest reimporting a CSV when all five listing texts already match.'
}
Invoke-StoreReleaseCheck 6>$null
if ((Get-Sha256 $report) -cne $reportHash -or (Get-Content "$first\Screenshots\de-DE\01.png") -cne 'Local image' -or
    (Compare-Object @('assets','Evidence','History','public','Phase-A','Phase-B','Screenshots') @(Get-ChildItem $cache -Directory -Name))) {
    throw 'Repeat checks must not reset reports, replace screenshots or leave new check folders.'
}
Add-Content -LiteralPath "$cache\export.csv" -Value 'DesktopScreenshot3,45,Image,,,,es.png,fr.png,'
$complete = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
if ($complete.Contains('No Desktop screenshots') -or (Read-Guide $first).Contains('No Desktop screenshots')) {
    throw 'Every language has a Desktop screenshot, including languages using short column names.'
}

# Exercise a fresh export with the real slot IDs, mixed language aliases and existing assets.
$export = "$first\export.csv"
$folder = "$first\ListingImport"
$rows = @($rows | Where-Object { $_ -notmatch '^DesktopScreenshot' })
$rows += 'Trailer1,1000,Relative path (or URL to file in Partner Center),,https://example.org/trailer,,,,'
foreach ($slot in 1..6) {
    $rows += "DesktopScreenshot$slot,$(99+$slot),Relative path (or URL to file in Partner Center),,https://example.org/old$slot,,,,"
    $rows += "DesktopScreenshotCaption$slot,$(149+$slot),Text,Default,Old caption,,,,"
}
$rows | Set-Content -LiteralPath $export -Encoding utf8BOM
$exportHash = Get-Sha256 $export
$bitmap = [Drawing.Bitmap]::new(1366,768)
try {
    foreach ($locale in $locales) {
        $inputDir = [IO.Directory]::CreateDirectory("$first\Screenshots\$locale").FullName
        Copy-Item -LiteralPath "$root\store-submission\screenshot-captions\$locale.txt" -Destination "$inputDir\CAPTIONS.txt"
        foreach ($line in Get-Content "$inputDir\CAPTIONS.txt" | Where-Object { $_ -like '*.png' }) {
            $bitmap.SetPixel(0, 0, [Drawing.Color]::FromArgb(255, $locale[0], $line[1], 0))
            $bitmap.Save("$inputDir\$line", [Drawing.Imaging.ImageFormat]::Png)
        }
    }
}
finally { $bitmap.Dispose() }
$bulk = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
$guide = Read-Guide $first
$csv = "$folder\$($listing.Name)"
$import = @(Import-Csv -LiteralPath $csv)
if ($bulk -notmatch 'Import listings > Import folder' -or !$bulk.Contains($folder) -or !$guide.Contains($folder) -or
    "$bulk`n$guide" -match 'Import \.csv|No import needed|Add PNGs' -or (Test-Path -LiteralPath $listing.FullName) -or
    @(Get-ChildItem -LiteralPath $folder -Force).Count -ne 31 -or (Get-Sha256 $export) -cne $exportHash -or
    ($import | Where-Object Field -eq 'Trailer1').'en-us' -cne 'https://example.org/trailer' -or
    ($import | Where-Object Field -eq 'Description').'en-us' -ceq 'a') {
    throw 'Offer one folder with the updated text, preserved trailer and exactly 30 PNGs and one CSV.'
}
$columns = @{'en-US'='en-us';'de-DE'='de';'es-ES'='es-ES';'fr-FR'='fr-FR';'ja-JP'='ja'}
foreach ($locale in $columns.Keys) {
    $column = $columns[$locale]
    $lines = @(Get-Content "$first\Screenshots\$locale\CAPTIONS.txt" | Where-Object { $_ })
    foreach ($slot in 1..6) {
        $image = $import | Where-Object Field -ceq "DesktopScreenshot$slot"
        $caption = $import | Where-Object Field -ceq "DesktopScreenshotCaption$slot"
        $png = $lines[2*$slot-2]
        if ($image.$column -cne "ListingImport/$locale-$png" -or $caption.$column -cne $lines[2*$slot-1] -or
            $caption.default -cne 'Default' -or
            (Get-Sha256 "$folder\$locale-$png") -cne (Get-Sha256 "$first\Screenshots\$locale\$png")) {
            throw "Wrong folder, image or caption for $locale slot $slot."
        }
        $image.$column = "https://example.org/$locale/$slot"
    }
}
$priorCsv = Get-Sha256 $csv
$small = "$first\Screenshots\en-US\01-containers-light.png"
$icon = [Drawing.Bitmap]::new(32,32)
try { $icon.Save($small, [Drawing.Imaging.ImageFormat]::Png) }
finally { $icon.Dispose() }
Check-Stop 'small-image' 'at least 1366 x 768'
Copy-Item -LiteralPath "$folder\en-US-01-containers-light.png" -Destination $small -Force
$bad = "$first\Screenshots\ja-JP\CAPTIONS.txt"
$original = [IO.File]::ReadAllText($bad)
[IO.File]::WriteAllText($bad, $original.Replace($original.Split("`n")[1].Trim(), ('x' * 201)))
Check-Stop 'long-caption' '1-200 characters'
[IO.File]::WriteAllText($bad, $original)
$rows[0..($rows.Count-2)] | Set-Content -LiteralPath $export
Check-Stop 'missing-row' 'DesktopScreenshotCaption6'
if ((Get-Sha256 $csv) -cne $priorCsv -or (Read-Guide $first) -cne $guide) { throw 'Bad inputs replaced the valid folder.' }
($import | ConvertTo-Csv -UseQuotes AsNeeded) | Set-Content -LiteralPath $export
'Do not upload' | Set-Content -LiteralPath "$folder\notes.txt"
Check-Stop 'extra-file' 'unexpected item'
[IO.File]::Delete("$folder\notes.txt")
$again = (Invoke-StoreReleaseCheck 6>&1) -join "`n"
if (!$again.Contains('Skip the import') -or !(Read-Guide $first).Contains('Skip the import') -or
    (Get-Sha256 $csv) -cne $priorCsv -or (Get-Sha256 $report) -cne $reportHash) {
    throw 'Re-exported URLs and matching captions should prompt preview, not another upload.'
}
Add-Content -LiteralPath "$cache\wack-evidence.zip" -Value 'changed'
Check-Stop 'gone' 'Existing file differs'
Add-Content -LiteralPath "$cache\assets\PodWin.msixupload" -Value 'changed'
Check-Stop 'local-modification' 'Existing file differs'
Write-Output 'Offline release handoff complete'
