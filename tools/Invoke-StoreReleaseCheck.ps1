#Requires -Version 7.4
<#
.SYNOPSIS
Checks the current PodWin Store release and prints the next owner action.
.DESCRIPTION
Run again after tagging, publishing and exporting the listings. Git and GitHub
are read-only. Private downloads and generated files stay under LocalAppData.
.PARAMETER Checkout
Clean main checkout to verify when running the checker beside a tagged release.
.PARAMETER CommandWindow
Wait for a key in the double-click launcher and offer to open verified results.
#>
[CmdletBinding()]
param(
    [string]$Checkout = (Split-Path -Parent $PSScriptRoot),
    [switch]$CommandWindow
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

$repo = 'swigerb/PodWin'
$site = "https://github.com/$repo"
$source = (Resolve-Path -LiteralPath $Checkout).Path
$tools = Join-Path $source 'tools'
$locales = 'en-US', 'de-DE', 'es-ES', 'fr-FR', 'ja-JP'

function Get-Api([string]$Route) {
    $json = gh api --hostname github.com --method GET "repos/$repo/$Route"
    if (!$json) { throw "GitHub returned no data for $Route." }
    $json -join "`n" | ConvertFrom-Json -NoEnumerate
}

function Get-Release([string]$Tag) {
    $id = Get-ReleaseId $Tag
    if (!$id) { return }
    $release = Get-Api "releases/$id"
    if ($release.id -ne $id -or $release.tag_name -cne $Tag -or $release.draft -isnot [bool] -or
        $release.prerelease -isnot [bool] -or $release.prerelease -or $release.assets -isnot [array]) {
        throw 'Unexpected release, tag or prerelease state. Stop and review GitHub Releases.'
    }
    # Exclude changing download counts when comparing snapshots.
    $release | Select-Object id, tag_name, draft, published_at, body, @{ Name='assets'; Expression={
        @($_.assets | Select-Object id, name, state, digest, size | Sort-Object name)
    }}
}

function Get-ReleaseId([string]$Tag) {
    # Published-only lookup by tag misses drafts. Use the authenticated, paginated list.
    $ids = @(gh api --hostname github.com --method GET "repos/$repo/releases?per_page=100" --paginate `
        --jq ".[] | select(.tag_name == `"$Tag`") | .id")
    if ($ids.Count -gt 1 -or ($ids.Count -and $ids[0] -cnotmatch '^[1-9][0-9]*$')) {
        throw "Ambiguous release for $Tag. Inspect GitHub Releases."
    }
    if ($ids.Count) { [long]$ids[0] }
}

function Get-TagObject([string]$Tag, [string]$Commit) {
    $refs = Get-Api "git/matching-refs/tags/$Tag"
    if ($refs -isnot [array]) { throw 'Invalid tag response.' }
    $found = @($refs | Where-Object ref -ceq "refs/tags/$Tag")
    if (!$found.Count) { return }
    if ($found.Count -ne 1 -or $found[0].object.type -cne 'tag') {
        throw "Expected one annotated $Tag. Do not move or recreate it."
    }
    $id = $found[0].object.sha
    $tagObject = Get-Api "git/tags/$id"
    if ($tagObject.tag -cne $Tag -or $tagObject.object.type -cne 'commit' -or $tagObject.object.sha -cne $Commit) {
        throw "$Tag does not resolve to the promoted commit. Do not move or recreate it."
    }
    $id
}

function Assert-Checkout([string]$Commit) {
    if ($Commit -cnotmatch '^[0-9a-f]{40}$' -or (git --no-pager branch --show-current) -cne 'main') {
        throw 'STOP: use the main checkout, not a review branch.'
    }
    if ((git --no-pager status --porcelain) -or (git --no-pager rev-parse HEAD) -cne $Commit) {
        throw 'STOP: use a clean main checkout. Leave your local edits untouched.'
    }
    if ((git --no-pager remote get-url origin) -cne "$site.git" -or
        (@(git --no-pager remote get-url --push --all origin) -join ',') -cne "$site.git") {
        throw "STOP: use a fresh HTTPS checkout of $site.git."
    }
    if ((git --no-pager ls-files --eol 'docs\user-guide.rst') -notmatch '\bw/crlf\b') {
        throw 'The packaged guide requires Windows line endings. Re-clone with -c core.autocrlf=true.'
    }
    # These reviewed workflow blobs define the job names, public assets and evidence format below.
    if ((git --no-pager rev-parse 'HEAD:.github/workflows/release.yml') -cne '9bddfe9d533deae0130f6183c8f7b0a506989ab3' -or
        (git --no-pager rev-parse 'HEAD:.github/workflows/wack.yml') -cne '53f11292054c265e3cfc278cedb60b957532aea5') {
        throw 'STOP: the reviewed Store-only release and WACK workflows are not both present. Do not tag.'
    }
    # NativeSmoke requires unpackaged test binaries. Pin the entire validation workflow,
    # not just its Store commands, so changes to jobs or artifact boundaries need review.
    if ((Get-Sha256 '.github\workflows\build-and-test.yml') -cne '0e6faf2b22c0fc2d627508a20f95a8ac8b17834fbe36e9b75efd80aba33240d4') {
        throw 'STOP: build-and-test.yml changed. Review native smoke and Store artifact isolation before tagging.'
    }
}

function Get-Promotion([string]$Commit) {
    $pulls = Get-Api "commits/$Commit/pulls?per_page=100"
    $promotions = @($pulls | Where-Object {
        $_.merged_at -and $_.merge_commit_sha -ceq $Commit -and $_.base.ref -ceq 'main' -and
        $_.head.ref -ceq 'dev' -and $_.head.repo.full_name -ceq $repo
    })
    if ($pulls.Count -ge 100 -or $promotions.Count -ne 1 -or (Get-Api "git/commits/$($promotions[0].head.sha)").tree.sha -cne
        (git --no-pager rev-parse 'HEAD^{tree}')) {
        throw 'No unique dev-to-main promotion with an identical source tree. Review the promotion record.'
    }
    "$site/pull/$($promotions[0].number)"
}

function Get-ProductVersion {
    [xml]$props = Get-Content -LiteralPath 'Directory.Build.props' -Raw
    $versions = $props.SelectNodes('/Project/PropertyGroup/Version')
    if ($versions.Count -ne 1 -or $versions[0].InnerText -cnotmatch '^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}$') {
        throw 'Expected exactly one stable three-part product version.'
    }
    $version = $versions[0].InnerText
    [xml]$manifest = Get-Content -LiteralPath 'src\PodWin.App\Package.appxmanifest' -Raw
    $identity = $manifest.Package.Identity
    if ($identity.Name -cne 'MightyB.PodWin' -or $identity.Version -cne "$version.0" -or
        $identity.Publisher -cne 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166' -or
        $manifest.Package.Properties.PublisherDisplayName -cne 'MightyB') {
        throw 'The Store reservation or version does not match the product.'
    }
    $notes = Get-Content -LiteralPath "release-notes\$version.md" -Raw
    if ([string]::IsNullOrWhiteSpace($notes) -or $notes -match '(?m)^## Store package validation\s*$') {
        throw 'Missing curated release notes or prewritten validation block.'
    }
    foreach ($locale in $locales) {
        if ([string]::IsNullOrWhiteSpace((Get-Content -LiteralPath "store-submission\$locale.md" -Raw))) {
            throw "Missing listing for $locale."
        }
    }
    $version
}

function Get-Run([string]$Workflow, [string]$Event, [string]$Ref, [string]$Commit) {
    $page = Get-Api "actions/workflows/$Workflow/runs?event=$Event&head_sha=$Commit&per_page=100"
    if ($page.total_count -ne $page.workflow_runs.Count) { throw "Incomplete $Workflow run list." }
    $runs = @($page.workflow_runs | Where-Object {
        $_.head_branch -ceq $Ref -and $_.path -ceq ".github/workflows/$Workflow" -and
        $_.head_sha -ceq $Commit -and $_.event -ceq $Event
    } | Sort-Object id -Descending)
    if (!$runs.Count -and $Event -eq 'workflow_dispatch') {
        throw 'Missing hosted smoke for this commit. Owner: Actions > Build and test > Run workflow on main.'
    }
    if (!$runs.Count -or ($Event -eq 'push' -and $runs.Count -ne 1)) {
        throw "Missing or ambiguous $Workflow run for $Ref at $Commit. Inspect Actions and rerun this check."
    }
    $run = $runs[0]
    if ($run.id -notmatch '^[1-9][0-9]*$' -or $run.run_attempt -notmatch '^[1-9][0-9]*$' -or
        $run.status -cne 'completed' -or $run.conclusion -cne 'success' -or
        $run.html_url -cne "$site/actions/runs/$($run.id)") {
        throw "No successful current $Workflow result. Check $site/actions/runs/$($run.id) and rerun this check."
    }
    $run
}

function Get-CheckedJobs($Run, [string[]]$Required) {
    $page = Get-Api "actions/runs/$($Run.id)/attempts/$($Run.run_attempt)/jobs?per_page=100"
    if ($page.total_count -ne $page.jobs.Count) { throw 'Incomplete job list.' }
    foreach ($name in $Required) {
        $job = @($page.jobs | Where-Object name -ceq $name)
        if ($job.Count -ne 1 -or $job[0].run_id -ne $Run.id -or $job[0].run_attempt -ne $Run.run_attempt -or
            $job[0].status -cne 'completed' -or $job[0].conclusion -cne 'success') {
            throw "Missing, ambiguous or unsuccessful job: $name. Inspect $($Run.html_url)."
        }
        $job[0]
    }
}

function Get-Sha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Save-Download([string]$Route, [string]$Path) {
    if ($Route.StartsWith("$site/releases/download/", [StringComparison]::Ordinal)) {
        Invoke-WebRequest -Uri $Route -OutFile $Path
        return
    }
    # Release assets require octet-stream; the Actions ZIP endpoint rejects it.
    $headers = if ($Route -like 'releases/assets/*') { '-H', 'Accept: application/octet-stream' }
    gh api --hostname github.com --method GET "repos/$repo/$Route" @headers > $Path
}

function Receive-File([string]$Route, [string]$Path, [string]$Digest) {
    if ($Digest -cnotmatch '^sha256:[0-9a-f]{64}$') { throw "Missing SHA-256 for $Route." }
    if (!(Test-Path -LiteralPath $Path)) {
        # An interrupted native download must not leave an unexpected file in the six-asset directory.
        $part = Join-Path (Split-Path -Parent (Split-Path -Parent $Path)) "$([guid]::NewGuid().ToString('N')).part"
        try {
            Save-Download $Route $part
            if ("sha256:$(Get-Sha256 $part)" -cne $Digest) { throw "Download SHA-256 mismatch: $Route." }
            [IO.File]::Move($part, $Path)
        }
        finally { [IO.File]::Delete($part) }
    }
    if ("sha256:$(Get-Sha256 $Path)" -cne $Digest) { throw "Existing file differs: $Path. Stop and review it." }
}

function Assert-Checksums([string]$Directory, [string]$List, [string[]]$Names) {
    $expected = foreach ($name in $Names) { "$(Get-Sha256 (Join-Path $Directory $name))  $name" }
    $actual = @(Get-Content -LiteralPath (Join-Path $Directory $List))
    if ($actual.Count -ne $Names.Count -or (Compare-Object @($expected) $actual -CaseSensitive)) {
        throw "Checksum mismatch: $List."
    }
}

function Get-WackEvidence($Run, $Job, [string]$Cache, [string]$Check, [string]$StoreVersion, $Release) {
    $page = Get-Api "actions/runs/$($Run.id)/artifacts?name=wack-evidence&per_page=100"
    if ($page.total_count -ne $page.artifacts.Count -or $page.total_count -gt 1) {
        throw 'Expected one same-run wack-evidence artifact.'
    }
    $path = Join-Path $Cache 'wack-evidence.zip'
    $record = Join-Path $Cache 'verified-wack.json'
    $archived = !$page.artifacts.Count -or $page.artifacts[0].expired
    if ($archived) {
        if ($Release.draft -or !(Test-Path -LiteralPath $record -PathType Leaf) -or
            !(Test-Path -LiteralPath $path -PathType Leaf)) {
            throw 'WACK evidence is expired or missing. A draft requires live evidence. For a published release use the PC with the verified archive.'
        }
        $saved = Get-Content -LiteralPath $record -Raw | ConvertFrom-Json
        $item = $saved.artifact
        if (!$item.expires_at -or [datetimeoffset]$item.expires_at -gt [datetimeoffset]::UtcNow) {
            throw 'The WACK artifact disappeared before its recorded expiry. Check the run before continuing.'
        }
        if ($saved.releaseId -ne $Release.id -or $saved.attempt -ne $Run.run_attempt -or
            ($page.artifacts.Count -and ($page.artifacts[0].id -ne $item.id -or $page.artifacts[0].digest -cne $item.digest))) {
            throw 'The local WACK record does not match this release and attempt.'
        }
        Write-Host '  WACK source   Rechecking the previously verified private archive.'
    }
    else {
        $item = $page.artifacts[0]
        $expiry = ([datetimeoffset]$item.expires_at).UtcDateTime.ToString('yyyy-MM-dd HH:mm')
        Write-Host "  WACK archive  Keep your copy. GitHub retention ends $expiry UTC."
    }
    if ($item.name -cne 'wack-evidence' -or $item.id -notmatch '^[1-9][0-9]*$' -or
        $item.expired -isnot [bool] -or $item.expired -or
        $item.workflow_run.id -ne $Run.id -or $item.workflow_run.head_sha -cne $Run.head_sha -or
        $item.workflow_run.head_branch -cne $Run.head_branch -or
        [datetimeoffset]$item.created_at -lt [datetimeoffset]$Job.started_at -or
        [datetimeoffset]$item.created_at -gt [datetimeoffset]$Job.completed_at) {
        throw 'WACK evidence expired or belongs to another tag, commit, run or attempt.'
    }
    Receive-File "actions/artifacts/$($item.id)/zip" $path $item.digest
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        foreach ($name in 'wack-summary.json', 'x64-wack.xml', 'arm64-wack.xml', 'upload-verification.json') {
            $entry = @($zip.Entries | Where-Object FullName -ceq $name)
            if ($entry.Count -ne 1) { throw "Missing or duplicate WACK file: $name." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0], (Join-Path $Check $name))
        }
    }
    finally { $zip.Dispose() }

    # Dot-sourcing imports the repository's report parser, never its kit entry point.
    . "$tools\Invoke-WackValidation.ps1"
    $summary = Get-Content -LiteralPath (Join-Path $Check 'wack-summary.json') -Raw | ConvertFrom-Json
    foreach ($arch in 'x64', 'arm64') {
        $parsed = ConvertFrom-WackReport -Path (Join-Path $Check "$arch-wack.xml") -ExpectedVersion $StoreVersion
        $package = @($summary.packages | Where-Object architecture -ceq $arch)
        $checks = @($parsed.Tests | ForEach-Object { [pscustomobject]$_ })
        if ($parsed.Verdict -cne 'PASS' -or $package.Count -ne 1 -or $package[0].appcertExitCode -ne 0 -or
            $package[0].checksNotRun.Count -ne 0 -or $checks.Count -ne $package[0].checksRan.Count -or
            (Compare-Object $checks $package[0].checksRan -Property index,name,result,optional,executionTime -CaseSensitive)) {
            throw "The $arch WACK report failed or differs from the summary."
        }
        Write-Host ('  WACK {0,-8} PASS   {1} checks, {2} optional findings' -f
            $arch, $checks.Count, $parsed.InformationalTestNames.Count)
    }
    $item
}

