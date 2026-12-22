[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Repository,

    [Parameter(Mandatory)]
    [string]$Tag,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string]$ExpectedCommit,

    [Parameter(Mandatory)]
    [string]$AssetDirectory,

    [Parameter(Mandatory)]
    [string]$NotesFile,

    [string]$GhCommand = 'gh'
)

$ErrorActionPreference = 'Stop'

if ($Repository -cnotmatch '^[^/]+/[^/]+$') { throw "Invalid repository: $Repository" }
if (-not (Test-Path -LiteralPath $AssetDirectory -PathType Container)) {
    throw "Asset directory not found: $AssetDirectory"
}
if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) {
    throw "Release notes file not found: $NotesFile"
}
$tagPath = [uri]::EscapeDataString($Tag)
$files = @(Get-ChildItem -LiteralPath $AssetDirectory -File | Sort-Object Name)
if (-not $files.Count) { throw 'No verified release assets.' }
$notes = Get-Content -LiteralPath $NotesFile -Raw
if ([string]::IsNullOrWhiteSpace($notes)) { throw 'Release notes are empty.' }

function Invoke-Gh {
    param([Parameter(ValueFromRemainingArguments)][string[]]$Arguments)

    $output = & $GhCommand @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "GitHub API command failed: $($Arguments -join ' ')"
    }
    return $output
}

function ConvertTo-JsonLines {
    param([object[]]$Lines)

    return @($Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { $_ | ConvertFrom-Json })
}

function Assert-TagCommit {
    $ref = @(Invoke-Gh 'api' "repos/$Repository/git/ref/tags/$tagPath") -join "`n" | ConvertFrom-Json
    $target = $ref.object
    if ($target.type -ceq 'tag' -and $target.sha -cmatch '^[0-9a-f]{40}$') {
        $annotated = @(Invoke-Gh 'api' "repos/$Repository/git/tags/$($target.sha)") -join "`n" | ConvertFrom-Json
        $target = $annotated.object
    }
    if ($ref.ref -cne "refs/tags/$Tag" -or $target.type -cne 'commit' -or $target.sha -cne $ExpectedCommit) {
        throw 'The release tag does not point to the checked-out commit.'
    }
}

function Get-ReleaseById {
    param([long]$Id)

    $text = @(Invoke-Gh 'api' "repos/$Repository/releases/$Id") -join "`n"
    if ([string]::IsNullOrWhiteSpace($text)) { throw "Release $Id returned no state." }
    $release = $text | ConvertFrom-Json
    if ([long]$release.id -ne $Id) { throw "Release-state ID mismatch: expected $Id." }
    return $release
}

function Assert-DraftForTag {
    param([long]$Id)

    Assert-TagCommit
    $release = Get-ReleaseById -Id $Id
    if ($release.draft -isnot [bool] -or -not $release.draft) { throw 'Refusing to modify a published release.' }
    if ($release.tag_name -cne $Tag) { throw 'The expected draft changed tags.' }
    if (([string]$release.body).ReplaceLineEndings().TrimEnd("`n", "`r") -cne
        $notes.ReplaceLineEndings().TrimEnd("`n", "`r")) {
        throw 'The draft body differs from the verified release notes. Review the draft before retrying.'
    }
    if ($release.assets -isnot [array] -or @($release.assets | Where-Object { $_.name -cnotin $files.Name }).Count) {
        throw 'The draft has missing asset metadata or an unexpected asset. Review the draft before retrying.'
    }
    return $release
}

Assert-TagCommit
$owner, $name = $Repository.Split('/', 2)
$releaseList = ConvertTo-JsonLines @(Invoke-Gh 'api' `
    "repos/$Repository/releases?per_page=100" '--paginate' `
    '--jq' '.[] | {id, tag_name, draft} | @json')
$graphqlList = ConvertTo-JsonLines @(Invoke-Gh 'api' 'graphql' '--paginate' `
    '-F' "owner=$owner" '-F' "name=$name" '-f' 'query=query($owner:String!, $name:String!, $endCursor:String) {
  repository(owner:$owner, name:$name) {
    releases(first:100, after:$endCursor, orderBy:{field:CREATED_AT, direction:DESC}) {
      nodes { databaseId tagName isDraft }
      pageInfo { hasNextPage endCursor }
    }
  }
}' '--jq' '.data.repository.releases.nodes[] | {id:.databaseId, tag_name:.tagName, draft:.isDraft} | @json')

$restMatches = @($releaseList | Where-Object { $_.tag_name -ceq $Tag })
$graphqlMatches = @($graphqlList | Where-Object { $_.tag_name -ceq $Tag })
if ($restMatches.Count -gt 1 -or $graphqlMatches.Count -gt 1) {
    throw 'Ambiguous release state.'
}
if ($restMatches.Count -eq 1 -and $graphqlMatches.Count -eq 1 -and
    [long]$restMatches[0].id -ne [long]$graphqlMatches[0].id) {
    throw 'REST and GraphQL release discovery disagree.'
}

$discovered = @($restMatches + $graphqlMatches)
if ($discovered.Count -gt 0) {
    if (@($discovered | Where-Object { -not $_.draft }).Count -gt 0) {
        throw 'Refusing to modify a published release.'
    }
    $releaseId = [long]$discovered[0].id
    $null = Assert-DraftForTag -Id $releaseId
}
else {
    Assert-TagCommit
    $prerelease = $Tag.Split('+')[0].Contains('-')
    $createdText = @(Invoke-Gh 'api' '-X' 'POST' "repos/$Repository/releases" `
        '-f' "tag_name=$Tag" '-f' "name=PodWin $Tag" '-F' "body=@$NotesFile" `
        '-F' 'draft=true' '-F' "prerelease=$($prerelease.ToString().ToLowerInvariant())") -join "`n"
    $created = $createdText | ConvertFrom-Json
    if (-not $created.id -or [long]$created.id -le 0) { throw 'Draft creation returned no numeric ID.' }
    $releaseId = [long]$created.id
}

foreach ($file in $files) {
    $release = Assert-DraftForTag -Id $releaseId
    $existing = @($release.assets | Where-Object { $_.name -ceq $file.Name })
    if ($existing.Count -gt 1) { throw 'Ambiguous draft asset name.' }
    if ($existing.Count -eq 1) {
        $null = Invoke-Gh 'api' '-X' 'DELETE' "repos/$Repository/releases/assets/$($existing[0].id)"
    }
    $null = Assert-DraftForTag -Id $releaseId
    $encodedName = [uri]::EscapeDataString($file.Name)
    $uploadUrl = "https://uploads.github.com/repos/$Repository/releases/$releaseId/assets?name=$encodedName"
    $null = Invoke-Gh 'api' '-X' 'POST' $uploadUrl `
        '-H' 'Content-Type: application/octet-stream' '--input' $file.FullName
}

$null = Assert-DraftForTag -Id $releaseId
