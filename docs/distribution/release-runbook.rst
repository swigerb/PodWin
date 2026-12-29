Release runbook
===============

Every step is an **Owner action**. Agents must not create tags, publish
releases, change repository visibility, or submit to Partner Center.

Release from another PC
-----------------------

**Double-click** ``tools\Check-StoreRelease.cmd`` in File Explorer. Use the
same file after each owner action. You can close the window between checks.
No run ID, hash or filename list to type, and no local build, WACK installation
or signing certificate. The checker never tags, pushes, publishes, submits,
posts comments or touches WSL.

Press **O** to open File Explorer. For a published release, this opens the
folder for Partner Center. ``STEPS.txt`` in it says what to do. Any other key
closes the window.

**Before you start:** Use Git for Windows, PowerShell 7.4 or later and a
current GitHub CLI signed in as the repository owner. Use a clean Windows
checkout of ``main`` from ``https://github.com/swigerb/PodWin.git`` outside
OneDrive, with Windows line endings. For a new copy, use
``git clone -c core.autocrlf=true --branch main https://github.com/swigerb/PodWin.git``.
Do not use a review branch or a ZIP.
If you prefer a terminal, the equivalent command from that checkout is:

.. code-block:: powershell

   pwsh -NoProfile -File .\tools\Invoke-StoreReleaseCheck.ps1

**Standalone launcher.** The launcher in the checkout keeps the folder for
Partner Center in LocalAppData. A copy of it beside the checkout keeps that
folder beside itself, for example in ``C:\PodWinRelease\<version>``. Use a
separate private folder per version, with a clean ``main`` checkout at the
release commit in a folder named ``PodWin``. Copy the launcher and the checker
**beside** it, not inside:

.. code-block:: powershell

   $folder = 'C:\PodWinRelease\<version>'
   git -C "$folder\PodWin" status --short --branch
   git -C "$folder\PodWin" rev-parse HEAD
   # Check the branch, clean status and exact release commit before copying.
   Copy-Item "$folder\PodWin\tools\Check-StoreRelease.cmd", "$folder\PodWin\tools\Invoke-StoreReleaseCheck.ps1" -Destination $folder
   & "$folder\Check-StoreRelease.cmd"

Use one launcher throughout a submission, so that the completed reports stay in
one place.

**Stop on any error.** Before tagging, the checker requires identical source
trees on live ``dev`` and ``main`` and the reviewed versions of all three
workflows. **Build and test** uses unpackaged binaries for native smoke tests;
none of its outputs enter **Release**, which builds only Store packages.
Review these boundaries before updating a workflow pin. Use **Actions >
Build and test > Run workflow** on the promoted ``main`` if that commit
has no successful hosted smoke run. The checker cannot approve a promotion.

What you do next
~~~~~~~~~~~~~~~~

1. **No tag yet.** Compare the displayed commit and promotion with the
   independent approval. Review the release scope, including
   `saved-image Load <https://github.com/swigerb/PodWin/issues/150>`_, the
   five listing texts and language review status. Check the project tagger
   identity and remaining owner gates. Only after lifting the hold, run the
   single printed tag command in PowerShell 7 at the repository root.
   This starts **Actions > Release**. Never recreate an existing tag.
2. **Draft.** Once Release succeeds, double-click again. The checker finds
   the exact tag push and attempt, downloads all six assets and same-run WACK
   evidence, and checks the hashes, provenance, upload, XML reports and draft
   notes. Review the logs and optional findings. If everything agrees, choose
   **Publish release** on GitHub yourself. Never publish to clear an error.
3. **Published.** Double-click again. The checker downloads a separate public
   copy of the upload, compares it with the verified release and builds the
   folder for Partner Center, ``PodWin-<version>.0-store``:

   * ``STEPS.txt`` has the order of the steps, with full paths.
   * ``PodWin.msixupload`` is the only file for **Packages**.
   * ``PodWin-<version>-store-listing`` is for **Import folder**. It has the
     texts, six pictures and captions of all five languages.
   * ``runFullTrust.txt`` and ``notes-for-certification.txt`` are the two texts
     that the import can't carry.

   The checklists for the x64 and ARM64 PCs are beside that folder, in
   ``Phase-A`` and ``Phase-B``. Running the check again builds the folder again
   and keeps the checklists. Complete **Phase A** of
   `physical validation <physical-release-validation.rst>`_ on both PCs before
   submission. The packages for it are in ``assets`` beside the private
   ``Evidence`` folder opened at draft review. Give each watcher the matching
   MSIX, report template, expected Windows and WSLc versions and the procedure.
   Every result starts at **Not run**. Keep the fresh baseline, consent and
   cleanup checks. An earlier preflight does not count.
