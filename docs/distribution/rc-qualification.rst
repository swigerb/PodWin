RC qualification checklist
==========================

Status and rules
----------------

Use this single checklist for each release candidate.
Native owner checks and Partner Center actions require the owner to do or approve
them; an agent must not sign in, submit, provision, publish, or make the
owner-side decision. Automated results support this checklist, but they do not
replace native owner evidence.

* Run native release-candidate qualifications only in a disposable environment.
* Never run ``wsl --shutdown``.
* Never mutate the default session or another external session. For mutations,
  use only the PodWin-owned session or synthetic fixture.
* Fill in the environment matrix and record a result for every applicable
  owner-only item. Mark an item not applicable only when the release scope has
  been reviewed.
* A Store-only release does not require the Direct channel prerequisites
  below.
* Direct deltas are disabled. Publish only the signed per-channel whole-package
  manifests; do not publish the unauthenticated Velopack release feed.
* Never paste secrets, environment values, inspect payloads, container logs,
  or account identifiers into evidence.
* Copy the completed sign-off block into the release record. Do not commit
  qualification results or evidence into this repository.

Environment matrix
------------------

==========  ======================  ==============  =============  ===========  ================  ============================
Commit SHA  Channel (Direct/Store)  Architecture    Windows build  WSL version  WSLc/SDK version  Session type (owned/default)
==========  ======================  ==============  =============  ===========  ================  ============================
<SHA>       <Direct or Store>       <x64 or ARM64>  <build>        <version>    <version>         <owned or default>
==========  ======================  ==============  =============  ===========  ================  ============================

Before submitting a Store update
--------------------------------

- [ ] **Confirm the final package version.**
  **Do:** Confirm that the team has completed the version bump and that every
  package, script, test, and listing version pin is changed together.
  **Where:** Reviewed commit, `Directory.Build.props`, and Partner Center.
  **Evidence:** Commit SHA, final version, and package SHA-256 values.

- [ ] **Approve the listing and supporting answers.**
  **Do:** Review the final app copy, privacy copy, support contact, pricing,
  age rating, runFullTrust justification, and certification notes. Complete
  the live IARC questionnaire.
  **Where:** Partner Center and the final listing draft.
  **Evidence:** Dated approval, completed IARC status, and the listing revision.

- [ ] **Approve real Store-build screenshots.**
  **Do:** Replace synthetic or incomplete listing media with approved captures
  taken from the final Store build and real WSLc workloads. Review light and
  dark captures for text, layout, and accuracy.
  **Where:** Partner Center screenshot fields and the release evidence record.
  **Evidence:** Capture set, reviewed commit SHA, host build, and owner approval.

- [ ] **Update the retained-sandbox privacy disclosure.**
  **Do:** Publish the privacy-page update that accurately describes retained
  sandbox storage and the approved consent-gated removal behavior.
  **Where:** The podwin.app privacy page.
  **Evidence:** Deployed privacy-page URL and the merge or deployment SHA.

- [ ] **Prepare the website refresh for the Store launch.**
  **Do:** Prepare the podwin.app 1.0 refresh, but merge it only when the Store
  listing is live. Do not publish a preview or unavailable-listing state
  ahead of Store availability.
  **Where:** The podwin.app repository and publication environment.
  **Evidence:** Pull request or merge SHA and the live Store listing URL.

- [ ] **Apply Partner Center listing-only updates.**
  **Do:** Apply approved screenshots, listing copy, IARC answers, release
  notes, and supporting information without changing the published package
  unexpectedly.
  **Where:** Partner Center.
  **Evidence:** Listing revision, submission timestamp, and owner approval.

- [ ] **Record final WACK evidence.**
  **Do:** Confirm the mandatory ``wack.yml`` gate passed for the exact
  ``PodWin.msixupload`` from the release run. The x64 package runs on x64;
  the ARM64 package's static tests run on that x64 host because the kit cannot
  install on ARM64.
  **Where:** The release's ``wack-evidence`` artifact and the WACK evidence
  template; a manual disposable-VM fallback is documented in the Store runbook.
  **Evidence:** Both raw reports, the upload and package SHA-256 values,
  overall PASS status, the checks that ran, and any informational finding.
  The evidence artifact retains verification JSON, summaries, XML reports, and
  logs; it does not retain the extracted MSIX copies.
  Passing this gate does not replace separate physical x64 and ARM64
  validation in ``physical-release-validation.rst``.

