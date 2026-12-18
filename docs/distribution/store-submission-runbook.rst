Store submission runbook
========================

Status
------

Every Store submission is owner-only. No agent submits, signs in to Partner
Center, dispatches the publishing workflow, or handles Store credentials.
Store credentials are not stored in GitHub unless the owner completes the
optional update setup, and even then the workflow can only create drafts. The
gate is the owner's Partner Center sign-in.

The first submission is made manually in Partner Center. The Store submission
API, and therefore ``store-publish.yml``, can only update a product that is
already live. ``store-publish.yml`` is not part of the release process until
#296 aligns it with the release asset and its WACK evidence. The owner must
not use ``store-publish.yml`` for a release.

Reserved identity
-----------------

``Package.appxmanifest`` carries the reserved Partner Center identity. Change it
only together with ``StoreManifestAssetContractTests``,
``tools\Test-StorePayload.ps1``, and ``tools\New-StoreUpload.ps1``.

.. list-table::
   :header-rows: 1

   * - Field
     - Value
   * - Store ID
     - ``9P48Q1CXZ8KH``
   * - Package family name
     - ``MightyB.PodWin_d0y5j9g26c5nc``
   * - ``Identity/Name``
     - ``MightyB.PodWin``
   * - ``Identity/Publisher``
     - ``CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166``
   * - ``PublisherDisplayName``
     - ``MightyB``
   * - Display name
     - ``PodWin``
   * - Version
     - Numeric prefix of ``<Version>`` in ``Directory.Build.props`` plus a
       Revision of ``0`` (``1.5.0.0`` for product version ``1.5.0``). The Store requires
       Revision 0, and every update needs a higher version.
   * - Target device family
     - ``Windows.Desktop``, with ``MinVersion`` ``10.0.26100.0`` and
       ``MaxVersionTested`` ``10.0.26300.0``. ``MinVersion`` is the Store package
       floor; the Direct build
       remains installable on Windows 11 22H2/build ``10.0.22621.0`` or later.

The only capability is ``runFullTrust``. Justify it in the submission: PodWin
is a full-trust desktop app that starts the ``wslc`` command-line runtime to
manage containers.

Store package
-------------