4. **Partner Center.** Follow ``STEPS.txt``. The import replaces the texts,
   pictures and captions in all five languages. Partner Center keeps every field
   whose row is missing in the CSV, so no export is needed first. After the
   upload, check the identity, version and architectures. After the import, check
   **View errors** and preview each language: Description, What's new, features,
   six pictures in order and captions. All five listings must say **Complete**.
5. **Certification.** Check pricing, availability, age ratings and the privacy
   URL. Submit manually and record the outcome.
   Once live, complete **Phase B** on both architectures from the Microsoft
   Store. Check installed identity, version, architecture, update, Reset,
   uninstall and retention, not the unsigned hash.

Keep the release folder and ``%LOCALAPPDATA%\PodWin-Release`` private.
Run the draft check within GitHub's 14-day retention window. Keep this
checkout at the tagged commit. After publication the checker can recheck
the saved WACK ZIP against its verified record even after expiry. Each check
uses temporary verification files. Never commit packages or raw reports.

``release-record.txt`` beside the checklists has the links and hashes of the
release. Review it before you post it in the issue for the checks of this
version. Add the independent approval, separate physical reports, submission and
certification results, failures, skips and retries. Leave unproven items open.

Prepare localized screenshots
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

The folder for Partner Center takes the pictures in
``store-submission\screenshots\<locale>`` as they are at the tag. Make new ones on
``dev`` before the release when a pictured page looks different. Close PodWin first.
The capture tool uses the native interface with fictional data, not a Store
install or real WSLc. ``PodWinChannel=Store`` makes the pictures show the Store
app. From the repository root:

.. code-block:: powershell

   dotnet publish src\PodWin.App\PodWin.App.csproj -c NativeSmoke -p:PodWinChannel=Store -r win-x64 -o artifacts\native-smoke
   if ($LASTEXITCODE) { throw 'NativeSmoke publish failed.' }
   foreach ($language in 'en-US','de-DE','es-ES','fr-FR','ja-JP') {
       powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Capture-SyntheticScreenshots.ps1 `
           -Store -Language $language -OutputDirectory .\store-submission\screenshots
       if ($LASTEXITCODE) { throw "Capture failed for $language." }
   }

The tool refuses a picture that has a black edge, that shows a feature that ships
off (Add tag, Open shell, Compact, or approved destinations), or that shows test
text. The tool names a refused picture at the end and keeps the others. Review
the six PNGs per language for accuracy, legibility, and privacy, then commit them.
The captions are in ``store-submission\screenshot-captions\<locale>.txt``: each
numbered filename on its own line, followed by one caption of 1-200 characters.
See the `screenshot plan <store-listing.md>`_.

What the workflow does
----------------------

``.github\workflows\release.yml`` builds only unsigned Microsoft Store MSIX
packages on native x64 and ARM64 runners. It checks the production payload and
five languages, bundles the two packages and requires WACK on that upload.
It stops when a package is larger than its limit in
``tools\store-package-limits.json``. It also stops before building when the
pinned .NET lacks a security update that is more than 30 days old, or when
Microsoft's release list can't be read.
The summary of the run shows what an update from the last release downloads.
Windows downloads only the changed 64 KB blocks of a package. Expect about 6 MB
for an ordinary update. A new .NET adds about 35 MB, because PodWin carries .NET itself.
The number is calculated from both packages, and a release never waits for it.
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
owner gates in ``rc-qualification.rst`` before tagging. Run
``pwsh -NoProfile -File .\tools\Test-DotNetSecurityUpdate.ps1`` too: if it
fails, update ``global.json`` first, because the workflow refuses the same tag.

Create the tag
--------------

Owner action only; agents must not. Follow step 1 above. Never push all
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
reserved publisher, listing folder and certification requirements.