Automated results
-----------------

Record the reviewed commit and the CI or agent result below. Automated results
do not substitute for a native owner check.

Fields:

* Commit:
* Run link:
* Result:
* Date:

Native checks only the owner can run
------------------------------------

- [ ] **Verify Store package activation and startup.**
  **Do:** On a certified Store package, launch in a clean profile and verify
  Store-owned session and startup behavior. Turn Start at sign-in on and off
  through its consent UI; sign out and back in as needed.
  **Where:** An installed Store build.
  **Evidence:** Package or commit SHA, Windows build, startup on/off result,
  and session state.

- [ ] **Run real multi-monitor and mixed-DPI placement checks.**
  **Do:** Run five cases on a real two-monitor or mixed-DPI setup: save and
  reopen placement, move and reopen on a second monitor, move across mixed
  DPI, disconnect the monitor that contains the window, and reconnect while
  checking taskbar offsets and second-instance focus. Also check minimum size.
  Record both pass and retry rows.
  **Where:** The owner's physical Windows desktop.
  **Evidence:** Monitor list and scales, case-by-case pass or fail results,
  and sanitized screenshots or RunIds.

- [ ] **Qualify physical ARM64 runtime hardware.**
  **Do:** On physical ARM64 hardware with virtualization enabled, install the
  native Arm64 package and run the runtime rows. Azure Arm64 or nested
  virtualization without physical hardware is not sufficient.
  **Where:** Physical ARM64 PC and the Arm64 results template.
  **Evidence:** Hardware model, virtualization status, Windows build, WSL and
  WSLc versions, and pass or fail for every runtime row.

- [ ] **Run the accessibility and text-scale checks.**
  **Do:** Run the documented high-contrast, text-scale, keyboard, Narrator,
  and Accessibility Insights checks. Restore Contrast themes, Text size, and
  Narrator after the run.
  **Where:** Exclusive owner desktop or an owner-authorized x64 VM, using
  `docs/accessibility.rst`.
  **Evidence:** RunIds, exit codes, measured environment lines, announcements,
  focus results, and residual findings.

- [ ] **Run the Store Reset check after certification.**
  **Do:** In Settings, reset an installed Store build. Confirm that the app
  reopens and that external session storage and the channel-owned session
  record remain intact.
  **Where:** Certified Store-installed build.
  **Evidence:** Reset date and result, package version, and record or disk
  identity that was preserved.

- [ ] **Test the private security mailbox.**
  **Do:** Send a harmless report from an external account, confirm receipt,
  and confirm the reply. Record the 5-business-day acknowledgment goal and
  90-day coordinated-disclosure window in the published policy. Do not publish
  a private reporting route until this test passes.
  **Where:** The external test mailbox and the published security policy.
  **Evidence:** Redacted message metadata, receipt and reply timestamps, and
  owner approval. Never record mailbox credentials.

- [ ] **Recheck owned sessions and MCP behavior.**
  **Do:** Run the owned-session lifecycle and the consented Agent Sandboxes
  journey, including create, reconnect, execute, destroy, and MCP opt-in.
  Record close and Reset behavior separately.
  **Where:** Owner-authorized real-WSLc Store build.
  **Evidence:** Session and sandbox state, no crash or shutdown failure, and
  sanitized native RunIds or logs.

- [ ] **Record qualification only for the builds in scope.**
  **Do:** If the release widens Windows build support, run and review the
  approved 24H2/26100 and 25H2/26200 x64 Direct and Store compatibility cells.
  For the 26100 Store package floor, mark earlier build cells not applicable.
  Record any separate read-cost or MCP output-budget measurement only when
  that behavior ships.
  **Where:** Owner-authorized disposable VM evidence.
  **Evidence:** Windows build, channel, WSLc version, measured result, and
  owner decision.

- [ ] **Open each About legal document from the certified build.**
  **Do:** Open Settings > About PodWin and select License, Notice, and
  Third-party notices.
  **Where:** Certified Store-installed build.
  **Evidence:** Dated result that every document opened and no launch failure
  was shown.

Repository and CI administration
--------------------------------

