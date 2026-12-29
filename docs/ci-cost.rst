CI cost and coverage
====================

The ``Build and test`` workflow
(``.github/workflows/build-and-test.yml``) uses only GitHub-hosted runners.
For a public repository, the standard hosted runners below are free and
covered by GitHub's public-repository allowance. That allowance does not remove
artifact-storage limits, concurrency limits, or queue time during high demand.
Recheck GitHub's current billing and runner documentation before changing the
matrix:

* https://docs.github.com/en/billing/concepts/product-billing/github-actions
* https://docs.github.com/en/actions/reference/runners/github-hosted-runners

Routine validation
------------------

Every push to ``dev`` or ``main`` and every pull request runs:

* ``Native validation (x64)`` on ``windows-latest``.
* ``Native validation (arm64)`` natively on ``windows-11-vs2026-arm``.
* ``Store payload validation (x64)`` on ``windows-latest``.
* ``Store payload validation (arm64)`` natively on
  ``windows-11-vs2026-arm``.
* ``Store unsigned bundle`` on ``windows-latest``.

Each architecture restores, builds with warnings as errors, runs the Core and
presentation tests, publishes production output, validates WinUI resources and
legal payload, and runs a bounded headless startup smoke. The smoke verifies the
PE machine type, logs ``PROCESSOR_ARCHITECTURE``, starts the real ``PodWin.exe``,
and requires the process to remain alive.

Every push to ``dev`` that changes more than ``.squad``, ``store-submission`` or Markdown
files in the root also runs the ``UI journeys`` workflow
(``.github/workflows/ui-journeys.yml``) on ``windows-latest``: the journeys in its list at
100% text, at 200% text, and at 200% text in High Contrast. It splits them into parallel
jobs of at most seventeen. One more job runs the consent journeys that depend on the exact
size of a dialog at 100% text in High Contrast. A run that has started always finishes. Of the pushes that wait
behind it, only the newest runs. Its 13 jobs run beside the four of ``Build and test``;
GitHub Free runs 20 jobs at once and queues the rest.

A change to ``docs/user-guide.rst`` also runs the short ``User guide`` workflow
(``.github/workflows/user-guide.yml``) on ``ubuntu-latest``. It converts the guide with a
pinned docutils and fails on any message.

The ``CodeQL`` workflow (``.github/workflows/codeql.yml``) runs three jobs on ``ubuntu-latest``:
on a push or a pull request to ``main``, every Tuesday, and on dispatch. It doesn't run on a
push to ``dev``.

A release, and a pull request that changes how PodWin is built, also run the ``Performance``
workflow (``.github/workflows/performance.yml``) on ``windows-2025`` and
``windows-11-vs2026-arm``. Its results are kept for 90 days.

The full NativeSmoke UIA journeys of ``Build and test``, which add ARM64 and the legacy
Direct checks, are restricted to ``workflow_dispatch``. They run on both native hosted architectures and cover
navigation, themes, consent, prerequisite recovery, close behavior, retained
storage, updates, owned sessions, image pull, and unrecognized-architecture behavior.
They also run most journeys of the ``UI journeys`` workflow, at 100% text only; the
comment in the workflow names the few that don't fit its time limits.
They do not touch real WSL, WSLc, registry data, or Docker Desktop.

Store artifacts are validated for each architecture and combined by MakeAppx
into the gated multi-architecture upload. Native execution of the Store package
is not part of CI.

Both Store payload jobs build and gate their architecture, and the bundle job downloads and bundles the gated x64 and ARM64 packages.
Native ARM64 install and launch evidence is recorded in #75. CI does not run WSLc runtime operations on ARM64; hands-on verification covers one ARM64 device only (build 28000, WSLc 3.1.0).

Cost controls
-------------

Concurrency groups cancel a superseded run for the same ref. Store package
transport artifacts use one-day retention; test evidence is retained for 14
days, and only a successful main-branch Store upload receives longer retention.
The separate ``CI artifact retention`` workflow removes eligible superseded
artifacts on a GitHub-hosted runner.

No runner-selection repository variable, self-hosted runner, or private-machine
desktop is supported. Keep the ARM64 leg native; cross-compilation alone would
not prove that the produced executable starts on the target architecture.

Owner actions
-------------

Repository owners may tune ``workflow_dispatch`` or branch triggers when
required, but branch protection must still include both stable matrix checks:

* ``Native validation (x64)``
* ``Native validation (arm64)``

Store payload, artifact-retention, and release settings are
separate owner decisions. Workflow changes do not create or remove GitHub
settings, submit to Partner Center, retire hardware, or create tags and
releases.
