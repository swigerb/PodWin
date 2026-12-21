Code signing design
===================

Status
------

Status: Superseded, not planned. The 2026-12-15 Store-only decision makes
Microsoft Store signing the only supported signing; the optional GitHub
Velopack release is unsigned; Authenticode signing (#73) is out of scope.

Nothing is configured. This is a design for #73, not a working pipeline.

* ``tools\Package-Direct.ps1`` refuses to package unless
  ``-AllowUnsignedPreview`` is passed; its packages are local previews only.
* ``.github\workflows\release.yml`` drafts Store files only, not the optional
  GitHub installers described above. Its only ``id-token: write`` grant
  belongs to the provenance job, not to signing.
* No signing account, certificate, secret, or protected environment exists.

Scope
-----

Direct channel only: ``PodWin.exe``, its DLLs, and the Velopack ``Update.exe``
and ``Setup.exe``. Velopack signs its own binaries at different points of the
packaging process, so signing happens inside ``vpk pack``, not afterward.
Microsoft re-signs Store MSIX packages after certification, so the Store
channel needs no certificate and is out of scope.

Proposed design
---------------

1. Azure Artifact Signing, passed to ``vpk pack`` as
   ``--azureTrustedSignFile <metadata.json>``. The JSON holds ``Endpoint``,
   ``CodeSigningAccountName``, and ``CertificateProfileName``.
2. The pinned vpk 1.2.161 predates Velopack 1.3. For those versions the
   Velopack documentation says this option uses ``signtool.exe`` with the
   Artifact Signing dlib and works only on Windows. The signing options
   shown here are captured from ``vpk pack --vhelp``. The regular
   ``vpk pack --help`` output hides ``--signExclude`` and ``--signParallel``:

   * ``--signTemplate <COMMAND>`` — Use a custom signing command. {{file}} will be substituted.
   * ``--signExclude <REGEX>`` — A regex which excludes matched files from signing.
   * ``--signParallel <NUM>`` — The number of files to sign in each signing command. [default: 10]
   * ``--signParams, -n <PARAMS>`` — Sign files via signtool.exe using these parameters.
   * ``--azureTrustedSignFile <PATH>`` — Path to Azure Trusted Signing metadata.json.

   This list was captured from ``vpk pack --vhelp`` for vpk 1.2.161 and must be
   rechecked when the vpk pin changes.
3. Authentication uses a GitHub OIDC federated credential, so no long-lived
   secret is stored. The identity holds only the Artifact Signing
   Certificate Profile Signer role.
4. Signing packaging runs in a separate job in the ``signing`` environment.
   A private repository needs GitHub Pro or higher for environments. Required
   reviewers need a public repository or GitHub Enterprise Cloud. Agents act
   with the owner's credentials, so GitHub approval cannot distinguish the
   owner from an agent. The owner must establish a real approval gate before
   creating the federated credential. Only that job gets ``id-token: write``
   for signing; the workflow default stays ``permissions: {}``.
5. ``signtool verify /pa /v`` must succeed for ``PodWin.exe``, ``Update.exe``,
   and ``Setup.exe`` (the #73 acceptance criterion), and every signature must
   be timestamped.

Costs and SmartScreen
---------------------

Microsoft lists Azure Artifact Signing at approximately USD 9.99 per month,
available to organizations in the USA, Canada, the EU, and the UK, and to
individuals in the USA and Canada. The owner confirms current pricing and
eligibility before provisioning.

Signing does not give instant SmartScreen trust. Reputation builds over
consecutive releases signed with a consistent identity, so early signed
releases can still show warnings. Unsigned builds show SmartScreen warnings.

Owner prerequisites
-------------------

All of these are **Owner actions**; agents do none of them.

* An Azure subscription with the Artifact Signing resource provider
  registered.
* An Artifact Signing account and a Public Trust certificate profile.
* Completed identity validation (organization or individual).
* A real approval gate established by the owner. For a private repository,
  environments need GitHub Pro or higher. Required reviewers need a public
  repository or GitHub Enterprise Cloud. Agents act with the owner's
  credentials, so GitHub approval cannot distinguish the owner from an agent.
* A federated credential scoped to this repository's ``signing`` environment,
  but the owner must not create it until that approval gate exists.

Non-goals
---------

* Storing PFX files, passwords, or tokens in the repository.
* Signing local preview builds from ``tools\Package-Direct.ps1``.
* Changing ``release.yml`` in the pull request that adds this document.

References
----------

* Velopack code signing: https://docs.velopack.io/packaging/signing
* Code signing options:
  https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options
* SmartScreen reputation:
  https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation
