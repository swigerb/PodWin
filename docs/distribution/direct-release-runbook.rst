Authenticated Direct release
============================

This runbook prepares a public authenticated Direct (Velopack) release. Every release,
tag, visibility, signing, Store submission, and WinGet submission action is
owner-only. No agent performs those actions.

Choose the public host
----------------------

The owner chose option A: make ``swigerb/PodWin`` public. The build already
bakes ``https://github.com/swigerb/PodWin`` as its update repository, so no
source change is required. The owner must make that repository decision and
then publish the GitHub release and assets at:

``https://github.com/swigerb/PodWin/releases/download/v<version>/<asset>``

Option B remains supported but was not selected. It would keep
``swigerb/PodWin`` private and use a public binaries-only repository such as
``swigerb/podwin-releases``. That would require rebuilding with:

.. code-block:: powershell

   "-p:PodWinUpdateRepositoryUrl=https://github.com/swigerb/podwin-releases"

For ``release.yml``, set the optional repository variable
``PODWIN_UPDATE_REPOSITORY_URL`` before a tag build. Its default is
``https://github.com/swigerb/PodWin``. Option B assets cannot be attached to the
private PodWin release feed. The owner must transfer the verified binaries and
signed update manifests to the public binaries-only release instead.

Both choices require the exact ``https://github.com/<owner>/<repo>`` form.
Builds reject other schemes, hosts, query strings, trailing slashes, and nested
paths. Store packages exclude Velopack and do not use this property.

Signing and SmartScreen
-----------------------

Manifest signing is mandatory. ``sign-update-manifests`` uses the protected
``direct-release`` environment and signs one whole-package manifest per
architecture with the pinned P-256 trust authority. Only public keys are stored
in this repository.

Authenticode is separate and remains defense in depth. Before publishing, decide
whether the final ``PodWin.exe``, ``Update.exe``, and both ``Setup.exe`` files
will be signed. An unsigned executable can show a Windows SmartScreen prompt.
Signing is not an immediate SmartScreen-reputation guarantee. Do not bypass
SmartScreen or distribute a bypass instruction.

Publish a tagged release by hand
---------------------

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

For option A, run these owner-only commands from PowerShell after the source
commit is on ``main``:

.. code-block:: powershell

   $version = '1.2.2'
   $root = Join-Path (Get-Location).Path "artifacts\release-$version"
   @(
       Get-Content "$root\release-notes-win-x64.md"
       ''
       '## SHA-256'
       '```text'
       Get-Content "$root\SHA256SUMS"
       '```'
   ) | Set-Content "$root\release-notes-final.md" -Encoding utf8

   gh release create "v$version" --repo swigerb/PodWin --verify-tag `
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
Verify all asset names in the GitHub UI and confirm that the pasted
``SHA256SUMS`` block contains the two ``Setup.exe`` and two full-package hashes.
For option B, replace the repository in the commands and paste the same checksums
in that repository's release. The binaries must come from a build that embeds
that same public repository URL.

Tag-driven alternative
----------------------

After the Actions artifact quota is restored, the owner can use
``.github\workflows\release.yml``. Create and push the version tag on the reviewed
``main`` commit. The workflow derives the version from the tag, passes the optional
``PODWIN_UPDATE_REPOSITORY_URL`` variable, builds both RIDs, runs vpk 1.2.161,
checks ``PodWin.pri``, writes per-RID ``SHA256SUMS``, signs and re-verifies both
channel manifests, and creates one draft release. It never publishes.

Review the draft, its checksums, signed manifests, notes, provenance state, and
both architectures. Then publish it manually in the GitHub UI. Do not rerun or
upload over an already-published release.

Verify the download and updater
-------------------------------

Download the exact public assets into an empty directory and compare every
hash:

.. code-block:: powershell

   $version = '1.2.2'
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
these authenticated updates because the old, unsigned feed is no longer
published; those clients require a manual reinstall.

WinGet
------

Microsoft Store type is not valid in the community manifest schema. The requested
``InstallerType: msstore`` and ``MSStoreProductIdentifier: 9P48Q1CXZ8KH``
attempt was run with ``winget validate --manifest``. The exact result was:

.. code-block:: text

   Manifest validation failed.
   Manifest Error: Schema Error. [Schema validation failed.
   Error context: <root>[InstallerType] Description: Failed to match against any enum values.
   Error context: <root> Description: Failed to validate against schema associated with property name 'InstallerType'.
   Error context: <root>[Installers][0][InstallerType] Description: Failed to match against any enum values.
   Error context: <root>[Installers][0] Description: Failed to validate against schema associated with property name 'InstallerType'.
   Error context: <root>[Installers][0] Description: Missing required property 'InstallerSha256'.
   Error context: <root>[Installers][0] Description: Missing required property 'InstallerUrl'.
   Error context: <root>[Installers] Description: Failed to validate item #0 in array.
   Error context: <root> Description: Failed to validate against schema associated with property name 'Installers'.
   ] File: MightyB.PodWin.installer.yaml
   Manifest Warning: Unknown field. [MSStoreProductIdentifier]
   Manifest Error: Field value is not supported. [InstallerType] Value: msstore

WinGet can already install the Microsoft Store build through WinGet's built-in
``msstore`` source, without a community manifest:

.. code-block:: powershell

   winget install --id 9P48Q1CXZ8KH --source msstore

``winget search PodWin --source msstore`` lists ``PodWin 9P48Q1CXZ8KH``, and
``winget show --id 9P48Q1CXZ8KH --source msstore`` shows publisher MightyB.
This route serves the current Store-certified version. The community manifest
(``MightyB.PodWin``) is still needed for the Direct (Velopack) build.

Use the owner-approved fallback: the public GitHub Release Velopack
``Setup.exe`` files for x64 and ARM64. The checked-in ``1.1.0`` manifests
record the pre-reset private release; that release does not exist in the
public repository, so do not submit them. The first public submission is
1.2.1. After the v1.2.1 release is public, generate the three schema 1.28
manifests in ``winget\manifests\m\MightyB\PodWin\1.2.1\`` from the exact
installers downloaded from that release:

.. code-block:: powershell

   $base = 'https://github.com/swigerb/PodWin/releases/download/v1.2.1'
   $manifest = "$PWD\winget\manifests\m\MightyB\PodWin\1.2.1"
   & .\tools\New-WingetManifest.ps1 -Version 1.2.1 `
       -X64InstallerUrl "$base/PodWin-win-x64-Setup.exe" `
       -Arm64InstallerUrl "$base/PodWin-win-arm64-Setup.exe" `
       -X64InstallerPath 'C:\PodWinSmoke\release-1.2.1\PodWin-win-x64-Setup.exe' `
       -Arm64InstallerPath 'C:\PodWinSmoke\release-1.2.1\PodWin-win-arm64-Setup.exe'
   winget validate --manifest $manifest
   winget install --manifest $manifest --silent
   winget uninstall --id MightyB.PodWin --silent

The script defaults to the repository path shown above. Test on a clean user
profile before submission. The manifest registers the Velopack
``ProductCode`` and uninstall key as ``PodWin``; Windows reports display name
``PodWin``, display version ``1.2.1``, and publisher ``Brian Swiger``.

The first submission must be manual. ``publish-winget.yml`` uses
``winget-releaser``, which runs ``komac update`` and refuses to run until the
package already has one accepted MightyB.PodWin version. The owner therefore
creates the first submission with ``wingetcreate new`` (using the two public
installer URLs), reviews its generated three files, and either submits them:

.. code-block:: powershell

   wingetcreate new "$base/PodWin-win-x64-Setup.exe,$base/PodWin-win-arm64-Setup.exe" `
       --out $manifest
   winget validate --manifest $manifest
   wingetcreate submit --prtitle 'New package: MightyB.PodWin 1.2.1' $manifest

Or copy the three manifest files to
``manifests\m\MightyB\PodWin\1.2.1\`` in a fork of
``microsoft/winget-pkgs``, run its documented validation, and open a pull
request. Wait for the community validation to pass. After this first version
exists, the owner can allow ``publish-winget.yml`` to submit later released
versions by setting the repository variable ``PODWIN_WINGET_AUTOPUBLISH`` to
the exact value ``true`` and adding the ``WINGET_TOKEN`` secret. The workflow's
owner-switch job writes only an enabled/disabled output; when either gate is
missing, the publish job skips cleanly without exposing the token. Leave the
variable unset or change it to any other value to disable automatic submission.
Agents do not set the variable, add the secret, or submit. The workflow forks
``microsoft/winget-pkgs`` under the repository owner, ``swigerb``, by default.
The owner's account (``swigerb``) is a member of organizations that enforce
SAML SSO. GitHub requires an SSO session for members to open pull requests in
``microsoft/winget-pkgs``, and the enterprise limits classic tokens to 8 days.
Community submissions therefore come from a dedicated MightyB machine account,
not from ``swigerb``. GitHub's Terms of Service allow one machine account per
person, in addition to a personal account, for use only with automated tasks.
A second personal account is not allowed. The machine account joins no
organizations and has 2FA enabled. Its classic token has the ``public_repo``
scope. Set the repository variable ``WINGET_FORK_USER`` to the machine account's
login and the ``WINGET_TOKEN`` secret to that account's token. The first manual
submission (``wingetcreate submit``) also uses the machine account's token, not
the owner's.

Microsoft Store 1.2.2
---------------------

The Store remains a separate channel and its 1.0.0 listing is already live
under Store ID ``9P48Q1CXZ8KH``. The next submission uses ``1.2.2.0`` in
``Package.appxmanifest`` and a product ``Version`` of ``1.2.2``. Build x64 and
ARM64 Store packages, gate them, rerun WACK on the final package architectures,
bundle and wrap them as ``PodWin.msixupload``, and follow
``store-submission-runbook.rst``. In Partner Center, create the 1.2.2 submission,
replace the package, review the listing and release notes, and submit manually.
Microsoft signs the Store package after certification; this is not the Direct
signing decision.
