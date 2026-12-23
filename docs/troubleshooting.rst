Troubleshooting PodWin
======================

This page accompanies the `User guide <user-guide.rst>`_.
Errors do not establish an empty inventory, stopped VM,
or permission to change runtime state.

Discovery and prerequisites
---------------------------

Most prerequisite notices link to failure-specific Microsoft documentation.
The shell-level architecture-specific notice (shown only when PodWin cannot
recognize the processor architecture) replaces the prerequisite checklist, has
no Microsoft setup link, and hides **Check again**. Empty-session notices do not link to the user guide or
troubleshooting pages. Use the available guidance before changing your
separately installed runtime.
PodWin checks
``%PROGRAMFILES%\WSL\wslc.exe``; it does not search arbitrary locations or install,
update, or elevate WSLc. Windows 11 22H2 is the Direct app minimum; the Store
package requires Windows 11 24H2 (build 26100). Neither minimum proves that all WSL
components are healthy. Before discovery, PodWin checks the reviewed host/client/
SDK configuration, the WSL package version, and SDK component readiness. Unknown
or unqualified results block discovery and reads; they do not establish an empty
inventory.

Match the displayed discovery notice:

Prerequisite failures use specific titles: **Container features aren't available
on this PC**, **Runtime configuration is not qualified**,
**WSLc was not found**, **Windows WSL was not found**, **WSL version could not
be read**, **WSL is below the required version**, **Virtual Machine Platform is
missing**, **Microsoft WSL package is missing**, **PodWin needs an update**,
**WSLc reported an unknown missing component**, **Windows or WSLc details could
not be checked**, **WSL version check failed**, and **WSLc component check
failed**. Read the specific reason and any numeric HRESULT. The `Getting
started requirements <user-guide.rst#getting-started>`_ distinguish the Direct
and Store installation baselines. The SDK-owner probe applies in both builds
to a qualified host on Windows 11 24H2, 25H2 or 26H2 (builds 26100, 26200 or
26300) or a newer build, on x64 or Arm64. On builds 26100 and 26200, owned-session, image-pull and
agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later.
On build 26300 and later, installed runtimes 3.0.3 or later work for those routes.
CLI-route reads and image, network and volume removal need Windows 11 build
22621 or later and WSLc client 3.0.3 or later. Direct and Store channel gates
apply; the Store bundle has a build 26100 minimum and contains native x64 and Arm64
packages.
PodWin runs natively on Arm64. Builds newer than the reviewed set show an informational
notice. Only a processor architecture PodWin cannot recognize makes runtime operations
unavailable. On other hosts, review official setup guidance
with your administrator, then retry; PodWin does not install components,
elevate or start a session as part of these checks.

* **Container features aren't available on this PC:** PodWin
  could not recognize this PC's processor architecture, so container features that use the WSLc
  runtime are unavailable. PodWin has not changed
  anything on this PC. You can still review PodWin settings and local
  diagnostics, and read the offline user guide.

* **WSLc executable not found:** Review `official WSLc setup
  <https://learn.microsoft.com/windows/wsl/wsl-container>`_ and the standard
  installation location, then choose **Retry discovery**.
* **WSLc access denied:** Review installation permissions with your
  administrator, then retry. PodWin does not elevate.
* **WSLc discovery timed out:** Review setup guidance and retry. The CLI
  deadline is 30 seconds; readiness remains unknown after a timeout.
* **WSLc response could not be read:** The response is unreadable or unsupported.
  Review setup guidance and retry; no inventory result was applied. Do not
  treat this as proof of no sessions.
* **WSLc discovery failed** or **WSLc readiness is unknown:** Review setup
  guidance and retry. If it persists, use the local diagnostic evidence below.