function Test-ReleaseFiles($Release, $Run, $Job, [string]$Version, [string]$Cache) {
    $assets = Join-Path $Cache 'assets'
    $names = @("PodWin.App_$Version.0_x64.msix", "PodWin.App_$Version.0_arm64.msix", 'PodWin.msixupload')
    $all = $names + 'SHA256SUMS-store.txt', 'provenance.sigstore.json', 'SHA256SUMS-provenance.txt'
    if ($Release.assets.Count -ne $all.Count -or (Compare-Object $all $Release.assets.name -CaseSensitive)) {
        throw 'Expected exactly the six public Store release assets, with no substitutions.'
    }
    [void][IO.Directory]::CreateDirectory($assets)
    foreach ($name in $all) {
        $asset = $Release.assets | Where-Object { $name.Equals($_.name, [StringComparison]::Ordinal) }
        if ($asset.state -cne 'uploaded' -or $asset.size -le 0) { throw 'Incomplete release asset.' }
        Receive-File "releases/assets/$($asset.id)" (Join-Path $assets $name) $asset.digest
    }
    if (Compare-Object $all @(Get-ChildItem -LiteralPath $assets -Force -Name) -CaseSensitive) {
        throw "Unexpected local asset. Inspect $assets before retrying."
    }
    $sums = 'SHA256SUMS-store.txt'
    Assert-Checksums $assets $sums $names
    Assert-Checksums $assets 'SHA256SUMS-provenance.txt' 'provenance.sigstore.json'
    foreach ($name in $names) {
        gh attestation verify (Join-Path $assets $name) --hostname github.com --repo $repo `
            --bundle (Join-Path $assets 'provenance.sigstore.json') --signer-workflow "$repo/.github/workflows/release.yml" `
            --source-ref "refs/tags/$($Run.head_branch)" --source-digest $Run.head_sha --deny-self-hosted-runners | Out-Null
    }

    $check = (New-Item -ItemType Directory -Path (Join-Path $Cache (Get-Date -Format 'yyyyMMdd-HHmmssfff'))).FullName
    $upload = Join-Path $assets 'PodWin.msixupload'
    $artifact = Get-WackEvidence $Run $Job $Cache $check "$Version.0" $Release
    $notes = Join-Path $check 'expected-notes.md'
    $verified = Join-Path $check 'verified'
    try {
        & "$tools\Test-StoreUpload.ps1" -Upload $upload -Version "$Version.0" -OutputDirectory $verified `
            -SourceRoot $source -ReleaseAssetsDirectory $assets -ChecksumsFile (Join-Path $assets $sums) | Out-Null
    }
    finally {
        foreach ($arch in 'x64','arm64') {
            $extracted = Join-Path $verified "$arch.msix"
            if (Test-Path -LiteralPath $extracted -PathType Leaf) { [IO.File]::Delete($extracted) }
        }
    }
    & "$tools\Test-WackEvidence.ps1" -EvidenceDirectory $check -UploadPath $upload `
        -StorePackageDirectory $assets -RunUrl $Run.html_url `
        -InputNotesFile (Join-Path $source "release-notes\$Version.md") -OutputNotesFile $notes
    if ($Release.body.ReplaceLineEndings().TrimEnd("`r","`n") -cne
        [IO.File]::ReadAllText($notes).ReplaceLineEndings().TrimEnd("`r","`n")) {
        throw 'Release body differs from the generated notes. Leave the draft unpublished.'
    }
    $proof = Get-Content -LiteralPath (Join-Path $verified 'upload-verification.json') -Raw | ConvertFrom-Json
    $hosted = Get-Content -LiteralPath (Join-Path $check 'upload-verification.json') -Raw | ConvertFrom-Json
    if ($proof.verdict -cne 'PASS' -or $hosted.verdict -cne 'PASS' -or $hosted.upload.sha256 -cne $proof.upload.sha256 -or
        $hosted.version -cne "$Version.0" -or (Compare-Object $hosted.packages $proof.packages -Property architecture,sha256 -CaseSensitive)) {
        throw 'Hosted and local upload verification do not agree.'
    }
    [pscustomobject]@{ Proof = $proof; Directory = $check; Artifact = $artifact }
}

function Write-ReportTemplates([string]$Directory, [string]$Version, $Proof) {
    $guide = Get-Content -LiteralPath 'docs\distribution\physical-release-validation.rst' -Raw
    $template = [regex]::Match($guide, '(?ms)^   # Microsoft Scout physical release validation.*?(?=^After Scout returns)').Value
    if (!$template) { throw 'Physical report template not found.' }
    foreach ($package in $Proof.packages) {
        $arch = $package.architecture
        $track = [regex]::Match($guide, "(?ims)^Track $arch\r?\n.*?(?=^Track |^Earlier qualification evidence)").Value
        $steps = [regex]::Matches($track, '(?m)^([0-9]+)\. (.+?)\.\s')
        $expected = if ($arch -ceq 'x64') { 26 } else { 21 }
        if ($steps.Count -ne $expected -or !$template.Contains('| 1 | Not run | |')) {
            throw "The $arch procedure changed. Review the physical report template."
        }
        $rows = foreach ($step in $steps) {
            "| $($step.Groups[1].Value). $($step.Groups[2].Value) | Not run | |"
        }
        foreach ($phase in 'A', 'B') {
            $folder = [IO.Directory]::CreateDirectory((Join-Path $Directory "Phase-$phase"))
            $asset = if ($phase -eq 'A') { "PodWin.App_$Version.0_$arch.msix" } else { 'Microsoft Store 9P48Q1CXZ8KH' }
            $hash = if ($phase -eq 'A') { $package.sha256 } else { 'Not applicable. Check certified identity, version and architecture.' }
            $text = ($template -replace '(?m)^   ', '').Replace('<x64-or-arm64>', $arch).Replace('<version>', $Version).
                Replace('<public-release-url>', "$site/releases/tag/v$Version").Replace('<A or B>', $phase).
                Replace('<A unsigned Store package or B Store>', $phase).Replace('* Asset or Store package:', "* Asset or Store package: $asset").
                Replace('* Expected SHA-256:', "* Expected SHA-256: $hash").Replace('| 1 | Not run | |', ($rows -join "`n"))
            $text | Set-Content -LiteralPath (Join-Path $folder.FullName "scout-$arch-$Version-report.md") -Encoding utf8NoBOM
        }
    }
}

