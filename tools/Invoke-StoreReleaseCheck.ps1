#Requires -Version 7.4
<#
.SYNOPSIS
Checks the current PodWin Store release and prints the next owner action.
.DESCRIPTION
Run again after tagging, publishing and exporting the listings. Git and GitHub
are read-only. The standalone launcher keeps the handoff beside the launcher.
With localized CAPTIONS.txt files, prepare one Partner Center folder import.
Private verification evidence stays under LocalAppData. Nothing is submitted.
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
$shots = '01-containers-light.png', '02-container-logs-dark.png', '03-session-flyout-light.png',
    '04-images-light.png', '05-networks-light.png', '06-agentsandboxes-dark.png'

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
    if ((Get-Sha256 '.github\workflows\build-and-test.yml') -cne '46d78a6fc7160bebfa7a33600e04998e77713c56d56152afa7909478fd756a53') {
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

function Test-ReleaseFiles($Release, $Run, $Job, [string]$Version, [string]$Cache, [string]$Check) {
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
    [pscustomobject]@{ Proof = $proof; Artifact = $artifact }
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
            $report = Join-Path $folder.FullName "scout-$arch-$Version-report.md"
            if (!(Test-Path -LiteralPath $report -PathType Leaf)) {
                $text | Out-File -LiteralPath $report -Encoding utf8NoBOM -NoClobber
            }
        }
    }
}

function Get-DesktopRow($Rows, [string]$Field, [int]$Id, [string]$Type) {
    $row = @($Rows | Where-Object { $_.Field -eq $Field -or $_.ID -eq "$Id" })
    if ($row.Count -ne 1 -or $row[0].Field -cne $Field -or $row[0].ID -cne "$Id" -or
        $row[0].'Type (Type)' -cne $Type) {
        throw "Expected exactly one $Field row with ID $Id and type '$Type'. Check the Partner Center export."
    }
    $row[0]
}

function New-ListingFolder([string]$Screenshots, [string]$Folder, [string]$Name, $Rows) {
    $images = foreach ($slot in 1..$shots.Count) {
        Get-DesktopRow $Rows "DesktopScreenshot$slot" (99 + $slot) 'Relative path (or URL to file in Partner Center)'
    }
    $captions = foreach ($slot in 1..$shots.Count) {
        Get-DesktopRow $Rows "DesktopScreenshotCaption$slot" (149 + $slot) 'Text'
    }
    [void][IO.Directory]::CreateDirectory($Folder)
    $matching = $true
    foreach ($locale in $locales) {
        $column = if ($images[0].PSObject.Properties[$locale]) { $locale } else { $locale.Split('-')[0] }
        $path = "$Screenshots\$locale\CAPTIONS.txt"
        foreach ($item in $Screenshots, "$Screenshots\$locale", $path) {
            if ((Get-Item -LiteralPath $item -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
                throw "Use local screenshot files, not links: $item"
            }
        }
        $lines = @([IO.File]::ReadAllLines($path, [Text.UTF8Encoding]::new($false, $true)) |
            Where-Object { ![string]::IsNullOrWhiteSpace($_) })
        if ($lines.Count -ne 2 * $shots.Count) { throw "Expected six PNG names and six captions in $path." }
        for ($i = 0; $i -lt $shots.Count; $i++) {
            $file = $shots[$i]
            $caption = $lines[2 * $i + 1].Trim()
            if ($lines[2 * $i] -cne $file -or $caption.Length -gt 200 -or $caption -match '\p{Cc}') {
                throw "Check $file in $path. Use the numbered filename and one caption of 1-200 characters."
            }
            $png = Get-Item -LiteralPath "$Screenshots\$locale\$file" -Force
            if ($png.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $png.Length -gt 50000000) {
                throw "Expected a local PNG of at most 50 MB: $($png.FullName)"
            }
            $copy = Join-Path $Folder "$locale-$file"
            [IO.File]::Copy($png.FullName, $copy)
            $image = [Drawing.Image]::FromFile($copy)
            try {
                if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                    $image.Width -lt 1366 -or $image.Height -lt 768) {
                    throw "Expected a PNG of at least 1366 x 768: $($png.FullName)"
                }
            }
            finally { $image.Dispose() }
            # Partner Center exports URLs, not image hashes. Only the owner can confirm the previews.
            if ($images[$i].$column -notmatch '^https://' -or $captions[$i].$column -cne $caption) { $matching = $false }
            # The portal expects a slash-separated path including the selected root folder.
            $images[$i].$column = "ListingImport/$locale-$file"
            $captions[$i].$column = $caption
        }
    }
    $csv = ($Rows | ConvertTo-Csv -UseQuotes AsNeeded) -join "`r`n"
    [IO.File]::WriteAllText((Join-Path $Folder $Name), $csv, [Text.UTF8Encoding]::new($true))
    $matching
}

