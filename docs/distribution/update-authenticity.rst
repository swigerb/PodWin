Direct update authenticity (decision record)
============================================

.. note::

   **Status: APPROVED DIRECTION.** PodWin implements fail-closed Direct update
   authentication with signed whole-package metadata and a pinned trust root.
   The public feed is authenticated; an unsigned or invalid manifest cannot
   become an available or restartable update.

Current behavior
----------------

``src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs`` creates a
``VerifiedUpdateSource`` and ``VerifiedUpdateManager`` instead of a
``GithubSource``. PodWin first verifies the release's
``podwin-update.<channel>.json`` envelope with the pinned ECDSA P-256 trust
root. The package is checked against the signed size and SHA-256 while it is
downloaded, again when a cached path is selected, and immediately before apply.
The flow requires consent as before. Any failure leaves the package unusable
and keeps the update-ready state false.

The public release no longer includes a Velopack ``releases.<channel>.json``
feed. The signed whole-package manifest identifies exactly one full package,
channel, version, size, and digest. ``MaximumDeltasBeforeFallback = -1`` keeps
the client on full packages, and ``release.yml`` and ``Package-Direct.ps1``
pass ``--delta None`` so packaging does not generate deltas.

Approved direction
------------------

* **Option A: signed whole-package metadata with a pinned trust root.**
  Authenticode is defense in depth after manifest signing; it is not
  sufficient as complete-package authorization. The package authorization is
  a signed whole-package manifest.
* Deltas are disabled initially.
* No public feed before authentication. The feed is public only in this
  authenticated form: one signed manifest per channel and the package it names.
* D5a and D5b are decided below.

D5a: trust authority and custody
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

* The primary signing key exists only in the protected ``direct-release``
  GitHub environment secret ``PODWIN_UPDATE_SIGNING_KEY``. Required reviewer
  ``@swigerb`` must approve the ``v*`` release job.
* The recovery key is offline.
* Both public keys are pinned, primary first, in ``Directory.Build.props`` and
  embedded as assembly metadata for Direct builds.

D5b: rotation, expiry, offline behavior, and revocation
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

* Manifests are valid for 365 days by default. The verifier permits at most
  400 days and five minutes of future clock skew.
* Rotation ships a newly pinned set in a signed update. Both the primary and
  recovery public keys can verify that rotation.
* Revocation is only by key rotation. A client that never updates continues to
  trust a compromised key until its manifest expires. Recovery for that client
  is a manual reinstall.
* Offline operation means no update, and the app remains usable.
* Deltas remain disabled. A future delta decision requires another reviewed
  security design.

Option letter mapping
---------------------

* **A. Signed whole-package metadata with a pinned trust root.**
* **B. GitHub/Sigstore provenance verification.**
* **C. Authenticode/publisher check alone.**
* **D. Written acceptance of the present residual risk.**
* **E. Defer the public self-updater.**

Implementation boundary
-----------------------

Verification occurs before Velopack receives package metadata, before the
downloaded package can be moved or used to extract ``Update.exe``, and before
activation. Store builds remain Store-managed and exclude the verifier and
Velopack. Missing proof or a mismatch leaves PodWin running without offering a
restart.

Residual risks
--------------

There is a local time-of-check/time-of-use window between the synchronous
pre-apply hash and ``Update.exe``. This is outside the threat boundary: a
same-user local attacker who can alter the install directory can already
replace PodWin or intercept its execution.

PodWin 1.1.0 Direct builds use the former ``GithubSource`` and therefore
cannot find the new authenticated update because the unverified Velopack feed
is no longer published. Existing 1.1.0 Direct installations require a manual
reinstall of a release that contains this verifier. Direct executables are
unsigned, so Windows SmartScreen may warn. The Microsoft Store signs the Store
package after certification, and the signed update manifest is the authenticity
control for Direct updates.

References
----------

* ``src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs``.
* ``src\PodWin.App\DirectUpdates\UpdateViewModel.cs``.
* ``.github\workflows\release.yml``.
* ``tools\Sign-UpdateManifest.ps1``.