* **WSLc version is missing, malformed or older:** PodWin requires WSLc 3.0.3 or later.
  Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions.
  After successful discovery, PodWin shows the informational "Newer than tested"
  notice when the WSLc client is newer than 3.1.0; it never blocks. It shows the same notice, with a Windows-build sentence, when the Windows build is 26100 or later and not reviewed (26100, 26200, 26300 or 28000). PodWin refuses missing, malformed or older-than-3.0.3
  WSLc client and runtime versions, with the reason shown. Host and channel
  gates apply. PodWin runs on x64 and Arm64. Hands-on verification covers x64 on Windows 11 builds 26100, 26200 and 26300 and one Arm64 device (a Snapdragon X2 Elite PC on build 28000 with WSLc 3.1.0, container create, pull, inspect, logs, stats, events, Stop, Delete, image removal and Agent Sandbox). Newer Windows builds run with an informational notice. The human sandbox trial stays x64-only.
  PodWin can read one on-demand, session-wide resource usage snapshot of the running containers in the exact PodWin-owned session after consent. This is a single snapshot with no live, auto-refreshing, or streaming stats; runtime metrics that are not reported are shown as "Not reported". Open Watch session events from the session status flyout in the title bar. Choose Start watching in the dialog to start the stream; events from before Start are not available. If the stream ends or fails, or the PodWin-owned session or owner changes, the dialog marks the watch disconnected and the timeline incomplete.
  Consult setup guidance before changing versions, then retry.
  PodWin-owned sessions, image pull and Agent Sandboxes need Windows 11 build 26100 or later. On builds 26100 and 26200, owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later. On build 26300 and later, installed runtimes 3.0.3 or later work for those routes.
  PodWin is built with WSLc SDK 3.1.0. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming requires installed WSLc runtime 3.0.5 or later on every build.
  CLI-route reads and removals require Windows 11 build 22621 or later and WSLc client 3.0.3 or later.
* **PodWin needs an update:** This version of PodWin does not support the WSL
  version on this PC. Check the Microsoft Store for a PodWin update, then choose
  **Check again**. **Create session**, **Reconnect**, **Pull image** and **Run** show the
  same advice when the SDK that PodWin is built with refuses the request.
* **The installed version of WSL is too old for this action:** **Create session**,
  **Reconnect**, **Pull image** and **Run** show this when the installed WSL does not
  support the request. Run ``wsl --update`` in a terminal, then try again. PodWin never
  updates WSL for you.
* **WSL containers are turned off:** A Windows policy (``AllowWSLContainer``) turns
  off WSL containers on this PC, so the WSLc client stops before it lists anything.
  **Create session** and **Reconnect** show the same reason. PodWin cannot change the
  policy. Ask your administrator, then choose **Retry discovery**.
* **Your organization does not allow images from a registry:** A policy on this PC
  limits which registries WSLc may use, so an image pull from another registry stops
  with this reason. Use an allowed registry or ask your administrator.
* **No existing WSLc sessions:** Discovery succeeded but found none. Discovery
  cannot create one; **Create session** can, after you confirm its dialog. Review
  `Choose the intended runtime and session
  <runtime-architecture.rst#choose-the-intended-runtime-and-session>`_ rather
  than expecting another engine's containers to appear.

Retry only repeats discovery. It does not create or connect a session. Selecting
a session does not authorize an inventory read: choose **Connect**, check the
name and VM-impact warning, and explicitly confirm. Canceling is not an error.

Owned session storage
---------------------

**A retained PodWin session already exists on this PC. Choose Reconnect to use
it. To start a new session instead, first remove the retained session; see the
Install channels section of the user guide.**

PodWin found a channel-owned ``owner-v2.json`` that passed its local validation.
Direct uses ``PodWin`` under
``%LOCALAPPDATA%\PodWin.Sessions.Direct``; Store uses ``PodWinStore`` under
``%USERPROFILE%\.podwin\PodWin.Sessions.Store``. The Create request did not
delete, replace, or register any session data. Choose **Reconnect** to reopen
the retained disk. If you intend to start over instead, close PodWin and follow
only the matching `Install channels
<user-guide.rst#install-channels>`_ removal steps.

This reusable-session notice is distinct from the unusable-data caution and
neutral storage failure below, and from the Store private-access warning. The
local storage check does not read WSLc or start a VM.

**PodWin found retained session data or an incomplete session folder on this PC
that it can't reuse. PodWin never deletes it. To start over, close PodWin and
follow the Install channels section of the user guide for removal steps.**

PodWin found the channel root, but its ownership record, session identity, settings,
contents, or disk identity cannot be reused. This includes an interrupted Create
and a root left without ``owner-v2.json``. Both **Create session** and **Reconnect**
are hidden because neither action can safely use or replace the data. Close PodWin,
preserve the data, and follow the matching `Install channels
<user-guide.rst#install-channels>`_ removal steps only after confirming that the
channel's exact WSLc session registration is absent.

