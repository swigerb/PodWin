Release runbook
===============

Every step is an **Owner action**. Agents must not create tags, publish
releases, change repository visibility, or submit to Partner Center.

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

Owner action only; agents must not. The owner types ``git tag`` and
``git push`` for the tag on the intended commit. There is no unattended
command here; the owner types it.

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

Not covered
-----------

Only the release asset ``PodWin.msixupload`` goes to Partner Center. Follow
``store-submission-runbook.rst`` for the separate owner submission, fresh
listing import and certification. Record physical x64 and ARM64 qualification
separately using ``physical-release-validation.rst``.
