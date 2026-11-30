Direct update authenticity (decision record)
============================================

.. note::

   **Status: APPROVED DIRECTION.** Fail-closed Direct update authentication
   is approved, but the updater implementation and public feed have not shipped.
   This record makes no owner decision about the trust authority or key
   custody.

Current shipped behavior
------------------------

``src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs`` creates an
``UpdateManager`` with a ``GithubSource("https://github.com/swigerb/PodWin",
accessToken: null, prerelease: false)``. The flow checks, downloads, and later
applies after consent. It exposes no publisher or provenance verifier,
and it passes ``MaximumDeltasBeforeFallback = -1`` so the Direct updater
downloads only full packages. ``release.yml`` and ``Package-Direct.ps1`` also
pass ``--delta None`` so packaging does not generate deltas. The release
workflow may produce SHA-256 files and optional provenance, but PodWin does not
consume or verify that provenance.

Approved direction
------------------

* **Option A: signed whole-package metadata with a pinned trust root.**
  Authenticode is defense in depth after signing exists; it is not sufficient
  as the complete-package authorization. This record calls the package
  authorization a signed whole-package manifest.
* Deltas are disabled initially.
* No public feed before authentication.
* D5a and D5b remain open.

D5a covers the trust authority, custody, approval, and recovery model. D5b
covers rotation, expiry, freshness, offline and revocation policy, and the
eventual delta policy.

Option letter mapping
---------------------

* **A. Signed whole-package metadata with a pinned trust root.**
* **B. GitHub/Sigstore provenance verification.**
* **C. Authenticode/publisher check alone.**
* **D. Written acceptance of the present residual risk.**
* **E. Defer the public self-updater.**

Implementation boundary
-----------------------

This record authorizes no updater code. A later implementation must verify
before staging can replace or execute updater components and again before
activation. Missing proof or mismatch must leave the app usable and must not
show a ready-to-restart state. Store updates remain Store-managed and exclude
Velopack.

References
----------

* ``src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs``.
* ``src\PodWin.App\DirectUpdates\UpdateViewModel.cs``.
* ``.github\workflows\release.yml``.
