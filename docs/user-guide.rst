PodWin user guide
=================

PodWin is a native Windows 11 app for inspecting WSLc containers and images. It
can also create or check a PodWin-owned WSLc session, but only with your consent.
The supported scope is described on each page; unavailable workflows are not
started.

PodWin is not a Docker Engine client and does not provide Docker API, Kubernetes, or Compose
compatibility. PodWin does not load or run Compose files.

Screenshots
-----------

Every screenshot in this guide is synthetic. It shows fixture data from PodWin's fake
test runtime, not real WSLc output. Each image has a dark-theme variant
(``*-dark.png``) in docs/images/synthetic.

Getting started
---------------

* **Platform:** Optional unsigned Velopack Direct Setup and Portable assets are
  published for x64 and Arm64 and require Windows 11 22H2 (build 22621) or later.
  No hands-on verification of the Arm64 Direct package is recorded. The
  Microsoft Store bundle contains native x64 and Arm64 packages and requires
  Windows 11 24H2 (build 26100) or later on both architectures.
  PodWin runs on x64 and Arm64. Hands-on verification covers x64 on Windows 11 builds 26100, 26200 and 26300 and one Arm64 device (a Snapdragon X2 Elite PC on build 28000 with WSLc 3.1.0, container create, pull, inspect, logs, stats, events, Stop, Delete, image removal and Agent Sandbox). Newer Windows builds run with an informational notice. The human sandbox trial stays x64-only.
* **WSLc setup:** The separately installed Microsoft WSLc client is required. Follow the
  `official WSLc setup guide
  <https://learn.microsoft.com/windows/wsl/wsl-container>`_ for prerequisites. PodWin
  does not bundle, install, or update WSL or WSLc, and it does not elevate permissions.
* **Supported WSLc clients:** PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0.
  PodWin does not block newer WSLc versions. After successful discovery, you see the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0.
  A separate message appears in the same notice for Windows builds at or above 26100 outside the reviewed set (26100, 26200, 26300 and 28000).
* **Qualified WSLc versions:** PodWin can discover sessions, read inventory, inspect container and image details, follow bounded container logs, read network and volume data, and manage a PodWin-owned session on qualified hosts in both Direct and Store builds. PodWin can read one on-demand, session-wide resource usage snapshot of the running containers in the exact PodWin-owned session after consent. This is a single snapshot with no live, auto-refreshing, or streaming stats; runtime metrics that are not reported are shown as "Not reported". Open Watch session events from the session status flyout in the title bar. Choose Start watching in the dialog to start the stream; events from before Start are not available. If the stream ends or fails, or the PodWin-owned session or owner changes, the dialog marks the watch disconnected and the timeline incomplete.
* **PodWin-owned sessions and SDK routes:** Both builds can manage their PodWin-owned session (create, reconnect, check state, terminate, and close), pull images, and use the qualified agent-sandbox route. Network list and inspect reads are supported in either build after that channel-owned session is confirmed Running.
* **Ordinary container actions:** Ordinary container actions use the SDK-owner route and keep every SDK gate: a recognized architecture, Direct or Store channel, Windows 11 build 26100 or later, the exact SDK package 3.1.0, and the installed-runtime floor.
* **SDK route requirements:** On builds 26100 and 26200, owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later. On build 26300 and later, installed runtimes 3.0.3 or later work for those routes. Agent Sandbox streaming also requires installed WSLc runtime 3.0.5 or later on every build. PodWin is built with WSLc SDK 3.1.0.
* **CLI-route actions:** CLI reads and image, network and volume removal require Windows 11 build 22621 or later and WSLc client 3.0.3 or later. Direct and Store channel gates apply, and CLI reads remain independent of the installed runtime.
* **Missing, malformed or older WSLc versions:** Only missing, malformed or older-than-3.0.3 client and runtime versions are refused, with the reason shown. SDK routes on builds 26100 and 26200 additionally require installed runtime 3.0.5 or later. The host and channel gates apply.
* **Runtime requirements:** Read-only discovery and inventory use the supported WSLc client. Owned-session operations (create, reconnect, check state, and terminate) also require the SDK that PodWin is built with (3.1.0). Microsoft WSL 2.9.3 or later is a separate minimum. A supported environment is not proof that the runtime is healthy.

* **Discovery starts:** Open PodWin to start discovery. Before it runs, **Discovery only** explains that no session has been opened and no inventory has been read. **Checking WSLc** replaces it while discovery runs, including retries.
* **Discovery failures:** Each failure has a title and a next step. Checklist rows for fixable prerequisites normally link to Microsoft documentation.
* **Unrecognized architecture:** The shell-level unavailable notice, shown only when PodWin cannot recognize the processor architecture, replaces the prerequisite checklist and has no Microsoft setup link. It hides **Check again** and keeps the reason informational. Runtime pages replace session and MCP setup actions with an unavailable state; **Learn about supported PCs** opens the offline **Limits** section.
* **Retry:** For the other prerequisite failures, **Retry discovery** (Alt+D) repeats the read-only checks. It does not install, repair, update, or elevate dependencies, create a session, or start a VM.
* **While discovery is blocked:** While that checklist is shown, inventory pages wait for the listed prerequisites instead of offering **Connect WSLc session**.
* **Recovery:** If discovery fails, see `Troubleshooting <troubleshooting.rst>`_.

* **Open the guide:** Open **Help** in the navigation footer or press **F1** to view this document inside PodWin in both Direct and Store builds.
* **Settings location:** It is also available from **Settings > About PodWin > User guide**.
* **First-run setup:** The first-run card on the default page links to this guide and shows four live steps: prerequisites, session storage, the owned PodWin session, and the connected state.
* **Owned-session steps:** The owned-session step advances from **Create session** or **Reconnect** to **Check state**, then **Connect**. It uses no browser, network request, or external file association.
* **Offline behavior:** HTTPS links on ``podwin.app``, ``apps.microsoft.com``, and
  ``learn.microsoft.com`` open in your browser; images are not shown in this view.
  A missing or unreadable guide shows an error in the dialog and does not change
  discovery or inventory state.

Install channels
~~~~~~~~~~~~~~~~

PodWin deliberately retains its one channel-owned session disk and ``owner-v2.json``
ownership record outside the app. Before showing session actions, PodWin validates that
record by reading only its own local storage root; this check does not read WSLc, start a
VM, or require consent. A validated retained session is **Reusable**: PodWin promotes
**Reconnect** and hides **Create session**, because a new session cannot occupy the same
channel-specific storage. If the root exists but PodWin cannot validate it for reuse,
the state is **Unusable**: both **Create session** and **Reconnect** are hidden and the
flyout shows a caution with the removal steps below. A transient **Unknown** result
keeps the last state rather than hiding or promoting an action from incomplete evidence.
PodWin never deletes the owned session's retained ownership record or disk.

