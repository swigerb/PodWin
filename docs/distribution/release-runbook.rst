Release runbook
===============

This runbook is the owner's procedure for the first tag-driven draft run of
``.github\workflows\release.yml`` and the log and artifact secret review that
follows it. Every step is an **Owner action**. Agents must not create tags,
publish releases, or change repository visibility.

Purpose and status
------------------

The workflow ``.github\workflows\release.yml`` has run for ``v1.2.0-rc.1``,
``v1.2.0``, ``v1.2.1``, and ``v1.2.2``; outcomes include successes and
failures. The guarded-draft lag handling from ``#106`` is proven only with a
fake ``gh`` harness. No live release-candidate dry run or real tagged release
has run since that change.

What the workflow does (verified)
---------------------------------

The workflow triggers only on ``v*`` tags. It builds the ``win-x64`` and
``win-arm64`` packages with the pinned vpk and Velopack 1.2.161. The packages
are unsigned. For each RID it writes ``SHA256SUMS-<rid>.txt``. The provenance
job runs only if the repository is public. The ``draft`` job runs
``tools\Publish-GuardedDraft.ps1``. The script first requires the pushed tag
to exist (``GET repos/{repo}/git/ref/tags/<tag>``) and stops before any
discovery, creation, or upload if it does not. The script creates the draft
with ``POST repos/{repo}/releases`` (``draft=true`` and ``prerelease=true``
when the tag before any ``+`` contains ``-``). It finds earlier releases for
the tag through both the REST release list and GraphQL. If either source,
or both with the same ID, shows a draft for the tag (the other source may lag
and show nothing), the script reuses that draft only after
``GET repos/{repo}/releases/{id}`` confirms the ID, that it is still a draft,
and that it has the exact tag. Rerunning the ``draft`` job therefore reuses the
existing draft instead of creating a second one. IDs from both sources that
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
optional ``-prerelease`` and ``+build`` suffix; the workflow validates it and
fails otherwise. Confirm that ``release-notes\<version>.md`` exists at the
tagged commit and is not empty. The file is the curated user-facing release
body; the workflow fails with a clear error when it is missing or empty. A tag
with ``-`` before any ``+`` creates a GitHub
prerelease. The Direct updater uses the GitHub ``latest`` release endpoint, so
it does not consume prereleases as an in-app update. The product version and
Direct release tag must match. The workflow passes that tag's version to
``dotnet publish`` and
Velopack rather than relying on the default project version. ARM64 packages
remain cross-built only and are not qualified (#75). Hosted runners must be
available.

Create the tag
--------------

Owner action only; agents must not. The owner types ``git tag`` and
``git push`` for the tag on the intended commit. There is no unattended
command here; the owner types it.

Review the draft
----------------

Owner action. For each RID, confirm the expected assets:
``PodWin-<rid>-Setup.exe``, ``PodWin-<rid>-Portable.zip``,
``PodWin-*-<rid>-full.nupkg``, ``podwin-update.<rid>.json``,
``SHA256SUMS-<rid>.txt``, and ``release-notes-<rid>.md``. If the provenance
job ran, also confirm ``provenance.sigstore.json`` and
``SHA256SUMS-provenance.txt``. The workflow verifies every checksum line
before uploading; verify the checksums again yourself. Confirm the release is
a draft and that the pre-release flag matches the tag.

The release also carries the ``PodWin.msixupload`` made from this run's exact
x64 and ARM64 Store packages, plus ``SHA256SUMS-store.txt``. The mandatory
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

Re-run all jobs for a failed release run, or delete the draft first.
Re-running only the failed ``wack`` job can collide with the existing
``wack-evidence`` artifact name because upload-artifact v4 does not overwrite
an artifact. ``Publish-GuardedDraft.ps1`` sets the draft body only when it
creates the draft, so rerunning against an existing draft keeps the old notes.

Secret and log review
---------------------

Owner action. Read every job log for tokens or paths that contain user names.
Confirm the artifacts contain no secrets. The draft job uses only the built-in
``github.token`` (as ``GH_TOKEN``). The protected signing job is the sole
repository-secret consumer and receives ``PODWIN_UPDATE_SIGNING_KEY`` only
inside the ``direct-release`` environment.

Publish or abort
----------------

Owner action. Publishing is manual in the GitHub UI and is the only
publication path. To abort, the owner deletes the draft and the tag. The
workflow refuses to modify a published release.

Not covered
-----------

Authenticode signing (#73) is out of scope. Microsoft Store certification (#80)
remains separate. Microsoft Store physical x64 and ARM64 qualification remains a
post-release owner gate and is documented in
``physical-release-validation.rst``.
Update authenticity is covered by ``update-authenticity.rst`` and is required
before a Direct release is published.