**PodWin could not create or open its private session storage. The session action
did not start a session.**

No storage-originated launch could proceed. This neutral message does not claim
that retained data exists. PodWin did not delete or replace retained data and did
not start a session. Preserve the channel root, close PodWin, and report the
exact message with the action you attempted. If the retained-data caution is shown
instead, use the Install channels removal steps above. If PodWin names a path with
the required private access policy, follow the access-repair steps in the user
guide instead.

Log and inventory failures
--------------------------

**Runtime prerequisites are unavailable. Review setup guidance and retry.**
means the prerequisite recheck blocked the read. Return to **Discover** for the
specific prerequisite notice, address it, and confirm the exact session again.

If the runtime or session identity changed, choose **Discover** and connect
again, confirming the exact intended session.
Do not substitute a default session or a similarly named WSL distribution.

**Operation failed**, **Stale**, or **Inventory unavailable** means the read
did not establish a current result. Existing rows/counts can be last known.
Choose Refresh after addressing the failure; if runtime/session identity changed,
discover and reconnect instead. Clear filters only to investigate a no-matches
message, not to dismiss an error.

The shell's **Operation failed** notice uses fixed guidance for the failure
category, not exception messages, runtime stderr, or file paths. A failure does
not prove that a requested change had no effect; refresh before retrying it.
Validation and image-pull refusals also use fixed guidance.

**Logs** in the container selection inspector needs exactly one selected container from a current successful
snapshot with a valid, unambiguous ID, and the connected exact session. A stale
snapshot, busy operation, invalid or ambiguous ID, or multiple selection
prevents the Logs tab from opening. Opening the Logs tab leaves it **Idle** and
starts no log stream: choose **Follow**, and PodWin first rechecks prerequisites
and both the exact session ID and name. The Logs tab shows only the generic
failure below for a failed recheck, so return to **Discover** to see the specific
prerequisite notice or to confirm the exact session again. A failed log stream
does not mark the container snapshot stale or clear the selection; after fixing
the cause, choose **Follow** again.

**Log following failed. No automatic reconnect was attempted.** means the
recheck failed, the runtime log process exited with a nonzero code, or the
stream otherwise failed. PodWin shows no runtime details, never reconnects on
its own, and keeps the lines already received on screen. After a failure or
**Log stream ended**, choose **Stop** to release the finished stream, then
**Follow** to start a new one; a new stream clears the previous lines and
counters. Lines labeled ``[stderr]`` are container output, not by themselves a
CLI failure.
Other Logs tab messages:

* **Stopping logs timed out. The process may still be stopping; close the dialog
  and check runtime status.** means PodWin waited five seconds for the log
  process to end.
* **Logs could not be started. Confirm the connection and try again.** means the
  start request itself failed.
* **Tail size must be a whole number from zero through 2,147,483,647.** and
  **Enter a valid UTC date and time, or leave Since empty.** mean no stream
  started; correct the field and choose **Follow** again.
* **Acknowledge the secrets warning before copying or saving logs.** means
  **Copy** or **Save** did nothing until you select the acknowledgment.
  **The Windows clipboard is unavailable. No logs were copied.** and **Logs
  could not be saved.** mean the export did not happen; the displayed lines are
  unchanged.

Switching to another details tab, closing the dialog, or exiting PodWin cancels
a running stream, and returning to the **Logs** tab does not resume it. PodWin
saves no log text automatically; **Save** writes only to a file you choose.

**WSLc did not finish within 30 seconds.** and output safety-limit errors apply
to PodWin's one-shot CLI reads, such as discovery, inventory, and inspect. They
fail the operation without partial results, and PodWin bounds each output stream
of those reads at 2,000,000 characters. There is no app setting to bypass these
limits. They do not apply to the streaming Logs tab, which follows until the
output ends, it fails, or you stop it, and keeps only the most recent 2,000
lines of up to 4,096 characters each.

An output-limit or other non-cancellation failure shows the fixed **Operation
failed** notice, leaves PodWin open, and does not apply a partial inventory.
Previously successful rows remain marked stale until a successful refresh.
Overlapping shell operations are refused with safe guidance. If another dialog
is already open, a second request is declined and does not grant consent.