* **Direct:** The default build is unpackaged and self-contained, with Velopack startup
  and update integration. Keep the full published folder together and run ``PodWin.exe``.
  Do not copy the executable alone, and do not bypass Windows security warnings. Installed
  Direct builds can check for updates on request (see `Direct updates`_). Development and
  folder builds cannot update. Settings live in ``%LOCALAPPDATA%\PodWin.Settings.Direct``
  and survive uninstall. Logs live in ``%LOCALAPPDATA%\PodWin`` and are removed on
  uninstall. See `Settings and local diagnostics
  <troubleshooting.rst#settings-and-local-diagnostics>`_. Developers can follow
  `Build and run <development.rst#build-and-run>`_.
  The owned session's VHDX and ownership record are retained under
  ``%LOCALAPPDATA%\PodWin.Sessions.Direct``. To remove retained Direct session data:

  1. Close or uninstall PodWin.
  2. Use a read-only WSLc session list to confirm that ``PodWin`` is not registered.
     If it is still registered, do not remove any files; use the supported WSLc
     process to remove only that registration, then repeat the read-only list.
  3. After ``PodWin`` is absent, remove only the
     ``%LOCALAPPDATA%\PodWin.Sessions.Direct`` folder.

  For a stopped Agent Sandbox, use **Remove retained data** on **Agent
  Sandboxes** first. The exact-folder procedure in that section is the
  manual fallback for data PodWin cannot verify.

* **Microsoft Store:** Install PodWin from Microsoft Store. The Store bundle
  contains native x64 and Arm64 packages and requires Windows 11 24H2 (build 26100) or
  later on both architectures; the lower Direct installation baseline does not
  apply to Store installation. PodWin runs natively on both architectures. The Store build
  excludes Velopack. Its **Microsoft Store updates** card in
  **Settings** states that Microsoft Store manages updates, and PodWin offers no update
  action. It offers an optional **Settings > Updates and startup > Start at sign-in**
  choice, which is off until you turn it on and confirm in PodWin's consent dialog.
  Windows stores that choice. Store settings and diagnostics are package-local and
  are removed by uninstall or Reset. The owned session's VHDX and ownership record
  are retained under ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` and survive
  uninstall or Reset; the WSLc session registration is released, and Reconnect
  re-registers the retained disk. To remove retained Store session data:

  1. Close or uninstall PodWin.
  2. Use a read-only WSLc session list to confirm that ``PodWinStore`` is not
     registered. If it is still registered, do not remove any files; use the
     supported WSLc process to remove only that registration, then repeat the
     read-only list.
  3. After ``PodWinStore`` is absent, remove only the
     ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` folder.

  Consented agent sandboxes use separate per-sandbox directories under
  ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. Their ownership records and
  disks also survive application exit, uninstall, and Reset. There is no
  next-start stale-sandbox cleanup and no VHDX compaction. For a stopped
  sandbox, use **Remove retained data** on **Agent Sandboxes** first. The
  action is consent-gated and removes one verified sandbox at a time. For data
  PodWin cannot verify, use the manual fallback:

  1. Close or uninstall PodWin.
  2. Use a read-only WSLc session list to confirm that the sandbox's exact
     ``<32-hex ID>`` registration is not present. If it is still registered,
     do not remove any files; use the supported WSLc process to remove only
     that exact registration, then repeat the read-only list.
  3. After that exact registration is absent, remove only the exact
     ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>`` folder.
     Never remove the whole ``.podwin`` directory.

  Because ``.podwin`` is under the classic user profile, it roams
  with classic roaming profiles unless an administrator excludes it with the
  ``ExcludeProfileDirs`` policy. Install only one Store PodWin package per user;
  Store and sideloaded packages share this root and the ``PodWinStore`` name. See
  `Start at sign-in
  <troubleshooting.rst#start-at-sign-in-store-build-only>`_ for Windows-controlled states.

Retained session storage access repair
--------------------------------------

**The retained session path named by PodWin does not have the required private
access policy.** PodWin refuses to open or create retained session data at that
path and offers **Repair access** when the path is one of PodWin's approved
private session or sandbox roots. Select **Repair access**, review the exact
folder path and the signed-in account, and confirm the change. PodWin removes
inherited permissions and gives only the current Windows account full control.
It does not delete, move, or create a file. PodWin revalidates the folder and
returns to Ready after a successful repair; it does not create or start a
session automatically. If the folder is owned by another account or is a link,
rename or delete it in File Explorer and then choose Retry.

For Direct, the error can name
``%LOCALAPPDATA%\PodWin.Sessions.Direct``, its ``storage`` directory,
``storage\storage.vhdx``, or ``owner-v2.json``. For Store, it can also name
``%USERPROFILE%\.podwin``,
``%USERPROFILE%\.podwin\PodWin.Sessions.Store``, its ``storage`` directory,
``storage\storage.vhdx``, ``owner-v2.json``, or a private sandbox root. Manual
repair is a fallback for an error that PodWin cannot repair in the app. To
repair only the file or folder the message names:

1. Close PodWin.
2. In File Explorer, open **Properties > Security > Advanced** for
   **the path named in the error message**. Confirm that the owner is the
   signed-in Windows account.
3. Disable inherited permissions by removing all inherited permissions. Leave
   **Replace all child object permission entries with inheritable permission
   entries from this object** cleared.
4. For a VHDX file named in the error, keep the **Administrators** entry only if
   it is an **Allow** entry, and remove every **Deny** entry. The validator rejects
   any Deny entry. Remove every other entry, then give the signed-in Windows
   account **Full control**. For a folder or ``owner-v2.json``, remove every
   other access entry, including any Deny entry, and give the signed-in Windows
   account **Full control**. On a directory, retain that permission for this
   folder, subfolders, and files.
5. Apply the change and reopen PodWin. Do not add **Everyone**, **Users**, or
   broader access.

Do not delete or replace a Direct or Store ownership record, a retained sandbox
ownership record, or a VHDX as an access-repair step. If another account or
process legitimately owns data at the named path, stop and have the profile
administrator confirm the repair.

Connect to an existing session
------------------------------

Opening PodWin runs the read-only prerequisite checks and, if they pass, WSLc discovery.
**Discover** or **Retry discovery** repeats them. Discovery reports client and
session-manager versions and existing session names. It does not connect to a session or
read container or image inventory. A sign-in launch follows the same path.

For the session selection steps, see `Choose the intended runtime and session
<runtime-architecture.rst#choose-the-intended-runtime-and-session>`_. The **Connect to
<name>?** dialog warns that reading containers and images can start that session's VM and
consume resources. Choose **Cancel** to change nothing, or **Connect** to authorize the
read. PodWin rechecks prerequisites after you confirm and before it reads inventory.
Connecting does not create, start, stop, or remove containers.

Inventory is a point-in-time read for the connected session only. VM state shows
**Unknown** when discovery does not observe it.

Choosing a different session keeps the current connection and snapshot until you choose
**Switch session** (J) and accept the **Connect to <name>?** dialog. The dialog also says
which session PodWin will disconnect first. **Cancel** restores the connected picker
selection and changes nothing. Accepting clears the previous connection and inventory
before PodWin rechecks prerequisites, confirms the exact identity, and reads the new
session. Running discovery clears the connection and requires a new confirmed connect or
switch. **Refresh** on Containers and **Refresh inventory** on Images read both
inventories for the connected session. **Follow** in the Logs tab rechecks prerequisites
and the exact session ID and name. A registered session is not proof that its VM is
running. PodWin does no background polling.

The title-bar session button (access key **Q**) shows the current state, such as
**Connected · PodWin session**, **Session running (detached)**, **Session stopped**,
**No active session**, or **WSLc unavailable**. Select it to open the **WSLc session**
flyout. The flyout shows a status badge, the session picker, a runtime version line, and
only the actions that apply to the current state. Each action that starts, reads, or
stops a session asks first. A live connection also shows **External · Read-only** or
**PodWin-owned**. The External pill includes the steps needed for network reads and image
pull: disconnect and create or reconnect a PodWin-owned session when none is held, repair
unusable retained data, or confirm a held owner and switch to it when appropriate. PodWin
never presents these capabilities as full container, volume, or network control. The
user guide and **Microsoft WSLc setup** links are in **Settings > About PodWin**.

