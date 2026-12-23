Physical release validation with Microsoft Scout
================================================

Purpose and timing
------------------

Microsoft Scout performs this manual validation on one physical x64 PC and
one physical ARM64 PC. A separate report and verdict are required for each
architecture. Run this procedure after every release, once for the published
unsigned Store-build package and once for the Microsoft-certified Store
package. A watcher accompanies Scout for all consent-bearing actions.

Phase A - pre-certification uses the unsigned Store-build MSIX from the
coordinator's release files. It proves the exact Store-build package,
installation, launch, and real WSLc journey, but not Store certification or
signing. Phase B - post-certification uses the Microsoft-signed package from
the MightyB.PodWin Microsoft Store listing. It proves the certified Store
package and Store identity.

Record the Store channel in Settings > About. Settings > About shows no
running-process architecture; record architecture separately with
``Get-AppxPackage``, Task Manager, or Environment diagnostics.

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
   for this test. The only CLI mutation allowed is the named network fixture
   command in the optional extended check.
4. The only software installation allowed is the named PodWin package of the
   selected phase, installed by the watcher or by Scout with the watcher's
   explicit approval of the exact command. Install no other software. Do not
   change a Windows setting except an approved setting specifically named in
   a track.
5. Use one install source at a time. The registered unsigned package and Store
   package share identity ``MightyB.PodWin``. Before removal, confirm name,
   architecture, version, and install location. Do not infer that a setting is
   missing or that a copy is safe to remove from app settings alone.
6. Stop and ask the watcher about anything unexpected, including an unknown
   outcome, an unknown retained item, or work that continues outside PodWin's
   consent dialog. Never guess or retry silently.
7. No secrets, tokens, environment values, container logs, inspect payloads,
   account names, or private identifiers belong in the report or screenshots.
8. Stop at an IT-policy block. Record ``Fail`` or ``Not run`` and do not retry.
9. Never turn ``Skip`` into ``Pass``. Record warnings verbatim. The watcher,
   not Scout, decides whether to continue after SmartScreen or another warning.
10. For a 200 percent text-scaling check, the watcher approves the change and
    restoring it.

Verdicts and evidence
---------------------

End every numbered step with exactly one verdict:

* ``Pass``: the stated expected result was observed.
* ``Fail``: the step ran and did not meet the expected result.
* ``Skip``: the watcher or procedure deliberately excluded the step.
* ``Not run``: no result was produced because a stop condition blocked it.

Give each step one line of evidence. Quote exact on-screen text for a failure.
Record every retry.

Package preparation
-------------------

Phase A: unsigned Store package
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Before installing, download only the package named in the per-release inputs.
Compare the downloaded file with the release ``SHA256SUMS-store.txt`` value.
Use a case-insensitive comparison because Get-FileHash prints uppercase hex
and the release file can use lowercase hex:

.. code-block:: powershell

   $msix = '<downloaded-msix-path>'
   (Get-FileHash -LiteralPath $msix -Algorithm SHA256).Hash

If the hash differs, stop and record ``Fail``. For Phase A, the
watcher confirms Developer Mode in Settings. Scout never changes it. If Developer Mode
is off, Scout stops and records ``Not run``. Microsoft Learn documents the
settings location at
https://learn.microsoft.com/windows/advanced-settings/developer-mode.

Phase A uses Microsoft Learn's loose-file registration method only: MakeAppx
unpacks the selected package and Add-AppxPackage registers the resulting
manifest. These methods are documented at
https://learn.microsoft.com/windows/msix/package/create-app-package-with-makeappx-tool
and
https://learn.microsoft.com/windows/apps/develop/testing/loose-file-registration.
The watcher either installs the named PodWin package or explicitly approves
the exact command before Scout runs it. If makeappx.exe is not found, record
the Phase A install as ``Not run``. No alternative tool or installation method
may be improvised.

If a registered copy exists, the watcher must approve and perform removal
after identity is checked:

.. code-block:: powershell

   Get-AppxPackage MightyB.PodWin
   Get-AppxPackage MightyB.PodWin | Remove-AppxPackage

Install only the named PodWin package for Phase A as the current user:

.. code-block:: powershell

   $toolArchitecture = if (
     [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq
       [System.Runtime.InteropServices.Architecture]::Arm64
   ) { 'arm64' } else { 'x64' }
   $mk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" `
     -Recurse -Filter makeappx.exe |
     Where-Object FullName -like "*\$toolArchitecture\*" |
     Select-Object -Last 1 -ExpandProperty FullName
   if (-not $mk -and $toolArchitecture -eq 'arm64') {
     $mk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" `
       -Recurse -Filter makeappx.exe |
       Where-Object FullName -like '*\x64\*' |
       Select-Object -Last 1 -ExpandProperty FullName
     # This fallback intentionally runs x64 Windows SDK tooling under ARM64
     # emulation. It never changes the ARM64 package under test.
   }
   & $mk unpack /p $msix /d <unpacked-directory> /o
   Add-AppxPackage -Register <unpacked-directory>\AppxManifest.xml
   Get-AppxPackage MightyB.PodWin |
     Select Name,Architecture,Version,InstallLocation

Phase B: Microsoft-signed Store package
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

After certification, open the MightyB.PodWin listing in the Microsoft Store
and install Store ID ``9P48Q1CXZ8KH``. If the listing is not live, mark every
Phase B step ``Not run``. Before changing sources, inspect the registered
copy:

.. code-block:: powershell

   Get-AppxPackage MightyB.PodWin |
     Select Name,Architecture,Version,InstallLocation

The watcher must approve removal of an existing copy before removal outside
PodWin.

Machine baseline
----------------

Each track runs its own baseline commands. Keep the read-only output local.
At minimum record Windows edition and build, OS architecture, CPU model,
WSL version, WSLc version, and registered package name, architecture,
version, and install location. Existing sessions are baseline evidence, not
cleanup targets.

Per-release preparation
-----------------------

Before Scout begins, the coordinator substitutes:

* release version and public release URL;
* x64 and ARM64 Store-build package names and SHA-256 values;
* Store ID ``9P48Q1CXZ8KH``;
* Phase A and Phase B availability;
* expected Windows, WSL, and WSLc versions.

When a quoted title contains ``{0}``, ``{1}``, ``{host}``, or ``{container}``,
the on-screen dialog shows actual values. In PowerShell examples, replace
``<downloaded-msix-path>`` and ``<unpacked-directory>`` with watcher-approved
values before running. The WSLc session names are literal fixture names in
each track.

Track x64
---------

Use a physical x64 Windows PC. Create ``scout-x64-<version>-report.md``.

1. Machine and runtime baseline. Run the following read-only commands and save
   their output locally:

   .. code-block:: powershell

      [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
      Get-CimInstance Win32_OperatingSystem |
        Select Caption,OSArchitecture,BuildNumber
      wsl --version
      wslc version
      wslc system session list
      Get-AppxPackage MightyB.PodWin |
        Select Name,Architecture,Version,InstallLocation

   Microsoft Learn verifies ``wsl --version`` and ``wslc version`` but does
   not document ``wslc system session list``. The latter is an owner-provided,
   read-only command. Record its failure as ``Fail`` or ``Not run``; do not
   replace it with a guessed command.

   Record the required baseline fields. Every existing session is a baseline
   item, not a cleanup target. Expected result: the commands complete and the
   OS architecture evidence says x64; the package architecture, if present,
   also says x64. Stop rule: if a command is blocked, truncated, or shows an
   unexpected session, mark ``Not run`` or ``Fail`` and ask the watcher; do
   not mutate anything.

2. Package identity and hash. For Phase A, compare the downloaded package hash
   with the x64 value in ``SHA256SUMS-store.txt``. For Phase B, record package
   identity, architecture, version, and install location from
   ``Get-AppxPackage MightyB.PodWin``. Expected result: Phase A's SHA-256
   matches exactly; Phase B is MightyB.PodWin, x64, and the named release
   version. Stop rule: on a mismatch or unavailable package evidence, record
   ``Fail`` or ``Not run`` and stop before installation.

3. Install and first launch. Install only the selected package source, then
   launch PodWin from the installed package. Open Settings > About and record
   version and Store channel. Obtain architecture from ``Get-AppxPackage
   MightyB.PodWin``. Expected result: version and Store channel match the
   prepared inputs and package architecture is x64. Stop rule: if the package
   identity, source, version, channel, or architecture is wrong, record ``Fail``;
   do not continue to a session mutation.

4. Verify the running native process. After PodWin is running from step 3,
   open Task Manager > Details, enable the Architecture column, and find
   ``PodWin.exe``. Expected result: Architecture says ``x64``; this confirms
   a native x64 process and not emulation. Any other value is a ``Fail``.
   Stop rule: if the process is not found or architecture is unknown, stop
   and ask the watcher; do not infer the process architecture from the
   package alone.

5. Read readiness. Open Environment or Containers and record WSL and WSLc
   readiness. A newer-than-tested notice is recorded but is not itself a
   readiness failure. Expected result: PodWin reports the read-only readiness
   state and names no missing prerequisite. Stop rule: if readiness is unknown,
   malformed, blocked, or missing, mark ``Not run`` and ask the watcher.

6. Discover sessions. Choose **Discover** (Alt+D). Read the returned inventory
   and compare it with the baseline. Expected result: existing sessions are
   visible and no baseline session changed. Stop rule: if a session is missing,
   changed, or unknown, stop before Create, Reconnect, or any container action.

7. Create or reconnect the PodWin-owned session. Detect retained data by the
   flyout text **A retained PodWin session exists on this PC. Choose Reconnect to use it, or follow the Stored data section of the user guide to remove it before creating a new session.**
   or if **Reconnect** is enabled. If no retained PodWin session exists,
   choose **Create session** (Alt+M). In **Set up your PodWin session**, enter
   ``podwin-qual-x64``, 2 CPUs, and 2048 MiB in **Session name**, **CPUs**,
   and **Memory (MiB)**.
   Choose **Continue**, read **Create & connect '{0}'?**, and choose
   **Create & connect** only after the watcher approves.

   If one retained PodWin session exists, choose **Reconnect** (Alt+F), read
   **Reconnect & connect to '{0}'?**, and verify its displayed session name
   before choosing **Reconnect & connect**. If the retained session name shown
   in the confirmation is not ``podwin-qual-x64``, STOP: do not reconnect and
   do not terminate; ask the watcher.

   If PodWin reports **An empty private session folder is blocking creation. Remove the empty folder, then choose Create session.**
   STOP without removing it; ask the watcher. If PodWin reports **Retained PodWin session data cannot be reused**
   STOP; retained data is not deleted by PodWin. Expected result: the chosen
   consent completes for exactly ``podwin-qual-x64`` and the session is Running.
   Stop rule: on a different name, an unknown outcome, or either retained-data
   message, stop before any image or container mutation.

8. Pull alpine. On Images, choose **Pull image…**, choose **Type a reference** in
   **From**, type ``alpine:latest`` into
   **Image reference**, choose **Review pull…**, verify **Pull this image?**
   names ``alpine:latest``, then choose **Pull image** after approval. Expected
   result: ``alpine:latest`` appears in Images. Stop rule: if the typed image
   differs, the confirmation shows a different reference, or the pull outcome
   is unknown, record it and do not continue.

9. Pull nginx. On Images, choose **Pull image…**, choose **Type a reference** in
   **From**, type ``nginx:alpine`` into
   **Image reference**, choose **Review pull…**, verify **Pull this image?**
   names ``nginx:alpine``, then choose **Pull image** after approval.
   Expected result: ``nginx:alpine`` appears in Images. Stop rule: on a
   different reference, confirmation, or unknown pull outcome, do not open Run.

10. Validate the Run form. Open ``alpine:latest``, choose **Run…**, whose
    accessible action is **Run image as a container**. In the **Run image** dialog,
    establish a valid baseline: set **Container name** to
    ``podwin-qual-form``, set **Arguments** to:

    .. code-block:: text

       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

    The help text is **One argument per line. No shell.** Turn
    **Publish one port to this PC only** **On**. Set **Host port** to 18080 and
    **Container port** to 80. Verify **Review** is enabled for this baseline,
    then test only one invalid value at a time:

    * Empty **Container name** with the valid Arguments and port baseline:
      expect **Enter a container name.** and disabled **Review**.
    * **Container name** ``not valid`` with the other fields valid:
      expect **Start the name with a letter or digit. Use only letters, digits, underscores (_), periods (.) or hyphens (-).**
      and disabled **Review**.
    * Enter the three Arguments lines by typing them with Enter between lines,
      then clear the field and paste the same three lines. Each way must keep
      three separate lines and an enabled **Review**. Then, with Name and both
      ports valid, press Enter at the end of line 1 to insert an empty line
      (and separately paste text containing an empty line between lines 1 and
      2): expect **Line {0} is blank. Enter an argument or remove the line.**
      with the line number 2 in place of ``{0}``, both directly under
      **Arguments** and next to the disabled
      **Review**. Remove the empty line and verify that both messages clear and
      **Review** is enabled again.
    * Host port 0 while Container port is 80: the NumberBox clamps to 1 and
      **Review** remains enabled because both ports are then valid.
    * Host port 70000 while Container port is 80: the NumberBox clamps to 65535
      and **Review** remains enabled because both ports are then valid.
    * Container port 0 while Host port is 18080: the NumberBox clamps to 1 and
      **Review** remains enabled because both ports are then valid.
    * Container port 70000 while Host port is 18080: the NumberBox clamps to
      65535 and **Review** remains enabled because both ports are then valid.
    * Host port is 18080 and Container port is empty: expect
      **Enter a container port from 1 to 65535.** and disabled **Review**.
    * Container port is 80 and Host port is empty: expect
      **Enter a host port from 1 to 65535.** and disabled **Review**.

    Expected result: each observed error or clamp matches exactly; **Review**
    remains disabled for each still-invalid form and is never chosen. Stop rule:
    if any value is accepted without the stated behavior or a different error
    appears, choose Cancel and do not launch a container. After all cases are
    recorded, choose Cancel.

11. Configure podwin-qual-run1. On ``alpine:latest``, choose **Run…**. In the
    **Run image** dialog, set **Container name** to ``podwin-qual-run1``. Set
    **Arguments** to exactly:

    .. code-block:: text

       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

    Leave **Publish one port to this PC only** **Off**. Expected result: the
    dialog displays the exact three arguments and **Review** is enabled.
    Stop rule: if the form has an error or a different image, choose Cancel.

12. Review and approve the first run. Choose **Review**. Confirm the title
    **Run {0}?**. Verify rows **Session**, **Image**, **Image ID**, **Name**,
    **Arguments**, **Network** = **Bridged**, and **Published port** =
    **No published ports**. Confirm the chosen image and name. Choose **Run**
    once after approval.
    Expected result: the consent describes ``podwin-qual-run1`` with no
    published port, then closes for the result. Stop rule: if any consent row
    differs, choose Cancel and do not run.

13. Verify the running result. Expected result: **Container is running**
    appears with **The container was created and started.** and Containers
    shows ``podwin-qual-run1`` as Running with a Container ID. Stop rule: if
    the result is unknown, failed, duplicated, or names another container,
    stop and inspect no environment values.

14. Inspect and log the first container. Open Inspect, keep the environment
    values hidden, and verify PodWin shows redacted inspect data. Open Logs, choose
    **Follow**, then read and approve **Start following logs**. Observe live
    ``tick`` lines, then stop following. Expected result: the selected
    container name and ticks are visible while Follow is active.
    Stop rule: if environment values become visible or the inspect or log
    target is unknown, close the view and record ``Fail``.

15. Configure and run podwin-qual-run2. On ``nginx:alpine``, choose **Run…**.
    In the **Run image** dialog, set **Container name** to
    ``podwin-qual-run2``. Turn **Publish one port to this PC only** On, set
    **Host port** to 18080 and **Container port** to 80, choose **Review**, and
    verify **Published port** shows
    **127.0.0.1:{0} → {1}/tcp** with actual values 18080 and 80. Choose **Run**
    once after approval. Then run:

    .. code-block:: powershell

       curl.exe http://127.0.0.1:18080/

    Expected result: nginx page text is returned and Containers shows
    ``podwin-qual-run2`` Running. Stop rule: on a different consent, no page,
    or any non-fixture container, choose Cancel and stop.

16. Exercise Restart, Stop, and Start. On ``podwin-qual-run1``, read and
    approve **Restart container {0}?**, with the name substituted. Choose
    **Restart container** after the title is correct, then verify Running.
    Read and approve **Stop container {0}?**, choose **Stop container**, then
    read and approve **Start container {0}?** and choose **Start container**.
    Expected result: the same ``podwin-qual-run1`` returns to Running after
    each lifecycle action. Stop rule: if the title names another container or
    the state becomes unknown, stop without another mutation.

17. Cancel Delete, then delete fixtures. Choose Delete for
    ``podwin-qual-run1`` and verify **Delete container {0}?**. Choose Cancel
    once and verify the container remains. Then stop and delete
    ``podwin-qual-run1`` and ``podwin-qual-run2``, verifying each exact title
    and choosing **Delete container** separately. Expected result: Cancel
    changes nothing; each approved delete removes only its named fixture.
    Stop rule: on a different name or unexpected pre-delete inventory, stop
    and leave it.

18. Read an optional resource snapshot. On Containers, choose
    **Read resource usage**, read
    **Read resource usage for '{0}' (ID {1})?**, then choose **Read snapshot**
    after approval. Expected result: one session-wide snapshot is displayed;
    it does not imply live or per-run monitoring. Stop rule: on an unknown
    session title or stream-like behavior, close the view and record ``Fail``.

19. Watch optional session events. Open **WSLc session status** (Alt+Q), then
    choose **Watch session events**, read and approve
    **Start watching**. Record only future events while the view is open, then
    close it. Expected result: the exact owned session is watched and the
    result is clearly bounded to this open view. Stop rule: if
    **Watch session events** is not shown or stays disabled while PodWin shows
    the owned connected session, record ``Fail`` with the exact on-screen
    state and stop; do not improvise. On a different session, historical
    events, or an unexplained disconnect, close it and record ``Fail``.

20. Optionally create and delete one network fixture. After watcher approval
    before running it, run the only allowed CLI mutation:

    .. code-block:: powershell

       wslc --session podwin-qual-x64 network create podwin-qual-net1

    This command is owner-provided and is not documented by Microsoft Learn. A
    failure is recorded as ``Fail`` or ``Not run``; do not improvise a
    replacement. On Networks, choose **Read networks** and approve its consent.
    After the read, open the row actions menu of a built-in network and verify
    its disabled Delete notice shows
    ``Delete is unavailable because built-in networks cannot be deleted.``.
    For ``podwin-qual-net1``, choose Delete, verify
    **Delete network {0}?**, Cancel once, then read and approve
    **Delete network**. Expected result: Cancel changes nothing and the approved
    deletion removes only ``podwin-qual-net1`` after inventory refresh.
    Stop rule: on any other network name or an unexpected delete result, stop.

21. Read volumes. On Volumes, choose **Read volume inventory**, give the read
    consent, and record read-only inventory. Expected result: inventory is
    displayed without a volume mutation. Stop rule: if the action names a
    delete, create, or other mutation, do not continue and record ``Fail``.

22. Spot-check themes and text scaling. Record Light, Dark, and one
    high-contrast theme. With watcher approval, set text scaling to 200 percent,
    use keyboard-only navigation to verify visible focus, then restore scaling.
    Expected result: controls remain readable and reachable in each mode, and
    scaling is restored. Stop rule: if the watcher does not approve a setting
    or restoration fails, stop; do not infer ``Pass``.

23. Leave Agent Sandboxes and MCP off. Expected result: Agent Sandboxes and the
    MCP server remain off throughout this track. Stop rule: if separate owner
    authorization is absent, never enable either feature.

24. Clean up the owned session and images. After both containers are gone,
    remove each image separately. Open the row menu for ``nginx:alpine``,
    choose **Remove…**, verify **Remove {0}?** names that image, and choose
    **Remove image** without the force option. Repeat for ``alpine:latest``.

    Close PodWin while ``podwin-qual-x64`` is open. Verify that **Close PodWin and
    release its session?** names that exact session, choose **Cancel**, and
    confirm that the window stays open. Close again and choose **Release and
    close**. PodWin must exit without an error dialog. Open it, choose
    **Reconnect** (Alt+F), then **Reconnect & connect**, and confirm that the
    same session connects.

    Terminate only ``podwin-qual-x64`` if this track created or reconnected
    that exact fixture. If the selected session is not ``podwin-qual-x64``,
    STOP: do not terminate it and leave it unchanged. Never terminate any
    other pre-existing session. Choose **Terminate** (Alt+Y), verify
    **Terminate {0} (ID {1})?** names that exact session and ID, and choose
    **Terminate session** after approval. Expected result: only
    ``podwin-qual-x64`` stops; Disks are retained. Stop rule: if name, ID,
    title, or confirmation differs, choose Cancel and ask the watcher.

25. Before uninstall, exercise the Store lifecycle. In Phase B, Update in place
    from the previously certified Store version, if available, and confirm that
    the owned-session disk and settings survive. Then open Settings > Apps >
    PodWin > Reset, confirm settings reset, and confirm that the owned-session
    disk remains retained. Never delete retained session data. In Phase A,
    mark both checks Not run. Expected result: the Phase B update and Reset
    preserve settings as specified and retain the owned-session disk. Stop rule:
    if retained data is deleted or reset behavior is different, record Fail and
    do not uninstall.

    Uninstall the selected package. In Phase A, remove the unpacked package
    with watcher approval and delete only the unpacked fixture directory. In
    Phase B, uninstall MightyB.PodWin from Settings > Apps or with the
    watcher-approved ``Remove-AppxPackage`` command. Expected result:
    ``Get-AppxPackage MightyB.PodWin`` no longer reports the selected copy.
    Stop rule: on a different package, owner, or install location, stop; never
    remove it.

26. Record retained data, but do not delete it. Confirm the owned-session disk
    and ownership record remain under
    ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` by design. Expected result:
    the path is recorded as retained, not deleted. Stop rule: if another path
    is returned or its contents cannot be identified, stop and ask the watcher.

Track ARM64
-----------

Use a physical ARM64 Windows PC. Create
``scout-arm64-<version>-report.md``.

1. Machine and runtime baseline. Run the following read-only commands and save
   their output locally:

   .. code-block:: powershell

      [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
      Get-CimInstance Win32_OperatingSystem |
        Select Caption,OSArchitecture,BuildNumber
      wsl --version
      wslc version
      wslc system session list
      Get-AppxPackage MightyB.PodWin |
        Select Name,Architecture,Version,InstallLocation

   Microsoft Learn verifies ``wsl --version`` and ``wslc version`` but does
   not document ``wslc system session list``. The latter is an owner-provided,
   read-only command. Record its failure as ``Fail`` or ``Not run``; do not
   replace it with a guessed command.

   Record the required baseline fields. Every existing session is a baseline
   item, not a cleanup target. Expected result: the commands complete and the
   OS and package evidence says ARM64. Stop rule: if a command is blocked,
   truncated, or shows an unexpected session, record ``Fail`` or ``Not run``
   and ask the watcher; do not mutate anything.

2. Package identity and hash. For Phase A, compare the downloaded package hash
   with the ARM64 value in ``SHA256SUMS-store.txt``. For Phase B, record package
   identity, architecture, version, and install location. Expected result:
   Phase A's hash matches; Phase B is MightyB.PodWin, ARM64, and the prepared
   release version. Stop rule: on a mismatch or unavailable package evidence,
   stop before installation.

3. Install and launch. Install only the selected ARM64 package source. Launch
   PodWin and keep it running. Open Settings > About and record version and
   Store channel; obtain package architecture from ``Get-AppxPackage
   MightyB.PodWin``. Expected result: version, channel, and package
   architecture match ARM64 release inputs. Stop rule: on a different package,
   identity, or source, record ``Fail`` and do not mutate a session.

4. Verify the running native process. After PodWin is running from step 3,
   open Task Manager > Details, enable the Architecture column, and find
   ``PodWin.exe``. Expected result: Architecture says ``ARM64``; this confirms
   a native ARM64 process and not emulation. Any ``x64`` or ``x86`` value is a
   ``Fail``. Stop rule: if the process is not found or architecture is unknown,
   stop and ask the watcher; do not infer native ARM64 from the package alone.

5. Read readiness and discover sessions. Open Environment or Containers and
   record WSL and WSLc readiness. Then choose **Discover** (Alt+D), read the
   inventory, and compare it with the baseline. Expected result: readiness is
   reported, discovery completes, and existing sessions are unchanged.
   Stop rule: on an unknown, blocked, missing, or changed result, stop before
   session mutation.

6. Create or reconnect the PodWin-owned session. Detect retained data by the
   flyout text **A retained PodWin session exists on this PC. Choose Reconnect to use it, or follow the Stored data section of the user guide to remove it before creating a new session.**
   or if **Reconnect** is enabled. If none exists, choose **Create session**
   (Alt+M). In **Set up your PodWin session**, enter ``podwin-qual-arm64``,
   2 CPUs, and 2048 MiB in **Session name**, **CPUs**, and **Memory (MiB)**.
   Choose **Continue**, read **Create & connect '{0}'?**, and choose
   **Create & connect** after approval.

   If a retained PodWin session exists, choose **Reconnect** (Alt+F), read
   **Reconnect & connect to '{0}'?**, and verify its displayed name before
   choosing **Reconnect & connect**. If the retained session name shown in the
   confirmation is not ``podwin-qual-arm64``, STOP: do not reconnect and do
   not terminate; ask the watcher.

   If PodWin reports **An empty private session folder is blocking creation. Remove the empty folder, then choose Create session.**
   STOP without removing it. If PodWin reports **Retained PodWin session data cannot be reused**
   STOP without deletion. Expected result: the approved operation completes
   for exactly ``podwin-qual-arm64`` and the session is Running. Stop rule:
   on a different name, unknown result, or retained-data message, stop before
   any image or container mutation.

7. Pull alpine. Choose **Pull image…**, choose **Type a reference** in **From**,
   type ``alpine:latest`` into
   **Image reference**, choose **Review pull…**, verify **Pull this image?**
   names ``alpine:latest``, then choose **Pull image** after approval.
   Expected result: ``alpine:latest`` appears in Images. Stop rule: on a
   different reference, confirmation, or unknown pull outcome, do not open Run.

8. Pull nginx. Choose **Pull image…**, choose **Type a reference** in **From**,
   type ``nginx:alpine`` into
   **Image reference**, choose **Review pull…**, verify **Pull this image?**
   names ``nginx:alpine``, then choose **Pull image** after approval.
   Expected result: ``nginx:alpine`` appears. Stop rule: on a different
   reference, confirmation, or unknown result, do not continue.

9. Validate the Run form. Open ``alpine:latest``, choose **Run…**, whose
   accessible action is **Run image as a container**. In the **Run image** dialog, set
   **Container name** to ``podwin-qual-form`` and **Arguments** to:

   .. code-block:: text

      sh
      -c
      i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

   The help text is **One argument per line. No shell.** Turn
   **Publish one port to this PC only** **On**. Set **Host port** to 18080 and
   **Container port** to 80. Verify **Review** is enabled, then test one value
   at a time:

   * Empty **Container name** while Arguments and ports are valid: expect
     **Enter a container name.** and disabled **Review**.
   * **Container name** ``not valid`` while other fields are valid: expect
     **Start the name with a letter or digit. Use only letters, digits, underscores (_), periods (.) or hyphens (-).**
     and disabled **Review**.
   * Enter the three Arguments lines by typing them with Enter between lines,
     then clear the field and paste the same three lines. Each way must keep
     three separate lines and an enabled **Review**. Then, with Name and ports
     valid, press Enter at the end of line 1 to insert an empty line (and
     separately paste text containing an empty line between lines 1 and 2):
     expect **Line {0} is blank. Enter an argument or remove the line.** with
     the line number 2 in place of ``{0}``, and disabled **Review**.
     Remove the empty line and verify the error clears and **Review** is
     enabled again.
   * Host port 0 while Container port is 80: expect the box clamps to 1 and
     **Review** remains enabled because both ports are then valid.
   * Host port 70000 while Container port is 80: expect the box clamps to 65535
     and **Review** remains enabled because both ports are then valid.
   * Container port 0 while Host port is 18080: expect the box clamps to 1 and
     **Review** remains enabled because both ports are then valid.
   * Container port 70000 while Host port is 18080: expect the box clamps to
     65535 and **Review** remains enabled because both ports are then valid.
   * Host port is 18080 and Container port is empty: expect
     **Enter a container port from 1 to 65535.** and disabled **Review**.
   * Container port is 80 and Host port is empty: expect
     **Enter a host port from 1 to 65535.** and disabled **Review**.

   Expected result: each clamp or exact error is observed and no invalid form
   reaches **Review**. Stop rule: on a different behavior, choose Cancel and do
   not launch a container. After all cases are recorded, choose Cancel.

10. Configure podwin-qual-run1. On ``alpine:latest``, choose **Run…**. In the
    **Run image** dialog, set **Container name** to ``podwin-qual-run1``, and
    set **Arguments** to:

    .. code-block:: text

       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done

    Leave **Publish one port to this PC only** **Off**. Expected result: the exact
    three lines are present and **Review** is enabled. Stop rule: if an error
    or different image appears, choose Cancel.

11. Review and approve the first run. Choose **Review**, verify **Run {0}?**
    and rows **Session**, **Image**, **Image ID**, **Name**, **Arguments**,
    **Network** = **Bridged**, and **Published port** = **No published ports**.
    Confirm ``podwin-qual-run1`` and choose **Run** once after approval. Expected
    result: the consent exactly describes that name and the alpine image with
    no published port. Stop rule: on any different row, image, or name, choose
    Cancel.

12. Verify running, inspect, and logs. Expected result: **Container is running**
    appears with **The container was created and started.** and a Container
    ID. Open Inspect and keep the environment values hidden. Open Logs, choose
    **Follow**, approve **Start following logs**, then follow ``tick`` lines
    and stop following. Stop rule: if environment values become visible, the
    result or container is unknown, or no live ticks appear, record ``Fail``.

13. Configure and run podwin-qual-run2. On ``nginx:alpine``, choose **Run…**.
    In the **Run image** dialog, set **Container name** to
    ``podwin-qual-run2``, turn **Publish one port to this PC only** On, set
    **Host port** to 18080 and **Container port** to 80, choose **Review**, and
    verify **127.0.0.1:{0} → {1}/tcp** resolves to 18080 and 80. Choose
    **Run** once after approval. Then run:

    .. code-block:: powershell

       curl.exe http://127.0.0.1:18080/

    Expected result: nginx page text is returned and ``podwin-qual-run2`` is
    Running. Stop rule: on another consent, image, port, or no page, stop.

14. Exercise Restart, Stop, and Start. On ``podwin-qual-run1``, approve
    **Restart container {0}?**, choose **Restart container**, verify Running,
    approve **Stop container {0}?**, choose **Stop container**, approve
    **Start container {0}?**, and choose **Start container**. Expected
    result: each title names ``podwin-qual-run1`` and it is Running at the end.
    Stop rule: on another name or unknown state, do not continue mutating it.

15. Cancel Delete, then delete both fixtures. Verify **Delete container {0}?**
    names ``podwin-qual-run1`` and Cancel it once. Confirm it remains. Stop and
    delete ``podwin-qual-run1`` and ``podwin-qual-run2``, verifying each exact
    title and choosing **Delete container** separately. Expected result:
    Cancel changes nothing and approved deletes remove only the two named
    fixtures. Stop rule: on any other name or inventory, leave all containers
    unchanged.

16. Read optional Stats and Events. On Containers, choose
    **Read resource usage**, verify
    **Read resource usage for '{0}' (ID {1})?**, and choose **Read snapshot**.
    Open **WSLc session status** (Alt+Q), then optionally choose
    **Watch session events**, approve **Start watching**, record future
    events only, and close it. Expected result: one session-wide snapshot and,
    if selected, one bounded live watch for the exact session. Stop rule: if
    **Watch session events** is not shown or stays disabled while PodWin shows
    the owned connected session, record ``Fail`` with the exact on-screen
    state and stop; do not improvise. On an unknown session or
    stream/disconnect behavior, close it and record ``Fail``.

17. Optionally create and delete one network fixture. After watcher approval
    before running it, run:

    .. code-block:: powershell

       wslc --session podwin-qual-arm64 network create podwin-qual-net1

    This command is owner-provided and is not documented by Microsoft Learn. A
    failure is recorded as ``Fail`` or ``Not run``; do not improvise a
    replacement. On Networks, choose **Read networks** and approve its consent.
    After the read, open the row actions menu of a built-in network and verify
    its disabled Delete notice shows
    ``Delete is unavailable because built-in networks cannot be deleted.``.
    For ``podwin-qual-net1``, choose Delete, verify
    **Delete network {0}?**, Cancel once, then approve **Delete network**.
    Expected result: Cancel changes nothing and the approved deletion removes
    only ``podwin-qual-net1``. Stop rule: on any other name or result, stop.

18. Read volumes, themes, scaling, and keyboard focus. On Volumes, choose
    **Read volume inventory**, give the read consent, and record read-only
    inventory. Spot-check Light, Dark, and one high-contrast theme. With
    watcher approval, use 200 percent text scaling and keyboard-only
    navigation, verify visible focus, and restore scaling. Expected result:
    inventory is read-only; controls remain readable and reachable; scaling is
    restored. Stop rule: on a mutation prompt, missing focus, or restoration
    failure, stop and do not infer ``Pass``.

19. Leave Agent Sandboxes and MCP off. Expected result: neither Agent Sandboxes
    nor the MCP server is enabled. Stop rule: without separate owner
    authorization, never enable either feature.

20. Clean up images and terminate the owned session. Remove each image
    separately. Open the row menu for ``nginx:alpine``, choose **Remove…**,
    verify **Remove {0}?** names that image, and choose **Remove image**
    without force. Repeat for ``alpine:latest``.

    Close PodWin while ``podwin-qual-arm64`` is open. Verify that **Close PodWin and
    release its session?** names that exact session, choose **Cancel**, and
    confirm that the window stays open. Close again and choose **Release and
    close**. PodWin must exit without an error dialog. Open it, choose
    **Reconnect** (Alt+F), then **Reconnect & connect**, and confirm that the
    same session connects.

    Terminate only ``podwin-qual-arm64`` if this track created or reconnected
    that exact fixture. If the selected session is not ``podwin-qual-arm64``,
    STOP: do not terminate it and leave it unchanged. Never terminate any other
    pre-existing session. Choose **Terminate** (Alt+Y), verify **Terminate {0}
    (ID {1})?** names that session and ID, and choose **Terminate session**.
    Expected result: only ``podwin-qual-arm64`` stops; Disks are retained. Stop
    rule: on a different name, ID, title, or confirmation, choose Cancel and
    ask the watcher.

21. Uninstall and record retained data. Before uninstall, exercise the Store
    lifecycle. In Phase B, Update in place
    from the previously certified Store version, if available, and confirm that
    the owned-session disk and settings survive. Then open Settings > Apps >
    PodWin > Reset, confirm settings reset, and confirm that the owned-session
    disk remains retained. Never delete retained session data. In Phase A,
    mark both checks Not run. Expected result: the Phase B update and Reset
    preserve settings as specified and retain the owned-session disk. Stop rule:
    if retained data is deleted or reset behavior is different, record Fail and
    do not uninstall. In Phase A, remove the selected
    unpacked package with watcher approval and delete only its unpacked
    fixture directory. In Phase B, uninstall MightyB.PodWin from Settings >
    Apps or with watcher-approved ``Remove-AppxPackage``. Record the owned
    session disk and ownership record remaining under
    ``%USERPROFILE%\.podwin\PodWin.Sessions.Store``; do not delete it.
    Expected result: the selected package is no longer registered and the
    retained path is recorded. Stop rule: on another package, source, path, or
    owner, stop and remove nothing.

Earlier qualification evidence is not carried over. This procedure verifies
the exact package and real WSLc behavior for this release.

Owner-only exclusions
---------------------

Narrator checks, including the Run form live-region check tracked in #153,
real mixed-DPI and multi-monitor checks, Partner Center, and Store submission
remain owner-only. Scout marks them ``Not run`` and never infers a ``Pass``.

Report template
---------------

Copy this block into the architecture-specific report:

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

The coordinator compares the report against release hashes and versions and
posts a summary to the release tracking issue and #20. No qualification or
close claim is made on Scout's word alone.

Scout prompt: x64
~~~~~~~~~~~~~~~~~

.. code-block:: text

   Read this whole file first. This is a manual physical x64 test for the
   public release named by the coordinator. Run only Track x64, use no
   repository or source access, and return scout-x64-<version>-report.md.
   A human watcher approves every consent-bearing step. Stop at an IT-policy
   block and do not retry.

Scout prompt: ARM64
~~~~~~~~~~~~~~~~~~~

.. code-block:: text

   Read this whole file first. This is a manual physical ARM64 test for the
   public release named by the coordinator. Run only Track ARM64, use no
   repository or source access, and return scout-arm64-<version>-report.md.
   A human watcher approves every consent-bearing step. Stop at an IT-policy
   block and do not retry.

Related
-------

* `RC qualification checklist <rc-qualification.rst>`_
* `Release runbook <release-runbook.rst>`_
* `ARM64 results template <arm64-results-template.rst>`_
* `Installer lifecycle <installer-lifecycle.rst>`_
* `Run configuration <../run-configuration.rst>`_
