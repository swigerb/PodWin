Physical release validation with Microsoft Scout
================================================

Purpose and timing
------------------

Microsoft Scout performs this manual validation on one physical x64 PC and
one physical ARM64 PC. A separate report and verdict are required for each
architecture. Run this procedure after every release candidate is published,
then again after Microsoft certifies the Store package.

There are two phases:

* **Phase A - pre-certification:** install the unsigned Store-build MSIX
  package from the GitHub release in Windows Developer Mode. The package is
  named ``PodWin.App_<version>_x64.msix`` or
  ``PodWin.App_<version>_arm64.msix`` and its release SHA-256 is listed in
  ``SHA256SUMS-store.txt``. This proves the exact Store-build package,
  installation, launch, capability reporting, and a real WSLc journey. It does
  not prove Microsoft Store certification or signing.
* **Phase B - post-certification:** install the Microsoft-signed Store package
  with ``winget install --id 9P48Q1CXZ8KH --source msstore``. This proves the
  certified Store package and Store identity. It does not prove the unsigned
  package or replace WACK, Partner Center, or owner-only submission evidence.

Both phases use the Store build. About must show the Store channel and the
running architecture. Direct Velopack ``Setup.exe`` assets are out of scope
unless the owner separately asks for them.

Draft GitHub releases are not visible to Scout. The owner or coordinator gives
Scout the exact package files and SHA-256 values in a per-release file.

Strict safety rules
-------------------

Read this whole document first. A human is watching and must approve each consent-bearing step.

1. Use only fixtures that start with ``podwin-qual-``. Read and approve every
   create, pull, Run, stop, restart, start, delete, image removal, session
   termination, and other mutating consent in PodWin.
2. Never run ``wsl --shutdown``, run WACK, sign anything, change WSL or WSLc
   configuration, change Windows Update or Defender, or touch Docker Desktop,
   registry login, Partner Center, Store credentials, or signing.
3. Do not delete or modify any session, container, image, network, or volume
   that does not start with ``podwin-qual-`` or that PodWin did not create
   for this test. The only CLI mutation allowed is the network fixture command
   in the optional extended check.
   Install no software, including the Windows SDK, and change no Windows setting
   except those the human watcher explicitly approves in this procedure.
4. Use one install source at a time. The Store copy and a registered unsigned
   MSIX share package identity ``MightyB.PodWin``. Remove one before installing
   the other.
5. Stop and ask the human watcher about anything unexpected, including an
   unknown outcome, a retained item without a matching fixture name, or an
   operation that continues outside PodWin's consent dialog.
6. No secrets, tokens, environment values, container logs, inspect payloads, account names, or private identifiers belong in the report or screenshots.
7. Stop at an IT-policy block. Record ``Fail`` or ``Not run`` and do not retry.
8. Never turn ``Skip`` into ``Pass``. Never retry silently.
9. Windows SmartScreen or another warning is recorded verbatim. The human
   watcher decides whether to continue; Scout does not bypass or disable the
   warning.
10. Text scaling is a Windows setting. The human watcher approves the 200
    percent change and approves restoring it after the check.

Verdicts and evidence
---------------------

Every step ends with exactly one verdict:

* ``Pass`` - the stated pass condition was observed.
* ``Fail`` - the step ran and did not meet the pass condition.
* ``Skip`` - the watcher or procedure deliberately excludes this step.
* ``Not run`` - no result was produced because of a blocker or stopped
  procedure.

Give each step one line of evidence: what was seen. Quote exact on-screen text
for a failure. Do not omit a retry or turn it into a pass.

Package preparation
-------------------

Phase A: unsigned Store package
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Before installing, download only the package named by the per-release file.
Compare the downloaded file with the release SHA-256 list in
``SHA256SUMS-store.txt``. If the hash differs, stop and record Fail.

Unsigned MSIX package installation requires Developer Mode.

If Developer Mode is off, Scout stops and asks the human watcher; Scout never changes it.

On Windows PowerShell, use:

.. code-block:: powershell

   $msix = '<downloaded-msix-path>'
   (Get-FileHash -LiteralPath $msix -Algorithm SHA256).Hash

If makeappx.exe is not found, record the Phase A install as Not run. The
human watcher decides whether to install the Windows SDK; Scout installs
nothing on its own.

If a Microsoft Store copy is registered, remove it first:

.. code-block:: powershell

   Get-AppxPackage MightyB.PodWin
   Get-AppxPackage MightyB.PodWin | Remove-AppxPackage

Install the package as the current user:

.. code-block:: powershell

   $mk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" `
     -Recurse -Filter makeappx.exe |
     Where-Object FullName -like '*\x64\*' |
     Select-Object -Last 1 -ExpandProperty FullName
   & $mk unpack /p $msix /d <unpacked-directory> /o
   Add-AppxPackage -Register <unpacked-directory>\AppxManifest.xml
   Get-AppxPackage MightyB.PodWin |
     Select Name,Architecture,Version,InstallLocation

Phase B: Microsoft-signed Store package
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

After Microsoft certification, install from the Store with:

.. code-block:: powershell

   winget install --id 9P48Q1CXZ8KH --source msstore

If the Store listing is not live, mark every Phase B step Not run. Detect the
installed copy before changing sources:

.. code-block:: powershell

   Get-AppxPackage MightyB.PodWin |
     Select Name,Architecture,Version,InstallLocation

An existing copy has no separate app settings for this check. Confirm the
package identity and source, then remove the existing copy before installing
the other copy.

Machine baseline
----------------

Use these commands on both tracks:

.. code-block:: powershell

   [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
   Get-CimInstance Win32_OperatingSystem |
     Select Caption,OSArchitecture,BuildNumber
   wsl --version
   wslc version
   wslc system session list
   Get-AppxPackage MightyB.PodWin |
     Select Name,Architecture,Version,InstallLocation

Record Windows edition and build, architecture, CPU, WSL version, WSLc version,
package source, identity, and version.

Track x64
---------

Use a physical x64 Windows PC. Create
``scout-x64-<version>-report.md``.

1. **Machine and runtime baseline.** Record all baseline values and save the
   read-only command output locally. Every existing session is a baseline
   item, not a cleanup target.
2. **Package hash.** In Phase A, compare ``Get-FileHash`` with the release
   ``SHA256SUMS-store.txt`` value before installation. In Phase B, record the
   Store package identity and installed version. Stop on hash mismatch.
3. **Install and first launch.** Install only the selected source and launch
   PodWin. Open Settings > About. Pass only if version, architecture, and Store
   channel agree with the release.
4. **Read readiness.** Open Environment or Containers and record WSL and WSLc
   readiness. A newer-than-tested notice does not itself block readiness.
5. **Discover sessions.** Choose **Discover** (Alt+D). Read existing sessions
   only. Do not mutate a session that predated this test.
6. **Create or reconnect.** Choose **Create session** (Alt+M). The Setup dialog
   has a **Session name** field. Use ``podwin-qual-x64`` and 2 CPUs and
   2048 MiB. The confirmation is titled ``Create & connect '{0}'?`` and names
   the exact session and effects. Choose **Create session**. Read and approve
   the consent. On a later launch, choose **Discover** (Alt+D), choose
   **Check state** (Alt+H), confirm **Check state**, then rediscover and pick
   the session in the **Existing WSLc session** picker (Alt+W), and choose
   **Connect** (Alt+T).
7. **Pull alpine.** On Images, choose **Pull image…**, review with
   **Review pull…**, read the pull consent, and choose **Pull image**. Pass
   when ``alpine:latest`` appears.
8. **Pull nginx for the second container.** Pull ``nginx:alpine`` through the
   same Pull image flow. Pass only when it appears.
9. **Check Run validation and Run wizard.** Open Images, choose the **Run…** row action
   named **Run image as a container**. In the **Run image** dialog, test and
   record exact text for an empty name, a name containing a space, an empty
   argument line, host port 0, host port 70000, and only one of Host port or
   Container port. Never choose **Run** on an invalid form.
10. **Run podwin-qual-run1 and start a container.** In **Run image**, set **Container name** to
    ``podwin-qual-run1``. Set **Arguments** to exactly these three lines:

    .. code-block:: text

       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

    The form says exactly "One argument per line. No shell."
    Arguments are one per line with no shell.
11. **Review Run.** The form fields are **Image**, **Container name**,
    **Arguments**, **Publish one port to this PC only**, **Host port**, and
    **Container port**. Fixed address is 127.0.0.1. Choose **Review**. The
    consent is titled ``Run {0}?`` and lists a Session row, followed by Image,
    Image ID, Name, Arguments, a Network row with value Bridged, and a Published port row showing
    ``127.0.0.1:{host} → {container}/tcp`` or ``No published ports``.
    Its primary button is **Run**. Read and approve once.
12. **Verify running state.** Pass only when **Container is running** appears
    and Containers shows ``podwin-qual-run1`` as Running. The result dialog
    has message ``The container was created and started.`` and a Container ID.
13. **Inspect and open its logs.** Open Inspect and verify real inspect data without
    displaying environment values. Open Logs, choose Follow, see live ticks,
    then stop following.
14. **Run podwin-qual-run2.** Pull nginx is already complete. Open its Run
    dialog, set name ``podwin-qual-run2``, turn **Publish one port to this PC
    only** On, set Host port 18080 and Container port 80, review and approve.
    Run read-only:

    .. code-block:: powershell

       curl.exe http://127.0.0.1:18080/

    Pass if the nginx page text is returned.
15. **Stop, restart and start.** On ``podwin-qual-run1``, read and approve
    Restart, record title ``Restart container podwin-qual-run1?``, verify
    Running, then Stop with title ``Stop container podwin-qual-run1?``, then
    Start with title ``Start container podwin-qual-run1?`` and verify the same
    container is Running again.
16. **Delete with Cancel.** Try Cancel once on
    ``Delete container podwin-qual-run1?`` and verify nothing changed. Then
    stop and delete ``podwin-qual-run1`` and ``podwin-qual-run2`` with specific
    approval for each.
17. **Optional Stats.** Open the run's resource snapshot with its own consent.
    It is a one-snapshot check, not a streaming result.
18. **Optional Events.** If offered, open Watch session events, choose
    **Start watching** with consent, record future events, and close it.
19. **Optional network delete.** Before this check, use the only CLI mutation:

    .. code-block:: powershell

       wslc --session <session> network create podwin-qual-net1

    The built-in network Delete action must show
    ``Delete is unavailable because built-in networks cannot be deleted.``
    For ``podwin-qual-net1``, open Networks, give the read consent, choose
    Delete, review ``Delete network podwin-qual-net1?``, Cancel once, then delete
    and confirm inventory refresh. Never use this check to mutate another network.
20. **Read volumes.** Give read consent and record read-only inventory only.
21. **Theme and scaling.** Spot check Light, Dark, and one high-contrast theme.
    With human approval, set text scaling to 200 percent and complete keyboard-
    only navigation with visible focus, then restore the setting.
22. **Agent Sandboxes and MCP.** Leave the Agent Sandboxes page and MCP server
    OFF unless the owner gives separate written authorization.
23. **Cleanup.** Remove remaining containers and remove ``nginx:alpine`` and
    ``alpine:latest`` with PodWin and consent. Reconnect or terminate only
    ``podwin-qual-x64``.
24. **Uninstall.** In Phase A remove the unpacked package with
    ``Remove-AppxPackage`` and delete only the unpacked fixture folder.
    In Phase B uninstall from Settings > Apps or with ``Remove-AppxPackage``.
25. **Retained data.** Confirm the owned-session disk and ownership record remain
    under ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` by design. Do not
    delete it.

Track ARM64
-----------

Use a physical ARM64 Windows PC. Create
``scout-arm64-<version>-report.md``.

1. **Machine and native process baseline.** Record all machine values and use
   the OS architecture command to confirm ARM64.
2. **Native process check.** Open Task Manager Details, show the
   ``Architecture`` column, find ``PodWin.exe``, and verify it says ``ARM64``.
   This confirms the running process is native ARM64 and is not emulated. ``x64`` or ``x86`` with
   emulation is a Fail for this native-process check.
3. **Package hash.** In Phase A compare ``Get-FileHash`` with the ARM64 release
   SHA-256 before installation. In Phase B verify Store package identity,
   architecture and version.
4. **Install and About.** Install one source only, launch, and verify Store
   channel and ARM64 architecture in Settings > About.
5. **Readiness and discovery.** Record WSL and WSLc readiness, then choose
   Discover and inventory sessions without mutating existing ones.
6. **Create or reconnect.** Follow the exact x64 sequence, with session name
   ``podwin-qual-arm64``. Use the **Session name** field and approve the
   ``Create & connect '{0}'?`` consent.
7. **Pull alpine.** Use **Pull image…**, **Review pull…**, and **Pull image**
   consent, and verify ``alpine:latest``.
8. **Pull nginx.** Pull ``nginx:alpine`` and verify it appears.
9. **Check Run validation.** Open **Run…** / **Run image as a container** and
   record exact text for empty name, name with a space, empty argument line,
   host port 0, host port 70000, and only one port field. Never press Run.
10. **Run podwin-qual-run1.** Set **Arguments** to exactly these three lines:

    .. code-block:: text

       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

    Arguments are one per line with no shell.
11. **Review and run.** Read **Run image** fields and the ``Run {0}?`` consent,
    then choose **Run** once.
12. **Verify running and logs.** Confirm **Container is running**, open Inspect,
    and open Logs, Follow live ticks, then stop following.
13. **Run podwin-qual-run2.** Name ``podwin-qual-run2``, publish
    127.0.0.1:18080 to container port 80, and verify nginx with
    ``curl.exe http://127.0.0.1:18080/``.
14. **Restart, Stop and Start.** Use the exact consent titles and restore
    ``podwin-qual-run1`` to Running.
15. **Cancel Delete and delete fixtures.** Cancel one Delete consent and verify
    no state changed. Stop and delete both run containers with consent.
16. **Optional Stats and Events.** Give separate consent for each and record
    only the observed outcome.
17. **Optional network delete.** Use the same single CLI network fixture
    command and PodWin's read and delete consents.
18. **Read volumes and themes.** Perform read-only volume inventory and
    Light, Dark and high-contrast spot checks.
19. **Text scaling and keyboard.** At 200 percent text scale, use keyboard-only
    navigation and verify visible focus, then restore the human-approved setting.
20. **Agent Sandboxes and MCP.** Leave both OFF.
21. **Cleanup and uninstall.** Remove both containers and both images, terminate
    only ``podwin-qual-arm64``, and uninstall using the same phase-specific
    method. Do not delete the retained Store session disk or ownership record.

Earlier qualification evidence is not carried over. This procedure verifies
the exact package and real WSLc behavior for this release.

Owner-only exclusions
---------------------

Narrator checks, including the Run form live-region item tracked in #153,
real mixed-DPI/multi-monitor checks, Partner Center, and Store submission stay
owner-only. Scout must mark these Not run and never infer a Pass.

Report template
---------------

Copy this literal block into the named report:

.. code-block:: text

   # Microsoft Scout physical release validation

   Report: <x64-or-arm64>
   Version: <version>
   Release page: <public-release-url>
   Date and UTC time: <YYYY-MM-DD HH:mm>

   ## Machine

   * Windows edition:
   * Windows build:
   * OS architecture:
   * CPU/model:
   * WSL version:
   * WSLc version:
   * PodWin process architecture:
   * Package phase: <A unsigned Store package or B Store>
   * Package source:
   * Package identity:
   * Installed package version:

   ## Package identity and hash

   * Asset or Store package:
   * Expected SHA-256:
   * Observed SHA-256:
   * Hash verdict: <Pass/Fail/Skip/Not run>
   * Install source: <A or B>
   * Developer Mode: <for Phase A>

   ## Per-step table

   | Step | Verdict | Evidence |
   |---|---|---|
   | 1 | Not run | |

   ## Deviations

   <Exact unexpected text or behavior; none if none.>

   ## Screenshots

   <File names only, saved locally; no secrets or sensitive output.>

   ## Honest limits

   <One machine, one Windows build, one WSLc version, package phase,
   and unperformed owner-only steps.>

After Scout returns
-------------------

The coordinator compares the report against the release hashes and versions.
The coordinator posts a summary to the release tracking issue and to issue
#20 (ARM64 qualification). No close or qualification claim is made on Scout's
word alone.

Per-release preparation
-----------------------

The coordinator substitutes:

* Release version and public GitHub release URL.
* x64 Store-build package name and SHA-256.
* ARM64 Store-build package name and SHA-256.
* Store ID ``9P48Q1CXZ8KH``.
* Store install command ``winget install --id 9P48Q1CXZ8KH --source msstore``.
* Phase A and Phase B availability.
* Expected Windows, WSL, and WSLc versions.

Scout prompt: x64
~~~~~~~~~~~~~~~~~

.. code-block:: text

   Read this whole file first. Follow the strict safety rules. This is a
   manual physical x64 test for the public release named by the coordinator.
   Run only Track x64, use no repository or source access, and return
   scout-x64-<version>-report.md. A human watcher must approve every
   consent-bearing step. Stop at an IT-policy block and do not retry.

Scout prompt: ARM64
~~~~~~~~~~~~~~~~~~~

.. code-block:: text

   Read this whole file first. Follow the strict safety rules. This is a
   manual physical ARM64 test for the public release named by the coordinator.
   Run only Track ARM64, use no repository or source access, and return
   scout-arm64-<version>-report.md. A human watcher must approve every
   consent-bearing step. Stop at an IT-policy block and do not retry.

Related
-------

* `RC qualification checklist <rc-qualification.rst>`_
* `Release runbook <release-runbook.rst>`_
* `ARM64 results template <arm64-results-template.rst>`_
* `Installer lifecycle <installer-lifecycle.rst>`_
* `Run configuration <../run-configuration.rst>`_