* **Disconnect** (Z) clears PodWin's connection only. Nothing is read, stopped, or changed
  in the session. It asks no confirmation and appears only while a session is connected.
* **Switch session** (J) appears when the picker names a different session from the live
  connection. It uses the same read consent as **Connect**; only acceptance clears the
  current connection and reads the selected session.
* **Create session** (M) opens **Set up your PodWin session**. The name defaults to
  ``PodWin``. You can also choose 1 to the logical processor count and at least
  1024 MiB of memory, up to half of available physical memory or 64 GiB,
  whichever is lower. A discovered session name cannot be reused. The following
  consent shows the exact name, CPU count, and memory and is Cancel by default.
  Only a successful create saves those choices for this install channel. The VHDX
  and ownership record survive uninstall and, for Store, Reset. PodWin never
  deletes them. The consent points to the Install channels section for exact
  session removal steps.
* **Reconnect** (F) asks to reopen the retained channel-owned disk with the same
  saved settings and re-register it under the exact owned session name. Only
  **Reusable** retained ownership data is opened. Upgrades with no saved request
  use the legacy Direct ``PodWin`` or Store ``PodWinStore`` name with 2 CPUs and
  2048 MiB so a retained 1.x session remains reconnectable.
* **Remove empty folder** (2) appears only when the channel's session root is an
  empty, current-user-owned private directory. It asks before removing only that
  folder and then checks the retained-session state again. A failed removal is
  reported without claiming the folder is gone.
* **Check state** (H) names the exact session and ID and warns that checking may start its
  VM and consume system resources.
* **Terminate** (Y) names the exact session and ID. While the owner is Running or its
  state is Unknown, it stops that session and every container in it. The action is hidden
  after an authoritative **Stopped** result. Disks are retained, and no other session is
  affected. It acts only after you choose **Terminate session**.

While a session is connected, Create session, Reconnect, and Discover are hidden.
Discover returns only after a failed discovery, so you can recover. Check state and
Terminate are shown only while a PodWin-owned session is held; Terminate is omitted when
that session is confirmed Stopped. Declining a dialog changes nothing and runs nothing. Starting a
session never shows **Running**. Only a successful, consented **Check state** of that exact
target can show it. Failures and cancellation are reported without claiming success. An
outcome PodWin cannot confirm shows as unknown, with a recovery hint. Only a confirmed stop
shows **Stopped**. The flyout then explains that PodWin keeps the stopped session until
you close it, retains its disks, and can use it again only after a later **Reconnect**.
These actions never target a discovered external session or the default session.

Create session and Reconnect are shown in both Direct and Store builds after
**Discover** shows an environment that meets the baseline, only while no session
is connected and no owned session is held. The local retained-state probe determines
their final state:

* **None** shows Create session and Reconnect, with Create session as the accent.
* **Reusable** hides Create session, keeps Reconnect as the accent, and displays a
  retained-session notice. PodWin validates the exact saved request under the
  channel root. Store never adopts an external ``PodWin`` session.
* **Empty private root** offers Remove empty folder so Create session can proceed
  after you confirm removal of the verified empty folder.
* **Unusable** hides both Create session and Reconnect, shows a caution with the
  exact Install channels removal guidance, and does not offer an accent launch action.
* **Unknown** preserves the last known state. A sharing violation or another transient
  probe failure cannot turn an in-flight operation into a misleading launch state.

Retained notices and shell status appear only after a successful, ready discovery.
Discovery failure and runtime-not-ready status take precedence.

The flyout guarantees the following. PodWin creates its own private session or reconnects
to the one it retained. Nothing starts, and no session is read, until you confirm a
specific action. PodWin never uses the default session. PodWin requires the separately
installed Microsoft WSLc runtime. It does not install, update, or elevate that runtime.

A confirmed Running owned session can remain detached from inventory. Connect to it
separately before PodWin reads its containers or images.

**Environment** groups runtime versions, session and inventory status, and discovered
sessions into separate cards. Unknown, not-read, and last-known values appear in secondary
italic text. The general inventory snapshot lists containers and images, not volumes,
networks, or live machine usage. Navigation alone does not start a VM or read inventory.
Closing PodWin while CLI work is running remembers the close and resumes it after
the work finishes; it does not confirm that a VM or workload stopped. Release consent
uses the current owned state. For a confirmed Stopped session it says only that closing
releases PodWin's owner and retains the disks, without claiming that a running workload
may be interrupted. Running and Unknown states keep the interruption warning.

.. figure:: images/synthetic/environment-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Environment page in light theme with WSLc and session manager version 3.0.4 cards, UI smoke inventory status showing 1 container and 1 image row, and a discovered UI smoke session.
   :width: 100%

Containers
----------

After you connect, open **Containers** to see running and stopped containers. State, name,
image, ports, and status come from the runtime summary. A missing field says **Not
reported**, never zero or healthy. The state icon reflects the reported state only, not
health.

.. figure:: images/synthetic/containers-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Containers page in light theme with the Filter containers field, Running only check box, Sort: Name (A-Z) control, Refresh, and one running smoke-web row for smoke:latest with Not reported ports and Details and More actions.
   :width: 100%

* Type part of a name, image, or ID in **Filter containers…**. Search ignores case and
  surrounding whitespace. Select **Running only** to include only rows whose reported
  state is Running.
* Use **Sort: Name (A-Z)**, **Sort: Name (Z-A)**, **Sort: Image (A-Z)**, or
  **Sort: State (A-Z)**. The caption shows matches out of the full snapshot, for example
  **Snapshot · 100 of 1,000 containers**, followed by the local read time when known.
  Clear filters to tell **No matching containers** apart from **No containers**.
* Each row separates the container and image, a labeled state pill and runtime status,
  ports, and actions. The state dot is a secondary cue; the localized state text carries
  the meaning. **Details** opens the **Overview**, **Inspect**, and **Logs** tabs.
  Overview shows structured details, and Inspect shows a redacted inspect view.
  Environment values stay hidden until you reveal them, and closing the dialog discards
  the inspect data. The ellipsis (**More**) button offers **Copy full container ID** and
  **View container logs**.
* Select one row to open the selection inspector with **Logs**, **Inspect**, and structured
  ID, Image, State, and Ports rows. Use the × button to clear the selection. Select multiple
  rows to copy their full IDs. Copy writes to the Windows clipboard, so review IDs before
  you share them. A successful refresh keeps unchanged rows selected and drops changed or
  removed rows. A failed or stale read, or a connection change, clears the selection.
* Choose **Read resource usage** on the Containers page. The action asks for consent for the exact PodWin-owned session and defaults to **Cancel**. One confirmed read lists CPU and memory for every running container in the PodWin-owned session; the dialog does not live-update or stream stats. Choose **Refresh** only to prompt for consent again and take another snapshot. If the runtime does not report CPU or memory, PodWin shows **Not reported**. A stale banner and stale status mean the displayed snapshot is no longer current for the session context.

Rows are point-in-time results. After a failed refresh, retained rows are labeled last known
or **Stale**. Copy and log actions need a current successful snapshot.

**Results of an action**

After PodWin loads or pulls an image, runs a container, or starts, stops, restarts, deletes or
removes something, one result says what happened and whether the list was read again.

