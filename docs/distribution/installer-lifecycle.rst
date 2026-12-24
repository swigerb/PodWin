PodWin installer and uninstall lifecycle
========================================

This document records the current installer integration and the required
lifecycle behavior for PodWin's Direct and Store channels. Velopack hook names
and Windows behavior below are checked against the Velopack 1.2.161 reference
documentation and source linked at the end. Hook implementation and
clean-machine verification remain follow-up work. The Direct build targets
Windows 11 22H2 (10.0.22621.0). The Store manifest separately sets
``MinVersion`` to 10.0.26100.0 (Windows 11 24H2) and ``MaxVersionTested`` to
10.0.26300.0. The Store bundle contains x64 and ARM64 packages. Native ARM64
install and launch evidence is recorded in #75. WSLc runtime operations run on ARM64;
hands-on verification covers one ARM64 device only (build 28000, WSLc 3.1.0).
The Store channel is the only supported channel; the Direct sections describe
the optional unsigned build.

Current Direct state
--------------------

``src\PodWin.App\Program.cs`` calls
``Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).OnBeforeUninstallFastCallback(static _ => RemoveOwnedStartupValue()).Run()``
before starting the application only under the
``#if PODWIN_DIRECT && !PODWIN_UI_SMOKE`` guard. It registers exactly one
callback, ``OnBeforeUninstallFastCallback``, which removes only the exact
PodWin-owned Run value (see `Direct sign-in startup cleanup`_). It registers
no install, first-run, update, or restart callbacks. Except for that uninstall
callback, the design below is not implemented.

Direct hook and shortcut design
-------------------------------

When hooks are implemented, keep Velopack startup as early as it is now, before
any UI. Use the documented C# callbacks for narrowly scoped, local bookkeeping:

* ``OnAfterInstallFastCallback`` runs after extraction and before install
  completion. Keep it bounded to essential install bookkeeping.
* ``OnFirstRun`` runs during the application's normal first launch after
  installation. It may mark first-run state; normal application onboarding
  belongs in the ordinary UI flow, not in an installer callback.
* ``OnBeforeUpdateFastCallback`` and ``OnAfterUpdateFastCallback`` run around an
  update. ``OnRestarted`` is the normal-launch callback when Velopack restarts
  the app after applying an update.
* ``OnBeforeUninstallFastCallback`` runs before Velopack removes the app.
  The Direct build uses it to remove only the exact PodWin-owned Run value
  that launches this installation (see below).

Fast callbacks must finish within Velopack's limits: 30 seconds for install and
uninstall, and 15 seconds for update callbacks. They must not show UI and
cannot cancel the install, update, or uninstall. Keep every lifecycle callback
fast and noninteractive. No callback may start, stop, inspect, delete, or
otherwise mutate WSL or WSLc state, including sessions, VHDX files, or disks.
Uninstall must not depend on a callback to preserve user data.