The Store manifest requires Windows 11 24H2 (build 26100). ``build-and-test.yml`` builds unsigned
x64 and ARM64 packages, gates each one, bundles them, and wraps the bundle in
``PodWin.msixupload``. Native ARM64 install and launch evidence is recorded in
#75. WSLc runtime operations run on ARM64; hands-on verification covers one ARM64
device only (build 28000, WSLc 3.1.0). Clean builds of the same source do not
have to be byte-identical (#296), so WACK evidence belongs only to the package
hashes from the run that produced it.

The Store upload for a release is the ``PodWin.msixupload`` release asset made
by the ``store-upload`` job of ``release.yml`` from that same run's x64 and
ARM64 package artifacts. The ``store-msixbundle`` artifact of
``build-and-test.yml`` is a different build and is not the release upload.
Microsoft signs the package after certification.

To reproduce the package locally:

.. code-block:: powershell

   foreach ($rid in 'win-x64', 'win-arm64') {
       dotnet restore src\PodWin.App\PodWin.App.csproj -r $rid -p:PodWinChannel=Store
       dotnet build src\PodWin.App\PodWin.App.csproj -c Release -r $rid -p:PodWinChannel=Store `
           -p:AppxPackageSigningEnabled=false "-p:AppxPackageDir=$PWD\artifacts\store\$rid\" --no-restore
   }

Then copy one ``.msix`` per architecture into an empty folder, run
``makeappx bundle /bv <version> /d <folder> /p PodWin-unsigned.msixbundle``,
and run ``tools\New-StoreUpload.ps1``.

Automated WACK gate and manual fallback
----------------------------------------

WACK is a mandatory ``release.yml`` gate. The reusable ``wack.yml`` workflow
verifies the exact ``PodWin.msixupload`` produced by ``store-upload``, extracts
the two packages, compares their SHA-256 values with that run's release
package artifacts, and runs the Windows App Certification Kit on hosted
Windows runners before ``draft`` can run. The x64 package runs the kit's
selected workflow on x64. The kit cannot run natively on ARM64, so the ARM64
package's static tests run on the x64 host. The evidence states exactly which
tests ran; it does not claim native ARM64 installation or launch. A candidate's
WACK evidence is never evidence for a later build.
The uploaded evidence retains ``upload-verification.json``,
``wack-summary.json``, XML reports, and logs, but not the extracted MSIX
copies. The draft job compares the recorded hashes against the separate
release package assets before it writes the release body.

The owner can dispatch ``wack.yml`` for a published release tag. A draft
release is not visible to the workflow's read-only token. For a draft, use the
ID of the ``release.yml`` run while it retains its ``release-store-upload`` and
``release-store-package-*`` artifacts. Run-ID mode accepts only the
``release-store-upload`` artifact. A push to ``dev`` that changes ``wack.yml``
or the WACK tools validates the latest published release's upload with the new
workflow and tools. These routes preserve the evidence while the release tag
remains the provenance for the package source tree.

Do not push changes to ``wack.yml``, ``tools\Test-StoreUpload.ps1``,
``tools\Test-WackEvidence.ps1``, ``tools\Test-StorePayload.ps1`` or
``tools\Invoke-WackValidation.ps1`` on ``dev`` while the release is deleted,
unpublished or still a draft. In push mode, the workflow resolves the latest
published GitHub release. With no published release, the push-mode run fails
closed. With an older published release, the push-mode run tests that release's
upload, not a new candidate.

Manual fallback is limited to a disposable Windows 11 test machine or VM with
Developer Mode enabled. Use an upload produced by the exact candidate run and
extract its packages with ``tools\Test-StoreUpload.ps1``; never substitute a
Direct package or a different CI build. The WACK kit cannot install on Arm64,
so run the static tests for the ARM64 package on the x64 machine. Rerun WACK
after the package version, ``TargetDeviceFamily`` MinVersion, or bundle inputs
change. A report for an earlier hash does not qualify the final package.

Create a short-lived, non-exportable code-signing certificate whose subject
matches the manifest ``Identity Publisher``, trust it in
``LocalMachine\TrustedPeople`` on that machine only, and sign a copy:

The certificate and trust-store commands write to ``LocalMachine`` stores, so
run them from an elevated PowerShell session.

.. code-block:: powershell

   $subject = 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166'
   $certificate = New-SelfSignedCertificate -Type CodeSigningCert `
       -Subject $subject -CertStoreLocation 'Cert:\LocalMachine\My' `
       -HashAlgorithm SHA256 -KeyExportPolicy NonExportable `
       -NotAfter (Get-Date).AddDays(2)
   $trustedPeople = [System.Security.Cryptography.X509Certificates.X509Store]::new(
       'TrustedPeople', 'LocalMachine')
   $trustedPeople.Open(
       [System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
   $trustedPeople.Add($certificate)
   $trustedPeople.Close()

   Copy-Item <unsigned-package> <signed-copy>
   $signtool = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\<SDK-version>\x64\signtool.exe"
   & $signtool sign /fd SHA256 /s My /sm /sha1 $certificate.Thumbprint <signed-copy>

Never commit the certificate, export it from the machine, or distribute it.
The Store re-signs the submitted package.

WACK is installed by the Windows SDK's **Windows App Certification Kit**
feature. Run these commands elevated against the signed copy:

.. code-block:: powershell

   $appcert = "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe"
   & $appcert reset
   & $appcert test -appxpackagepath <signed-copy> `
       -reportoutputpath .\artifacts\wack-report.xml

All required tests must pass. The **App resources** test must pass, and packaged
PNG assets must be smaller than 204,800 bytes; ``StoreManifestAssetContractTests``
enforces the source-asset limit.

The final pre-submission WACK run must use the signed-package procedure above
or the automated hosted-runner procedure. Record the release run URL, exact
upload and package SHA-256 values, and whether each final run deployed the
application. The release tracking issue holds the 1.5.0 evidence; for 1.5.0
that issue is #309.

For the current Windows App SDK dependency set, the tracked report marks two
tests as ``OPTIONAL="TRUE"``. The overall result is PASS, and all 14 report
messages are in Windows App SDK ``.winmd`` files. That kit output is the basis
for treating these findings as informational; do not infer optional status
from a test-page list. Both findings are informational for this full-trust
desktop app.

* **General metadata correctness:** duplicate GUIDs in
  ``Microsoft.UI.Xaml.winmd`` and ``Microsoft.UI.winmd``, plus MethodImpl rows
  in ``Microsoft.Windows.Internal.AI.Generative.winmd``.
* **Blocked executables:** the test flags process-launch references, including
  ``Process.Start``, ``CreateProcess``, and ``ShellExecute``, plus blocked-name
  strings across PodWin's own files (``PodWin.Core.dll``, including the strings
  ``cmd`` and ``csi``, ``PodWin.dll``, ``PodWin.exe``, ``resources.pri``, and
  ``user-guide.rst``) and third-party libraries (``wslcsdk.dll``,
  ``ModelContextProtocol.Core.dll``, and ``onnxruntime.dll``). PodWin's launch
  of ``wslc.exe`` is required and intentional for its managed runtime.

Microsoft's `Windows Desktop Bridge app tests
<https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-desktop-bridge-app-tests>`_
page lists General Metadata correctness under required tests, while the kit
report controls the optional status for this run. The page calls optional tests
informational and ties Blocked executables to Windows 10 S mode restrictions;
its guidance does not make these report findings Store-blocking failures.
Passing WACK is not certification assurance.

Record results with the `WACK evidence template
<wack-evidence-template.rst>`_. Never submit the locally signed copy. Remove the
test package and the certificate from both machine stores, or discard the VM.

Listing import record
---------------------

Every Store submission records the exact CSV imported into Partner Center. The
listing text remains in ``store-submission\<locale>.md``. The recorded import
CSV is a historical artifact; do not edit it when a later version changes the
listing.

1. In Partner Center, open the submission's Store listings and choose
   **Export listings**. Save the download outside the repository.
2. Generate the import CSV from that export:

   .. code-block:: powershell

      $version = '1.6.0'
      & .\tools\New-StoreListingImport.ps1 `
          -ExportPath <downloaded-export.csv> `
          -SubmissionDirectory .\store-submission `
          -OutputPath "artifacts\PodWin-$version-listing-en-us-import.csv"

   The generator keeps the export's rows, columns, encoding, row separators and
   every untouched cell. It fills only Description, ReleaseNotes and Feature1
   through Feature20 for language columns present in the export. The script
   fails closed for an unexpected header, missing or duplicate required rows,
   invalid carriage returns or values over Partner Center's limits.
3. In Partner Center, choose **Import listings**, select **Import .csv**, and
   import the generated file. Select **View errors** and correct any reported
   issue before proceeding. Re-export after any listing change and generate a
   new CSV; do not hand-edit a previously imported CSV.
4. After the import succeeds, copy the exact imported file to
   ``store-submission\listing-imports\<version>\``. Record its SHA-256 in the
   submission evidence and in the commit description:

   .. code-block:: powershell

      Get-FileHash `
          "store-submission\listing-imports\$version\PodWin-$version-listing-en-us-import.csv" `
          -Algorithm SHA256

To add a language, declare it in the package and add it in Partner Center
first. Then export a fresh listing, which supplies the new language column, and
generate the import from the matching ``store-submission\<locale>.md`` file.

msixupload verification
-----------------------

Run ``tools\Test-StoreUpload.ps1`` before a manual submission and retain its
``upload-verification.json``:

1. Supply the release's ``PodWin.msixupload``, the four-part Store version, and
   an empty output directory.
2. Supply ``-ReleaseAssetsDirectory`` with the release's x64 and ARM64
   ``.msix`` assets. The verifier must show a byte-identical SHA-256 match for
   both inner packages.
3. Supply the release's ``SHA256SUMS-store.txt``. The upload hash in the JSON
   must match the checksum line.
4. Confirm the verdict is ``PASS``, the bundle is unsigned, the package
   identity and publisher are the reserved values, and exactly one x64 and one
   ARM64 application package were extracted.
5. Use the exact upload SHA-256, not the hash of a separately rebuilt package,
   in the release and Partner Center evidence.

For historical packages, pass the package source commit as ``-SourceRoot``.
The verifier uses that tree's ``tools\Test-StorePayload.ps1`` and user guide,
while the verification script itself may come from the current workflow.

Owner checklist: first submission
---------------------------------

- [ ] Confirm the Store packaging contract (#76) holds for the commit.
- [ ] Record passing WACK evidence for both final x64 and ARM64 MSIX packages
  in the release tracking issue, and confirm the ARM64 install and launch evidence (#75) in the
  `ARM64 results template <arm64-results-template.rst>`_. Record any further
  ARM64 hardware results there; do not claim ARM64 verification beyond the one
  device and operations already recorded.
- [ ] Review the `Store listing <store-listing.md>`_ text (#79).
- [ ] Download ``PodWin.msixupload`` from the release assets of the reviewed
  tag; run the verification checklist above and record its SHA-256. Do not use
  the ``build-and-test.yml`` ``store-msixbundle`` artifact as the release
  upload.
- [ ] In Partner Center, complete pricing (free), properties, age rating, and
  the listing; upload the package; justify ``runFullTrust``.
- [ ] Complete the separate physical x64 and ARM64 checks in
  `physical release validation <physical-release-validation.rst>`_.
- [ ] Record explicit approval in #80, then submit for certification.
- [ ] Record the outcome in #80 without credentials.

Automated updates
-----------------

Until the prerequisites exist, the owner uploads each update manually in
Partner Center.

``store-publish.yml`` publishes the ``store-msixbundle`` artifact of a
``build-and-test.yml`` run on ``main``. This is a different build from the
release asset (#296), and the workflow has no WACK gate. ``wack.yml`` cannot
validate that build because its run-ID mode expects the ``release-store-upload``
and ``release-store-package-*`` artifacts of a ``release.yml`` run. The
``build-and-test.yml`` ``store-package-*`` inputs also expire after one day.
The Store upload for a release is the manual upload in Partner Center of the
``PodWin.msixupload`` release asset. Aligning ``store-publish.yml`` with that
asset and its WACK evidence is tracked in #296.

When used outside the release process, ``store-publish.yml`` creates a draft
with the Microsoft Store Developer CLI (``msstore``). One-time setup:

1. Confirm the prerequisites. A private repository needs GitHub Pro or higher
   for environments (GitHub Free ignores them), and required reviewers need
   GitHub Enterprise Cloud, so no GitHub approval step gates this workflow.
   Keep the gate in Partner Center: the workflow always creates a draft for
   the owner to review and submit.
2. In Partner Center, under **Account settings > User management > Microsoft
   Entra applications**, add an Entra application with the **Manager** role.
3. The ``microsoft-store`` GitHub environment already exists. Its ``main``-only
   deployment-branch rule is already configured; confirm it remains enforced
   after the step 1 upgrade.
4. Add the environment secrets ``AZURE_AD_TENANT_ID``, ``SELLER_ID``,
   ``AZURE_AD_APPLICATION_CLIENT_ID``, and ``AZURE_AD_APPLICATION_SECRET``.

Both ``tools\Test-StorePayload.ps1`` and ``tools\New-StoreUpload.ps1`` pin
the product identity version to ``1.5.0.0``. The
``$identity.Version -cne '1.5.0.0'`` guard is in both scripts.

The complete 1.5.0.0 pin set is:

* ``Directory.Build.props`` — ``<Version>1.5.0``
* ``src\PodWin.App\Package.appxmanifest`` — ``Identity/Version="1.5.0.0"``
* ``tools\Test-StorePayload.ps1``
* ``tools\New-StoreUpload.ps1``
* ``tools\Test-StoreStaging.ps1``
* ``tests\PodWin.Core.Tests\StoreManifestAssetContractTests.cs``
* ``tests\PodWin.Core.Tests\StoreBundleContractTests.cs``
* ``tests\PodWin.Core.Tests\DocsContractTests.cs``
* ``docs\distribution\store-listing.md``
* ``docs\distribution\direct-release-runbook.rst``

Change every pin together. For every update:

* bump ``<Version>`` in ``Directory.Build.props``;
* set ``Identity/Version`` to the matching ``Major.Minor.Build.0`` value in
  ``src\PodWin.App\Package.appxmanifest``;
* replace both ``1.5.0.0`` script pins together;
* update the test fixtures, assertions, and
  ``docs\distribution\store-listing.md`` field map;
* set the previous-version constant in
  ``tests\PodWin.Core.Tests\VersionPinContractTests.cs`` to the version being
  replaced, then move the previous-release notes and fixtures it allowlists to
  that version;
* refresh every entry in the ``whatsNewHashes`` SHA-256 table in ``tests\PodWin.Core.Tests\VersionPinContractTests.cs``;
* rerun ``release.yml`` and its ``wack`` job, then stage the manual upload of
  the release asset.

Revision must remain ``0``.

After changing those versions, merge to ``main`` and build the release through
``release.yml``. The selected ``build-and-test.yml`` ``store-msixbundle``
artifact remains a different build, not the release asset, and is not a
qualified release route.

Outside the release process, ``store-publish.yml`` accepts a ``main`` branch
build run's ID and the Store ID. It verifies the run, extracts the single
bundle from that run's ``store-msixbundle`` artifact, re-gates the bundle
identity, version, and x64/ARM64 application contract, and uploads it as a
draft. The pinned Microsoft Store Developer CLI
(``msstore``) version ``v0.4.4`` is checked on the owner's first publishing
run and is updated only through a reviewed change.

.. warning::

   If ``store-publish.yml`` is used outside the release process, run it before
   staging any Partner Center listing or release-note edits. When a published
   submission exists, ``msstore publish`` discards the pending draft and
   creates a new one from the last published submission, so staged edits are
   lost. The required **confirm_no_staged_draft_edits** input guards against
   that loss.

The workflow only creates a draft, and the owner reviews and submits it in
Partner Center.

* Developer account:
  https://learn.microsoft.com/windows/apps/publish/partner-center/open-a-developer-account
* Store Developer CLI:
  https://learn.microsoft.com/windows/apps/publish/msstore-dev-cli/overview