* If the action worked but the list could not be read, the result is a warning that names both,
  for example **Archive loaded. Inventory refresh failed.** The action is done, so don't repeat it.
* **Refresh inventory** in the result reads the list of the session that the action used. It never
  repeats the action. If you disconnect first, the button stays disabled until you connect to that
  session again.
* **Result unknown** means that PodWin couldn't confirm what happened. Check the list before you
  continue.

Images
------

Open **Images** for local image rows in the connected session. This is not a registry
catalog. Filter by repository, tag, or ID. Sort by repository, tag, ID, created time, size,
or usage. Created time is local time when reported; a missing timestamp says **Not
reported**. Unknown values sort after known values. Each digest ID shows 12 characters
on one line; its tooltip contains the full ID.

In a narrow window, or with large text, image, network, and volume rows stack instead of
using columns. The name, ID, and row menu stay in view. Select the arrow at the end of a row
to see its other fields.

.. figure:: images/synthetic/images-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Images page in light theme with Filter images…, Sort: Repository (A-Z), Dangling only (untagged), an About image usage counts button, Refresh, Pull image…, Snapshot · 1 image, and one smoke:latest row showing a short image ID, Not reported creation time, 1 MB size, and In use by 1 container.
   :width: 100%

The caption above the list reports the snapshot, for example **Snapshot · 3 images**. When
PodWin knows when the inventory was read, the local time follows the count.
Clear filters to tell **No matching images** apart from **No images**.

**Dangling only (untagged)** means the repository and tag are both ``<none>``. It does not
mean unused. **Usage unknown** is not zero. The **About image usage counts** button explains
how usage is determined and keeps the qualifier available to keyboard and screen-reader
users.

Choose an image and then **Image details** to review its configuration, digests, layers,
and the containers that use it. The **Overview** separates labels and values and shows the
full ID with a copy action, localized creation time, and readable disk size. **Layers** are
numbered in base-first order. **Used by** shows each container's name and short ID; **View
in Containers** closes the dialog, selects that container, and does not read the runtime.
Environment variable names stay visible while values are
masked, and revealing a value is temporary. Cmd, Labels, and Metadata are shown verbatim
and may contain secrets. The row menu also provides **Copy image ID**, **Copy reference**,
and **Show containers using this image**. Copy actions exclude the value from clipboard
history and device sync.

**Pull image…** is visible while a session is connected and opens the pull dialog when no
pull is running. It is hidden while the Connect action shows, and it is disabled while a
pull runs. **Review pull…** in the dialog stays disabled, and the dialog shows a
**Pull unavailable** warning until PodWin confirms that your PodWin-owned environment is Running:
**Create session** or **Reconnect**, followed by a consented **Check state**. The Store build
re-registers its retained ``PodWinStore`` disk in the same way; connecting to an external
session does not grant ownership. **Open session controls** in the warning returns to the
title-bar session controls. The launcher is accented only for a confirmed, running
PodWin-owned target.
Only public image references are supported.

Select **Pull image…** to open the pull dialog, enter the image reference, and select
**Review pull…**. A reference that is invalid, or an all-tags request, keeps the dialog open
with an inline message and starts nothing. A valid reference opens a consent dialog that
names the exact image and the PodWin-owned environment. Select **Pull image** there to
start the pull, or **Cancel** to stop without changes. Edits or owner changes made while
the consent dialog is open are refused and need a new confirmation.
While a pull runs, the pull status area below the toolbar shows a progress bar and the
layer progress. A pull never reads the list on its own, so its result offers
**Refresh inventory** and the list is marked as last known until you refresh it.

**Cancel pull** (Alt+X) is disabled after one request. The pull continues until the native
operation settles. Partial layers, or even a completed image, may remain, so refresh
inventory before you retry. Registry sign-in is not available.

Load a saved image
~~~~~~~~~~~~~~~~~~

**Load archive…** is turned off in this version of PodWin. It was last proven with an
earlier WSLc SDK, and PodWin keeps it off until the same check passes with the SDK
that PodWin is built with. When Load is on, it is available in the Microsoft Store
app on native x64 PCs with Windows 11 build 26300 and WSLc client and runtime 3.1.0 or later.
Other builds, versions and Arm64 PCs are not yet supported for Load. Connect to
your running PodWin-owned session. If needed, use **Check state** to confirm it
is running. An external session cannot receive a load.

In **Images**, select **Load archive…** and pick one trusted local ``.tar`` file.
Check the file name, size and destination session before selecting **Load**.
Canceling the picker or declining the confirmation does not read the archive
contents. After confirmation, PodWin copies the file to a private cache, checks
the copy and asks WSLc to load it. Allow disk space for both the temporary copy
and the image. A load can add or replace a tag. PodWin deletes the copy after
the operation finishes and warns you if cleanup fails.

Ask the sender for a Docker-save-style archive with one Linux/amd64 image, one
explicit repository tag and one uncompressed layer. The tested layout is the
flat, uncompressed USTAR format written by go-containerregistry v0.22.1:
``manifest.json`` (up to 64 KiB), ``sha256:<config hash>`` (up to 1 MiB)
and ``<layer hash>.tar``. Both hashes are SHA-256. The 16 GiB picker limit
does not override USTAR's limit of less than 8 GiB per member. The layer
must contain ordinary files and may include directories, up to 32,768 entries.
Use relative paths without ``./`` or ``../`` components. Links, extended
tar headers (PAX or GNU), compression and network paths are not supported.

Do not assume a file produced by ``docker save`` or ``podman save`` will work.
Per-layer folders, OCI layouts and root filesystem exports do not qualify.
Load does not contact a registry, pull or run an image, or guarantee offline
access to that image in a separate sandbox.

**Cancel load** requests a stop, not a rollback. Once WSLc starts the load,
even a failed or canceled load can leave changes. PodWin waits for WSLc and
refreshes the inventory if the same session is still connected and running.
It reports new or changed tags when it can compare the two inventories. If
the refresh fails, select **Refresh inventory** in the result and check the tags before
you load anything again.

Try an image in a sandbox
~~~~~~~~~~~~~~~~~~~~~~~~~

**Try in sandbox** is an action in an image row's menu. It needs a pullable repository tag
or repository digest; a row without one is refused when you choose it. A local image ID is
not a pull reference. It is separate from MCP: it
works with the MCP listener off and needs no MCP setup. For agent-driven sandboxes, see
Agent Sandboxes and opt-in MCP in this guide.

**The action stays unavailable, with its reason shown, until PodWin observes a qualified
native runtime on this PC. On other PCs it stays disabled.** This section describes what
the flow shows when the action is available.

Before anything is created, a consent dialog names:

* the network pull of the exact image reference into a separate sandbox session. The
  Images cache is not reused;
* the fixed command ``cat /etc/os-release``, with output kept in memory only;
* workload networking set to deny all;
* a sandbox lifetime of 600 seconds and a command timeout of 60 seconds;
* a command output limit and a cumulative output limit of 16,384 UTF-8 bytes each.

Choose **Run trial** to confirm. **Cancel** creates nothing and runs nothing.

The result dialog shows the observed exit code and the bounded standard output and
standard error. Output that reaches a limit is marked truncated. A command that runs past
its timeout is reported as timed out. **Stop sandbox** reports either that a stop was
requested but not yet confirmed, or that the stop was confirmed.