- [ ] **Restore Actions artifact storage.**
  **Do:** Free or raise the account-wide Actions storage or spending limit.
  Restore the normal upload behavior and confirm that green main builds publish
  the Store package bundle artifact.
  **Where:** GitHub billing or storage settings and the Actions run.
  **Evidence:** Restored storage result and a green run that includes the bundle
  artifact.

- [ ] **Decide runner isolation and PR routing.**
  **Do:** Give CI an isolated interactive desktop or VM. Record whether private
  PR jobs from the development branch may use the persistent runner, and require
  hosted or ephemeral runners before repository visibility changes.
  **Where:** GitHub runner settings, repository workflow settings, and the
  owner runner environment.
  **Evidence:** Recorded decision, runner isolation configuration, workflow
  routing, and a PR run with no shared-state spillover.

- [ ] **Configure the Store publishing environment when Store updates are used.**
  **Do:** After the listing is live, add a managed Entra application and set
  `AZURE_AD_TENANT_ID`, `SELLER_ID`, `AZURE_AD_APPLICATION_CLIENT_ID`, and
  `AZURE_AD_APPLICATION_SECRET` in the `microsoft-store` environment. Confirm
  that deployment remains limited to the main branch. This setup is optional
  for a manual Partner Center submission.
  **Where:** Partner Center and the `microsoft-store` GitHub environment.
  **Evidence:** Secret names configured, main-only branch policy confirmed,
  and the owner-reviewed first draft run. Never record secret values.

Direct channel prerequisites
----------------------------

**Not required for a Store-only release.**

- [ ] **Confirm the Direct signing approval mechanism.**
  **Do:** Confirm that the protected ``direct-release`` environment still
  requires reviewer ``@swigerb`` for ``v*`` tags and that the primary signing
  secret is present without recording its value.
  **Where:** GitHub environment and protection settings.
  **Evidence:** Sanitized approval-policy and environment configuration.

- [ ] **Choose Direct hosting and publisher identity.**
  **Do:** Confirm GitHub Releases as the hosting provider, select the Direct
  publisher display name, and establish the anonymous update-artifact endpoint.
  **Where:** Hosting configuration and distribution accounts.
  **Evidence:** Live endpoint or decision record and approved publisher identity.

- [ ] **Verify Direct update trust decisions D5a and D5b.**
  **Do:** Confirm the pinned primary and recovery public keys, 365-day default
  validity, five-minute skew limit, 400-day cap, offline behavior, and
  rotation-only revocation. Direct package deltas remain disabled.
  **Where:** Update-authenticity decision record and signing custody design.
  **Evidence:** Approved D5a and D5b decisions and the no-delta configuration.

- [ ] **Rehearse the Direct release pipeline.**
  **Do:** Push a prerelease tag, review the draft release, unsigned package
  assets, signed update manifests, package hashes, provenance, and logs for
  secrets, and record the result.
  **Where:** GitHub release workflow and owner account.
  **Evidence:** Tag, workflow run, sanitized asset list, signed-manifest
  verification, SHA-256 sums, and release result.

- [ ] **Run Direct lifecycle checks only if Direct ships.**
  **Do:** On clean hardware, verify unsigned Direct install, update, uninstall,
  and Restart and apply behavior. Record Windows SmartScreen behavior and do not
  bypass it. Direct run-key startup behavior is also owner-only.
  **Where:** Clean Direct qualification profile or VM.
  **Evidence:** Exact unsigned Direct package or asset, OS build, lifecycle
  result, SmartScreen observations, and any retained-data result.

Sign-off
--------

Paste the completed block into the release record::

   Date: <YYYY-MM-DD>
   Owner: <name>
   Commit: <SHA>
   Scope: <Store-only or Direct>
   Channel: <Direct/Store>
   Result: <qualified or not qualified>
   Open owner actions: <none or names>
   Open qualification gaps: <none or names>

Related issues
--------------

* `Store submission runbook <store-submission-runbook.rst>`_
* `Release runbook <release-runbook.rst>`_
* `Windows App Certification Kit evidence template <wack-evidence-template.rst>`_
* `Arm64 results template <arm64-results-template.rst>`_
* `Accessibility owner run book <../accessibility.rst>`_
* `Update authenticity design <update-authenticity.rst>`_
