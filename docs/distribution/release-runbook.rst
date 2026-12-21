Release runbook
===============

Every step is an **Owner action**. Agents must not create tags, publish
releases, change repository visibility, or submit to Partner Center.

Release from another PC
-----------------------

Use this checklist for `issue 317 <https://github.com/swigerb/PodWin/issues/317>`_.
You can verify both packages and submit from one Windows PC. You still need
separate physical x64 and ARM64 reports. You do not need to build, sign,
install PodWin or run WACK on the submission PC.

**Stop before tagging** until the reviewed Store-only workflow is on
``main``. A review branch is not a release target. Confirm that normal CI
also respects the Store-only restriction before any promotion or dispatch.
Never submit the **Build and test** artifact, a local rebuild or an individual
MSIX. Only the verified **Release** asset ``PodWin.msixupload`` qualifies.

1. Identify the approved source
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Use Git for Windows, PowerShell 7.4 or later and GitHub CLI with
``gh attestation verify``. Sign in as the repository owner. Keep the same
PowerShell window throughout. Use a fresh local folder outside OneDrive;
stop at any error, missing input or mismatch.

.. code-block:: powershell

   $ErrorActionPreference = 'Stop'
   $PSNativeCommandUseErrorActionPreference = $true
   $repo = 'swigerb/PodWin'
   $version = '1.6.0'
   $tag = "v$version"
   $storeVersion = "$version.0"
   $work = Join-Path $env:LOCALAPPDATA ("PodWin-release-" + [guid]::NewGuid().ToString('N'))
   $src = Join-Path $work 'source'
   $assets = Join-Path $work 'assets'
   $wack = Join-Path $work 'wack'
   New-Item -ItemType Directory -Path $assets
   gh api user --jq .login
   git clone -c core.autocrlf=true --branch main "https://github.com/$repo.git" $src
   Set-Location -LiteralPath $src
   $sha = Read-Host 'Approved 40-character main commit from the promotion record'
   if ($sha -cnotmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $sha -or
       (git status --porcelain)) { throw 'Not the clean, approved main commit' }
   git --no-pager log -1 --oneline
   git ls-remote origin refs/heads/main "refs/tags/$tag" "refs/tags/$tag^{}"

Check that the account shown is the owner and the remote ``main`` SHA
matches the approval. Confirm the exact-head
review, promotion and x64 and ARM64 hosted results. Check the version in
``Directory.Build.props``, the matching four-part manifest version with
revision zero, the curated release notes and the five listing texts. Record
the language review status. Resolve the release scope of
`saved-image Load <https://github.com/swigerb/PodWin/issues/150>`_ explicitly;
do not infer availability from a fake test or RC sign-off.

2. Start or locate the release run
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Inspect ``.github\workflows\release.yml`` at that commit. Expect only
``validate``, ``store``, ``store-upload``, ``wack``, ``provenance`` and
``draft``. **Stop** if an installer or updater signing job would run.

* No tag: only after lifting the release hold, check the approved project
  tagger identity. As owner, type ``git tag -a $tag $sha -m "PodWin $tag"``.
  Compare ``git rev-parse "refs/tags/${tag}^{commit}"`` with ``$sha``.
  Only if they match, type
  ``git push --no-follow-tags origin "refs/tags/${tag}:refs/tags/${tag}"``.
  Pushing that tag starts **Actions > Release** automatically.
* Existing tag: do not move or recreate it. Verify the commit (use the
  peeled ``^{}`` line for an annotated tag). Resume only the matching run.

In **Actions > Release**, open the tag push. Copy the numeric ID from
``/actions/runs/<ID>``. Check every job, including both Store architectures,
same-run WACK and public provenance. Save the evidence before its 14-day
retention expires. A separately dispatched WACK run cannot replace it.

.. code-block:: powershell

   $id = Read-Host 'Release run ID'
   if ($id -notmatch '^\d+$') { throw 'Expected a numeric run ID' }
   $run = gh api "repos/$repo/actions/runs/$id" | ConvertFrom-Json
   if ($run.path -cne '.github/workflows/release.yml' -or $run.event -cne 'push' -or
       $run.head_branch -cne $tag -or $run.head_sha -cne $sha -or
       $run.conclusion -cne 'success') { throw 'Not the successful release run' }
   gh run download $id --repo $repo --name wack-evidence --dir $wack
   $assets