Stopping the sandbox, or reaching its lifetime, does not delete retained sandbox storage.
Cleaning it up needs its own separate consent.

Run an image as a container
---------------------------

**Run is available in production builds when ordinary container actions are available
for the current runtime.** PodWin still hides or refuses the action when the connected
owned session, selected image, or runtime capability check is not ready.

Run creates and starts one container from an image that is already in the connected
session, after an exact-target review. The review names the image and its ID, the session,
the container name, the arguments, the network, and the published port. PodWin never
downloads images for Run, and never deletes or retries when something fails.

Arguments are one per line, with no shell. V1 supports the container name, optional
command arguments, and one optional TCP port bound to ``127.0.0.1``. It does not expose
mounts, environment variables, TTY, Compose, network allowlisting, or disk reclamation.
Every result is reported honestly: running, exited quickly, not created, created but
not started (the container ID is shown and the container is left in place), or outcome
unknown when PodWin lost contact with the operation. If the Containers list could not be
read after the run, the result says so and offers **Refresh inventory**. Check
**Containers** before you try again.

Container logs
--------------

Select one container and choose **Logs** in the selection inspector, or use
**More > View container logs** on a row. Both open **Container details** on the **Logs** tab.
They need exactly one selected
container from a current successful snapshot, with a valid ID, and the exact connected
session.

.. figure:: images/synthetic/container-logs-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Container details dialog for smoke-web in light theme with the Logs tab selected, an idle prompt to start following logs, Follow and Stop controls, a Search logs field, Idle status, collapsed Options, and no log lines.
   :width: 100%

Opening the tab leaves it **Idle** and reads no logs. The output area explains that
PodWin reads logs only after an explicit **Follow**. Choose **Start following logs**
to start a stream. Before it starts, PodWin rechecks prerequisites and the exact
session ID and name. Once a stream starts, the top bar shows **Follow** and
**Stop**; **Stop** ends the stream.

**Options** is collapsed by default. It holds **Tail** (a whole number from zero
through 2,147,483,647; default 200), **Timestamps** (on by default),
**Since (UTC)** (optional date/time, for example ``2026-11-23T14:30:00Z``),
**Wrap lines**, and **Pause automatic scrolling**.
**Tail**, **Since (UTC)**, and **Timestamps** apply on the next Follow.
If **Tail** or **Since (UTC)** is invalid, PodWin expands **Options**
and moves focus to that field. **Search logs** shows case-insensitive matches in bold
accent text and shows a singular or plural count; the count is hidden while the
search is empty.

Each line is shown in a monospace font and labeled ``[stdout]`` or ``[stderr]``.
The stderr prefix uses a critical color and stdout uses secondary text color, while
the label text still distinguishes the streams without color. Stderr alone does not
mean failure. PodWin strips ANSI and other terminal control sequences. **Follow** uses
``--tail N --follow`` and the selected **Since (UTC)** and timestamp settings. PodWin
keeps at most 2,000 lines of 4,096 characters each and reports how many were
dropped or truncated. There is no separate non-follow log snapshot read.

PodWin never reconnects automatically. If the log process exits with a nonzero
code or the stream fails, the status reads **Log following failed. No automatic
reconnect was attempted.** and the lines already received stay on screen. A
normal end reads **Log stream ended**. Choose **Stop** to release a finished
stream, then **Follow** to start a new one. Switching tabs, closing the dialog,
or exiting PodWin cancels a running stream and ends the log process PodWin
started.

PodWin does not save container logs automatically. The text stays in memory
while the dialog is open. The **Export** group puts its warning and acknowledgment
in a caution strip. Select **I understand logs may contain secrets and want to
export them.** before using **Copy** or **Save**; unchecked export buttons explain
that the acknowledgment is required and selecting either action moves focus to it.
This acknowledgment is required for export, not for starting **Follow**. Each
action exports only the lines currently displayed. **Copy** places that text on
the Windows clipboard. **Save** opens a file picker and writes a text file only
to the location you choose. Canceling the picker writes nothing.

Volumes and networks
--------------------

**Volumes** is an inventory for the connected WSLc session. Visiting the page does
not read the runtime. Choose **Read volume inventory** from the empty state to list volumes
after connecting; later reads use **Refresh**. PodWin shows the name, driver, scope,
mountpoint, and reported size with filter, sort, and a single snapshot caption. Choose a
row's **Details** action, double-click the row, or select it and choose **Volume details**
to run one inspect read for that exact volume. The header identifies the driver and scope
separately. The overview provides selectable metadata and a copy action for the mountpoint.
Option, label, and status values are redacted by default. **Reveal values** exposes them
only in that open dialog; the action then reads **Values revealed**. Closing the dialog
discards the details.

.. figure:: images/synthetic/volumes-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Volumes page in light theme showing the Filter volumes field, Sort: Name (A-Z), Refresh, and centered Volume inventory not read empty state with a Read volume inventory action.
   :width: 100%

Refresh and inspect errors are shown as failures, never as successful empty inventories.
If a refresh fails after a successful read, PodWin keeps the last snapshot visibly marked as
stale and disables details until another successful refresh.

**Delete an unused volume**

Each volume row has an actions menu with **Delete**, and the volume details dialog
has a **Delete volume** button. Delete is offered only for an unused volume. PodWin
disables it with a reason when containers use the volume (``Delete is unavailable
because N container(s) use this volume.``), when usage cannot be verified, or when
the device or WSLc capability does not allow it.

Delete is available for unused volumes when WSLc 3.0.3 or later is observed on
a qualified host. This limit applies only to Delete; it
does not change where volume reads are available.

Before anything runs, PodWin shows **Delete volume {name}?** with the volume,
driver, session, and **Containers using it** (0). The dialog states that the data
will be permanently deleted and cannot be undone. **Cancel** is the default
button. Right before removal, PodWin re-reads a fresh volume inventory and refuses
to remove the volume if it is now in use or usage cannot be verified. It then runs
``wslc --session <exact session> volume remove <name>`` without force removal. After
removal, PodWin refreshes the inventory. The result is deleted, not deleted, unknown,
or deleted with a failed refresh. PodWin never creates volumes or removes
in-use volumes. Force removal, pruning, and VHDX or disk reclamation are unavailable.
Stopping a sandbox does not delete its disk or prove that a volume is unused or safe
to remove.

**Networks** reads only an exact PodWin-owned session confirmed Running (after **Create
session** or **Reconnect**, then a consented **Check state**) and requires a specific read
confirmation. When an external session is selected, **Open session controls** opens the
session flyout; disconnect, create or reconnect the PodWin session, and check its state before
reading networks. After a fresh connected inventory read, **Delete** is available for an
unused, non-reserved network, Windows 11 build 22621 or later, in Direct
or Store, with WSLc client 3.0.3 or later. PodWin shows
**Delete network {name}?** with the exact network name, short ID, driver, and session, and
makes **Cancel** the default. PodWin must re-read the network inventory and confirm the exact
name immediately before removal; no force option is used. **Refresh inventory** in a network
result asks for the same read confirmation first. Bridge creation, including an
optional subnet, and network prune are not available. Host
networking and other host modes are unsupported, and PodWin changes no host configuration.
Filter an observed inventory by network name, driver, scope, or ID and sort by name, driver,
or endpoint count; filtering and sorting never reread the session. When there is room, the
list keeps its Name, Driver / Scope, ID, Endpoints, and Actions columns aligned below the
toolbar. Network IDs show their first 12 characters; **Copy ID** copies the full ID to the
clipboard.
The endpoint-count button opens the observed endpoint names and container IDs, or says that
none were observed in this read. Attached endpoints are observations, not a complete
reference inventory. Observed endpoints, including none, never prove that a network is unused
or safe to delete. Visiting these pages performs no runtime operation.