Velopack's Windows installer creates Desktop and Start Menu root shortcuts by
default (subject to the package's ``--shortcuts`` setting). Its uninstaller
removes shortcuts it finds for the application. PodWin should not duplicate
that work in hooks. A future custom shortcut location must be verified to be
removed on uninstall; do not remove unrelated shortcuts.

Data retention policy
---------------------

For the Direct channel, ``--packId PodWin`` makes the Velopack install root
``%LOCALAPPDATA%\PodWin``. Logs, cache, and exports are inside that root.
Velopack 1.2.161 removes the entire root on uninstall, so those files are
removed.

Direct settings now live outside the root, in
``%LOCALAPPDATA%\PodWin.Settings.Direct\settings.json``, and are retained across
uninstall. The sibling ``%LOCALAPPDATA%\PodWin.Sessions.Direct`` directory is
also outside the root and is retained; it holds session data, not settings.
Agent sandbox data has another sibling root,
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct``. Closing the application, updating,
or uninstalling it releases retained owners. Destroy deletes the sandbox
container, and Kill Switch or TTL expiry stops it, but none of those paths
deletes the per-sandbox ownership record or VHDX. The next PodWin launch does
not scan or clean stale sandbox directories. Use **Remove retained data** on
**Agent Sandboxes** to remove one stopped sandbox folder, or select several and
use **Remove selected**, after specific confirmation. PodWin must verify the
ownership record and disk, confirm that
nothing holds it open, and confirm that WSLc no longer lists the sandbox.
There is no automatic cleanup. The owned-session root is the only root that
Reconnect re-registers.

* Logs, cache, and exports remain under the root and are intentionally removed.
  This is the privacy-conservative default; the owner may override it.
* Migration is copy-only. On first load, an existing legacy
  ``%LOCALAPPDATA%\PodWin\settings.json`` is copied once. The legacy file is
  never moved or deleted.
* Retained preferences may include allowlisted sandbox host names. These
  survive uninstall.

**Direct settings retention is implemented in code but not qualified by a real
uninstall (#74).** An unsigned local Direct build, 0.74.1 to 0.74.2, was
exercised on 2026-11-19. An owner-directed agent run on the owner's development
machine, using a PodWin-clean profile, covered install, first launch, shortcut
launch, a Velopack update (``Update.exe apply`` of the full package), uninstall,
and reinstall. These behaved as documented. Settings were retained with an
unchanged hash.

That run does not qualify #74. Still unqualified: a signed build (#73); a clean
machine or disposable profile; Run-value cleanup, because Start at sign-in was
not enabled; and session-data retention, because no WSLc session existed. The
owner-gated clean-machine checklist remains the acceptance path. Do not describe
uninstall as verified to retain session data or to remove the Run value until
those checks are performed. Do not add cleanup that sweeps unrelated
``%LOCALAPPDATA%`` paths.

For Store, settings and diagnostics remain under the package's
``ApplicationData.Current.LocalFolder``. Windows removes that package data on
uninstall and Reset, so those files are intentionally expendable. The owned
session, ownership record, and VHDX storage are under
``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` instead. This is outside
AppData and survives package uninstall and Reset. The package lifecycle is
OS-managed; PodWin adds no uninstall hook and never uses uninstall or Reset to
remove WSLc session data. The separate Store sandbox root is
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. ``.podwin`` is in the classic
Windows user profile, so it roams with classic roaming profiles; administrators
who want to exclude PodWin data can apply the Windows roaming-profile
``ExcludeProfileDirs`` policy.
Store uninstall and Reset remove package-local settings and diagnostics, not
this external sandbox root. Each consented sandbox gets a GUID-named directory
with a private current-user ACL. Destroy, exit, update, uninstall, and Reset do
not delete its retained ownership record or VHDX, and PodWin performs no
next-start stale-directory cleanup. The in-app **Remove retained data** and
**Remove selected** actions delete only the stopped sandbox folders that the
person chose, each after the same ownership, in-use, registration, and consent
checks. They do not remove the owned-session root, the sandbox root, or another
GUID folder.

Install only one PodWin Store package per Windows user. A Store package and any
sideloaded development package share the external ``.podwin`` root, so parallel
Store installations cannot own independent retained sessions.

Microsoft documents that virtualized packaged apps redirect new files in
``AppData`` to a private per-user, per-package location and clean those writes
when the package is removed. Writes outside the package are allowed when the
user has permission. Therefore ``%LOCALAPPDATA%`` is not a retention boundary
for the Store session. See `Understanding how packaged desktop apps run on
Windows
<https://learn.microsoft.com/windows/msix/desktop/desktop-to-uwp-behind-the-scenes>`_.

WSLc session safety
-------------------

Application exit, update, Reset, or uninstall releases the PodWin-owned WSLc
registration. It must not silently delete the PodWin ownership record or
VHDX/disks. This applies to both channels, regardless of whether an installer
or operating system removes PodWin's local files. Reconnect reads the retained
record and disk, then re-registers the exact channel-owned session. The Store
storage boundary now meets this invariant in code. VM qualification must still
prove uninstall and Reset retention before release.

The sandbox lifecycle is deliberately different. Kill Switch and TTL stop the
exact container. The consent-gated Destroy path deletes the container but
retains its GUID directory, ownership record, and VHDX. Closing PodWin releases
the manager and clears its in-memory registry; it does not claim native cleanup
or delete sandbox storage. There is no automatic or stale-sandbox cleanup. The
user can ask Windows to compact one stopped disk from the **Storage** card after
a review. That deletes nothing, and it is off until it has been proven on a real
PC. The user can remove one stopped sandbox folder, or several after one review, in
the app with **Remove retained data** or **Remove selected** after specific
confirmation. PodWin first verifies
ownership, that nothing holds the folder open, and that WSLc no longer lists the
sandbox.

PodWin does not yet implement an app workflow for removing an owned session.
The eventual flow must require specific confirmation and tell the user which
exact session and associated disk data are affected, that removal is
destructive, and that uninstall itself does not perform that action. Until
that flow exists, do not treat session removal through PodWin as an available
step. If managing a session outside the app is necessary, give the user one
procedure that cannot delete data. Close PodWin and run ``wslc info``, which
lists the registered WSLc sessions and changes nothing. If it lists the exact
session, restart Windows and run it again. WSLc keeps its session list in memory,
so a restart clears it. If the session is still listed after the restart, keep
the folder and ask for help. Remove remaining PodWin files only after ``wslc info``
no longer lists the session and after verifying they belong to it. For Store,
remove only ``%USERPROFILE%\.podwin\PodWin.Sessions.Store``. The session is named
``PodWin`` unless the user chose another name; early versions used ``PodWinStore``.
Prefer the in-app **Remove retained data** action for a stopped sandbox. Keep the
manual fallback for a folder PodWin cannot verify: close PodWin, verify its full
GUID and ownership record, check with ``wslc info`` that the sandbox is no longer
listed (restart Windows if it is), and then remove only the exact folder. In Direct,
use ``%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<32-hex ID>``. In Store, use
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>``. Do not remove
the whole ``%USERPROFILE%\.podwin`` directory or the Direct/Store owned-session
root. Do not recommend
``wsl --shutdown``, broad filesystem deletion, or removal of unrelated WSLc
sessions.

Direct sign-in startup cleanup
------------------------------

The Direct build's ``DirectStartup`` backend owns the
``HKCU\Software\Microsoft\Windows\CurrentVersion\Run`` value named ``PodWin``.
It is wired as an opt-in, consent-gated Direct Settings control; Direct adds
that Run value only after that confirmation. The
``OnBeforeUninstallFastCallback`` removes the value only when it launches this
installation's ``PodWin.exe``. A value pointing elsewhere is kept, and other
startup entries are never touched. Cleanup is local, bounded, and
noninteractive, and it never touches WSLc state. If the installation path cannot
be resolved or the registry cannot be read, cleanup changes nothing. This path
has not been qualified by a real uninstall on a clean machine (#74).

Store lifecycle
---------------

Store is distributed as MSIX from the same source, without Velopack. Windows
owns package install, update, shortcut, and uninstall behavior; updates are
Store-managed. The Store package declares the opt-in ``PodWinStartup``
``windows.startupTask``. Windows manages the task's registration and enabled
state with the package lifecycle; PodWin must not add a separate Run key or
Startup-folder entry. Uninstall must not try to emulate Velopack hooks.

The package's LocalFolder is OS-managed and removed on uninstall or Reset.
Only settings and diagnostics live there. Owned-session and per-sandbox storage
live outside the package/AppData boundary, use PodWin's private current-user
ACLs, and are retained. This resolves the Store storage blocker pending VM
qualification. There is no automatic migration between the Store-owned session
and any other channel's session, and the app does not reconnect retained sandbox
directories on the next launch.

Owner-gated clean-machine checklist
-----------------------------------

**Owner-gated: agents run this only on the owner's explicit direction for a
named machine.** The owner must use a clean Windows 11 machine or disposable
test profile and record evidence before considering the installer lifecycle
verified. Leave boxes unchecked until performed.

Direct channel:

* [ ] Install the optional unsigned Direct package; record the package/version,
  Windows SmartScreen behavior, and result. Do not bypass SmartScreen.
* [ ] Confirm first launch and diagnostics/settings locations. When WSLc is
  absent, first launch shows the "WSLc was not found" notice; there is no
  onboarding flow. Confirm no WSLc session is created or changed by install
  hooks.
* [ ] Verify the Desktop and Start Menu shortcuts launch PodWin.
* [ ] Apply an update; verify the new version launches and settings, logs, and
  session data remain intact. Verify that the old WSLc registration is released,
  then use Reconnect to re-register the retained disk.
* [ ] Uninstall from Windows Apps; verify that
  ``%LOCALAPPDATA%\PodWin.Settings.Direct`` and
  ``%LOCALAPPDATA%\PodWin.Sessions.Direct`` remain, that any retained
  ``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` data remains without automatic
  cleanup, that ``%LOCALAPPDATA%\PodWin`` is removed, that Velopack shortcuts
  and app files are removed, and that no registered ``PodWin`` Run value
  dangles. Record the result as evidence; this item alone does not mark #74 as
  met.
* [ ] Reinstall; verify that preferences from ``PodWin.Settings.Direct`` are
  restored and that logs start empty. PodWin's explicit session-removal
  workflow is not yet implemented; do not remove test session data as
  installer cleanup.
* [ ] Destroy a stopped test sandbox, open **Agent Sandboxes**, and use **Remove
  retained data**. Verify the dialog names the full ID, Direct folder,
  ``%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<32-hex ID>``, existing files, exact
  disk space, and last-used time. Cancel first, then confirm and verify only
  that GUID folder is removed. The sandbox storage root,
  ``PodWin.Sessions.Direct``, and every other GUID folder remain.
  Verify every retained-sandbox-storage line in ``diagnostics.log`` is one of
  these four fixed event names, with an HResult value (``none`` on success)
  and no sandbox ID, path, or size: ``SandboxStorageInventoryFailed``,
  ``SandboxStorageRemoved``, ``SandboxStorageRemovalIncomplete``, and
  ``SandboxStorageRemovalFailed``.

Store channel:

* [ ] Install the matching Store package from the x64/ARM64 bundle; verify first
  launch and the opt-in StartupTask behavior. Use hardware qualified for the
  WSLc runtime operations below; only one ARM64 device (build 28000, WSLc 3.1.0)
  has been hands-on verified.
* [ ] Verify a Store-managed update preserves expected package data and does
  not change the external session storage path. Verify the previous owner
  registration is released and Reconnect can re-register the retained disk.
* [ ] Create the PodWin-owned session, confirm it Running with **Check state**,
  pull an image, and verify network reads only while that exact owned session is
  confirmed Running. Create a consented MCP sandbox, then verify Ctrl+6, Kill
  Switch, TTL, and Destroy behavior. Terminate and close the owned session with
  the normal confirmations. Perform these WSLc operations on qualified x64
  hardware; ARM64 has hands-on verification on one device only.
* [ ] Uninstall the Store package; verify
  ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` and its ownership record and
  VHDX, plus any ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`` GUID
  directories, remain while the WSLc registrations and LocalFolder settings
  and diagnostics are removed. Reinstall and prove Reconnect opens the retained
  exact owned-session record and re-registers the disk.
* [ ] Reset PodWin from Windows Settings; verify LocalFolder settings and
  diagnostics are removed while the same external session storage, ownership
  record, and VHDX are retained. Verify the registration is released, reopen
  PodWin, and reconnect to re-register the disk.
* [ ] Confirm manual removal guidance affects only the exact retained Store
  session or GUID sandbox and its matching storage directory, never another
  WSLc session or the entire ``.podwin`` root.
* [ ] Destroy a stopped test sandbox, open **Agent Sandboxes**, and use **Remove
  retained data**. Verify the dialog names the full ID, the Store folder
  ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>``, existing
  files, exact disk space, and last-used time. Cancel first, then confirm and
  verify only that GUID folder is removed. ``.podwin``, the sandbox root,
  ``PodWin.Sessions.Store``, and every other GUID folder remain. Verify
  every retained-sandbox-storage line in ``diagnostics.log`` is one of these
  four fixed event names, with an HResult value (``none`` on success) and no
  sandbox ID, path, or size:
  ``SandboxStorageInventoryFailed``, ``SandboxStorageRemoved``,
  ``SandboxStorageRemovalIncomplete``, and ``SandboxStorageRemovalFailed``.

Record machine/profile details, package version, evidence, and any failures
with the release sign-off. Agents must not install or launch the app, invoke
Velopack packaging/installation, or run real WSL/WSLc during this checklist,
unless the owner explicitly directs a run on a named machine. Record any such
owner-directed run with its evidence, as for an owner-performed run.

Collecting evidence
~~~~~~~~~~~~~~~~~~~

The owner performs every install, update, reinstall, and uninstall manually, or
directs an agent to do so on a named machine. After each step, run the read-only
collector, which never installs, launches, deletes, or writes to the registry or
``%LOCALAPPDATA%``. In Store mode it makes no WSL or WSLc calls and needs no
elevation. It refuses reparse points anywhere on an inspected Store storage
path rather than following them. Output is sanitized: it contains no user name,
machine name, settings content, ownership-record content, or runtime logs. Store
evidence includes the package identity, package-local settings-file presence,
32-character sandbox folder names, and file identities only.

Direct mode:

1. Before installing: ``tools\Get-InstallLifecycleEvidence.ps1 -Channel Direct -Step BeforeInstall -OutputDirectory <dir>``
2. Install, then run with ``-Channel Direct -Step AfterInstall``.
3. Launch PodWin once, close it, then run with ``-Step AfterFirstRun``.
4. Update, then run with ``-Step AfterUpdate``.
5. Uninstall from Windows Apps, then run with ``-Step AfterUninstall``.
6. Reinstall, then run with ``-Step AfterReinstall``.
7. Compare: ``tools\Compare-InstallLifecycleEvidence.ps1 -Channel Direct -EvidenceDirectory <dir> -UpdateMethod VelopackUpdate``
   (or ``SetupOverSetup``; the collector cannot tell them apart).

Store mode:

1. Before installing: ``tools\Get-InstallLifecycleEvidence.ps1 -Channel Store -Step BeforeInstall -OutputDirectory <dir>``.
2. Install or sideload the Store package, then run with ``-Channel Store -Step
   AfterInstall``. The collector uses ``Get-AppxPackage -Name MightyB.PodWin``
   for the current user and records package presence, version, architecture,
   ``PackageFullName``, and the package LocalFolder under
   ``%LOCALAPPDATA%\Packages\MightyB.PodWin_<publisherId>\LocalState``.
3. Launch PodWin once if the checklist requires runtime setup, close it, then
   run with ``-Channel Store -Step AfterFirstRun``.
4. Apply the Store-managed or sideloaded upgrade, then run with ``-Channel
   Store -Step AfterUpdate``. For
   ``%USERPROFILE%\.podwin\PodWin.Sessions.Store\owner-v2.json`` and its
   ``storage\storage.vhdx``, and for each retained GUID folder under
   ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``, the collector opens files
   read-only and records volume serial number, file ID, length, and SHA-256.
5. Uninstall from Windows Apps and collect ``-Channel Store -Step
   AfterUninstall``. For a Reset run, collect ``-Channel Store -Step
   AfterReset`` instead.
6. Reinstall and collect ``-Channel Store -Step AfterReinstall`` when that
   checklist path is being exercised.
7. Compare: ``tools\Compare-InstallLifecycleEvidence.ps1 -Channel Store -EvidenceDirectory <dir>``.
   The comparison fails on a package-version or retained-identity change across
   the upgrade. It anchors each retained identity to its earliest pre-update
   observation, using ``AfterFirstRun`` when the identity first appears there;
   an identity change made during first run, before the upgrade, can therefore
   fail the comparison. It reports package, LocalFolder, owned-session, and
   sandbox presence after uninstall or Reset as NOTE rows; it does not judge
   those removal states.

Both comparisons print PASS, FAIL, MISSING, and NOTE rows and exit non-zero on
any FAIL or MISSING. An unsigned Direct build is reported as a NOTE, not a pass.
Store update comparison is read-only and does not call WSL or WSLc; the owner
still performs the separate qualified VM checks above.

A "Not exercised" NOTE row means that no step before uninstall observed the
item, so the uninstall check had nothing to compare. The Run-value row reads
"Not exercised: no PodWin Run value was observed before uninstall"; the session
row reads "Not exercised: no PodWin.Sessions.Direct directory existed before
uninstall". A NOTE never fails the run and is never counted as a pass. Record
it as unexercised, not as verified.

References
----------

* `Velopack Windows packaging <https://docs.velopack.io/packaging/operating-systems/windows>`_
* `Velopack hooks <https://docs.velopack.io/integrating/hooks>`_
* `Velopack Windows shortcuts <https://docs.velopack.io/integrating/shortcuts>`_
* `Velopack uninstall behavior <https://docs.velopack.io/integrating/uninstalling>`_
* `Velopack preserved files <https://docs.velopack.io/integrating/preserved-files>`_
* `Velopack C# API source at 1.2.161 <https://github.com/velopack/velopack/blob/1.2.161/src/lib-csharp/VelopackApp.cs>`_
* `Velopack 1.2.161 Windows uninstaller source <https://github.com/velopack/velopack/blob/1.2.161/src/bins/src/commands/uninstall.rs>`_