**Pull image…** opens the pull dialog while a session is connected and no pull runs.
**Review pull…** in that dialog stays disabled, and the dialog shows **Pull unavailable**,
until a PodWin-owned environment is confirmed Running: **Create session** or
**Reconnect**, then a consented **Check state**. **Read networks** stays disabled until
the same confirmation. Direct and Store use the same gate, with ``PodWin`` and
``PodWinStore`` respectively. Connecting to or selecting an external session
does not enable them, and no setting bypasses that gate.

An empty successful inventory belongs only to the connected session. See the
`runtime comparison <runtime-architecture.rst#choose-the-intended-runtime-and-session>`_
for separate inventories. PodWin cannot inspect Docker Desktop's engine.

Closing PodWin
--------------

If an operation is still running, a close request is remembered rather than
dropped. PodWin shows **Operation in progress**:
**PodWin will close when the current operation finishes. If PodWin holds a
session, you'll be asked before it's released.** The close resumes automatically
when the current operation finishes. No second close request is needed. This
also applies to owner-flow work and the Direct update work tracked as an active
operation.

When PodWin owns a session or an owner operation is still in flight, the close
waits for that owner work and then asks for consent before it releases anything.
A known owner is identified by its exact name/ID and workload interruption
warning. PodWin asks **Close PodWin and release its session after an unknown
outcome?** when it could not confirm an earlier owner-start request. In both
cases, choose **Release and close** to release the retained owner handle or
**Cancel** to keep PodWin open and release nothing. Retained disks and ownership
records are not deleted, external sessions are not terminated, and continuing
workloads in the background is not guaranteed. Reconnect re-registers a retained
disk.
Without an owner or owner operation in flight, close proceeds without a
release dialog.

If the close confirmation cannot be shown because another dialog is open or
the window's Xaml root is unavailable, PodWin shows **Shutdown incomplete**:
**The close confirmation could not be shown. No shutdown was requested. Close
other dialogs and try again.** PodWin does not treat this state as a declined
release or release an owner. Close the other dialog and close PodWin again.

If owner or teardown work takes more than three seconds, PodWin shows
**Closing PodWin**: **PodWin closes after its current session work and cleanup
finish. It doesn't skip releasing a session it owns.** This notice means work
is still completing; the owner gate, sandbox close, and owner release are never
time-boxed or skipped. After the owner phase completes, provider disposal is
bounded so that service cleanup cannot keep the window or process open
indefinitely.

**Shutdown incomplete** means owner or teardown cleanup failed before the owner
phase completed. It is not an empty or stopped environment. Runtime actions are
disabled once teardown starts. The notice reads **PodWin couldn't finish
releasing what it owns. The window stays open and runtime actions are disabled.
Close again to retry. Workload state is unknown.** Close again to retry an
owner-release or other pre-owner failure. If cleanup fails after the owner phase
completes, PodWin closes the window because no owner remains to release. A
provider-disposal timeout also closes the window and ends the process with an
error status. Do not delete retained disks as a workaround.

Normal close and Direct **Restart and apply** now use awaited teardown instead
of synchronous disposal of the async-only owner. A genuine teardown failure
records the fixed ``ShutdownFailed`` diagnostic and numeric HRESULT, not a
false ``StartupCrash``. A normal-close crash dialog is still a defect: report
the build, channel and action. The correction has fake regression coverage;
native close/restart, packaged Store and ARM64 qualification remain separate.

Agent sandbox retention
-----------------------

Kill Switch and TTL expiry stop a sandbox container but do not delete its disk.
The consent-gated ``destroy_sandbox`` MCP tool deletes the container and releases
the sandbox owner; it still retains the per-sandbox ownership record and VHDX.
Closing PodWin clears the in-memory sandbox registry and releases retained
owners, but does not delete those files or establish that every native artifact
was removed. The next launch does not scan or clean stale sandbox directories.

Direct sandbox data is under
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct``. Store sandbox data is under
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`` and is created only after a
consented sandbox create request. Store uninstall and Reset remove package-local
settings and diagnostics, not this external sandbox root. VHDX reclamation is
not available in the pinned SDK.