.. figure:: images/synthetic/networks-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Networks page in light theme showing the centered Open session controls action and the Owned session required state with guidance to disconnect, create or reconnect the PodWin session, and check its state.
   :width: 100%

Settings, navigation and keyboard
---------------------------------

**Settings** keeps **Appearance** visible and groups the other choices into collapsed,
keyboard-accessible sections:

* **Appearance**: **Use Windows setting**, **Light**, or **Dark**. The dialog shown when
  PodWin must close after an unexpected error is a standard Windows dialog and always
  uses the light style. See `Startup errors and recovery
  <troubleshooting.rst#startup-errors-and-recovery>`_.
* **Updates and startup**: `Direct updates`_ or the Store-managed update message, plus the
  channel's **Start at sign-in** switch. Windows owns that choice.
* **Agent sandbox defaults** (Direct and Store): **Sandbox CPUs**, **Sandbox memory (MiB)**,
  and **Sandbox output budget (MiB)** for each new agent sandbox. The output budget is
  a cumulative output allowance in MiB. It accepts whole-number values from 1 through
  64 MiB. These defaults apply to new agent sandboxes only; changes do not resize or
  alter running sandboxes or the PodWin-owned session. Saved preferences do not enable
  an MCP server, start a sandbox runtime, or authorize agent actions.
* **Privacy and diagnostics**: diagnostics logs and privacy. See `Settings and local
  diagnostics <troubleshooting.rst#settings-and-local-diagnostics>`_ for storage warnings
  and **Open logs folder**. PodWin sends no telemetry and uploads no diagnostic files.
  Local diagnostics use fixed event names from a closed list and numeric HRESULTs
  only. Event names cover discovery, crashes, startup and shutdown, sandboxes,
  placement, settings migration, and retained-sandbox storage. They contain no
  IDs, paths, file sizes, or event content.
  WSLc and workloads have their own storage, networking, and data handling. The in-app
  WSLc privacy note is under **Release notes** in **About PodWin**.
* **About PodWin**: the app version and channel appear beside the **Copy version** button.
  **Help** contains **User guide**, **Release notes**, and **Microsoft WSLc setup**.
  **Resources** contains **podwin.app**, **Privacy and support**, **Report a problem**,
  and the channel's **Microsoft Store** link. **Legal** contains **License**,
  **Attribution**, and **Third-party notices**, which open bundled legal texts through
  Windows. **Release notes** is a collapsed expander with runtime activation, update,
  privacy, and compatibility notes (**Settings > About PodWin > Release notes**). Its
  **Compose files** note says that PodWin does not load or run Compose files and is not
  a Docker Engine client.

.. figure:: images/synthetic/settings-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Settings page in light theme showing Light as the selected Appearance option and collapsed Updates and startup, Agent sandbox defaults, Privacy and diagnostics, and About PodWin sections.
   :width: 100%

PodWin saves the window size, position, and maximized state on exit and restores them at
the next launch, within one display's work area. If that display is gone, the window moves
to the primary display. The preferred minimum window size is 900 by 640 effective pixels.

Keyboard shortcuts:

* **Ctrl+1** through **Ctrl+6** select Containers, Images, Volumes, Networks,
  Environment, and Agent Sandboxes. **Ctrl+,** opens Settings. **Ctrl+7** and **Ctrl+8**
  are unassigned.
* **Ctrl+K** opens the command palette. The title-bar **Search or jump to** button opens
  the same palette.
* **Alt+Left** or the title bar's back button goes back. The navigation button expands or
  collapses the pane.
* Press Alt to reveal access keys: O for command palette search; C, I, V, N, E, A, and S
  for the visible destinations; W for the session picker; D for discovery; T for connection;
  2 for removing a verified empty session root; and J for switching after another session
  is picked. Navigation alone does not connect.

Agent Sandboxes and opt-in MCP
------------------------------

* Open **Agent Sandboxes** (Ctrl+6, access key A). Only app-owned sandboxes appear here.
  Direct and Store builds expose the same page, controls, and local MCP workflow.
  Ctrl+6 selects the page in either channel without enabling the listener.
* **Refresh registry** reads the cached registry of PodWin-owned sandbox records held by
  the shared manager. It does not read the runtime or native WSLc inventory.
* Navigation never enables MCP, reads native inventory, or starts a VM. The panel and the MCP
  tools share one retained manager. A page-level caption says that Kill Switch stops the sandbox container and keeps its storage.
* Each sandbox card labels the short **Sandbox** ID (the first eight hex digits of the sandbox
  GUID), followed by its copy-sandbox-ID button, then labels the short **Container** ID and its copy-container-ID button.
* The state badge uses a dot and semantic success or attention colors.
* The TTL countdown uses attention styling at five minutes or less and updates every second.
  It is measured in minutes (or hours once at least 60 minutes remain). The caption starts with
  the local TTL deadline in visible text, using the short time for today and the general date
  for another day, then shows any available command activity, the allowlist, output, and tokens.
* A production card shows **Allowlist: none (deny all) (requested; enforcement not qualified)**
  and never shows raw JSON.
* Token usage appears only when a meter reports it; otherwise it is omitted. When present, it uses
  a culture-aware group separator.
* The caption also shows cumulative output usage and limit when both are known—for example,
  **Output 768 KB of 4 MB used**.
* When only usage is unknown, it says **Output usage unavailable; limit 4 MB**.
* When only the limit is unknown, it says **Output 768 KB used; limit unavailable**.
* When both are unknown, it says **Output usage and limit unavailable**.
* A failed refresh keeps the last snapshot with a stale or error notice.
* When an agent's request to create a sandbox fails, PodWin adds nothing to the list and
  says so. If you or your administrator can fix the cause, the page names it first: PodWin
  or WSL needs an update, or your organization turned off WSL containers or blocked the
  registry. It never shows error numbers or runtime text.

.. figure:: images/synthetic/agentsandboxes-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Agent Sandboxes page in light theme. The description is Local agents, sandboxes, and MCP. MCP is off. The warning says MCP is unavailable with NativeSmoke: listener unavailable (fake only). The Enable MCP for this launch action is visible. The Preview scope message says Kill Switch stops the sandbox container without deleting disk storage. This panel does not destroy sandboxes or reclaim storage. No agent sandboxes are active.
   :width: 100%

* The MCP listener is off by default. **Enable MCP for this launch** requires a disclosure and
  your confirmation. A saved preference never opens the pipe at startup.
* While the listener is serving, the compact client configuration box shows the command and
  arguments; **Copy client config** copies the full JSON.
* In the Store install, the copied command is the absolute
  ``%LOCALAPPDATA%\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe`` alias
  path. In the Direct build, use ``PodWin.McpServer.exe`` from the Direct distribution;
  its client command is unchanged.
* Use the exact ``--pipe`` and ``--app-executable`` arguments that PodWin shows while serving.
* Run the MCP client as the same Windows user and at the same elevation as PodWin. If PodWin
  runs as administrator, start the MCP client as administrator too. Otherwise, PodWin refuses
  the sidecar before any MCP bytes are sent.
