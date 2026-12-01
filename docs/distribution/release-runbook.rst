Release runbook
===============

This runbook is the owner's procedure for the first tag-driven draft run of
``.github\workflows\release.yml`` and the log and artifact secret review that
follows it. Every step is an **Owner action**. Agents must not create tags,
publish releases, or change repository visibility.

Purpose and status
------------------

The workflow ``.github\workflows\release.yml`` has never been run; no run is
recorded in this repository. This runbook is unverified until the owner
performs it.

What the workflow does (verified)
---------------------------------

The workflow triggers only on ``v*`` tags. It builds the ``win-x64`` and
``win-arm64`` packages with the pinned vpk and Velopack 1.2.161. The packages
are unsigned. For each RID it writes ``SHA256SUMS-<rid>.txt``. The provenance
job runs only if the repository is public or ``PRIVATE_ATTESTATIONS_SUPPORTED``
is ``true``. The ``draft`` job runs ``gh release create <tag> --verify-tag
--draft`` (plus ``--prerelease`` when the tag, before any ``+``, contains
``-``) and uploads with ``gh release upload --clobber``, rechecking before
every mutation that the release is still a draft. It never publishes. The
contract tests (``ReleaseWorkflowContractTests``) pin these properties
statically and do not prove a run.

Preflight
---------

Owner action. Confirm dev is reviewed and promoted to ``main``. The tag must be
a strict v-prefixed SemVer 2.0 tag, ``v<major>.<minor>.<patch>`` with an
optional ``-prerelease`` and ``+build`` suffix; the workflow validates it and
fails otherwise. A tag with ``-`` before any ``+`` creates a GitHub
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

Authenticode signing (#73), WinGet (#94), and Store (#80) remain separate.
Update authenticity is covered by ``update-authenticity.rst`` and is required
before a Direct release is published.