On **Agent Sandboxes**, use **Remove retained data** for one stopped sandbox.
The action is the preferred removal path and is not available through MCP.
PodWin verifies ownership, refuses data that is in use or still registered with
WSLc, and asks for confirmation. Cancel is the default.

**PodWin couldn't read its sandbox storage folder** means the inventory read
failed. Nothing was changed. Refresh after the folder or permissions are
available. If it remains unavailable, use the manual steps below.

**Something is using retained data** means PodWin found an open record, disk,
or other exclusive lock. Close other PodWin windows and programs that may hold
the sandbox open, wait for antivirus or backup scans to finish, and retry.
Do not copy or rename the VHDX while this result is shown.

**WSLc still lists sandbox** means the registration is still present. Wait a
moment and retry. If it remains listed after PodWin restarts, close PodWin and
use a read-only WSLc session list. Remove only that exact sandbox registration
through the supported process, then repeat the read-only list before using the
manual folder fallback.

**PodWin couldn't confirm with WSLc** means discovery prerequisites or runtime
output could not prove that the exact registration is absent. Check that WSLc
is installed and working and that the discovery notice is clear. If WSLc is
uninstalled or the check cannot succeed, close PodWin and use the manual steps
below. Do not delete files to work around this result.

**Sandbox is still active in this launch** means the live sandbox manager has
the ID. Destroy or stop the sandbox and wait for PodWin to observe it. It can
be removed after it stops or after PodWin restarts; a live result is never a
permission to remove files.

**Can't verify** is a folder status, not a removal approval. The item explains
whether the issue is a link or junction, permissions, unexpected content, an
ownership-record problem, or disk identity. PodWin never follows links and never
removes a folder with these problems. Repair permissions by following the
existing access-repair guidance only at the exact path named by PodWin. Never
move a VHDX through a link or junction. If you cannot restore a verified
private folder, close PodWin and remove only that exact GUID directory manually
after proving that its registration is absent.

**Retained data changed after PodWin measured it** means the folder or disk
identity changed after the check. Review the item, make sure no program is
changing it, and retry. PodWin deletes nothing for this result.

**Retained data for sandbox is no longer on this PC** means another process or
earlier action already removed the folder. Refresh the list. Nothing else was
removed.

**PodWin's sandbox storage folder is unavailable on this launch** means that
channel's external storage root could not be opened. No list or removal is
available for this launch. Reopen the app with its usual user profile and
channel, then refresh retained data.

**Couldn't read** is a read-only inventory state. Its detail shows the numeric
HRESULT. Refresh after storage permissions or transient I/O problems are
resolved. If it remains, use the manual fallback.

**PodWin couldn't check retained data** means an inventory or WSLc check failed
before confirmation. Nothing was removed. Read the result code, refresh, and
retry. This is not an approval for manual deletion.

**Partially removed** means an earlier removal stopped after deleting some
verified objects. Its item remains eligible for another **Remove retained data**
attempt. Use **Removal of retained data ... didn't finish** guidance to measure
what remains.

**Removal of retained data didn't finish** means PodWin verified some files were
removed but stopped before the folder was gone. Refresh and retry. The notice
reports the exact bytes removed and, when it can measure them, the bytes that
remain. If only unexpected files remain, do not use a bulk delete; close PodWin
and remove those files manually only after confirming that they belong at that
exact folder.

**PodWin couldn't measure what remains** means a partial removal could verify
the files already removed but could not measure the remaining files. Refresh
and retry; do not infer that nothing remains.

**Removed ... verified that its folder no longer exists** means the removal
succeeded and PodWin verified that the exact GUID folder is gone. The list
refreshes and the summary removes those bytes.

**PodWin couldn't remove retained data** means no verified deletion happened.
For an access-denied code such as ``0x80070005``, close PodWin and other
programs that may hold the files, repair permissions at the exact folder only,
and retry. If the result remains, use the manual fallback.

**Removal canceled. Nothing was removed.** means you chose **Cancel**, closed
the dialog, or canceled before deletion started. It changes nothing. Cancel is
available from the card's **Cancel** button while **Checking…** is active.

For the manual fallback, close PodWin, verify the exact GUID-named directory
and its ``owner-v2.json``, and use the supported WSLc process to remove only
that sandbox registration. Then remove only that one verified directory. Never
remove the whole ``.podwin`` directory, the
``PodWin.Sessions.Store`` owned-session root, or another sandbox directory as a
troubleshooting shortcut.