function New-Listing([string]$Directory, [string]$Stage, [string]$Version, [datetimeoffset]$Published) {
    $export = Join-Path $Directory 'export.csv'
    if (!(Test-Path -LiteralPath $export -PathType Leaf)) { return }
    $file = Get-Item -LiteralPath $export
    if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $file.LastWriteTimeUtc -lt $Published.UtcDateTime) {
        throw 'Use a fresh, local export from the published submission. Do not use a link or an earlier export.'
    }
    $exportHash = Get-Sha256 $export
    $name = "PodWin-$Version-listing-import.csv"
    $pending = Join-Path $Stage $name
    & "$tools\New-StoreListingImport.ps1" -ExportPath $export -SubmissionDirectory (Join-Path $source 'store-submission') `
        -RequiredLocales $locales -OutputPath $pending | Out-Null
    $hash = Get-Sha256 $pending
    $rows = @(ConvertFrom-Csv -InputObject ([IO.File]::ReadAllText($pending)))
    $screenshots = Join-Path $Directory 'Screenshots'
    if ($locales | Where-Object { Test-Path -LiteralPath "$screenshots\$_\CAPTIONS.txt" }) {
        $matching = New-ListingFolder $screenshots "$Stage\ListingImport" $name $rows
        [IO.File]::Delete($pending)
        return [pscustomobject]@{
            Folder = $true
            Path = Join-Path $Directory 'ListingImport'
            Hash = Get-Sha256 "$Stage\ListingImport\$name"
            ExportHash = $exportHash
            ReviewOnly = $matching -and $hash -ceq $exportHash
        }
    }
    # The text generator preserves image references. Captions alone aren't screenshots.
    $screens = @($rows | Where-Object Field -match '^DesktopScreenshot[0-9]+$')
    $missing = foreach ($locale in $locales) {
        $language = $locale.Split('-')[0]
        if (!($screens | Where-Object {
            $column = $_.PSObject.Properties[$locale] ?? $_.PSObject.Properties[$language]
            ![string]::IsNullOrWhiteSpace($column.Value)
        })) {
            $locale
        }
    }
    if ((Get-Sha256 $export) -cne $exportHash) { throw 'export.csv changed. Run the checker again.' }
    if ($hash -ceq $exportHash) { [IO.File]::Delete($pending) }
    [pscustomobject]@{
        Folder = $false
        Path = if ($hash -cne $exportHash) { Join-Path $Directory $name }
        Hash = $hash
        ExportHash = $exportHash
        Missing = @($missing)
    }
}

function Write-PartnerCenterGuide([string]$Stage, [string]$Directory, [string]$Version, $Listing) {
    $launcher = Join-Path $PSScriptRoot 'Check-StoreRelease.cmd'
    $export = Join-Path $Directory 'export.csv'
    $rerun = @"
   Save the untouched export beside START-HERE.txt:
$export

   Run this file, press O and reopen START-HERE.txt:
$launcher
"@
    $listings = if ($Listing -and $Listing.Folder) {
        if ($Listing.ReviewOnly) {
            '3. The text and captions match. All 30 images have links. Check the previews.'
            '   Skip the import if the images are current. To replace them, use:'
        }
        else {
            '3. This replaces Desktop images 01-06 and captions in all five languages.'
        }
        '   If you edited other fields since exporting, export again and rerun first.'
        '   Store listings > Import listings > Import folder'
        '   Select this folder, not the CSV inside it:'
        $Listing.Path
    }
    elseif ($Listing -and !$Listing.Path) {
        '3. No import needed. All five listing texts match the export.'
    }
    elseif ($Listing) {
        @"
3. Store listings > Import listings > Import .csv
   If the export is current, paste this path into File name and select Open:
$($Listing.Path)
   Check all five previews, including What's new.
"@
    }
    else {
        @"
3. Store listings > Export listing
   Check $($locales -join ', ').
$rerun
"@
    }
    $screens = if ($Listing -and $Listing.Folder) {
        '   Preview all five languages, including English. Use View errors if needed.'
        "   Check images 01-06, captions, descriptions, features and What's new."
    }
    elseif ($Listing -and $Listing.Missing.Count) {
        "   No Desktop screenshots in the export: $($Listing.Missing -join ', ')."
        '   Each listing needs at least one image. Add PNGs 01-06 in order and save.'
        foreach ($locale in $Listing.Missing) { "$Directory\Screenshots\$locale" }
    }
    else {
        '   Each language needs at least one Desktop screenshot.'
        '   Use the matching language folder for any missing images:'
        "$Directory\Screenshots"
    }
    $certification = "$site/blob/v$Version/docs/distribution/store-listing.md"
    $fields = "$Directory\paste-ready\runFullTrust.txt", "$Directory\paste-ready\certification-notes.txt"
    if ([IO.File]::Exists($fields[0]) -and [IO.File]::Exists($fields[1])) {
        $reference = [IO.File]::ReadAllText("$source\docs\distribution\store-listing.md").ReplaceLineEndings()
        foreach ($field in $fields) {
            $text = [IO.File]::ReadAllText($field).ReplaceLineEndings().Trim()
            if (!$text -or !$reference.Contains($text)) { throw "Check $field against the tagged Store listing." }
        }
        $certification = $fields -join "`r`n"
    }
    $guide = @"
PodWin $Version | Partner Center > Apps and games > PodWin
https://partner.microsoft.com/dashboard
Package already validated? Skip to step 3.

1. Before uploading, pass both Phase A checks (x64 and ARM64) with a watcher.
$Directory\Phase-A

2. Product release > Start update > Packages
   ONLY UPLOAD THE FILE ENDING IN ".msixupload" FROM THE PUBLIC FOLDER.
$Directory\public\PodWin.msixupload
   Confirm MightyB.PodWin $Version.0, x64 and ARM64. Select Save.

$($listings -join "`r`n")

4. Review Store listings > Screenshots > Desktop
$($screens -join "`r`n")
   Check that all five listings say Complete.

5. Confirm Phase A passed, then check pricing, availability, privacy and ratings.
   Copy the runFullTrust justification and Notes for certification from:
$certification
   Check Submission options, then select Submit for certification.

6. Once the update is live, check both Store installs using Phase-B:
$Directory\Phase-B
"@
    if ($Listing) {
        $guide += "`r`n`r`nTo refresh this check, export the current listings again.`r`n$rerun"
    }
    $guide | Out-File -LiteralPath (Join-Path $Stage 'START-HERE.txt') -Encoding utf8NoBOM -NoClobber
    # Keep the owner's profile name out of the public copy. Windows expands these paths in file dialogs.
    $guide.Replace($env:LOCALAPPDATA, '%LOCALAPPDATA%').Replace($env:USERPROFILE, '%USERPROFILE%') |
        Out-File -LiteralPath (Join-Path $Stage 'public\PARTNER-CENTER.txt') -Encoding utf8NoBOM -NoClobber
}

function Wait-ForOwner([string]$Directory) {
    if (!$CommandWindow -or [Console]::IsInputRedirected) { return }
    Write-Host
    if (!$Directory) {
        Write-Host 'Press any key to close.'
        [void][Console]::ReadKey($true)
        return
    }
    Write-Host '[O] Open this folder in File Explorer    [Any other key] Close'
    if ([Console]::ReadKey($true).Key -eq 'O') {
        Invoke-Item -LiteralPath $Directory
    }
}

function Publish-HandoffFile([string]$Stage, [string]$Directory, [string]$Cache, [string]$Name) {
    $pending = Join-Path $Stage $Name
    $target = Join-Path $Directory $Name
    if (Test-Path -LiteralPath $target -PathType Leaf) {
        $hash = Get-Sha256 $target
        if ([IO.File]::Exists($pending) -and (Get-Sha256 $pending) -ceq $hash) { return }
        # Keep earlier imports and annotated copies private, not selectable as the current CSV.
        $archive = [IO.Directory]::CreateDirectory((Join-Path $Cache 'History'))
        $copy = Join-Path $archive.FullName "$hash-$([IO.Path]::GetFileName($target))"
        if (![IO.File]::Exists($copy)) { [IO.File]::Copy($target, $copy) }
        if ((Get-Sha256 $copy) -cne $hash -or (Get-Sha256 $target) -cne $hash) {
            throw "The previous file changed. Review $target before retrying."
        }
        if (![IO.File]::Exists($pending)) {
            [IO.File]::Delete($target)
            return
        }
    }
    if ([IO.File]::Exists($pending)) { [IO.File]::Move($pending, $target, $true) }
}

function Publish-ListingFolder([string]$Stage, [string]$Directory, [string]$Cache, [string]$Name) {
    $target = Join-Path $Directory 'ListingImport'
    $ready = [IO.Directory]::Exists("$Stage\ListingImport")
    $files = foreach ($locale in $locales) { foreach ($file in $shots) { "$locale-$file" } }
    if (Test-Path -LiteralPath $target) {
        # Import folder sends every file. Never include or discard unrelated owner files.
        $folder = Get-Item -LiteralPath $target -Force
        if (!$folder.PSIsContainer -or $folder.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw "Expected a local folder: $target"
        }
        foreach ($item in Get-ChildItem -LiteralPath $target -Force) {
            if ($item.PSIsContainer -or $item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
                ($item.Name -cne $Name -and $item.Name -cnotin $files)) {
                throw "Move the unexpected item out of ListingImport before continuing: $($item.Name)"
            }
        }
    }
    elseif (!$ready) { return }
    else { [void][IO.Directory]::CreateDirectory($target) }
    foreach ($file in $files + $Name) {
        Publish-HandoffFile $Stage $Directory $Cache "ListingImport\$file"
    }
    if (!$ready) { [IO.Directory]::Delete($target) }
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
    $directory = if ($source -eq (Join-Path $PSScriptRoot 'PodWin')) { $PSScriptRoot } else { $cache }
    [void][IO.Directory]::CreateDirectory($cache)
    $lock = [IO.File]::Open((Join-Path $cache 'checker.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    $saved = Join-Path $cache 'Evidence'
    $stage = $null
    try {
        $stage = (New-Item -ItemType Directory -Path (Join-Path $cache ([guid]::NewGuid().ToString('N')))).FullName
        $evidence = [IO.Directory]::CreateDirectory((Join-Path $stage 'Evidence')).FullName
        $result = Test-ReleaseFiles $release $run ($jobs | Where-Object name -ceq $wack) $version $cache $evidence
        $proof = $result.Proof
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
        if (![IO.Directory]::Exists($saved)) { [IO.Directory]::Move($evidence, $saved) }
        else {
            foreach ($file in Get-ChildItem -LiteralPath $evidence -File) {
                if ((Get-Sha256 (Join-Path $saved $file.Name)) -cne (Get-Sha256 $file.FullName)) {
                    throw "Saved evidence differs: $($file.Name). Review $saved before retrying."
                }
            }
        }
        if (!$release.draft) {
            $listing = New-Listing $directory $stage $version $release.published_at
            $receipt = Join-Path $stage 'issue-317.txt'
            @(
                "PodWin $tag | $site/releases/tag/$tag | $commit | $promotion"
                "Hosted smoke: $($smoke.html_url) | Release and WACK: $($run.html_url) attempt $($run.run_attempt)"
                "Verified PodWin.msixupload SHA-256: $($proof.upload.sha256)"
                foreach ($package in $proof.packages) { "$($package.architecture) WACK PASS; MSIX SHA-256: $($package.sha256)" }
                'ARM64 WACK is static on x64. Physical checks, listing acceptance and Store certification require separate evidence.'
                if ($listing -and $listing.Folder) { "Prepared ListingImport CSV for 30 PNGs (not proof of acceptance): SHA-256 $($listing.Hash)" }
                elseif ($listing -and $listing.Path) { "Prepared listing CSV (not proof of acceptance): SHA-256 $($listing.Hash)" }
                elseif ($listing) { 'Exported listing text matches all five languages. No new import prepared.' }
            ) | Out-File -LiteralPath $receipt -Encoding utf8NoBOM -NoClobber
            [void][IO.Directory]::CreateDirectory((Join-Path $stage 'public'))
            [IO.File]::Copy((Join-Path $saved 'expected-notes.md'), (Join-Path $stage 'public\RELEASE-NOTES.md'))
            Write-PartnerCenterGuide $stage $directory $version $listing
            Write-ReportTemplates $directory $version $proof
            if ($listing -and (Get-Sha256 "$directory\export.csv") -cne $listing.ExportHash) {
                throw 'export.csv changed. Run the checker again.'
            }
            Publish-ListingFolder $stage $directory $cache "PodWin-$version-listing-import.csv"
            foreach ($name in 'public\RELEASE-NOTES.md', 'issue-317.txt', "PodWin-$version-listing-import.csv",
                'public\PARTNER-CENTER.txt', 'START-HERE.txt') {
                Publish-HandoffFile $stage $directory $cache $name
            }
        }
    }
    finally {
        $lock.Dispose()
        if ($stage) { [IO.Directory]::Delete($stage, $true) }
    }
    if ($release.draft) {
        Write-Host
        Write-Host 'DRAFT ONLY - Files verified. Do not upload to Partner Center.'
        Write-Host 'Review the logs, release notes and private evidence:'
        Write-Host $saved
        Write-Host
        Write-Host 'Owner: publish on GitHub after review, then rerun this check.'
        Write-Host "$site/releases"
        Wait-ForOwner $saved
        return
    }

    Write-Host
    Write-Host 'PUBLISHED ON GITHUB - Packages, upload, provenance and notes verified'
    Write-Host 'Open START-HERE.txt in this folder for full paths:'
    Write-Host $directory
    Write-Host
    if ($listing -and $listing.Folder) {
        if ($listing.ReviewOnly) {
            Write-Host 'All 30 image links and matching captions found. Check the previews.'
            Write-Host 'Skip the import if the images are current.'
        }
        else {
            Write-Host 'Ready: 30 Desktop screenshots and captions, including English.'
            Write-Host 'Store listings > Import listings > Import folder'
            Write-Host $listing.Path
        }
    }
    elseif ($listing -and !$listing.Path) {
        Write-Host 'No import needed. The listing text matches in all five languages.'
    }
    elseif ($listing) {
        Write-Host 'Listing CSV ready. In Partner Center, choose Import listings > Import .csv.'
        Write-Host "Select $([IO.Path]::GetFileName($listing.Path)) beside START-HERE.txt."
    }
    else {
        Write-Host 'Before upload: pass both Phase-A checks (x64 and ARM64).'
        Write-Host 'Upload only: public\PodWin.msixupload'
        Write-Host 'Release notes: public\RELEASE-NOTES.md'
        Write-Host 'Save export.csv beside START-HERE.txt, then run the checker again.'
    }
    if ($listing -and $listing.Folder) {
        Write-Host 'Review all five listings before submitting for certification.'
    }
    elseif ($listing -and $listing.Missing.Count) {
        Write-Host "No Desktop screenshots in export: $($listing.Missing -join ', ')"
        $needed = @($listing.Missing | Where-Object {
            ![IO.Directory]::Exists("$directory\Screenshots\$_") -or
                !(Get-ChildItem -LiteralPath "$directory\Screenshots\$_" -File -Filter '*.png')
        })
        if ($needed.Count) {
            Write-Host "No local PNGs for: $($needed -join ', ')."
            Write-Host 'Prepare screenshots first. See docs\distribution\release-runbook.rst.'
        }
        else {
            Write-Host 'Add the matching PNGs from Screenshots to each missing listing and save.'
        }
    }
    else {
        Write-Host 'Check Desktop screenshots for every language in Store listings.'
    }
    Write-Host 'After Store publication: complete Phase-B on both PCs.'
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