* This identity requirement never replaces consent. An agent request is not user consent.
* When no WSLc session is connected, the **Connect WSLc session** action appears in the empty
  state of the owned sandbox list, not in the MCP panel.
* Closing PodWin makes the sidecar return ``AppUnavailable``. It never launches PodWin
  automatically. The **MCP setup guide** link below that empty-state action opens this
  section of the offline user guide without changing MCP or the runtime.
* **Disable MCP** cancels pending requests.

If a tool call returns ``AppUnavailable``, read the sidecar's stderr:

* ``AppUnavailable: PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)``
  means the client and PodWin do not have matching Windows users or elevations.
  Restart the client as the same user and at the same elevation.
* ``AppUnavailable: the PodWin app identity did not match this configuration. Copy the client configuration from PodWin again.``
  means the configured PodWin process ID or exact executable path did not match
  the connected App. Copy the configuration from PodWin again.
* ``AppUnavailable: PodWin's MCP listener is not reachable (enable MCP for this launch and copy fresh client configuration)``
  means the listener is unavailable or the endpoint is stale. Open PodWin,
  enable MCP for this launch, and copy fresh client configuration.

* Create, execute, and destroy requests each need a fresh confirmation in the UI for their
  exact request. A canceled dialog, a missing window, a canceled request, or a changed listener
  refuses the operation.
* Creation discloses automatic TTL and budget stopping. The create-sandbox consent dialog
  lists the **Cumulative output budget** before you confirm.
* When the output budget is spent, later commands are refused; the sandbox keeps running until
  TTL, Kill Switch, or Destroy.
* **Kill Switch** is a one-click row action that stops that exact owned workload without a
  second dialog. It works during execution and while MCP is disabled or faulted, and it never
  deletes disks.
* A stopping row shows **Stopping** until PodWin observes the stop. The button stays available
  while stopping so you can retry and recheck; a request alone is not proof of completion.
* Destroy is a separate consent-gated MCP action. MCP exposes no reclaim or removal tool, and
  VHDX compaction is unavailable.

After confirmation, **Create** pulls the requested image into a new private WSLc session and
starts one container with networking disabled. Execute preserves the exact argv within the
command timeout and output limit. In images with POSIX ``sh`` and the required private-tmp
operations, a minimal lifecycle wrapper uses one of two modes:

* **Process-group mode:** a foreground probe selects this mode only when
  ``setsid`` can start an inner shell whose process group ID equals the tracked
  PID. An outer ``sh`` runs a foreground ``setsid sh -c`` without ``-w`` or a
  background job and passes the inner wrapper and argv positionally. The inner
  shell records its own PID and start identity and owns its own process group;
  it then uses ``exec "$@"``. The outer shell preserves stdin and the command's
  default SIGINT and SIGQUIT dispositions, and returns the child's status,
  including 128+signal for a signal death. This works with util-linux and
  BusyBox ``setsid``.
* **PID-only mode:** no usable ``setsid`` is available. The wrapper records the PID
  and start identity and uses ``exec "$@"``. The kill addresses only the tracked process.

* A missing command exits with status 127, and PodWin reports that status unchanged.
* For a script file without a shebang, an ``exec "$@"`` result of ``ENOEXEC`` follows
  POSIX shell rules: the shell runs the file under the sandbox's ``/bin/sh``.
* The wrapper writes the relevant PID and start identity to a unique file under a
  mode-0700 private in-container temporary directory.
* The probe rejects a symlinked or differently owned directory, and the temporary PID write
  uses atomic rename and noclobber semantics.
* In every mode, user-supplied values remain positional arguments and are never interpolated
  into a shell program.
* PodWin does not use the wrapper when the executable begins with ``-``, because the POSIX
  ``exec`` builtin can interpret that value as an option.
* On request cancellation or timeout, PodWin starts a fresh in-container shell that validates
  that recorded identity and uses the shell's ``kill`` builtin for the process group, then the PID.
* In process-group mode, the kill script requires the current group ID to equal the tracked PID
  before sending SIGKILL to that group, then falls back to the tracked PID.
* PID-only mode addresses only the PID. PodWin reports cancellation or timeout only after the
  tracked process exits, and it removes the per-command file afterward.
* A confirmed stop means that the tracked process exited. It is a best-effort stop for
  well-behaved commands, not containment against a hostile workload, and it does not prove that
  every group member stopped.
* A child that leaves the group can remain; PID-only mode confirms nothing beyond the tracked
  process.
* For immediate containment, only Kill Switch or Destroy contain the sandbox workload on demand.
  TTL expiry also stops survivors when it stops the sandbox container.
* If the image lacks the wrapper prerequisites, PodWin runs the original argv directly.
* If the in-container kill cannot be issued or confirmed, PodWin reports an unconfirmed failure
  rather than claiming the tracked process stopped. It does not silently stop the whole container
  for this path.
* Only an empty allowlist (deny all) is accepted. Token metering and VHDX compaction are unavailable.
* Destroy deletes the container, then releases the retained sandbox owner; it does not delete the
  sandbox directory, ownership record, or VHDX.
* TTL expiry and Kill Switch stop the container without deleting storage.
* Closing PodWin releases the manager's retained owners and clears the in-memory registry, but it
  does not delete sandbox storage or prove that native cleanup happened. The next launch does not
  scan, reconnect, or remove those stale per-sandbox directories.

Sandbox storage is channel-specific:
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` for Direct and
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`` for Store. Directories and
their ancestors are created only when a consented sandbox is created, with a
private current-user ACL. In Store, uninstall and Reset remove package-local
settings and diagnostics but leave this external sandbox root intact. To remove
one retained sandbox directory manually:

1. Close or uninstall PodWin.
2. Use a read-only WSLc session list to confirm that the sandbox's exact
   ``<32-hex ID>`` registration is not present. If it is still registered,
   do not remove any files; use the supported WSLc process to remove only
   that exact registration, then repeat the read-only list.
3. After that exact registration is absent, remove only the exact
   ``<32-hex ID>`` folder. In Direct, use
   ``%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<32-hex ID>``. In Store, use
   ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>``. Never remove
   the whole ``.podwin`` directory or another session's directory.

Retained sandbox data
~~~~~~~~~~~~~~~~~~~~~

The **Retained sandbox data** section is always shown on the Agent Sandboxes
page. It shows an empty state when no retained data is available. If the storage
folder is unavailable on this launch, it shows an unavailable notice. For
example, a Store install may have no local user profile. If the folder exists
but PodWin can't read it, it shows the read-failure error instead. Stopped
sandboxes keep their disk and ownership record on this PC. This list reads only
PodWin's sandbox storage folder for this channel:
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` for Direct or
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`` for Store. Opening the page
does not read WSLc, start a VM, or enable MCP.

Each item shows a short sandbox ID, status, disk space, and last-used time.
Disk space uses "Size on disk" semantics. **Last used** means the last time its
storage files were written. The status is:

* **Retained** means PodWin verified the ownership record and fixed storage
  files. PodWin offers **Remove retained data** for this item.
* **Partially removed** means an earlier removal did not finish. PodWin can
  remove what remains.
* **In use** means this launch or another window or program is using the data.
  PodWin does not offer removal until it is no longer in use.
* **Can't verify** means PodWin could not prove ownership or found a link,
  permission, unexpected-content, or disk-identity problem. PodWin never
  removes these items.
* **Couldn't read** means PodWin could not read the folder. PodWin does not
  offer removal.