Settings and local diagnostics
------------------------------

The Direct build saves appearance, optional window placement, and sandbox
preferences in ``%LOCALAPPDATA%\PodWin.Settings.Direct\settings.json`` (schema 2).
On first load, a legacy ``%LOCALAPPDATA%\PodWin\settings.json`` is copied once to
that location; the legacy file is never moved or deleted. Earlier schemas
migrate only on explicit save with sandbox preferences disabled. Invalid
placement or sandbox preferences produce a warning without discarding other
valid settings; a missing or invalid allowlist is not an explicit deny-all
policy. Choose an appearance to save repaired defaults; window placement never
repairs or migrates the file on its own. An unsupported schema is
preserved, not overwritten. These preferences do not enable a sandbox runtime,
and the file contains no command output, credentials, or runtime state.
**Appearance changed for this launch only** means saving failed and the existing
file was preserved. The settings file survives uninstall, and so do any allowlisted sandbox host
names it contains. To reset settings, close PodWin and delete
``%LOCALAPPDATA%\PodWin.Settings.Direct\settings.json`` and, if it exists, the
legacy ``%LOCALAPPDATA%\PodWin\settings.json``. Do not delete
``PodWin.Sessions.Direct``; it holds session data and environment disks, not
settings. The Store build keeps ``settings.json`` and ``logs`` in its package's
LocalFolder, which uninstall or Reset removes. Store session ownership records
and VHDX storage are instead retained under
``%USERPROFILE%\.podwin\PodWin.Sessions.Store``; sandbox records and VHDX
storage use ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. Do not delete
either directory as a settings reset. Packaged activation and retention still require VM
qualification. If saving keeps failing, check local storage permissions.

Choose **Settings > Privacy and diagnostics > Open logs folder**. The Direct build uses
``%LOCALAPPDATA%\PodWin\logs``. Each channel retains ``diagnostics.log`` and up to two
rotations (``.1`` and ``.2``), each bounded at 256 KiB. Records contain UTC
timestamps, fixed event names from a closed list, and numeric HRESULTs. Event
names cover discovery, crash, startup and shutdown, sandbox, placement,
settings-migration, and retained-sandbox-storage events. The retained-storage
events are ``SandboxStorageInventoryFailed``, ``SandboxStorageRemoved``,
``SandboxStorageRemovalIncomplete``, and ``SandboxStorageRemovalFailed``. These entries never
include sandbox or session IDs, folder or file paths, file sizes, settings
values, command or log content, or other payload data. Records contain no raw
exception messages or inspect payloads. Nothing is uploaded. This is limited
diagnostic evidence, not a complete operation trace or a full crash dump.

**Logs folder unavailable** asks you to check local storage permissions and
File Explorer. An absent log does not prove no failure: startup or storage
problems can prevent recording.

For a non-security report, follow `Support <../SUPPORT.rst>`_. Include the About
version, the action you attempted, and a fixed app error label/code or sanitized
summary, not copied runtime output. Remove sensitive content from screenshots.
Do not upload credentials, environment files/values, inspect payloads,
application/container logs, or personal data.

Start at sign-in (Store build only)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

This section describes the Microsoft Store **Settings > Updates and startup > Start at sign-in** choice;
for Direct builds see `Direct start at sign-in <user-guide.rst#direct-start-at-sign-in>`_.
The Store choice is off until you turn it on and confirm PodWin's
consent dialog, and it uses only the package's Windows startup task, not a registry
Run key, Startup folder, or scheduled task. The consent dialog shows a **Channel**
label ("Microsoft Store version · Windows startup task") and an **Impact** summary
that PodWin asks Windows to start it at sign-in; Windows may decline the request.
Windows owns the choice, so PodWin
shows what Windows reports each time Settings opens:

* **Off. PodWin does not start when you sign in.**
* **On. PodWin starts when you sign in to Windows.** A sign-in launch behaves
  like opening PodWin yourself: it runs the same startup checks and nothing extra.
* **Off in Windows.** PodWin was turned off in **Settings > Apps > Startup** or in
  Task Manager. PodWin cannot override that choice; turn it back on there, then
  leave and reopen Settings to read it again.
