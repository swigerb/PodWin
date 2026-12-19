Unsigned Velopack GitHub release
================================

This runbook prepares optional unsigned Velopack Setup and Portable assets for
x64 and ARM64 on GitHub Releases. Every release, tag, visibility, and Store
submission action is owner-only. No agent performs those actions. The
Microsoft Store remains the supported public channel.

Choose the public host
----------------------

The owner chose option A: make ``swigerb/PodWin`` public. The build already
bakes ``https://github.com/swigerb/PodWin`` as its update repository, so no
source change is required. The owner must make that repository decision and
then publish the GitHub release and assets at:

``https://github.com/swigerb/PodWin/releases/download/v<version>/<asset>``

For ``release.yml``, ``PODWIN_UPDATE_REPOSITORY_URL`` defaults to
``https://github.com/swigerb/PodWin``. Do not override it for a release without
a separate owner decision and reviewed build evidence. Repository URLs require
the exact ``https://github.com/<owner>/<repo>`` form. Builds reject other
schemes, hosts, query strings, trailing slashes, and nested paths. Store
packages exclude Velopack and do not use this property.

Curated release notes
--------------------

Keep the user-facing notes for each version in
``release-notes\<version>.md``. This root directory is a release input, separate
from the reStructuredText documentation under ``docs``. The tagged commit must
contain that exact version file and it must not be empty. The release workflow
fails clearly when either check fails.

``release.yml`` copies the curated file without rewriting it to the Velopack
release-notes input, so the per-RID notes artifacts and Direct package metadata
match the checked-in text. The draft job reuses that text and appends the
generated Store package validation evidence.

Update-manifest signing and SmartScreen
---------------------------------------

Update-manifest signing is mandatory. ``sign-update-manifests`` uses the protected
``direct-release`` environment and signs one whole-package manifest per
architecture with the pinned P-256 trust authority. Only public keys are stored
in this repository.

The executables and Setup and Portable assets are not Authenticode-signed. An
unsigned executable can show a Windows SmartScreen warning. Update-manifest
signing is not an immediate SmartScreen-reputation guarantee. Do not bypass
SmartScreen or distribute a bypass instruction.

Publish a tagged release by hand
--------------------------------

Use artifacts produced from the exact commit to be published. The filenames
below are the Velopack 1.2.161 output names for ``win-x64`` and ``win-arm64``:

* ``PodWin-<version>-win-x64-full.nupkg``
* ``PodWin-<version>-win-arm64-full.nupkg``
* ``PodWin-win-x64-Setup.exe``
* ``PodWin-win-arm64-Setup.exe``
* ``PodWin-win-x64-Portable.zip``
* ``PodWin-win-arm64-Portable.zip``
* ``podwin-update.win-x64.json``
* ``podwin-update.win-arm64.json``
* ``SHA256SUMS-win-x64.txt``
* ``SHA256SUMS-win-arm64.txt``
* ``release-notes-win-x64.md``
* ``release-notes-win-arm64.md``

Run these owner-only commands from PowerShell after the source commit is on
``main``:

.. code-block:: powershell

   $version = '1.6.0'
   $root = Join-Path (Get-Location).Path "artifacts\release-$version"
   @(
       Get-Content "$root\release-notes-win-x64.md"
       ''
       '## SHA-256'
       '```text'
       Get-Content "$root\SHA256SUMS"
       '```'
   ) | Set-Content "$root\release-notes-final.md" -Encoding utf8

   gh release create "v$version" --repo swigerb/PodWin --verify-tag --draft `
       --title "PodWin $version" --notes-file "$root\release-notes-final.md"

   $assets = @(
       "PodWin-$version-win-x64-full.nupkg"
       "PodWin-$version-win-arm64-full.nupkg"
       'PodWin-win-x64-Setup.exe'
       'PodWin-win-arm64-Setup.exe'
       'PodWin-win-x64-Portable.zip'
       'PodWin-win-arm64-Portable.zip'
       'podwin-update.win-x64.json'
       'podwin-update.win-arm64.json'
       'SHA256SUMS-win-x64.txt'
       'SHA256SUMS-win-arm64.txt'
       'release-notes-win-x64.md'
       'release-notes-win-arm64.md'
   )
   $assets | ForEach-Object {
       gh release upload "v$version" --repo swigerb/PodWin (Join-Path $root $_)
   }

The ``--verify-tag`` guard requires the owner-created version tag to exist.
Review the draft, verify all asset names in the GitHub UI, and confirm that the
pasted ``SHA256SUMS`` block contains the two ``Setup.exe`` and two full-package
hashes before publishing the release.

Tag-driven alternative
----------------------

The owner can also use ``.github\workflows\release.yml``. Create and push the
version tag on the reviewed ``main`` commit. The workflow derives the version
from the tag, passes the optional
``PODWIN_UPDATE_REPOSITORY_URL`` variable, builds both RIDs, runs vpk 1.2.161,
checks ``PodWin.pri``, writes per-RID ``SHA256SUMS``, signs and re-verifies both
channel manifests, and creates one draft release. It never publishes.

Review the draft, its checksums, signed manifests, notes, provenance state, and
both architectures. The draft body starts with ``release-notes\<version>.md``
and then contains the generated Store package validation block. Then publish it
manually in the GitHub UI. Do not rerun or upload over an already-published
release.

Verify the download and updater
-------------------------------

Download the exact public assets into an empty directory and compare every
hash:

.. code-block:: powershell

   $version = '1.6.0'
   $repository = (Get-Location).Path
   $download = Join-Path (Get-Location).Path "artifacts\download-$version"
   New-Item -ItemType Directory -Force $download | Out-Null
   gh release download "v$version" --repo swigerb/PodWin --dir $download
   Set-Location $download
   Get-Content SHA256SUMS-win-x64.txt, SHA256SUMS-win-arm64.txt |
       ForEach-Object {
           $expected, $name = $_ -split '  ', 2
           if ((Get-FileHash $name -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
               throw "Checksum mismatch: $name"
           }
       }
   foreach ($rid in @('win-x64', 'win-arm64')) {
       & "$repository\tools\Sign-UpdateManifest.ps1" -Verify `
           -Manifest "$download\podwin-update.$rid.json" `
           -Package "$download\PodWin-$version-$rid-full.nupkg" `
           -Version $version -Channel $rid `
           -PublicKeysFrom "$repository\Directory.Build.props"
   }

Install the matching ``Setup.exe`` with ``--silent``. Start PodWin, open
**Settings > Updates**, and select **Check for updates**. For the installed
release, the expected result is no newer version. Confirm that the app reaches
the ``podwin-update.<rid>.json`` endpoint and does not report an unavailable
feed. After publishing a strictly newer version, confirm that PodWin verifies
and offers that version before the restart consent. PodWin 1.1.0 cannot use
these signed-manifest updates because the old, unsigned feed is no longer
published; those clients require a manual reinstall.

Microsoft Store installation
----------------------------

Install the supported Microsoft Store build through the Store source:

.. code-block:: powershell

   winget install --id 9P48Q1CXZ8KH --source msstore

``winget search PodWin --source msstore`` lists ``PodWin 9P48Q1CXZ8KH``, and
``winget show --id 9P48Q1CXZ8KH --source msstore`` shows publisher MightyB.
This route serves the current Store-certified version. The optional unsigned
Velopack ``Setup.exe`` and Portable assets for x64 and ARM64 are available
separately on GitHub Releases; Windows SmartScreen may warn.

Microsoft Store 1.6.0
----------------------

The Store remains a separate channel and its 1.0.0 listing is already live
under Store ID ``9P48Q1CXZ8KH``. The next submission uses ``1.6.0.0`` in
``Package.appxmanifest`` and a product ``Version`` of ``1.6.0``. Build x64 and
ARM64 Store packages, gate them, rerun WACK on the final package architectures,
bundle and wrap them as ``PodWin.msixupload``, and follow
``store-submission-runbook.rst``. In Partner Center, create the 1.6.0 submission,
replace the package, review the listing and release notes, and submit manually.
Microsoft signs the Store package after certification, separately from Direct
update-manifest signing.