function New-Listing([string]$Cache, [string]$Directory, [string]$Version, [datetimeoffset]$Published) {
    $export = Join-Path $Cache 'export.csv'
    if (!(Test-Path -LiteralPath $export -PathType Leaf)) { return }
    $file = Get-Item -LiteralPath $export
    if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $file.LastWriteTimeUtc -lt $Published.UtcDateTime) {
        throw 'Use a fresh, local export from the published submission. Do not use a link or an earlier export.'
    }
    $csv = Join-Path $Directory "store-submission\listing-imports\$Version\PodWin-$Version-listing-import.csv"
    & "$tools\New-StoreListingImport.ps1" -ExportPath $export -SubmissionDirectory (Join-Path $source 'store-submission') `
        -RequiredLocales $locales -OutputPath $csv | Out-Null
    [pscustomobject]@{ Path = $csv; Hash = Get-Sha256 $csv }
}

function Write-PartnerCenterGuide([string]$Directory, [string]$Version, [string]$UploadHash, $Listing) {
    $public = Join-Path $Directory 'public'
    [IO.File]::Copy((Join-Path $Directory 'expected-notes.md'), (Join-Path $public 'RELEASE-NOTES.md'))
    $docs = "$site/blob/v$Version/docs/distribution"
    $listings = if ($Listing) {
        @"
4. Check the prepared listing file
   Use this file only if the export is still current for this submission.
   In the results folder, open:
   $([IO.Path]::GetRelativePath($Directory, $Listing.Path))
   CSV SHA-256:
   $($Listing.Hash)
"@
    }
    else {
        @"
4. Store listings > Export listing
   Check the languages: $($locales -join ', ').
   Use Add/remove languages for missing listings, then export all of them.
   Save the untouched file as export.csv one level ABOVE results, beside
   assets. Do not resave it in Excel.
   Rerun Check-StoreRelease.cmd and press O. Keep your completed reports;
   each run makes blank ones. In the NEW START-HERE.txt, find the generated
   CSV path under step 4 and continue at step 5. Do not upload again.
"@
    }
    $guide = @"
PodWin $Version | Microsoft Store update
=======================================
GitHub release: $site/releases/tag/v$Version
This check does not submit to Microsoft or confirm Store certification.
Do not upload anything until both physical PCs pass Phase A.

Press O in the checker to open the results folder. If you are reading
this in public, go up one folder to reach the results.
Open public\RELEASE-NOTES.md for the verified GitHub notes and WACK
results. The listing CSV supplies the localized What's new text instead.

1. Before uploading: complete Phase A
   Open Phase-A in the results. Complete the x64 and ARM64 reports with a
   human watcher. For the matching test MSIX files, go up one level from
   results and open assets. WACK does not replace these tests.
   Read the full procedure before you start:
   $docs/physical-release-validation.rst

2. Open the existing product
   Sign in at https://partner.microsoft.com/dashboard
   Choose Apps and games > PodWin (Store ID 9P48Q1CXZ8KH).
   Under Product release, select Start update or resume the existing draft.
   Do not create a new product.

3. Packages
   Browse to results > public and upload only PodWin.msixupload.
   Never upload individual MSIX files, preflight builds, ZIPs or documents.
   Verified upload SHA-256:
   $UploadHash
   Wait for processing. Confirm the package name MightyB.PodWin, publisher
   display name MightyB, version $Version.0 and both x64 and ARM64.
   Stop on errors or a mismatch.
   Save and return to the submission overview.

$listings

5. Store listings > Import listings > Import .csv
   Select the generated CSV, never export.csv. Choose Open. If the import
   fails, select View errors. After any listing change, save a fresh export
   beside assets as export.csv and run the checker again.
   Check Description, What's new and features in every language preview.
   After acceptance and privacy review, record the exact CSV and SHA-256
   in a reviewed dev change. Never commit the export or raw reports.

6. Review and save each section
   Store listings: upload six current, privacy-reviewed screenshots.
   Pricing and availability: confirm Free, markets and schedule.
   Properties: confirm Developer tools, https://podwin.app and
   support@podwin.app. Verify https://podwin.app/privacy/ is live and
   explains how to remove retained data. Complete Age ratings (IARC).
   Paste the full runFullTrust justification where requested. Under
   Submission options, paste Notes for certification and review the
   publishing hold. Use the two labeled text blocks in the tagged listing:
   $docs/store-listing.md

7. Submit and follow up
   Resolve all errors first. Only the owner selects Submit for certification
   on the app overview page. Record the submission ID, upload hash and result.
   Once live in the Store, complete Phase-B on both PCs using the Store
   install. Review issue-317.txt before sharing any evidence.
"@
    $guide | Out-File -LiteralPath (Join-Path $public 'PARTNER-CENTER.txt') -Encoding utf8NoBOM -NoClobber
    [IO.File]::Copy((Join-Path $public 'PARTNER-CENTER.txt'), (Join-Path $Directory 'START-HERE.txt'))
}

function Wait-ForOwner([string]$Directory) {
    if (!$CommandWindow -or [Console]::IsInputRedirected) { return }
    Write-Host
    if (!$Directory) {
        Write-Host 'Press any key to close.'
        [void][Console]::ReadKey($true)
        return
    }
    Write-Host '[O] Open results in File Explorer    [Any other key] Close'
    if ([Console]::ReadKey($true).Key -eq 'O') {
        Invoke-Item -LiteralPath $Directory
    }
}

function Invoke-StoreReleaseCheck {
    $commit = git --no-pager rev-parse HEAD
    Assert-Checkout $commit
    $help = (gh attestation verify --help) -join "`n"
    foreach ($flag in '--source-ref', '--source-digest', '--signer-workflow', '--deny-self-hosted-runners', '--bundle', '--hostname') {
        if (!$help.Contains($flag)) { throw "Update GitHub CLI. Missing attestation option: $flag." }
    }
    $version = Get-ProductVersion
    $tag = "v$version"
    $promotion = Get-Promotion $commit
    $smoke = Get-Run 'build-and-test.yml' 'workflow_dispatch' 'main' $commit
    $null = Get-CheckedJobs $smoke @('Native UI smoke (x64)', 'Native UI smoke (arm64)')
    Write-Host "PodWin $tag - Microsoft Store"
    Write-Host "  Main          $commit"
    Write-Host "  Promotion     $promotion"
    Write-Host "  Hosted smoke  $($smoke.html_url)"
    $tagId = Get-TagObject $tag $commit
    $release = Get-Release $tag
    if (!$tagId) {
        if ((Get-Api 'git/ref/heads/main').object.sha -cne $commit) {
            throw 'The local commit differs from live main. Recheck the promotion before tagging.'
        }
        $dev = (Get-Api 'git/ref/heads/dev').object.sha
        if ((Get-Api "git/commits/$dev").tree.sha -cne (git --no-pager rev-parse 'HEAD^{tree}')) {
            throw 'Live dev and main have different source trees. Review outstanding work before tagging.'
        }
        $previous = @(gh api --hostname github.com --method GET "repos/$repo/actions/workflows/release.yml/runs?event=push&per_page=100" `
            --paginate --jq ".workflow_runs[] | select(.head_branch == `"$tag`") | .id")
        if ($previous.Count) { throw "Previous release run found for $tag. Do not recreate an aborted tag." }
        if ($release -or (git --no-pager for-each-ref '--format=%(refname)' "refs/tags/$tag")) {
            throw 'Release or local tag exists without the remote tag. Inspect it; do not recreate it.'
        }
        Write-Host
        Write-Host 'HOLD - No tag was created.'
        Write-Host 'Confirm the exact review, scope, language review and tagger identity.'
        Write-Host 'Owner only: after approval, run in PowerShell 7 from this checkout:'
        Write-Host $source
        Write-Host
        Write-Host "git tag -a $tag $commit -m `"PodWin $tag`" && git push --no-follow-tags origin refs/tags/${tag}:refs/tags/$tag"
        Wait-ForOwner
        return
    }
    $run = Get-Run 'release.yml' 'push' $tag $commit
    $wack = 'Certify the same-run Store upload with WACK / Validate final Store upload with WACK'
    $jobs = Get-CheckedJobs $run @('Validate release contract', 'Store package (x64)', 'Store package (arm64)',
        'Store multi-architecture upload', $wack, 'Attest the WACK-validated Store files', 'Attach guarded draft release')
    if (!$release) { throw "No matching release. Review $($run.html_url) and rerun this check." }
    $cache = Join-Path $env:LOCALAPPDATA "PodWin-Release\$tag-$commit-$($run.id)-$($run.run_attempt)"
    if ([IO.Path]::GetFullPath($cache).StartsWith("$source\", [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Release evidence must stay outside the checkout.'
    }
    Write-Host "  Release       $($run.html_url)"
    Write-Host
    Write-Host "Checking files and WACK reports (attempt $($run.run_attempt))..."
    $result = Test-ReleaseFiles $release $run ($jobs | Where-Object name -ceq $wack) $version $cache
    $proof = $result.Proof
    $directory = $result.Directory
    if (!$release.draft) {
        if (!$release.published_at) { throw 'No publication date. Inspect the release on GitHub.' }
        $public = Join-Path $directory 'public\PodWin.msixupload'
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $public))
        Receive-File "$site/releases/download/$tag/PodWin.msixupload" $public "sha256:$($proof.upload.sha256)"
    }
    Assert-Checkout $commit
    $current = Get-Run 'release.yml' 'push' $tag $commit
    if ($current.id -ne $run.id -or $current.run_attempt -ne $run.run_attempt -or
        (Get-TagObject $tag $commit) -cne $tagId -or
        ((Get-Release $tag) | ConvertTo-Json -Depth 5) -cne ($release | ConvertTo-Json -Depth 5)) {
        throw 'Release state changed during verification. Do not use these files. Rerun the check.'
    }
    # Save only the binding used for rechecking the ZIP, never a reusable pass flag.
    $record = Join-Path $cache 'verified-wack.json'
    if (!(Test-Path -LiteralPath $record)) {
        $metadata = $result.Artifact | Select-Object id,name,digest,expired,created_at,expires_at,workflow_run
        @{releaseId=$release.id;attempt=$run.run_attempt;artifact=$metadata} |
            ConvertTo-Json -Depth 6 | Out-File -LiteralPath $record -NoClobber -Encoding utf8NoBOM
    }
    if ($release.draft) {
        Write-Host
        Write-Host 'DRAFT ONLY - Files verified. Do not upload to Partner Center.'
        Write-Host 'Review the logs, release notes and private evidence:'
        Write-Host $directory
        Write-Host
        Write-Host 'Owner: publish on GitHub after review, then rerun this check.'
        Write-Host "$site/releases"
        Wait-ForOwner $directory
        return
    }
    Write-ReportTemplates $directory $version $proof
    $listing = New-Listing $cache $directory $version $release.published_at
    $receipt = Join-Path $directory 'issue-317.txt'
    @(
        "PodWin $tag | $site/releases/tag/$tag | $commit | $promotion"
        "Hosted smoke: $($smoke.html_url) | Release and WACK: $($run.html_url) attempt $($run.run_attempt)"
        "Verified PodWin.msixupload SHA-256: $($proof.upload.sha256)"
        foreach ($package in $proof.packages) { "$($package.architecture) WACK PASS; MSIX SHA-256: $($package.sha256)" }
        'ARM64 WACK is static on x64. Physical checks, listing acceptance and Store certification require separate evidence.'
        if ($listing) { "Prepared listing CSV (not proof of acceptance): SHA-256 $($listing.Hash)" }
    ) | Set-Content -LiteralPath $receipt -Encoding utf8NoBOM
    Write-PartnerCenterGuide $directory $version $proof.upload.sha256 $listing

    Write-Host
    Write-Host 'PUBLISHED ON GITHUB - Packages, upload, provenance and notes verified'
    Write-Host 'Private results folder (.. means one folder up):'
    Write-Host $directory
    Write-Host 'Open START-HERE.txt for the Partner Center steps.'
    Write-Host 'In public: PARTNER-CENTER.txt and RELEASE-NOTES.md are for reference.'
    Write-Host
    Write-Host '1. Phase A - Check both physical PCs with a watcher before upload'
    Write-Host '   Checklists start at Not run. ARM64 WACK is static on x64.'
    foreach ($package in $proof.packages | Sort-Object architecture -Descending) {
        $arch = $package.architecture
        Write-Host ('   {0,-6} Checklist   Phase-A\scout-{0}-{1}-report.md' -f $arch, $version)
        Write-Host "          Test MSIX   $([IO.Path]::GetRelativePath($directory, $package.releaseAsset.path))"
    }
    Write-Host
    Write-Host '2. Partner Center - Only after Phase A passes on both PCs'
    Write-Host "   Upload only: $([IO.Path]::GetRelativePath($directory, $public))"
    if ($listing) {
        Write-Host '   Review and import this CSV, not the export:'
        Write-Host "   $([IO.Path]::GetRelativePath($directory, $listing.Path))"
        Write-Host '   After acceptance and privacy review, record the exact CSV and SHA-256:'
        Write-Host "   $($listing.Hash)"
    }
    else {
        Write-Host '   After processing, save a fresh five-language export one folder up'
        Write-Host '   as ..\export.csv and rerun this check.'
    }
    Write-Host
    Write-Host '3. Phase B - After Store certification and publication'
    Write-Host '   Checklists: Phase-B\  (same filenames as Phase A)'
    Write-Host '   Review issue-317.txt before posting.'
    Wait-ForOwner $directory
}

if ($MyInvocation.InvocationName -ne '.') {
    Push-Location -LiteralPath $source
    try {
        try { gh auth status --active --hostname github.com *> $null }
        catch [System.Management.Automation.NativeCommandExitException] {
            throw 'GitHub login required. Sign in with gh auth login on github.com and try again.'
        }
        if ((gh api --hostname github.com --method GET user --jq .login) -cne 'swigerb') {
            throw 'STOP: use the repository owner account on github.com. No account was switched.'
        }
        Invoke-StoreReleaseCheck
    }
    finally { Pop-Location }
}