* **Off by policy.** Windows reports that an administrator policy, or this
  device, does not allow PodWin to start at sign-in.
* **On by policy.** An administrator policy can start PodWin when you sign in.
  You can ask Windows to turn it off; if the policy requires it, Windows keeps
  it on and PodWin shows what Windows reports.
* **PodWin has not confirmed this Windows setting.** The state could not be read.
  Leave Settings and return to read it again; there is no separate retry button.
* **The Windows startup request did not complete (error 0x...)** or **Windows did
  not apply the change.** PodWin assumes nothing: the status above the message is
  what Windows reports now. Include the error code, not other text, in a report.

Microsoft documents that you must open PodWin at least once, or turn it on in
**Settings > Apps > Startup**, before Windows can start it at sign-in. Native
packaged verification of these states, and of the
setting's behavior across upgrade, reset and uninstall, is still outstanding.

Direct updates
--------------

**Updates require an installed Direct build. This development or folder build
cannot update.** is expected for folder publishes and development builds.
Replace the whole published folder with a newer one; do not copy individual files.

**Update failed (0x...). Nothing will be applied automatically. Retry the
action.** covers network, GitHub, storage and permission failures. It also
appears when restart is refused because a WSLc operation is still running, the
window is closing, or the PodWin-owned session changed. Finish or cancel the
WSLc operation, then repeat the step. While the repository is private and no
feed is published, a check can fail or find nothing; neither proves which
version is current.

**Update operation canceled. No restart was requested.** follows **Cancel
check**, **Cancel download** or closing the window. Start that step again when
ready. **Update in progress** means discovery and inventory actions are refused
until the update action finishes or is canceled.

Do not bypass Windows security warnings or install PodWin from unofficial
sources. Store package signing and signed update manifest verification remain release controls.

Startup errors and recovery
---------------------------

**PodWin ran into an unexpected error and must close.** is followed by one of
two outcomes. When a redacted diagnostic entry was saved to a known location,
the dialog shows that path and offers **Open diagnostics folder** and **Close**.
**Close** is the default; **Close** or **Esc** exits without opening the folder.
Press **Ctrl+C** to copy the message, including the path. If the location is not
available, the dialog reports that the entry was saved and points to
**Settings > Privacy and diagnostics > Open logs folder**. If the entry could
not be saved, check disk space and folder permissions for local app data, then
restart PodWin.

This is a standard Windows dialog, not part of PodWin's window, because it must
work even when PodWin's interface has already stopped. Windows draws it in the
light style even when Windows or PodWin uses **Dark**.

Failures before PodWin resolves its storage cannot be recorded. This includes a
build whose channel does not match its package identity, such as Direct files
run from an MSIX package or Store files run unpackaged. Use one channel's
complete, unmodified build; Direct and Store keep separate settings and logs.

Retained session storage access repair
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Choose **Repair access** in PodWin first. PodWin shows the exact path and says
which signed-in account will keep full control before changing anything. It
removes inherited permissions, changes no files, and never starts a session.
For manual fallback and for the complete permission-repair steps, follow the
`Retained session storage access repair
<user-guide.rst#retained-session-storage-access-repair>`_ section in the user
guide shipped with PodWin. The section identifies which Direct or Store file or
folder to repair from the path in PodWin's error message. If another account
owns the folder or it is a link, rename or delete it in File Explorer and then
choose Retry.

Recovering PodWin never requires deleting environment disks, running
``wsl --shutdown`` or changing WSL configuration. PodWin settings and logs are
separate from WSLc session state.

Legal documents and window activation
-------------------------------------

**Legal document could not be opened** reports either a missing installed
document or a Windows launch failure. Check the full app installation and try
again; the folder publish must retain ``LICENSE``, ``LICENSE.txt``, ``NOTICE``,
``NOTICE.txt`` and ``Assets\THIRD_PARTY_NOTICES.txt``. The About actions open the
``.txt`` files. Do not replace required legal files with blanks.

A second launch redirects to the existing window. If Windows declines foreground
focus, select PodWin from the taskbar rather than assuming it failed to start.
If redirection fails, the second launch exits without a window and reports the
reason only on standard error; the existing instance may still be running.