Choose **Remove retained data** for one item. PodWin first checks that the
sandbox is not active in this launch, that nothing is using its files, and that
WSLc no longer lists it. If a check refuses removal, PodWin shows a notice and
does not open a confirmation.

For a removable item, PodWin shows a confirmation dialog with the full sandbox ID, channel folder, existing files, exact disk space, and last-used time.
**Cancel** is the default. Pressing Enter or Escape cancels. Choose **Remove permanently** to continue.

After confirmation, PodWin deletes only the listed record and disk files, then
the exact sandbox folder. The files don't go to the Recycle Bin, and this can't be undone. It does not change your PodWin-owned session, another sandbox, or
the sandbox storage folder itself. Agents can't request this action, and no MCP tool removes retained data.

While checking, the card shows **Checking…** and offers **Cancel**. Once deletion
starts, the card shows **Removing… This can't be canceled.** PodWin reports only
verified bytes removed. If removal stops partway, the notice identifies verified
removed bytes and any measured bytes that remain. A partial item keeps **Partially
removed** status when the remaining objects still pass verification, so you can
try again. If unexpected content or another verification problem appears, the
item changes to **Can't verify** instead and is not removed.

The **Kill Switch** action stops a running sandbox container. It
never deletes retained storage. Destroy is separate and also retains the
sandbox disk and ownership record until you use **Remove retained data**.

PodWin does not automatically remove retained data at startup, shutdown, update,
uninstall, or Reset. If PodWin cannot verify an item, keep the existing manual
steps above and never follow links or remove a folder without proving that the
exact registration is absent.

Command palette
---------------

Press **Ctrl+K** to open the command palette. Type to search the page-navigation commands,
container names, images, IDs, and states, and image repositories, tags, and IDs. Results are
grouped under **Pages**, **Actions**, **Containers**, and **Images**. **Open session controls** and
**Open user guide** open those surfaces without starting a runtime operation. Use **Up** and
**Down** to select a result, **Enter** or **Open** to activate it, and **Escape** or **Close** to
cancel. Canceling returns focus to the control that opened the palette. Choosing a container or
image opens its inventory page, filters it by full ID, and focuses that page's search field.
Focusing the title-bar **Search or jump to** button and pressing Space opens the same palette.
At 100% text size, below 1140 effective pixels, the button becomes icon-only but keeps its
accessible name and shortcut. That threshold grows with text size, up to 2280 effective pixels.

The palette searches only the current in-memory inventory snapshot. It never connects,
discovers sessions, refreshes inventory, or starts a WSLc read. Before a successful
connection, it says **Not connected. Showing pages only. Connect to a WSLc session to search
containers and images.** A failed or canceled read is reported as
unavailable, not empty. Stale results stay searchable only as labeled last-known data.

Direct start at sign-in
-----------------------

**Settings > Updates and startup > Start at sign-in** reads the Windows startup setting
without connecting to a container environment. Turning it on registers an installed Direct
build's stable launcher in your per-user Run key, and only after you confirm the exact
command. If you decline, the switch returns to off. Turning it off removes the registration
without a second prompt.

The consent dialog is titled **Register PodWin to start at sign-in?**. It shows a **Channel**
label ("Direct version · Windows Run key") and a one-sentence **Impact** summary, then the
exact command and the full disclosure. A stale command shows as on. Turn the switch off to
remove it, then on to register this installation with consent. Portable, development, and
folder builds report unavailable and cannot register.

If Windows disabled PodWin, use **Windows Settings > Apps > Startup** or **Task Manager >
Startup apps**, then reopen PodWin Settings. PodWin does not override Windows. If Windows
startup approval is missing or unrecognized, enabling is blocked and the UI explains why. A
canceled or failed operation stays unconfirmed until it can be read again. Session CPU and
memory preferences are not part of this setting.

Direct updates
--------------

An installed Direct build shows **Direct channel updates** in Settings. PodWin does not check
at launch or in the background, and it never applies an update at startup. Each step needs
your action:

1. **Check for updates** (access key U) queries the public PodWin GitHub Releases feed. It
   needs no account or token. Prereleases are not offered.
2. If a newer version is reported, **Download update** asks **Download PodWin <version>?**
   **Cancel** is the default. Downloading does not install or restart PodWin.
3. When the status says the version is ready, **Restart and apply update** appears. It asks
   **Restart and apply PodWin <version>?** Closing PodWin normally does not apply a
   downloaded update.

Each dialog starts with a **Channel** label (for example "Direct version · GitHub Releases")
and an **Impact** summary, followed by the full disclosure. The restart dialog says whether a
PodWin-owned session will be terminated before exit, with its disk and ownership record
retained for Reconnect. No owned session is terminated unless you created
or reconnected one in this run. External WSLc sessions are never stopped.

While an update action runs, discovery, session selection, Connect, and Refresh are disabled.
**Cancel check** appears while checking. **Cancel download** and a progress bar appear while
downloading. Each cancel button stops its step, as does closing the window. A failure shows
**Update failed (0x...)**, applies nothing, and offers a retry. Use the status text, not the
progress bar, as the completion signal.

Folder and development builds hide **Check for updates** and report that updates require an
installed Direct build. Store package signing and signed update manifest verification remain release controls.

Limits
------

* PodWin is not a Docker Engine client and provides no Docker API, Kubernetes, or Compose
  compatibility. It does not load or run Compose files.
* Volumes support listing and inspection. Delete is available only for unused
  volumes. Volume Delete uses the CLI route and requires Windows 11 build
  22621 or later, Direct or Store, and WSLc client 3.0.3 or later. Creating volumes, removing
  in-use volumes, force removal, pruning, and VHDX or disk reclamation are
  unavailable. Networks support separately gated reads and exact-name-confirmed
  Delete for unused, non-reserved networks with WSLc CLI 3.0.3 or later.
* WSLc 3.1.0 is the latest version tested with PodWin. PodWin does not block newer
  WSLc versions or newer Windows builds. After successful discovery, a notice appears
  when the WSLc client is newer than 3.1.0 or the Windows build is 26100 or later and not reviewed.
* Registry sign-in and pulls from private registries are not available.
* MCP is opt-in for each launch and uses only a local named pipe.
* Network allowlisting is deny-all only: any listed host is refused.
* Token metering and VHDX compaction are unavailable.
* PodWin runs on x64 and Arm64. If PodWin cannot recognize the processor architecture,
  every WSLc runtime operation is unavailable.
  Arm64 hands-on verification covers one device (build 28000, WSLc 3.1.0) and the operations listed under Getting started; Start, Restart and the Run wizard were not verified on Arm64.

For planned features, see the README roadmap.

Source and related guides
-------------------------

Use these resources and in-app recovery notes:

* `Official PodWin website <https://podwin.app>`_: current product information.
* `Microsoft Store listing <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_: the canonical Store package.
* **Setup troubleshooting:** If discovery is blocked, keep the complete PodWin installation
  together, verify Windows and WSLc versions, and read each prerequisite row in the
  environment page. **Retry discovery** repeats read-only checks; it does not install,
  update, repair, elevate, or create a session.
* **Session troubleshooting:** Do not delete ``owner-v2.json`` or the retained PodWin
  session disk manually. For an unusable private-storage state, use **Settings > Session
  storage > Repair access** only after reviewing the explanation.
* **Support information:** Reproduce the issue with fake or non-sensitive data when
  possible. Report the PodWin and Windows versions and the visible steps, but do not
  include container environment values, registry credentials, logs, or private
  session details.
