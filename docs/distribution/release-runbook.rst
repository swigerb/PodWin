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

Press **O** to open File Explorer. For a published release, the standalone
launcher always opens **its own folder**, for example
``C:\PodWinRelease\2.0.0``. Open ``START-HERE.txt`` there. Rerunning the
check updates that guide without resetting checklists or screenshots.
Any other key closes the window.

**Before you start:** Use Git for Windows, PowerShell 7.4 or later and a
current GitHub CLI signed in as the repository owner. Use a clean Windows
checkout of ``main`` from ``https://github.com/swigerb/PodWin.git`` outside
OneDrive, with Windows line endings. For a new copy, use
``git clone -c core.autocrlf=true --branch main https://github.com/swigerb/PodWin.git``.
Do not use a review branch or a ZIP.
If you prefer a terminal, the equivalent command from that checkout is:

.. code-block:: powershell

   pwsh -NoProfile -File .\tools\Invoke-StoreReleaseCheck.ps1

**Recreate the standalone launcher.** No build or script edits are needed.
Use the tracked ``tools\Check-StoreRelease.cmd`` and
``tools\Invoke-StoreReleaseCheck.ps1`` from the same revision. To use a
newer checker with a previously published release, keep the clean ``main``
checkout at the tagged commit in a folder named ``PodWin``. From the
repository containing the updated tools, copy the pair **beside**, not
inside, that folder. For example, for an existing 2.0.0 release checkout:

.. code-block:: powershell

   $folder = 'C:\PodWinRelease\2.0.0'
   git -C "$folder\PodWin" status --short --branch
   git -C "$folder\PodWin" rev-parse HEAD
   # Check the branch, clean status and exact release commit before copying.
   Copy-Item .\tools\Check-StoreRelease.cmd, .\tools\Invoke-StoreReleaseCheck.ps1 -Destination $folder
   & "$folder\Check-StoreRelease.cmd"

The standalone launcher selects its adjacent ``PodWin`` checkout. Use a
separate private folder per version. The in-repository launcher uses the parent
of ``tools`` and keeps the handoff outside the checkout in the displayed
LocalAppData folder. Both use the release checkout's validation scripts,
listing sources and notes. Use one launcher throughout a submission. If
switching from a dated folder, bring over any completed reports for the same
packages and save a fresh export beside ``START-HERE.txt``.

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
   copy of the upload and compares it with the verified release. Press **O**
   and open ``START-HERE.txt`` for full paths you can paste into file dialogs.
   The guide is also in
   ``public\PARTNER-CENTER.txt`` beside ``public\RELEASE-NOTES.md``, the
   verified GitHub notes including WACK results. These are local reference
   files, not extra GitHub assets or uploads. The localized **What's new**
   text comes from the listing import, not the GitHub release notes.
   Open ``Phase-A`` beside ``START-HERE.txt`` for the x64 and ARM64 checklists.
   The matching packages are in ``assets`` beside the private ``Evidence``
   folder opened at draft review.
   Keep ``Phase-B`` for the certified Store installations. Complete
   **Phase A** of `physical validation <physical-release-validation.rst>`_
   on both PCs before submission. Give each watcher the matching MSIX, report
   template, expected Windows and WSLc versions and the procedure. Every
   result starts at **Not run**. Keep the fresh baseline, consent and cleanup
   checks. An earlier preflight does not count.
4. **Partner Center.** In `Partner Center <https://partner.microsoft.com/dashboard>`_,
   open **Apps and games > PodWin** (Store ID ``9P48Q1CXZ8KH``). Under
   **Product release**, choose **Start update** or resume the existing
   submission, then select **Packages**.
   Upload only ``public\PodWin.msixupload``. After processing, check the identity,
   version and architectures. Add any missing listings for English (US),
   German, Spanish (Spain), French and Japanese. Save **Export listing** as
   ``export.csv`` beside ``START-HERE.txt`` at the displayed path.
   Do not resave it in Excel.