3. Verify the draft before publishing
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

In **GitHub > Releases**, open the matching draft as owner. Save the six
attached files listed in **Review the draft** below in the printed assets
folder. Do not download the automatic source archives into it. Keep the
WACK files separate. Check the asset names, checksums and provenance:

.. code-block:: powershell

   $packages = @("PodWin.App_${storeVersion}_x64.msix", "PodWin.App_${storeVersion}_arm64.msix")
   $files = $packages + 'PodWin.msixupload'
   $expected = $files + @('SHA256SUMS-store.txt','provenance.sigstore.json','SHA256SUMS-provenance.txt')
   if (Compare-Object $expected @(Get-ChildItem -LiteralPath $assets -Force -Name) -CaseSensitive) {
       throw 'Wrong asset set'
   }
   function Assert-Checksums($list, $names) {
       $lines = foreach ($name in $names) {
           $hash = (Get-FileHash -LiteralPath (Join-Path $assets $name) -Algorithm SHA256).Hash
           "$($hash.ToLowerInvariant())  $name"
       }
       if (Compare-Object @($lines) @(Get-Content -LiteralPath (Join-Path $assets $list)) -CaseSensitive) {
           throw "Mismatch: $list"
       }
   }
   Assert-Checksums 'SHA256SUMS-store.txt' $files
   Assert-Checksums 'SHA256SUMS-provenance.txt' 'provenance.sigstore.json'
   foreach ($name in $files) {
       gh attestation verify (Join-Path $assets $name) --repo $repo `
           --bundle (Join-Path $assets 'provenance.sigstore.json') `
           --signer-workflow "$repo/.github/workflows/release.yml" `
           --source-ref "refs/tags/$tag" --source-digest $sha
   }

Run the tagged scripts on the same files. They check the upload and
existing WACK evidence; they do not execute the kit.

.. code-block:: powershell

   $upload = Join-Path $assets 'PodWin.msixupload'
   $checked = Join-Path $work 'verified'
   $notes = Join-Path $work 'expected-notes.md'
   .\tools\Test-StoreUpload.ps1 -Upload $upload -Version $storeVersion `
       -OutputDirectory $checked -ReleaseAssetsDirectory $assets `
       -ChecksumsFile (Join-Path $assets 'SHA256SUMS-store.txt') -SourceRoot $src
   .\tools\Test-WackEvidence.ps1 -EvidenceDirectory $wack -UploadPath $upload `
       -StorePackageDirectory $assets -RunUrl $run.html_url `
       -InputNotesFile (Join-Path $src "release-notes\$version.md") -OutputNotesFile $notes
   Get-Content -LiteralPath (Join-Path $checked 'upload-verification.json')
   Get-Content -LiteralPath $notes

* Require ``PASS``, one unsigned bundle, reserved identity ``MightyB.PodWin``
  and publisher, the expected version, and exactly one x64 and one ARM64
  application. Both inner package hashes must match their release assets.
* Keep ``wack-summary.json``, ``x64-wack.xml``, ``arm64-wack.xml`` and the
  verification JSON privately. Inspect both reports: matching app and
  version, ``PARTIAL_RUN=FALSE``, ``OVERALL_RESULT=PASS``, no unapproved
  failures or cleanup errors. Check optional findings against the
  `Store submission runbook <store-submission-runbook.rst>`_.
  ARM64 WACK is static on x64, not a native launch.
* Match the draft body to the generated notes, including all three hashes
  and the run URL. Review the logs and prerelease flag. On a discrepancy,
  leave the draft unpublished. Do not edit a verdict into the notes.

4. Publish and check the unsigned release
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Recheck the tag, then choose **Publish release** in GitHub. If resuming a
published release, verify its assets as above without republishing. Download
the public upload to a separate folder. Compare its SHA-256 from
``Get-FileHash`` with the verified draft; stop on a mismatch. Record the public URL,
commit, run URL and attempt, upload hash and both package hashes in issue 317.

Run **Phase A** of `physical validation <physical-release-validation.rst>`_
before submission. Give each watcher the matching public MSIX, SHA-256,
version, expected Windows and WSLc versions and that procedure. Follow its
separate x64 and ARM64 tracks with a fresh baseline, approved disposable
fixtures and explicit consent at each step. Stop on existing owned state,
IT policy blocks or unknown outcomes. Record real Enter and paste separately.
Keep two reports; do not count an earlier preflight as either one.

5. Upload first, then export all five listings
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

In `Partner Center <https://partner.microsoft.com/dashboard>`_, open
**Apps and games > PodWin** (Store ID ``9P48Q1CXZ8KH``). Start the update
submission. In **Packages**, upload only the checked ``PodWin.msixupload``.
Wait for processing. Verify the identity, version and architectures.
In **Store listings**, confirm English (United States), German (Germany),
Spanish (Spain), French (France) and Japanese (Japan). Add missing listings
before choosing **Export listings**. Save this new export as ``export.csv``
in ``$work``. Do not open and re-save it in Excel.

.. code-block:: powershell

   $export = Join-Path $work 'export.csv'
   $csv = Join-Path $work "PodWin-$version-listing-import.csv"
   if (Test-Path -LiteralPath $csv) { throw 'Move the earlier import aside first' }
   $headers = (Import-Csv -LiteralPath $export | Select-Object -First 1).PSObject.Properties.Name
   $languages = @($headers | Select-Object -Skip 4 | ForEach-Object { ($_ -split '-')[0] })
   if (Compare-Object @('en','de','es','fr','ja') $languages) { throw 'Recheck the five listings' }
   .\tools\New-StoreListingImport.ps1 -ExportPath $export `
       -SubmissionDirectory (Join-Path $src 'store-submission') -OutputPath $csv
   Get-FileHash -LiteralPath $csv -Algorithm SHA256

6. Record the accepted file and submit
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Choose **Import listings > Import .csv** and select the generated file, not
the export. Check **View errors** and review Description, What's new and
features in all five languages. If anything changes, export again and
regenerate. Do not hand-edit an import.

After acceptance, copy the **exact imported bytes** into
``store-submission\listing-imports\<version>\`` in a clean ``dev`` checkout.
Rehash that copy and match the hash above. Check for private data before
committing. If present, stop rather than publishing or altering the record.
Use the reviewed contribution process and include the SHA-256 in the commit
description and issue 317. Never commit the export, packages or raw reports.

Review pricing, availability, properties, age ratings, privacy URL, screenshots,
certification notes and the ``runFullTrust`` justification against the
`Store listing <store-listing.md>`_. Record owner approval, submit manually
for certification and record the result. Submission alone is not certification.

7. Check the certified release and finish the record
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

When that version is live, repeat both tracks for **Phase B** from the
Microsoft Store. Verify installed identity, architecture and version rather
than expecting the unsigned hash. Keep Phase A and B results distinct.
Record update, Reset, uninstall and retained storage as the procedure directs.
If the listing is not live, record **Not run**.

Add a redacted comment to issue 317 for each item before checking it off:
source and review links, hosted run, published release, same-run WACK results,
three hashes, accepted CSV commit and hash, submission and certification
outcome, and separate x64 and ARM64 reports for both phases. Record failures,
skips and retries. Keep raw evidence out of ``docs`` and private identifiers
out of comments. Leave the issue open for missing proof.

What the workflow does
----------------------

``.github\workflows\release.yml`` builds only unsigned Microsoft Store MSIX
packages on native x64 and ARM64 runners. It checks the production payload and
five languages, bundles the two packages and requires WACK on that upload.
In a public repository, provenance for those three files is mandatory. Only a
private repository can skip provenance. No updater key or installer is needed.

The ``draft`` job runs ``tools\Publish-GuardedDraft.ps1``. It requires the
live tag to resolve to the checked-out commit before discovery and rechecks
it before each mutation. The script creates the draft
with ``POST repos/{repo}/releases`` (``draft=true`` and ``prerelease=true``
when the tag before any ``+`` contains ``-``). It finds earlier releases for
the tag through both the REST release list and GraphQL. If either source,
or both with the same ID, shows a draft for the tag (the other source may lag
and show nothing), the script reuses that draft only after
``GET repos/{repo}/releases/{id}`` confirms the ID, that it is still a draft,
and that it has the exact tag, matching notes and no unexpected assets.
IDs from both sources that
conflict fail closed; more than one release for the tag in either source and
any published release for the tag also fail closed. Before each upload, the
script re-confirms the draft by ID and deletes only an existing asset with the
same name, then uploads to
``releases/{id}/assets``. It never publishes.
``ReleaseWorkflowContractTests`` pins this guarded-draft behavior with a fake
``gh`` harness; the contract tests do not prove a live run.

Preflight
---------

Owner action. Confirm dev is reviewed and promoted to ``main``. The tag must be
a strict v-prefixed SemVer 2.0 tag, ``v<major>.<minor>.<patch>`` with an
optional ``-prerelease`` and ``+build`` suffix. The numeric portion must match
``Directory.Build.props`` and the manifest must add a zero revision.
Confirm that ``release-notes\<version>.md`` exists at the
tagged commit and is not empty. The file is the curated user-facing release
body. The workflow rejects missing or empty notes and a prewritten Store
validation block. Check the full version including any suffix. A tag with
``-`` before any ``+`` creates a GitHub prerelease. Check the remaining
owner gates in ``rc-qualification.rst`` before tagging.

Create the tag
--------------

Owner action only; agents must not. Follow step 2 above. Never push all
local tags, force a tag update or use a review branch as the release source.

Review the draft
----------------

Owner action. Confirm the draft has only these assets:

* ``PodWin.App_<Store version>_x64.msix`` and
  ``PodWin.App_<Store version>_arm64.msix``;
* ``PodWin.msixupload`` and ``SHA256SUMS-store.txt``;
* for a public repository, ``provenance.sigstore.json`` and
  ``SHA256SUMS-provenance.txt``.

Verify both checksum files where applicable, the provenance subjects and the
prerelease flag. The draft job runs ``tools\Test-StoreUpload.ps1`` to compare
the two MSIX files byte for byte with the upload and check its hash. The mandatory
``wack`` job must have passed before the draft job runs. In the release body,
confirm the curated notes from ``release-notes\<version>.md``, then confirm the
generated Store validation block's upload SHA-256, both architecture verdicts
and package hashes, the static-on-x64 ARM64 execution statement, and the WACK
run URL. The
``store-msixbundle`` artifact from ``build-and-test.yml`` is a different build
and is not evidence for this upload.

The draft job trusts the same-run ``wack-summary.json`` written by
``tools\Invoke-WackValidation.ps1`` in the same run and repository by the
reviewed script. It re-verifies the package and upload SHA-256 values against
the release assets and checks the summary's per-package ``overallResult``,
``failedTestNames``, ``cleanupErrors``, and the presence of both XML reports.
It does not re-parse the XML reports.

Re-run all jobs for a failed release run, or delete the draft first
if you have reviewed it and confirmed it is obsolete.
Re-running only the failed ``wack`` job can collide with the existing
``wack-evidence`` artifact name because upload-artifact v4 does not overwrite
an artifact. ``Publish-GuardedDraft.ps1`` sets the draft body only when it
creates the draft. If the body differs (including the WACK run URL or hashes)
or an asset is unexpected, it stops instead of mixing evidence or deleting
unrelated files. Review the existing draft before starting over.

Secret and log review
---------------------

Owner action. Read every job log for tokens or paths that contain user names.
Confirm the artifacts contain no secrets. The draft job uses only the built-in
``github.token`` (as ``GH_TOKEN``) for the guarded upload. The release workflow
uses no repository secrets. Only provenance has an OIDC grant.

Publish or abort
----------------

Owner action. Publishing is manual in the GitHub UI and is the only
publication path. To abort, the owner deletes the draft and the tag. The
workflow refuses to modify a published release.

Related procedures
------------------

Only the release asset ``PodWin.msixupload`` goes to Partner Center. See
the `submission reference <store-submission-runbook.rst>`_ for the
reserved publisher, listing import and certification requirements.