5. **Import all five listings once.** To refresh screenshots, first follow
   `Prepare localized screenshots`_ below. Run ``Check-StoreRelease.cmd``
   and press **O**. Choose **Store listings > Import listings > Import folder**.
   Select **ListingImport** beside ``START-HERE.txt`` and click **Select folder**.
   This updates listing text and replaces Desktop screenshots 01-06 and
   their captions in **all five languages**, including English. Do not rename
   the folder or select the CSV, the release root or ``Screenshots``.
   If you changed other listing fields after exporting, export again and
   rerun first. For a text-only release without caption files, follow
   ``START-HERE.txt``: use **Import .csv** only if the text differs.
6. **Review.** Check **View errors** if needed. Preview each language's
   Description, What's new, features, six images in order and captions.
   Confirm all five listings say **Complete**. A fresh export contains
   image URLs, not the image bytes. If captions and text match, check the
   previews before deciding whether to replace the images again.
   After acceptance and privacy review, copy the exact accepted CSV to
   ``store-submission\listing-imports\<version>\`` in a clean ``dev`` checkout.
   Verify and record its SHA-256 from ``issue-317.txt`` in the reviewed commit.
   Stop on private content or a mismatch.
7. **Certification.** Review the `Store listing <store-listing.md>`_, pricing,
   availability, age ratings, privacy URL, screenshots, certification notes
   and ``runFullTrust`` justification. Submit manually and record the outcome.
   Once live, complete **Phase B** on both architectures from the Microsoft
   Store. Check installed identity, version, architecture, update, Reset,
   uninstall and retention, not the unsigned hash.

Keep the release folder and ``%LOCALAPPDATA%\PodWin-Release`` private.
Run the draft check within GitHub's 14-day retention window. Keep this
checkout at the tagged commit. After publication the checker can recheck
the saved WACK ZIP against its verified record even after expiry. Each check
uses temporary verification files. Prior generated imports and changed
instructions are retained by hash in ``History`` beside ``Evidence``, not
offered as current imports. Never commit the export, packages or raw reports.

Review ``issue-317.txt`` before posting. Add the independent approval,
separate physical reports, accepted CSV commit and hash, submission and
certification results, failures, skips and retries to
`issue 317 <https://github.com/swigerb/PodWin/issues/317>`_. Leave unproven
items open.

Prepare localized screenshots
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Do this once per release on a build PC, not on every check. Use the release's
app sources and approved language resources. Close PodWin first. The capture
tool uses the native interface with fictional data, not a Store install or
real WSLc. ``PodWinChannel=Store`` makes the pictures show the Store app. From the
repository root, set the output folder to the one beside
``START-HERE.txt``. For example:

.. code-block:: powershell

   $images = 'C:\PodWinRelease\2.0.0\Screenshots'
   dotnet publish src\PodWin.App\PodWin.App.csproj -c NativeSmoke -p:PodWinChannel=Store -r win-x64 -o artifacts\native-smoke
   if ($LASTEXITCODE) { throw 'NativeSmoke publish failed.' }
   foreach ($language in 'en-US','de-DE','es-ES','fr-FR','ja-JP') {
       powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Capture-SyntheticScreenshots.ps1 `
           -Store -Language $language -OutputDirectory $images
       if ($LASTEXITCODE) { throw "Capture failed for $language." }
   }

Start with an empty ``Screenshots`` folder, or old captions stay. Each capture
copies ``store-submission\screenshot-captions\<locale>.txt``
to ``Screenshots\<locale>\CAPTIONS.txt`` unless it already exists. The tool refuses
a picture that has a black edge, that shows a feature that 2.0.0 ships off (Add
tag, Open shell, Compact, or approved destinations), or that shows test text. Load
archive may show, because the pictures show an x64 PC where it is on. The tool names
a refused picture at the end and keeps the others. Review
the six PNGs and captions per language for accuracy, legibility, and privacy.
Keep each numbered filename on its own line followed by one caption of
1-200 characters. Once any caption file is present, the checker requires
all five sets. It stages only the 30 PNGs and one UTF-8 CSV in ``ListingImport``.
Keep other files out of that folder. See Microsoft's
`folder import instructions <https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/import-and-export-store-listings>`_
and the `screenshot plan <store-listing.md>`_.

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
reserved publisher, listing import and certification requirements.
