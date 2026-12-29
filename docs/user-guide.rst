PodWin user guide
==================

PodWin is a Windows 11 app for running and managing Linux containers with WSLc, the
container feature in Windows Subsystem for Linux (WSL). It can also give a local AI coding
agent a Linux sandbox that you approve and control.

PodWin is not a Docker Engine client and does not provide Docker API, Kubernetes, or Compose
compatibility. PodWin does not load or run Compose files.

Screenshots
-----------

Every screenshot in this guide is synthetic. It shows fixture data from PodWin's fake
test runtime, not real WSLc output. Each image has a dark-theme variant
(``*-dark.png``) in docs/images/synthetic.

Getting started
---------------

Install PodWin from the `Microsoft Store <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_.
The Store also keeps it up to date. PodWin needs:

* Windows 11 24H2 (build 26100) or later, on an x64 or Arm64 PC.
* WSL 3.0.5 or later. WSL comes from Microsoft, and you install it separately. Follow the
  `official WSLc setup guide <https://learn.microsoft.com/windows/wsl/wsl-container>`_. To
  get the latest version, run ``wsl --update`` in a terminal.

WSL 3.0.3 and 3.0.4 also work, with limits. `Compatibility`_ lists the tested versions.

Then run your first container:

1. Open PodWin. It checks Windows and WSL, and changes nothing. If something is missing, a
   checklist says what to do.
2. On the **Set up PodWin** card, select **Create session**, then **Continue**, then
   **Create & connect**. PodWin creates your private PodWin session, starts it, checks that
   it runs, and reads its lists. The card shows each of these three steps. If the card
   offers **Reconnect** instead, select that, then **Reconnect & connect**. If a step
   fails, PodWin keeps the session. Select **Check & connect**, or **Connect** after
   step 3.
3. On **Images**, select **Pull image…**. Pick an image under **Safe starters**, or
   choose **Type a reference** in **From** and enter a public image, such as
   ``docker.io/library/nginx:alpine``. Select **Review pull…** (for a starter that keeps
   running, **Pull only…**), then **Pull image**. When the pull finishes, select
   **Refresh inventory**.
4. Open the image's menu, select **Run…**, and enter a container name. To open this example
   in your browser, turn on **Publish one port to this PC only**, and set host port 8080
   and container port 80. Select **Review**, then **Run**, then **Open in browser**.

For a starter that keeps running, such as NGINX, steps 3 and 4 can be one flow: choose it
under **Safe starters** and select **Pull & run…**. Each of its two steps still asks for its
own confirmation. See `Start an app from a starter`_.

PodWin asks before it downloads, runs, changes, or deletes anything. The only exception is
stopping a sandbox: **Kill Switch** and **Stop sandbox** act at once.

If PodWin isn't ready
~~~~~~~~~~~~~~~~~~~~~

Opening PodWin starts discovery. Discovery checks Windows, WSL, and WSLc, and lists the
names of existing sessions. It only reads. It doesn't connect to a session, read its
contents, or start a VM. The notice at the top of the window shows the result:

* **Checking WSLc:** Discovery is running.
* **Prerequisites need attention:** A checklist names each missing item. Most items link to
  Microsoft's instructions. After you fix one, select **Check again**. PodWin never
  installs, repairs, or updates WSL, and never asks for administrator rights.
* **Your organization turned off WSL containers:** The notice says so, and **Set up PodWin**
  says so first and offers no **Create session**, because it couldn't work. PodWin can't
  change the policy. Contact your administrator, then select **Check again**. `Managed by
  your organization`_ shows what PodWin read.
* **Any other failure:** Select **Retry discovery** (Alt+D). `Troubleshooting
  <troubleshooting.rst>`__ explains each message.
* **Container features aren't available on this PC:** PodWin can't recognize the processor.
  **Learn about supported PCs** opens `Limits`_ in this guide.

Use this guide offline
~~~~~~~~~~~~~~~~~~~~~~

Press **F1** in PodWin, or open **Help** in the navigation footer. The guide is also in
**Settings > About PodWin > User guide**. It comes with the app and needs no network.
HTTPS links on ``podwin.app``, ``apps.microsoft.com``, and ``learn.microsoft.com`` open in
your browser; images are not shown in this view.

Stored data
-----------

PodWin keeps its data on this PC, in four places:

* **Settings and diagnostics** are in the app's package folder. Windows removes them when
  you uninstall or reset PodWin. Your saved Run presets are there too, in
  ``run-presets.json``. A preset holds a hidden value only if you chose to save it, and
  Windows encrypts that value for your account on this PC.
* **Your PodWin session** is in ``%USERPROFILE%\.podwin\PodWin.Sessions.Store``. It has a
  virtual disk (VHDX), one more disk for each volume of the type **VHD** (in
  ``storage\volumes``), and an ownership record, ``owner-v2.json``. They stay when you
  uninstall or reset PodWin, so you can use **Reconnect** later. PodWin never deletes them.
* **Agent sandboxes** are in ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``, one folder
  for each sandbox. They stay too. To delete one, see `Retained sandbox data`_.
* **Temporary files** are in ``%USERPROFILE%\.podwin\PodWin.RunFiles.Store``: the packed files
  of a copy into a container, and the environment values of some runs. Only you can open them.
  PodWin deletes each one when the action ends, and deletes what a crash of Windows left when
  it starts again. If you uninstall PodWin after such a crash, delete this folder yourself.

Closing PodWin releases the session's WSLc registration. **Reconnect** re-registers the
retained disk.

``.podwin`` is in your user profile. Classic roaming profiles copy it unless an
administrator excludes it with the ``ExcludeProfileDirs`` policy. Install only one PodWin
package per user, because Store and sideloaded packages share this folder.

To remove your PodWin session's data:

1. Close or uninstall PodWin.
2. Run ``wslc info`` in a terminal. It lists the registered WSLc sessions and changes
   nothing. Confirm that your session is not in the list. Its name is ``PodWin`` unless you
   chose another one. A session from an early version is named ``PodWinStore``. If it is
   still registered, do not remove any files. Restart Windows and run ``wslc info`` again.
   A restart clears the list, because WSLc keeps it in memory.
3. If your session is still listed after the restart, keep the folder and `ask for help
   <https://podwin.app/privacy#support>`__. Keeping it costs only disk space.
4. After your session is absent, remove only the
   ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` folder.

Never remove the whole ``.podwin`` directory. It also holds your sandboxes.

Storage use
-----------

The **Storage** card on the **Environment** page shows how much disk space your PodWin
session and each retained sandbox use on this PC. It lists every item with its size, the time
of the measurement, and a total. Opening the page measures. **Measure again** measures anew,
and **Cancel** ends a measurement that is running. While a measurement runs, the buttons that
select or remove retained data on **Agent Sandboxes** and the **Compact** buttons are off, and
while one of those runs, **Measure again** is off. If you open the page while one of them runs,
the card says so and measures when that one is done.

Measuring only reads. For a retained sandbox it reads the ownership record that shows the data is
PodWin's, and it checks the size of each file. It starts no VM, opens no virtual disk, and runs no
``wslc`` command. Each size is the space that the files take on disk. A virtual disk can grow to a
larger size, and when PodWin knows that largest size, the card shows it under the item.

PodWin never shows a size that it could not read as 0. The item says **Not measured** and gives
the reason, for example that another program has the data open or that the folder holds a link.
PodWin never follows a link. When the card leaves items out, the total says **At least** and
how many items it left out. If a measurement fails or you cancel it, the earlier sizes stay on
screen and a notice says that nothing was changed.

A PodWin session that was never created shows 0 bytes and says that no session is stored on
this PC. A sandbox that is running is not retained data, so the card does not list it.

Cleaning up what nothing uses
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

**Clean up…** in the **Session and inventory** card of the **Environment** page lists what nothing in the
connected session uses, and removes only what you select. Nothing is selected at first, and
opening the dialog changes nothing.

* **Stopped containers:** Containers that ended or never started. Removing one deletes the files
  that were written inside it. Its volumes stay. PodWin leaves out the containers of agent
  sandboxes, which have their own page.
* **Unused images:** Images that no container uses. A stopped container still uses its image, so
  remove the container first and then open **Clean up…** again. An image with more than one name
  can only be removed on the **Images** page.
* **Unused volumes:** Volumes that no container uses. A volume holds data, such as the files of a
  database, and removing it deletes the data for good. So there is no **Select all** for volumes.

If PodWin can't read a list, or can't tell what is in use, the dialog says so and offers nothing
from that list. The size of an image is what WSLc reports. Images share layers, so the sizes
don't add up to the space that you get back.

Choose **Review…** to see the exact name and the short ID of everything that you selected. **Cancel** is the
default. **Remove** then removes the items one after the other: containers, images, volumes. PodWin
checks each item again right before it removes it, skips one that is in use by then, never uses
force, and never repeats a removal that failed. **Stop** ends the cleanup after the current item.
At the end the dialog shows what happened to each item. The disk file of the session on this PC may
not get smaller, but containers and images that you add later use the free space inside it.

Compacting a disk
~~~~~~~~~~~~~~~~~

A virtual disk grows when something writes to it, and it doesn't shrink by itself when the
space is free again. **Compact** asks Windows to give back space that a disk no longer uses.
Windows can release only the parts of the disk that hold nothing but zeros, so the disk may
shrink a lot, a little, or not at all. Nothing in the disk is deleted or changed, and the disk
opens as before. PodWin needs no administrator rights for this, and agents can't request it:
MCP has no tool that compacts a disk.

**Compaction is off in this version of PodWin.** PodWin turns it on only for a kind of PC where
it was proven on a real PC: the type of PC, the build of Windows, and the version of the WSLc
SDK. That has not happened yet, so the card says so and offers no **Compact** button. Where it
is on, each item with a disk that PodWin measured has one. A sandbox that was partly removed
and an item that PodWin couldn't read get no button.

Choose **Compact**. PodWin checks that the data is its own and that nothing uses it. For a
sandbox it also checks that WSLc no longer lists it. For your PodWin session it requires that
PodWin holds nothing: after PodWin has ended the session, or kept the folder of an attempt that
failed, close PodWin, open it again, and compact before you connect. A check that fails ends
with a notice that says why and that nothing was changed.

PodWin then shows one review with the disk, its size on disk, and its last use. **Cancel** is
the default, and Enter or Escape cancels. Choose **Compact** to continue. PodWin checks again
right before it asks Windows. While the compaction runs, the card shows the percentage that
Windows reports, and **Measure again**, the other **Compact** buttons, and the buttons that
remove retained data are off. **Cancel compaction** asks Windows to end it. Windows ends it
safely: the disk opens as before, and you can run the compaction again. Closing PodWin while a
compaction runs interrupts it in the same way, and that is safe too: Windows can interrupt a
compaction and run it again later, so the disk keeps its data.

While PodWin compacts the disk of your PodWin session, it doesn't start that session, because
starting it opens the same disk. **Create session**, **Reconnect**, and **Switch to PodWin
session** are off, and so are the Create and Reconnect buttons of the setup card. The session
controls and the card say: "PodWin is compacting the disk of your PodWin session. Wait until
it ends, or cancel it on the Storage card." If a request for one of them still gets through,
PodWin refuses it with the same sentence, before it opens a dialog, reads your session folder,
or calls WSLc. The buttons come back when the compaction ends. The compaction of a sandbox's
disk doesn't turn them off.

If PodWin can't tell how the compaction of your PodWin session's disk ended (see the result
below), it can't tell whether Windows is still working on that disk. Then the same buttons stay
off until you close PodWin, and the session controls and the card say: "PodWin doesn't know
whether Windows is still working on the disk. Restart Windows before you start the session."
A request that still gets through is refused with that sentence, too. Restart Windows, as the
sentence says: that is the sure way to know that nothing still has the disk open. PodWin
doesn't remember this after it closes. The compaction of a sandbox's disk never does this.

The result says the size on disk before and after, or that nothing could be freed, and the card
measures again. If Windows can't report how far the compaction is, PodWin asks Windows to end it
and says that it couldn't tell whether Windows finished. That result names no size, because
PodWin doesn't know how the disk looks at the end, and the card doesn't measure by itself: choose
**Measure again** to see the disk as it is. If that disk is the one of your PodWin session, the
session buttons stay off until PodWin closes, as described above. If PodWin shows that another
program has the disk open, close that program and try again. Compaction can take a few minutes
for a large disk. Swap isn't touched.

Retained session storage access repair
--------------------------------------

**The retained session path named by PodWin does not have the required private
access policy.** PodWin refuses to open or create session data at that path. It offers
**Repair access** when the path is one of its own private folders. Select **Repair
access**, review the exact path and the signed-in account, and confirm the change. PodWin
removes inherited permissions and gives only that Windows account full control. It does not
delete, move, or create a file, and it does not start a session. If a folder belongs to
another account or is a link, PodWin can't repair it. Rename the folder in File Explorer, for
example by adding ``.old`` to its name, and then choose **Retry**. PodWin starts with a new
private folder, and your data stays in the renamed one. Don't delete the renamed folder: it
can hold your session or sandbox disks. If Windows won't let you rename it, ask the PC's
administrator.

Repair access by hand only if PodWin can't do it. The message can name
``%USERPROFILE%\.podwin``, ``%USERPROFILE%\.podwin\PodWin.Sessions.Store``, its
``storage`` directory, ``storage\storage.vhdx``, ``owner-v2.json``, or a private sandbox
folder. To repair only the file or folder the message names:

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

Do not delete, rename, or replace an ownership record or a VHDX to repair access. If another
account or process owns one of them, stop and ask the PC's administrator.

Sessions
--------

WSLc keeps containers, images, volumes, and networks in *sessions*. Each session has its own
disk and its own small virtual machine (VM). PodWin works with one session at a time.

The title-bar session button (access key **Q**) shows the current state, such as
**Connected · PodWin session**, **Session running (detached)**, **Session stopped**,
**No active session**, or **WSLc unavailable**. Select it to open the **WSLc session**
flyout. The flyout has the session picker and only the actions that apply right now. Every
action that starts, reads, or stops a session names the exact session and asks first.
**Cancel** is the default and changes nothing.

Your PodWin session
~~~~~~~~~~~~~~~~~~~

PodWin creates one private session for your containers and keeps it until you delete it. You
need it to pull images, load images, run containers from images, and read networks. This
guide calls it the *PodWin session*. The session whose lists you are viewing is the
*connection*. A *sandbox* is a separate, short-lived session for an agent or a trial.

The **Set up PodWin** card shows one step and one action at a time:

1. **Starting:** PodWin creates the session, or reopens the one it kept.
2. **Checking:** PodWin confirms that the session runs.
3. **Reading:** PodWin reads its containers, images, and volumes.

A screen reader reads each step as it starts. A step that is over within about half a second is
not read, so a fast check does not talk over the next step. One voice speaks at a time: while the
card is on screen, it speaks for the session and the title-bar status stays quiet, and a failure is
spoken once, by the notice that the operation ends with. If a step fails, the card says which one
and that PodWin keeps the session:

* After step 2, select **Check & connect**. One confirmation covers the check and the
  connection.
* After step 3, the session runs. Select **Connect** to read its lists again.
* If PodWin can't tell whether it created a session, the card says so and offers **Check
  again**. After **Reconnect**, the card says that PodWin can't tell whether the session was
  opened. **Create session** stays away until a check that began later finds no kept session
  and no session with the requested name. That check reads folders and session names. It
  doesn't start a VM. Every check says what it found, also when nothing changed.
* If the request failed after PodWin took its session folder, the card says that PodWin
  still holds that attempt. PodWin lets go only when it closes, because nothing proves that
  WSLc has finished with the disk. Until then no check can read the folder, so **Check
  again** can only tell you that nothing changed, and **Create session** and **Reconnect**
  stay away. Close PodWin, then open it again. PodWin then finds the folder that the attempt
  left. It can't reuse that folder, and it never deletes it. The card shows the folder. To
  start over, remove it as `Stored data`_ describes, then select **Create session**.
* If WSLc refuses the name, or another program's session already has it, the card says that the
  session is still running, because another program has it open. A shell window that you opened
  with **Open shell…** is such a program. End the shell or close its window. After a failed
  request, PodWin still holds the attempt (see above), so close that program and PodWin, then
  open PodWin again. If **Create session**, **Reconnect**, or a check finds the name taken before
  anything started, PodWin holds nothing: close that program, then select **Check again**. PodWin
  never creates a session under another name, and never deletes anything.

PodWin counts the PodWin session as running only after a check that you confirmed.

* **Create session** (M) opens **Set up your PodWin session**. The name defaults to
  ``PodWin``. You can also choose 1 to the logical processor count and at least
  1024 MiB of memory, up to half of available physical memory or 64 GiB,
  whichever is lower. A discovered session name cannot be reused. Select **Continue** to
  review the exact values. **Create & connect** then creates the session, starts its VM,
  checks that it is running, and reads its containers, images, and volumes. PodWin saves
  your choices only after the session is created.
* **Reconnect** (F) opens the session that PodWin kept from last time, with the same name
  and settings. **Reconnect & connect** starts its VM, checks that it is running, and reads
  its contents. PodWin opens only a disk that its own ownership record describes. If there is
  no saved request, PodWin uses the name ``PodWinStore``, 2 CPUs, and 2048 MiB, so that a
  session from an early version still opens.
* **Check state** (H) reads the state of your connected PodWin session again if PodWin has
  lost track of it. This can start the session's VM. The card uses **Check & connect**
  instead.
* **Terminate** (Y) stops this session and every container in it. The disks stay, and no
  other session is affected. The action is hidden once PodWin has confirmed that the session
  stopped. A stopped session stays with PodWin until you close the app. After that,
  **Reconnect** opens it again.
* **Remove empty folder** (2) appears only when an empty private folder blocks
  **Create session**. It removes only that folder.

PodWin offers only what its own session folder allows. Looking there doesn't read WSLc or
start a VM:

* **None:** There is no session yet. You can create one.
* **Reusable:** PodWin found your session. It offers **Reconnect** and hides
  **Create session**, because a new session can't use the same folder.
* **Empty private root:** Only an empty folder is there. Use **Remove empty folder** first.
* **Unusable** hides both Create session and Reconnect, because PodWin can't safely use or
  replace what it found. A setup that didn't finish leaves such a folder, and the card shows
  where it is. To start over, follow the steps in `Stored data`_.
* **Unknown:** PodWin couldn't check, for example because another program held a file. It
  keeps the last known state.

These actions never touch another session. If PodWin can't confirm what happened, it says that
the state is unknown and what to do next. It never guesses that a session is running or stopped.

When you close PodWin, it asks before it releases its session. See `Closing PodWin
<troubleshooting.rst#closing-podwin>`_.

Other WSLc sessions
~~~~~~~~~~~~~~~~~~~

You can connect to a WSLc session that another tool created. Pick it in the flyout, select
**Connect** (T), and confirm. Reading its containers and images can start its VM. Connecting
never creates, starts, stops, or removes a container.

A session that PodWin didn't create shows **External · Read-only**. To pull images, load
images, run containers, or read networks, switch to the PodWin session.

* **Switch to PodWin session** is in the flyout. **Networks** and **Images** offer the same
  button, and so do the Pull dialog and the dialogs that **Load** and **Run** open while the
  connection can't serve them. PodWin shows one review that names the connection that
  closes and the PodWin session. If PodWin must create the session, you choose its name and
  size first, and a PC that can't run a PodWin session is told so before PodWin asks anything.
  **Cancel** is the default and changes nothing. After you confirm, PodWin creates or reopens
  the PodWin session with exactly the settings that the review showed, and checks that it
  runs, while you stay connected to the other session. Only then does it close that
  connection and connect to the PodWin session. The other session keeps running with its
  containers. PodWin never stops or changes it. While the switch runs, Images and Networks
  say that PodWin is working and offer no button, Pull and Load are disabled, and Run
  explains the wait, so nothing can start in the middle of it. If the connection or the
  session changes while you review, PodWin stops before it changes anything and says so.
  If a step fails before the connection closes, you are still connected to the other
  session, and the message names the connection that really exists. If connecting fails
  after it closes, the message says so and offers **Connect**.
  PodWin doesn't offer the switch while the kept session can't be reused or its folder needs
  repair. The flyout shows the text and action for that case.
* **Switch session** (J) appears when you pick a different session while one is connected.
  Your current connection stays until you confirm. If you cancel, nothing changes.
* **Disconnect** (Z) only clears PodWin's connection. It asks nothing, because nothing in the
  session is read, stopped, or changed.

When the PodWin session is the connection, the picker lists it first as **PodWin session**
with its exact name, selected. The other sessions follow. The picker never shows
**Connected** next to **Choose a session**.

While a session is connected, **Create session**, **Reconnect**, and **Discover** are hidden.
To create or reopen your PodWin session, use **Switch to PodWin session**. To discover
sessions again, disconnect first.

What PodWin reads, and when
~~~~~~~~~~~~~~~~~~~~~~~~~~~

PodWin reads a session only when you ask, or while you keep live usage on. It reads a
session when you connect, when you refresh, and after an action that changes it. A watch of
session events and a log **Follow** also read, until you stop them. Each list is a snapshot of
that moment. **Refresh** on Containers or Images reads both lists. Before each read, PodWin
checks the prerequisites and the exact session again. Moving between pages reads no session.
The one read that a page does by itself is your organization's WSL policy when **Environment**
opens (see `Managed by your organization`_).

A refresh keeps your place in the list. On Containers the list stays scrolled where it was, and
the row that has the keyboard focus, or else the first row that you selected, stays where it was
in the view, also when containers appear or disappear. On Images, Volumes, and Networks a refresh
that brings the same rows does the same. If it brings other rows there, such as the volume or
network that you just created, PodWin does not move the list, so the new row stays in view. If
you scrolled away from the row that has the keyboard focus, the focus goes to the row that you
selected. If you scroll, click, or press a key while PodWin reads, PodWin leaves the list as you put it.
On Networks, a row that gets the keyboard focus is scrolled until you see all of it, also after a refresh
or when a dialog closes. The list is empty while PodWin reads, and then the row gets the focus back.

Live usage is the only read that repeats by itself. It is off every time PodWin starts, asks
before it begins, and stops when you leave it. See `Live resource usage`_.

Watch session events
~~~~~~~~~~~~~~~~~~~~

**Watch session events** in the session flyout lists what happens in your PodWin session, such
as a container that starts or stops. Select **Start watching** to begin. Earlier events are not
available. If the watch ends or fails, or your PodWin session changes, the dialog says that the
list is incomplete.

While a watch runs, **Pause** stops the list from changing so that you can read it. Pausing
stops showing events, not reading them: PodWin keeps reading, holds the new events and counts
them on the button, for example **Resume (12 new)**. **Resume** adds the held events to the
list in the order they arrived. The list keeps the 100 newest events, and so does the held
group. If more than 100 events arrive while you are paused, a note beside the status says how
many were dropped, for example **30 new events dropped.** Open **Details** for the reason, for
what **Pause** does and for the limit of the list. **Stop**, a watch that ends, or a changed session ends the pause and shows
everything that PodWin read. A screen reader announces that you paused or resumed, not each new
event that arrives while you are paused. Image events, such as a pull, tag, or delete, and event
kinds that PodWin does not know appear as the runtime reports them.

The Environment page
~~~~~~~~~~~~~~~~~~~~

**Environment** shows runtime versions, session and inventory status, and discovered
sessions. Unknown, not-read, and last-known values are in secondary italic text. The snapshot
covers containers and images, not volumes, networks, or live machine usage.

.. figure:: images/synthetic/environment-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Environment page in light theme with a Runtime versions card (WSLc version 3.1.0, Session manager version 3.1.0, and WSL version Not reported), a Session and inventory card saying Connected to PodWin with 5 containers and 6 images, and an External WSLc sessions card saying that no external sessions were found.
   :width: 100%

Managed by your organization
~~~~~~~~~~~~~~~~~~~~~~~~~~~~

If your organization sets WSL policies on this PC, **Environment** shows them in a section
called **Managed by your organization**, at the end of the page. The section is read-only:
PodWin changes no policy and can't work around one. It has a row for each policy, **WSL
containers** (Allow WSL container), **Privileged containers** (Allow privileged WSL
containers) and **Allowed registries** (Allowlist for WSL container registries). Each row
says one of four things, and PodWin never merges them:

* **Allowed** or **Blocked:** The policy allows it or forbids it.
* **Not configured:** No policy is set, and the row says what WSL does then.
* **Couldn't read:** PodWin couldn't read the policy and says why. This is not a block.
  WSLc still decides what happens.

The section isn't on the page when no policy is set.

PodWin never starts a privileged container, whatever that policy says. **Allowed registries**
lists the registries that your organization allows, one on each line. A long list continues
down the page and long names wrap. **Copy list**, below the list, puts the list on the
clipboard without the clipboard history and your other devices.

If **WSL containers** is **Blocked**, WSLc refuses everything. **Set up PodWin** says so first,
names the policy and offers no **Create session**. Contact your administrator, then select
**Check again**. WSLc has the last word: if it refuses an action because of policy, PodWin
shows that refusal in plain words and suggests your administrator, even where its own reading
said allowed. This holds for a pull and a run, also in the two steps of **Pull & run**, for
starting, stopping, restarting and deleting a container, for opening a shell, for removing an
image, for creating and deleting a volume or a network, for connecting a container to a
network and disconnecting it, for the details, logs and resource usage views (live usage
too), and for the networks view of the PodWin session while it is the connection. It holds
also when your administrator turns off WSL containers while PodWin is open. Such a result
says that nothing changed and does not ask you to check the list, because WSLc refuses to
list it too. The watch of session events still says only that its stream failed.

PodWin reads the policy when **Environment** opens, when you select **Refresh** in the
section, when you open **Pull image**, and when it checks for sessions. It never watches for
changes, so select **Refresh** after your administrator changes a policy. Diagnostics record
only the state of each policy, never a registry name.

Containers
----------

After you connect, open **Containers** to see running and stopped containers. State, name,
image, ports, and status come from the runtime summary. A missing field says **Not
reported**, never zero or healthy. The state dot reflects the reported state only. Health has
its own icon and word.

.. figure:: images/synthetic/containers-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Containers page in light theme with the Filter containers field, Running only check box, Sort: Name (A-Z) control, Refresh, and Read resource usage, and five rows with their images, ports, Details, and More actions: nginx-web, postgres-db, redis-cache, and task-worker running (three of them with a Healthy check), and nightly-backup exited with Not reported ports.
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
  Overview shows structured details, and Inspect shows a redacted inspect view. Overview shows
  **Exit code** only for a container that has exited. A container that runs, is paused, restarts
  or was only created has no such row, and **Not reported** means that PodWin can't tell.
  Environment values stay hidden until you reveal them, and closing the dialog discards
  the inspect data. The ellipsis (**More**) button offers **Copy full container ID**,
  **View container logs**, **Copy from container…** and **Copy to container…**. The last two
  are described in `Copy files to and from a container`_. **Open shell…** is turned off in this
  version of PodWin, so no menu shows it yet; see `Open a shell`_.
* A running container with a health check shows **Healthy**, **Unhealthy** or **Starting** in
  its row, as an icon and a word. A row with no word shows nothing, because the list can't
  tell a container that has no health check from one that didn't report. **Details** shows
  **Health** on the **Overview** tab. When the runtime reported a result, it also shows
  **Failures in a row** and **Last health check**. **Health** says **No health check** when the
  container has none, **Not running** for a stopped container, and **Not reported** when PodWin
  can't tell. What you see is what the runtime reported when PodWin read the list, or when
  you opened **Details**. PodWin doesn't poll, so it changes only when you refresh or open
  **Details** again. A health check can print secrets. PodWin drops what it printed when it
  reads the data, and the **Inspect** tab hides it, even after you reveal environment values.
* Select one row to open the selection inspector with **Logs**, **Inspect**, and structured
  ID, Image, State, and Ports rows. Use the × button to clear the selection. Select multiple
  rows to copy their full IDs. Copy writes to the Windows clipboard, so review IDs before
  you share them. A successful refresh keeps unchanged rows selected and drops changed or
  removed rows. A failed or stale read, or a connection change, clears the selection.
* Choose **Read resource usage** on the Containers page. The action asks for consent for the exact PodWin session and defaults to **Cancel**. One confirmed read lists CPU and memory for every running container in the PodWin session. The dialog keeps that one snapshot until you turn on **Live usage**, which has its own confirmation (see `Live resource usage`_). Choose **Refresh** only to prompt for consent again and take another snapshot. If the runtime does not report CPU or memory, PodWin shows **Not reported**. A stale banner and stale status mean the displayed snapshot is no longer current for the session context, and **Details** says how to update it.

Rows are point-in-time results. After a failed refresh, retained rows are labeled last known
or **Stale**. Copy and log actions need a current successful snapshot.

**Results of an action**

After PodWin loads or pulls an image, runs a container, or starts, stops, restarts, deletes or
removes something, one result says what happened and whether the list was read again.

* If the action worked but the list could not be read, the result is a warning that names both,
  for example **Archive loaded. Inventory refresh failed.** The action is done, so don't repeat it.
* **Refresh inventory** in the result reads the list of the session that the action used. It never
  repeats the action. If you disconnect first, the button stays disabled and names the session to
  connect to again. If you connect to a different session, the result closes, because it describes
  a session that you left.
* **Result unknown** means that PodWin couldn't confirm what happened. Check the list before you
  continue.

Live resource usage
~~~~~~~~~~~~~~~~~~~

**Live usage** in the **Read resource usage** dialog repeats the read of CPU and memory, so you
can watch a container under load. It is a switch, and it is off every time PodWin starts. It is
the only read that PodWin repeats by itself. WSLc has no stats stream, so PodWin repeats the one
finite read.

* Choose **About every 2 seconds** or **About every 5 seconds** in **Interval**, then turn on **Live usage**.
  The dialog steps aside for a confirmation. It names the exact session and the interval, says
  that each reading uses CPU and can keep the session's VM awake, and lists when live usage
  stops by itself. **Cancel** is the default and changes nothing. After **Start live usage**, the
  dialog opens again with the run going. PodWin remembers your interval until you close PodWin.
  It asks for the confirmation every time.
* CPU, memory and the chart texts write numbers in the format of your region, for example
  **12,5 GiB** in German. **Copy snapshot** copies what the table shows, so it uses that format too.
* The next reading starts one interval after the previous one ended, so readings never overlap
  and a slow reading delays the next one. If PodWin is busy with another action on the session,
  it skips that reading and says so in a note. A skipped reading is not a failure.
* Each running container has a row with its CPU and memory and a chart for each, with the last 60
  readings. The text under a chart gives the current, lowest, and highest value and the scale. A
  value that the runtime does not report is a gap in the line, never a zero. A container that
  stops leaves the list.
* **Pause** stops reading until you choose **Resume**, which reads at once. The values stay on
  the screen.
* If a reading fails, or takes longer than 30 seconds, live usage ends. The last values stay on the
  screen, and an **Old values** label says that they are old. PodWin does not try again by itself: a
  failed reading also makes it lose track of whether the session is running. The status line says
  how to go on (see `Troubleshooting <troubleshooting.rst#resource-usage-and-live-usage>`__).
  **Details** lists the steps.
* Live usage stops, and the status line says why, when you turn the switch off, close the dialog,
  minimize the window, a reading fails, you change or lose the session, or you give no input for
  10 minutes. The last values stay on the screen until you read again. **Refresh** and
  **Interval** are off while live usage is on. **Details** says so too, and lists what ends live
  usage.
* With large text or a small window, the name and the values of the first container stay in view,
  and you scroll to its charts and to **Details**. **Watch session events** scrolls in the same way.

Readings stay in memory. PodWin never logs or saves them, and the charts show only the readings
of the current run. A screen reader reads the status line when live usage starts, pauses,
resumes, or stops, and says why it stopped. After you confirm, the dialog opens again and the
status line says that live usage is on a moment later, so that it is read. It does not read out
the values or the charts as they change, and the **Old values** label stays silent, because the
status line already said why the values are old. The values and the chart texts are ordinary
text in each row, so you can read them when you want.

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
   :alt: PodWin title bar reading "WSLc container manager"; Images page in light theme with Filter images…, Sort: Repository (A-Z), Dangling only (untagged), an About image usage counts button, Refresh, Remove unused images…, Pull image…, Load archive…, Snapshot · 6 images, and six rows (alpine, nginx, postgres, python, redis, and ubuntu), each with its tag, short image ID, Not reported creation time, size, and how many containers use it.
   :width: 100%

The caption above the list reports the snapshot, for example **Snapshot · 3 images**. When
PodWin knows when the inventory was read, the local time follows the count.
Clear filters to tell **No matching images** apart from **No images**.

**Dangling only (untagged)** means the repository and tag are both ``<none>``. It does not
mean unused. **Usage unknown** is not zero. The **About image usage counts** button explains
how usage is determined and keeps the qualifier available to keyboard and screen-reader
users.

**Check for updates…** tells whether the registries offer a newer image under the tags that you
have. PodWin never checks by itself. The dialog first names the registries that it would ask and
what they receive, and nothing is sent until you select **Check**. PodWin can ask Docker Hub,
Microsoft Artifact Registry and Quay.io, and never a registry that your organization blocks. It
compares digests, not dates or sizes, and gives one answer for each image:

* **Update available:** The registry offers another image for the processor type of yours. Often
  for Docker Hub, and sometimes for the others, PodWin can only tell that the tag changed, and says so.
* **Up to date:** The registry still offers the image that you have.
* **Can't tell:** The reason is below it, for example no network, a rate limit, a registry that
  PodWin can't ask, or an image that was built or loaded on this PC. It never means up to date.

PodWin reuses the answer of a registry for up to 5 minutes. **Pull…** beside an update opens the
usual review. A pull doesn't change running containers: they keep the image that they started
with, until you create them again.

**Remove unused images…** removes only untagged images that no container uses, and first asks
you with a list of them. To also clean up unused images that have a tag, together with containers
and volumes, use **Clean up…** on the **Environment** page. To remove one tagged image, choose **Remove…** in its row menu. An image
with several tags goes with all of them: WSLc does that only with ``--force``, and the
confirmation says so and names each tag.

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

**Pull image…** is visible while a session is connected, and disabled while a pull runs. Images
go into your PodWin session, so PodWin must know that it is running. **Create & connect**,
**Reconnect & connect**, **Check & connect**, and **Switch to PodWin session** confirm that.
While another program's session is the connection, one bar above the list says that the session
belongs to another program, so it is read-only, and that Pull, Load, and Run need the PodWin
session. The bar has **Switch to PodWin session**, or **Open session controls** when PodWin
can't offer the switch. If the PodWin session is the connection but PodWin couldn't confirm
that it runs, the bar says so and offers **Open session controls**. While PodWin works on its
session, the bar says that and has no button. **Load** and **Run** open a short dialog with
the same text and the same button instead of starting. **Review pull…** stays disabled and the
dialog shows a **Pull unavailable** warning with the same text and button. Only public image
references are supported.

Select **Pull image…** to open the pull dialog. **From** chooses where the image comes from, and
the dialog opens on **Safe starters**.

* **Safe starters** lists a short set of public images that PodWin ships. Each row names the
  image, who publishes it (**Microsoft**, **Docker Official Image**, **Docker-Sponsored Open
  Source**, or **Published by** a project), whether it has builds for x64, ARM64 or both, and
  its exact reference. What an image is, and what its environment values are for, is in the
  language of PodWin. Names and references are never translated. Use the filter box and the category buttons to narrow the list. The
  category buttons are one group, named **Starter categories**: Tab reaches it once, on the
  chosen button, and the arrow keys, Home and End move between the buttons. Enter on a row
  chooses it. A row can carry
  a note: an image that starts a shell stops at once in PodWin's **Run**, which has no
  terminal, and an image that needs your files or code can't run without them. Choosing a
  row only fills in the reference. **Review pull…** is still what starts the review. For a
  starter that keeps running, the dialog offers **Pull & run…** and **Pull only…** instead.
  See `Start an app from a starter`_.
  A starter that is good for a sandbox trial, and whose image is already on this PC, also has
  **Try in sandbox…** under it. It closes the dialog and starts the trial of that image, which
  shows its own review. It pulls nothing, and nothing starts until you confirm that review.
  The link is not there while the trial is off on this PC. If the image has no build for this
  PC, the row says so and offers no trial.
* The pin button on a row adds the image to **Pinned**. **Recent** lists the images that
  PodWin pulled for you, newest first. The two lists stay on this PC in a small file next to
  your settings. PodWin writes that file only when you pin or unpin an image, when a pull
  finishes, when you answer the notice of a registry or take that answer back, and when you
  start a new list. A pull that you cancel, or that fails, is not listed. If PodWin can't read
  that file, a notice offers **Start a new list**, and PodWin saves nothing until you select
  it. A new list also forgets the registries that you allowed.
* **Microsoft Artifact Registry** and **Quay.io** search by name. Select **Search**, or press
  Enter in the search box, then choose a repository to see its tags. In Microsoft Artifact
  Registry, several words, such as ``dotnet runtime``, find each name that has all of them.
  Each tag shows the architectures, compressed size and last update that the registry
  reports, and **Not reported** where it reports nothing. **Filter tags** narrows the list, **Look up tag** finds
  one tag by its exact name and also shows its architectures and its digest where the
  registry has them, and **Show more** reads the next 100. A tag can move to another image
  later. The review shows the digest that the registry reported when you looked, and PodWin
  pulls the tag, not that digest.
* **Docker Hub** publishes no search for apps. Type the exact name of a repository, such as
  ``nginx`` or ``bitnami/redis``, and select **Look up**. It also shows how many anonymous
  pulls Docker Hub reports as left for your internet address, for example 87 of 100 per 6
  hours. The window is the length of time that Docker Hub counts the pulls over, not a time
  from now. Others on your network share those pulls. Reading that number uses none up. If
  Docker Hub sends no window, the sentence leaves it out. After the first 1,000 tags, look a
  tag up by its exact name.
* **Type a reference** takes a reference that you type.

The line above the buttons says which image **Review pull…** will review, or why that button
is off. A search or look-up that fails doesn't change an image that you chose before it. The
line then says **Still chosen** in front of that image, and **Review pull…** acts on it. If the image has no build for this PC, the line says so in a few words, for example
"x64 only. This PC uses ARM64, so it may not run.", and **Review pull…** stays on because you
may want the image anyway. The review says it in full and shows the digest. When the window
and the text size leave the list less than one whole row, PodWin moves that short note to the
top of the list, so the line keeps the reference and the list keeps its row. If your
organization blocks a registry through Windows policy, its rows say **Blocked by your
organization** and can't be chosen, its search is off, and **Review pull…** is off for a typed
reference to it. Opening the dialog, choosing a registry, typing, filtering the starters,
choosing a row and pinning contact no registry and start nothing.

Start an app from a starter
~~~~~~~~~~~~~~~~~~~~~~~~~~~

When you choose a starter that keeps running in **Safe starters**, such as a web server, a
database or a cache, the first button of the dialog is **Pull & run…** and the second is
**Pull only…**. **Pull only…** is the review of the pull that is described above, with no
second step. **Pull & run…** is that review with one more step after it, and each step asks
for its own confirmation. A language, a runtime or a base system has **Review pull…** only,
because nothing keeps it running. A typed reference, a search result and an image with no
build for this PC have **Review pull…** only as well, and so does a PC where PodWin knows the
runtime can't run a container.

1. **Step 1 of 2: Pull this image?** names the exact reference and your session, and says
   that PodWin asks again before it creates or starts anything. **Cancel** is the default.
   Confirm it, and PodWin pulls the image and reads the list of images once. No container is
   created or started in this step.
2. PodWin looks for the row that the pull made, by repository and tag, and uses its full
   image ID. If it finds no such row, more than one, or no list because the read failed, it
   stops here, starts nothing, and says what happened to the image.
3. **Step 2 of 2: Run image** is the Run form, filled in from the starter: the container name
   (PodWin adds a number when a container already has that name), the arguments, the published
   port, the environment values and the folders that the starter suggests. You can change
   every value. A folder that the starter suggests stays empty and is left out unless you
   choose a Windows folder. It starts read-only, except the data folder of a database or
   another service that keeps its data there: the image can't run without changing it, so it
   starts writable, and the form and the review say so. If the port that the starter suggests
   is in use on this PC, the form proposes the next free one and says so under the port.
   A value that the starter leaves for you, such as the password of a database, is named
   beside its field and next to **Review**, and **Review** stays off until you enter it.
   PodWin never makes up a password. A license, such as the one of SQL Server, is accepted
   only when you select its check box.
4. The review of step 2 names the container, the image and its ID, the ports and every
   other value, and says that the image is the one that step 1 pulled. **Cancel** is the
   default again. The container starts from exactly that image ID. If the image has changed
   or was removed since, PodWin creates nothing.

If you decline step 1, nothing was pulled and there is no result. If the pull fails or you
cancel it, the result is the one of the pull, and there is no step 2. Every other way out ends
in one result on the Images page that says what happened to the image and to the container.
If you decline step 2, or its review, the image stays in the list and the result says that no
container was started. If the run is refused, can't start, or the container exits right away,
the result says so after the image was pulled, and the container that was created stays in
place. If the container runs, the result says so, PodWin reads the list of containers again,
and the result dialog of the run offers **Open in browser** for the exact ``127.0.0.1`` port
of a web page. PodWin never opens the browser by itself. If PodWin can't read the list after
the pull or the run, the result says so and offers **Refresh inventory**.

PodWin starts nothing if you close it, if the session that you chose is no longer the
connected one, or if the image can't be identified, and it never starts a container before you
confirmed step 2. If you leave the Images page while the image is pulled, step 2 opens when
you come back, and no dialog opens over another page.

What PodWin sends
~~~~~~~~~~~~~~~~~

In the **Pull image…** dialog, PodWin contacts a registry only when you ask it to: you select **Search** or **Look up**, press
Enter in that field, open a repository, apply a tag filter, look up a tag, or select **Show
more**. It does so only after you allowed that registry. The first time, PodWin shows a notice
instead of sending, and you choose **Allow and search** (or **Allow and look up**) or **Not
now**. **Not now** has the focus and sends nothing. The notice says what that registry receives:

* Microsoft Artifact Registry (``mcr.microsoft.com``) receives no search text and no tag
  filter, because PodWin reads its public lists and searches them on your PC. It receives the
  name of a repository when you open it, and the name of a tag when you look one up.
* Docker Hub (``hub.docker.com``) receives the exact repository name that you look up,
  and the name of a tag when you look one up. To show the anonymous pull limit, PodWin also
  contacts ``auth.docker.io`` and ``registry-1.docker.io``, which receive only a fixed test
  name and no text of yours. ``auth.docker.io`` gives PodWin an anonymous token, and PodWin
  hands it only to ``registry-1.docker.io``.
* Quay.io (``quay.io``) receives the text that you search for, the name of a repository
  when you open it, and the tag filter or tag name that you enter.

**Check for updates…** on the Images page is the other place that contacts them. It doesn't use
the permission above, and **Take back** doesn't turn it off: its dialog names the registries each
time, and nothing is sent until you select **Check**. Each registry then receives the names and
tags of the images that came from it. Microsoft Artifact Registry and Quay.io can also receive the
digest that such an image was pulled with.

Each of them also receives the IP address of your PC, as any website does. PodWin sends no
account, no cookie and no identifier of you or your PC, and its requests name only the program,
PodWin. It follows no redirect, and it writes no search text and no list of results to a log or
a file. Results stay in memory for a short time and are never saved.
**Allowed** and **Take back** appear under **From**. PodWin keeps your answer in the file of
the **Recent** and **Pinned** lists, so **Start a new list** and a Microsoft Store **Reset**
forget it. If that file can't be used at all, your answer holds only until you close the
dialog. If a save fails, for example while another copy of PodWin writes the file, PodWin
keeps your choice in memory, and the row beside **Take back** says that it is not saved. While
a save is still running, the row says what you did, and it says that the save failed only
after it did. An
answer that is not saved lasts until you close PodWin, and PodWin asks again after that. A
**Take back** that is not saved is the one to watch: the file still allows the registry, so a
restart would search without asking. PodWin asks again until you close it, and the row keeps
**Take back**, so you can choose it again to try the save again. When you close PodWin, it
waits up to 2 seconds for a save that is running, and no longer.
Registry text is untrusted: PodWin shows it as one short line of plain words, without the HTML,
pictures and marks that a README may hold, and shows hidden characters as codes. A failed lookup says so in plain words, says what to do next, and is never repeated by
itself. While a lookup runs, the first Escape stops it, wherever the focus is in the dialog, and
the next Escape closes the dialog. **Cancel search** stops it too. A key that you hold down counts as
one press: holding Enter in a search box or on a repository, a tag filter or an exact tag sends
one request, not one for every repeat of the key, and holding Enter or Space on **Search**,
**Look up** or **Show more** presses that button once. A held Escape stops a lookup once and
does not close the dialog.

**Review pull…** opens a consent dialog that
names the exact image and your PodWin session. Select **Pull image** there to
start the pull, or **Cancel** to stop without changes. If the image or the session changes while
that dialog is open, PodWin starts nothing and asks again.
While a pull runs, the pull status area below the toolbar shows a progress bar and the
layer progress. A pull never reads the list on its own, so its result offers
**Refresh inventory** and the list is marked as last known until you refresh it. If the list
has no images to show, it says **Pulled. Refresh to show the image.** If that refresh fails,
the image is still pulled, and PodWin doesn't pull it again.

**Cancel pull** (Alt+X) is disabled after one request. The pull continues until the native
operation settles. Partial layers, or even a completed image, may remain, so refresh
inventory before you retry. Registry sign-in is not available.

Add a local tag
~~~~~~~~~~~~~~~

**Add local tag…** in the menu of an image row is turned off in this version of PodWin, and
the menu does not show it. PodWin keeps it off until the same kind of check that Load needs
has passed for tags, on a type of PC, a build of Windows and a version of PodWin. When it is
on, it works only in your PodWin session. For a session of another program, and while the
PodWin session is not running, the entry is off, and its tooltip says to switch to the
PodWin session first.

**Add local tag…** opens one dialog with two steps. The first step names the image by its
full ID and asks for the new name, for example ``example/web:local``. When you select
**Review tag…**, or press Enter in the name box, PodWin checks the name and says beside the
field what is wrong. If another image already has the name, PodWin refuses it and says which
image: by its other name, or by its short ID if it has none. The second step is the consent.
It names the exact image, the exact name and your PodWin session, and **Cancel** has the
focus and is the default button, so Enter adds no tag while the focus is there. **Back** returns to the
first step with the name that you typed.

For a moment after each step, the first button stays off: for the double-click time of
Windows, and for at most one second. The second click of a double click on **Review tag…**
then does not land on **Add local tag** before you have read the consent.

One name has several spellings. WSLc lists ``docker.io/library/nginx:mine`` and
``index.docker.io/library/nginx:mine`` as ``nginx:mine``, as Docker does, so PodWin checks,
shows, sends and compares the name the way the list shows it. If you type a longer spelling,
the consent names the listed name, says so in one line (WSLc lists this name as
``nginx:mine``), and exactly that name is sent and appears in the list. So you never lose a
tag to another spelling of the same name: if another image has ``nginx:mine`` under any of
its spellings, PodWin refuses the name with that image. The name of another registry, such
as ``quay.io/library/nginx:mine``, is a different name.

PodWin only adds a name to the image. It does not push the image, and it does not delete,
untag, prune or force anything, so the names that the image has stay. It reads the list
again right before it adds the name. If the image is gone or another image has taken the
name since your review, PodWin sends nothing and says so. It does the same when the PodWin
session is gone or busy at that moment: the result says that the tag was not added. If the
image has the name already, the result says that nothing changed. After PodWin has sent the
name, only the list says whether it is there: the name must point to this image, and the
names that the image had must stay. After a name is added, PodWin refreshes the list once
and shows one result for both. If the list does not show the name, or cannot be read, the
result says that the outcome is unknown, and you check the list before you try again.

Load a saved image
~~~~~~~~~~~~~~~~~~

**Load archive…** is available in the Microsoft Store app on x64 and Arm64 PCs, from Windows 11
build 26100 on, with WSLc client and runtime 3.1.0 or later. `Compatibility`_ says on which PCs
it was tested. Switch to your PodWin session first. A session that PodWin didn't create cannot
receive a load.

In **Images**, select **Load archive…** and pick one trusted local ``.tar``, ``.tar.gz`` or
``.tgz`` file. PodWin opens one dialog for that file, with these steps:

1. The first step names the file, its size and your session. PodWin has read nothing and
   copied nothing yet. Select **Check file** to go on, or **Cancel** to stop. **Cancel** is the
   default button in every step and has the focus. For a moment after each step, the first
   button (**Check file**, then **Load**) stays off: for the double-click time of Windows, and
   for at most one second. A double click on **Check file** then cannot reach **Load**.
2. While PodWin checks the file, a bar and a count show how much of it has been read, and the
   last button is **Stop**. **Stop** ends the check at once and puts the dialog back at the
   first step. PodWin reads the whole file once and keeps it open while you decide, so that
   nobody can change it under you. It lets go of the file when you stop, cancel, choose
   another file or close PodWin, and when a load is over.
3. The next step shows what the file holds: its layout, its tags, the system and architecture
   of the image, the number of layers and their size unpacked, and, for each drive that the
   load uses, how much space it needs and how much is free. The tags are written the way WSLc
   lists them: ``docker.io/library/nginx:latest`` in a file is ``nginx:latest``. If a tag in
   the file is on an image in your list, under any of its spellings, the dialog says that the
   tag will point to the loaded image. If the image is for another type of PC, such as arm64
   on an x64 PC, it says that PodWin can store the image but that it cannot run on this PC.
   Select **Load** to agree, or **Cancel**. If a drive does not have the space, or Windows
   cannot say how much is free, **Load** stays off and the line above the buttons says why.
   PodWin never guesses.

If PodWin does not load the file, the dialog says why, in words of its own, and **Choose
another file** asks for another one. The one text that comes from the file is the list of
platforms in an archive for several platforms when none of them is for this PC: each is a
short name such as ``linux/arm64`` that PodWin has checked. Canceling
the picker, or **Cancel** or **Stop** in the dialog, loads nothing and leaves no result.

After **Load**, PodWin does not read your file name again. It writes its own copy of the
image from the file that it checked and showed you to a private cache, compares that copy
with what it checked, and asks WSLc to load that copy. WSLc never receives the path of your
file. A status line names the step: the copy, the check of the copy, and the load. A load can
add images and replace tags. PodWin deletes the copy after the operation finishes and warns
you if cleanup fails.

Before it copies anything, PodWin counts the disk space. The copy needs the unpacked size on
the drive of PodWin's cache. PodWin assumes that the engine of your session unpacks the
archive into a temporary folder before it applies the layers, so it counts about twice the
unpacked size on the drive of the session's data. When both are on one drive, that drive
needs all three. Each drive also has to keep 2 GiB free besides. If a drive does not have
the space, PodWin names the drive and what it needs, and loads nothing.

PodWin accepts the archive layouts that ``docker save`` (before and since Docker 25),
``docker buildx build --output type=docker`` or ``type=oci``, ``podman save``,
``skopeo copy``, go-containerregistry (``crane``) and Jib write. An archive holds one Linux
image with at least one tag. If it is an OCI archive with images for several platforms,
PodWin takes the one for this PC. Its layers can be plain tar or gzip files, and there can
be several. The whole file can be gzip too: that is what ``.tar.gz`` and ``.tgz`` are. A
layer can hold links, long names and device entries, as real images do.
PodWin checks the format, the sizes and the hashes of the layers and leaves the
extraction of their files to WSLc inside the session. This is a format check, not a
trust check, so load only archives you trust. PodWin does not refuse an image built for
another type of PC, such as arm64 on an x64 PC, but that image cannot run on this PC.

To save an image in a layout that PodWin reads, use one of these:

* ``docker save -o image.tar IMAGE`` writes the layout of Docker before 25, with a file for
  the configuration, or since 25, with a ``blobs`` folder. PodWin reads both.
* ``docker buildx build --output type=docker,dest=image.tar .`` writes the same layout, and
  ``type=oci,dest=image.tar`` writes an OCI layout.
* ``podman save -o image.tar IMAGE`` writes the Docker layout, and
  ``podman save --format oci-archive -o image.tar IMAGE`` writes an OCI layout.
* ``skopeo copy docker://IMAGE docker-archive:image.tar`` and
  ``skopeo copy docker://IMAGE oci-archive:image.tar`` write the same two layouts.
* ``crane pull IMAGE image.tar`` writes the flat layout of go-containerregistry.
* ``mvn jib:buildTar`` writes the archive of Jib, with gzip layers.

Replace ``IMAGE`` with the name of the image, and use a ``.tar`` file. A ``.tar`` file that
you pack with gzip afterwards works too.

If an archive is refused, ask the sender for the simplest layout: the flat,
uncompressed USTAR format written by go-containerregistry v0.22.1, with one Linux image for
your type of PC (amd64 for x64, arm64 for Arm64), one explicit repository tag and one
uncompressed layer. Its files are
``manifest.json`` (up to 1 MiB), ``sha256:<config hash>`` (up to 1 MiB)
and ``<layer hash>.tar``. Both hashes are SHA-256. The names of the three files
are relative, with no ``..`` component. A leading ``./``, as ``tar -C dir .`` writes it, is
accepted when the rest of the name is safe.

PodWin refuses, among other cases, an archive with several images or an image without a
tag, a Windows image, a layer that is not in the archive or is packed with zstd, bzip2
or xz, a tar of a whole root file system, and a file that is damaged, cut or over a
limit: 16 GiB for the file, 32 GiB for all layers unpacked, less than 8 GiB for one
layer, 128 layers, 8 tags, 4,096 files in the archive itself and 1,000,000 entries in the
layers. An archive that holds images for several platforms is read in full, so the limits
count all of them together, although PodWin loads only the one for this PC. If together
they are too large, the dialog says so, and you save only the image for this PC's
platform. A gzip stream that gives out more than 200 times its size is refused, but only
once its output passes 1 GiB. Network paths are not
supported. Each reason that PodWin names has its own sentence in the dialog, so you can tell a
damaged file from one that is over a limit. Load does not contact a registry, pull or run an
image, or guarantee offline access to that image in a separate sandbox.

**Cancel load** requests a stop, not a rollback. Once WSLc starts the load,
even a failed or canceled load can leave changes. PodWin waits for WSLc and
refreshes the inventory if the same session is still connected and running.
It reports new or changed tags when it can compare the two inventories. If
the refresh fails, select **Refresh inventory** in the result and check the tags before
you load anything again.

Try an image in a sandbox
~~~~~~~~~~~~~~~~~~~~~~~~~

**Try in sandbox…** is an action in an image row's menu. It needs a pullable repository tag
or repository digest; a row without one is refused when you choose it. A local image ID is
not a pull reference. A starter in the Pull image dialog that is good for a trial has it too,
once its image is already on this PC. It is separate from MCP: it
works with the MCP listener off and needs no MCP setup. For agent-driven sandboxes, see
Agent Sandboxes and opt-in MCP in this guide.

**The action stays unavailable, with its reason shown, until PodWin observes a qualified
native runtime on this PC. On other PCs it stays disabled.** This section describes what
the flow shows when the action is available. It is available on x64 and Arm64 PCs, from
Windows 11 build 26100 on. `Compatibility`_ says on which PCs it was tested.

Before anything is created, a consent dialog names:

* the network pull of the exact image reference into a separate sandbox session. The
  Images cache is not reused;
* the exact command, with output kept in memory only. It is one of five fixed, read-only
  commands, and the default is ``cat /etc/os-release``;
* workload networking set to deny all;
* the Linux privileges (capabilities) of the sandbox: all removed with WSLc 3.1.0 or later, and
  not removed with an older version;
* a sandbox lifetime of 600 seconds and a command timeout of 60 seconds;
* a command output limit and a cumulative output limit of 16,384 UTF-8 bytes each.

The first control in the dialog is **What to run**. The command in the review changes with
your choice:

* **Linux release** (the default): ``cat /etc/os-release``
* **Kernel and architecture**: ``uname -a``
* **Current user**: ``id``
* **Disk space**: ``df -h``
* **Top-level folders**: ``ls -la /``

PodWin keeps your last choice only while it runs. Each command is a fixed list of arguments
in PodWin. It is never built from text, and nothing that you or the image provides can
change it. The five commands only read, and the sandbox has no network. PodWin also runs a
small helper with the image's shell to track the command. The helper uses ``sh``, ``mkdir``,
``chmod``, ``mv`` and ``rm`` from the image, keeps a file with the command's process number
under ``/tmp/.podwin-command-pids`` in the sandbox, and removes the file when the command
ends. The limits are the same for every choice.

Choose **Run trial** to confirm. **Cancel** creates nothing and runs nothing.

The result dialog shows the observed exit code and the bounded standard output and
standard error. Output that reaches a limit is marked truncated. A command that runs past
its timeout is reported as timed out. **Stop sandbox** ends the container. When WSLc reports
that it ended, the result says that the stop was confirmed. If a stop was requested and WSLc
doesn't confirm it, the result shows an error, and you can choose **Stop sandbox** again.

Stopping the sandbox, or reaching its lifetime, does not delete retained sandbox storage.
Cleaning it up needs its own separate consent. Every trial pulls the image again into a new
sandbox disk, so the storage of each trial stays on this PC and adds up. After you close and
reopen PodWin, or after the next trial closed the sandbox first, you can remove that storage
under **Agent Sandboxes** > **Retained sandbox data**. See `Retained sandbox data`_.

An image that does not have the program, or whose engine can't start it, gives a plain
result, for example "This image doesn't have df." or "This image couldn't start df. It may
not have it." The exit code (127 or 126) and the engine's own message stay in the result.
That is not an error in PodWin. Small images leave out programs that larger ones include.
An image without a shell runs the command directly, and the engine then reports a program
that is missing as one that couldn't start.

PodWin runs one trial sandbox at a time. The sandbox of a trial that you stopped, or that
reached its lifetime, still holds the single sandbox slot, because WSLc 3.1.0 doesn't tell
PodWin that it has ended. The review of the next trial names that sandbox in its last field,
**Closes first**, with the first eight characters of its ID, as **Retained sandbox data**
shows them. When you choose **Run trial**, PodWin closes that sandbox first, as closing PodWin
does, and then starts the new trial. Closing deletes nothing: the storage of that sandbox
stays on this PC, and you can remove it under **Agent Sandboxes** > **Retained sandbox data**.
**Cancel** closes nothing, and the next review names the same sandbox. While that sandbox
still runs, the new trial tells you to stop it first. If PodWin can't tell that the sandbox
stopped, it does not close it, and the new trial tells you to close PodWin. If PodWin can't
close the sandbox, the new trial does not start, and the result says so.

If PodWin can read that an image is built for a different processor than this PC, for
example an Arm64-only image on an x64 PC, it shows a notice before the review and offers no
trial for that image.

Run an image as a container
---------------------------

**Run…** is in an image's menu while your PodWin session is connected. If PodWin can't run the
image, it hides the action or says why.

Run creates and starts one container from an image that is already in the connected
session, after an exact-target review. The review names the image and its ID, the session,
the container name, the arguments, the network, the published ports, and every other setting
you chose. PodWin never downloads images for Run, and never deletes or retries when
something fails.

The form starts with the container name, the arguments and one published port. Arguments are
one per line, with no shell. For an image that PodWin knows to start a shell, such as
Alpine, a note says that the container stops at once without arguments and gives ``sleep``
and ``300``, on separate lines, as an example. PodWin never fills in the arguments itself. A
published port is TCP and bound to ``127.0.0.1``, so only this PC can reach it. Everything
else is in groups that stay closed until you open them. A group that has a problem opens by
itself. Each problem is written beside its field, and the first one is also written next to
**Review**, which stays off until the form is valid.

* **Fill in from a docker run command:** This group is at the top of the form. Paste a command
  from the page of an image and choose **Fill in the form**. PodWin reads the command as text,
  with the line breaks of Bash, PowerShell or the Windows command prompt. It replaces what is
  in the form and runs nothing: you still review and confirm. PodWin isn't Docker, so it names
  every option that it leaves out, first the ones that change what the container can access,
  such as ``--privileged`` or ``--read-only``. It never replaces a variable such as ``$PWD`` and
  never reads a value from this PC, so you enter those values yourself. If the command names
  another image than the form, PodWin says so and keeps the image of the form. The command is
  not saved or logged, and the box is emptied when the form has its values. A text that isn't
  one complete command changes nothing.
* **More ports:** Publish up to ten ports in all. PodWin reads the ports that other programs
  use from Windows and refuses one that is taken. For a port that Windows doesn't list, it
  tries the port on ``127.0.0.1`` for a moment without listening. If Windows doesn't let
  PodWin use the port, because Windows reserves it (as Hyper-V and WSL do for whole ranges)
  or another program holds it, PodWin refuses it and names that port. It checks the ports
  again right before the run.
* **Environment values:** Set up to 50 names and values. A value is masked when you turn on
  **Keep this value hidden**, and PodWin turns it on by itself for a name that contains
  password, secret, token, key or credential. The review shows only the name of a hidden
  value. PodWin does not put a hidden value in a message, a log or a preset unless you ask.
  A value can't contain the Ctrl+Z character (U+001A), because WSLc can read it as the end
  of the values and drop the rest.
* **Folders and volumes:** Share up to ten Windows folders and named volumes with the
  container. A folder that you add starts read-only. If you let the container change a folder,
  the review warns that it can change and delete files there. PodWin asks Windows where each folder
  really is, so a short name such as ``PODWIN~2`` or a drive made with ``subst`` leads to the
  same answer as the long name. The review shows that real path, and the container gets it.
  PodWin refuses a folder on a network or device path, a whole drive, a link (a symbolic
  link or a junction), a folder that belongs to Windows, PodWin's own data under any of its
  names, and a folder that Windows can't place. It checks each folder again right before the
  run, and refuses the run if one changed. To choose a volume, open **Volumes** and refresh
  the list first.
* **Advanced:** Set the working directory, an absolute Linux path such as ``/app``, and the
  restart policy: no restart, on failure, always or unless stopped. A restart policy needs
  WSLc 3.1.0 or later in PodWin and in the installed runtime, and it can't be changed after
  the container is created. PodWin then creates the container through the WSLc command line.
  While that command runs, other programs on this PC can see its arguments and folder paths.
  Environment values go in a private file that PodWin deletes afterwards, so a value can't
  have a line break.
* **Presets:** Save what is in the form under a name, and apply it later. You can keep up to
  50. Applying a preset fills in the form and runs nothing. A preset leaves out hidden values,
  so you enter them again, unless you choose **Also save hidden values**. Then
  Windows encrypts them for your account on this PC. This protects them from other accounts
  and in a copy of the file on another PC, but not from programs that run under your account.
  If Windows can't decrypt a saved value, PodWin fills in the rest, names that value and asks
  you to enter it again. Versions before PodWin 2.1.0 wrote these values as plain text. PodWin
  still reads such a file and encrypts the values the next time you change any preset.
  Those older versions can't use the new file and leave it alone. If PodWin can't use the
  presets file, it keeps the file as it is and says so. **Start a new list** moves it aside.

Run has no TTY, standard input, entry point, user, label, CPU or memory limit, health check,
environment file, UDP port, port range, or network choice, and it does not run Compose files.
Every result is reported honestly: running, exited quickly (with its exit code when PodWin
can read it), not created, possibly created, refused because a shared folder changed or a published port is no
longer free, created but not started (the container ID is shown and the container is left in
place), or outcome unknown when PodWin lost contact with the operation. If the Containers
list could not be read after the run, the result says so and offers **Refresh inventory**.
Check **Containers** before you try again.

A failed Run also says what is known about a container:

* **The name is taken:** A stopped container keeps its name, so the form refuses a name that a
  container in the current list already has. If the list was out of date, the result says that
  the name is in use and that nothing was created.
* **No container with this name:** Nothing was found after the run. Images can still show the
  image as in use, because other containers use it.
* **Container may have been created:** WSLc reported an error, but a new container with the
  name appeared. PodWin can't prove that it came from this run.
* **Exit code 0:** The command finished without an error. An image that starts a shell, such
  as Alpine, stops at once, because Run gives it no terminal. To keep it running, enter a
  command in **Arguments**, for example ``sleep`` and ``300`` on separate lines.

When PodWin knows the container, **View in Containers** opens it in the list. When WSLc says why
a Run failed, the result shows its own words after **WSLc said**, with the real folder paths and
IDs. PodWin takes out environment values, arguments, credentials, your Windows user name and email
addresses first. The result also names the step that failed, such as **Create the container**, and
shows WSLc's error code, if there is one. A Run that a policy of your organization blocks, or that
needs an update of WSL or PodWin, says so without a code. **View logs** closes the result and opens
the log at the entry of this failure. A Run that PodWin stopped before it reached WSLc has no such
entry, so the log then opens at its list.

Container logs
--------------

Select one container and choose **Logs** in the selection inspector, or use
**More > View container logs** on a row. Both open **Container details** on the **Logs** tab.
They need exactly one selected
container from a current successful snapshot, with a valid ID, and the exact connected
session.

.. figure:: images/synthetic/container-logs-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Container details dialog for nginx-web in light theme with the Logs tab selected, an Idle status, a Search logs field, stdout and stderr filters, collapsed Options, a Start following logs button, and an Export section that warns that logs may contain secrets.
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
and moves focus to that field. The dialog scrolls to show the field, and the note with it
when both fit. **Search logs** shows case-insensitive matches in bold
accent text and shows a singular or plural count; the count is hidden while the
search is empty.

Each line is shown in a monospace font and labeled ``[stdout]`` or ``[stderr]``.
The stderr prefix uses a critical color and stdout uses secondary text color, while
the label text still distinguishes the streams without color. Stderr alone does not
mean failure. PodWin strips ANSI and other terminal control sequences. **Follow** uses
``--tail N --follow`` and the selected **Since (UTC)** and timestamp settings. PodWin
keeps at most 2,000 lines of 4,096 characters each and reports how many were
dropped or truncated. There is no separate non-follow log snapshot read.

The **stdout** and **stderr** buttons next to **Search logs** choose which lines the
viewer shows. Both start on, and one always stays on. They filter only the lines the
viewer already holds, so they read nothing from the container and never change what
PodWin keeps or the dropped and truncated counts. Search counts and marks only the lines
that are shown. If a stream alone shows nothing while other lines exist, the viewer says so
and names the stream to show. A container that runs with a terminal (TTY) sends
everything to stdout, so stderr alone shows nothing for it.

PodWin never reconnects automatically. If the log process exits with a nonzero
code or the stream fails, the status reads **Log following failed. No automatic
reconnect was attempted.** and the lines already received stay on screen. A
normal end reads **Log stream ended**. **Stop** is off after either, so choose
**Follow** to start a new stream. That is your own request and not a reconnect:
PodWin checks the prerequisites and the exact session again before it reads. The lines
of the old stream stay on screen while it checks, and the new stream clears them when it
starts. If the check fails again, the status reads **Log following failed. No automatic
reconnect was attempted.** again, and the lines of the old stream are still there to read
and copy. After **Stopping logs timed out**, **Follow** does nothing, because the old
process may still run: close the dialog and check the runtime status. When a stream
stops, ends or fails while **Stop** has the focus, the focus moves to **Follow**, and
the dialog scrolls so that **Follow** and the status are in view, also at large text
sizes. Switching tabs, closing the dialog, or exiting PodWin cancels a running stream
and ends the log process PodWin started.

PodWin does not save container logs automatically. The text stays in memory
while the dialog is open. The **Export** group puts its warning and acknowledgment
in a caution strip. Select **I understand logs may contain secrets and want to
export them.** before using **Copy** or **Save**; unchecked export buttons explain
that the acknowledgment is required and selecting either action moves focus to it.
This acknowledgment is required for export, not for starting **Follow**. Each
action exports only the lines currently displayed. **Copy** places that text on
the Windows clipboard. **Save** opens a file picker and writes a text file only
to the location you choose. Canceling the picker writes nothing. While you hide a
stream, the buttons read **Copy filtered** and **Save filtered**, because they use
only the lines that are shown.

Open a shell
------------

**Open shell…** is turned off in this version of PodWin. PodWin shows it only on a kind of PC
(x64 or Arm64) where it has been checked with real WSLc and Windows Terminal. The rest of this
section says what it does when it is on.

**Open shell…** starts a shell in Windows Terminal for one running container. It is in the
container's **More** menu and in the **Actions** menu of **Container details**; its access key
is **H**. PodWin offers it only for a running container in your PodWin session, with the WSLc
client and runtime at 3.1.0 or later and Windows Terminal installed. A newer WSLc never turns
it off. When PodWin can't open a shell, the item is off and the line under it says why.

The review names the session, the container, its full ID and the user that the shell runs as.
Choose **/bin/sh** (the default), **/bin/bash**, or a path of your own that starts with ``/``.
PodWin runs exactly the path that the review shows. A path can't start or end with a space or
contain a control character, such as a tab or a character that changes the direction of the text,
and the review says which of the two it is and keeps
**Open shell** off until the path is valid. A space that came with a paste is taken off when
you leave the field. **Cancel** is the default button, and each shell needs its own
confirmation. Nothing starts until you choose **Open shell**. Just before PodWin sends the
request, it reads the container again. If the container or the connection changed since the
review, PodWin opens nothing and says so.

A shell can read and change data in the container, including secrets that the container holds,
and data in Windows folders that are mounted in it. Windows Terminal may keep its own history.
PodWin doesn't record what you type or see, and writes no command, input or output to its logs.

What happens when the shell ends, or when you close its window:

* The container keeps running. Programs that you started in the shell may keep running too, and
  PodWin can't end them. Stop the container if you want them to end.
* PodWin can see that the shell runs, but not that Windows Terminal shows it. A shell that
  opened is reported as **Shell opened for** the container's name. When it ends, PodWin says
  that it **ended or was detached**. Neither report replaces an error, a warning or an offer
  to refresh that is still open on the page: that result stays, and the terminal window just
  opens or closes.
* If you close PodWin while a shell is open or opening, PodWin asks first. **Keep PodWin open**
  is the default. If you close anyway, the session keeps running until the shell ends. Then
  the session and all its containers stop. If you open PodWin again before then, WSLc refuses
  a second session with the same name, and the card says that the session is still running
  because another program has it open. A shell window that you opened with **Open shell…** is
  such a program. End the shell or close its window.
* Ending your PodWin session, switching to another session, and stopping, restarting or
  deleting the container already ask first. With a shell open, each question also says what
  happens to the shell. Disconnecting from the session asks only while a shell is open or
  still opening. The question says that an open shell stays open and keeps the session
  running, and that a shell that is still opening may not open.

If a shell doesn't start, the terminal window and PodWin both say so. An image may not have
the shell that you chose, and the message names it. When Windows Terminal is missing or its
alias is turned off, the menu says that before you try. When Windows Terminal can't be started,
for example because it is blocked, PodWin says so after the attempt, and nothing was started in
the container. Nothing that PodWin didn't verify is claimed: for example, **The container isn't
running.** appears only after PodWin read that it is so.

Windows Terminal lets programs in the shell write to the Windows clipboard with a terminal
escape sequence (OSC 52). PodWin can't filter that, and it doesn't change Windows Terminal's
settings. The profile setting ``compatibility.allowOSC52`` decides whether programs may do
this. It is on by default. To stop it, set ``"compatibility.allowOSC52": false`` for the
default profile in Windows Terminal's settings file. PodWin's own copy and export actions need
an explicit choice from you; a shell in Windows Terminal is outside PodWin's control.

Copy files to and from a container
----------------------------------

Use the **More** menu of a container row to copy one file or one folder. **Copy from container…**
saves a file or folder of the container on this PC. **Copy to container…** sends a file or folder
of this PC into a folder of the container.

Both items work only in the session that PodWin created, while it is running. They are off for a
container that **Agent Sandboxes** manages and for a row without a unique full ID, and a tooltip
says why an item is off. The container can be running or stopped. WSLc 3.0.3 can't reach the
volumes of a container that isn't running, so with that version PodWin turns the items off for a
stopped container and asks you to start it first.

**Copy from a container**

1. Enter the path of the file or folder in **Path in the container**, for example
   ``/home/user/report.txt``. It starts with a slash and can't be the root folder.
2. Select **Choose folder…** to pick the folder on this PC, and choose a **Size limit**: 100 MB,
   1 GB, 10 GB or 100 GB. The default is 1 GB.
3. Select **Review copy…**. The review shows the container and its full ID, the session, both
   paths and the limit. Nothing is copied until you select **Copy**. **Cancel** changes nothing.

PodWin asks WSLc for the path as one stream of files (a TAR archive) and reads it itself. WSLc
doesn't write to your folders, and PodWin doesn't run anything from the container. A container
isn't trusted, so PodWin checks every name, size and file type that comes out of it.

PodWin writes first into a temporary folder inside the folder that you chose. Its name starts with
``.podwin-copy-``, and only you and Windows can open it. When PodWin has read and checked the whole
archive and WSLc has finished successfully, PodWin moves the result into place with one rename. A
copy that is refused, that fails or that you cancel saves nothing, and PodWin removes the temporary
folder in every outcome. If it can't, the result says where the folder is, and you can delete it.
If PodWin or Windows stops in the middle of a copy, for example in a power failure, a
``.podwin-copy-`` folder with part of the copy can stay behind. You can delete it too.

If the folder already has an item with the same name, PodWin asks first. **Keep both**, the
default, saves the copy as ``name (2)`` or ``name (2).ext`` and leaves the item that was there
alone. **Replace** is offered only when both are single files and the one that is there isn't a
link. **Cancel copy** saves nothing. PodWin never merges folders.

Saved files carry the mark of the web, so Windows treats them like downloads and can warn before
you open them. PodWin writes the mark before the data of a file. If it can't write the mark, it
tries again and then refuses the copy, so a file is never saved without it on a drive that keeps
it. A drive that can't hold the mark, such as a FAT or exFAT drive, gets none. The review says
that before you confirm, and the result says how many files lack it. Files keep the modification
time that the container gave them.
PodWin doesn't copy owners or permissions: a saved item has the permissions of the folder that you
chose. If PodWin can't give it those permissions, for example on a network share that doesn't
allow it, the result says so, and only you and Windows can open the item. After a copy, **Open
folder** in the result shows the folder in File Explorer.

PodWin refuses the whole copy, says why and saves nothing when the container sends:

* a symbolic link, a hard link, a device or another special file;
* a name outside the path that you asked for, or a name that Windows can't store: a reserved name
  such as ``CON``, a name that ends in a dot or a space, a name with one of the characters
  ``< > : " | ? * \`` or a control character, or text that isn't valid UTF-8;
* two names that differ only in letter case, or a name that is used twice;
* more than 100,000 files and folders, more bytes than your limit, or a path of more than about 229
  characters on this PC (PodWin counts the temporary folder inside the folder that you chose too,
  which adds 30 characters to every path while it copies, so the limit of Windows is 259);
* something that isn't a whole archive.

It also refuses when the drive would keep less than 1 GB free, when the folder that you chose is
gone, when that folder is inside PodWin's own storage, and when the drive can't mark files as
downloaded although the review didn't say so. In that last case, start the copy again to see a
new review.

**Copy to a container**

1. Select **Choose file…** or **Choose folder…** to pick one item on this PC. PodWin reads what is
   in it and shows the number of files and folders and their total size.
2. Enter the **Folder in the container**: the path of a folder that already exists, for example
   ``/home/user``.
3. Select **Review copy…**. The review shows the source, its contents, the container and its full
   ID, the session and the folder. Nothing is sent until you select **Copy**.

A copy into a container changes it, so the review is a caution. It opens with one line, **Can
replace or delete items in the container.**, and **Copy** carries the same words for a screen
reader. **Files with the same names in the
container are replaced.** If a folder there has the name of a file that you send, the folder is
deleted with everything in it. A folder with the same name as yours keeps its other files, and its
owner becomes root. WSLc can't ask first, and PodWin can't undo it. The copied items belong to
root. Files get the mode 0644 and folders 0755, so a script needs ``chmod +x`` in the container,
and a program that runs as another user may need ``chown``. Files keep their modification times.

PodWin reads the contents of the source only after you confirm. First it packs the source into a private temporary file on this
PC, because WSLc needs a file to read. Only you can open that file. PodWin deletes it when the copy ends, whichever way it ends:
if PodWin stops in the middle, Windows deletes the file with the last handle to it, and PodWin deletes what a power failure or a
crash of Windows left at its next start. The drive needs room for twice the size of the source, because the temporary file is as
large as the source and the container stores the files once more, and PodWin keeps at least 1 GB free after that. Without that
room PodWin refuses and says so, before it writes anything. While it packs, PodWin opens each
file again, checks that it is still the same file with the same size, and stops when something changed since the review. Only
then does it start WSLc and send the temporary file.

PodWin refuses a source that contains a link, a junction or another kind of
reparse point (a file or folder that OneDrive keeps is not one of them), a device or another
special file, a source on a network location, a whole drive, a source inside PodWin's own storage,
more than 100,000 files and folders, a file of 8 GB or more, a name that can't be sent, or names
of files and folders that add up to more than 64 MB.
**Cancel copy** stops the copy. Files that were already sent stay in the container, and the result
says so. The file that was being sent can stay cut off, and it can have replaced a complete file
with the same name: the container replaces a file as soon as its first bytes arrive. The result
names that file with "may be incomplete", so check it or send it again. A copy that stops while
PodWin packs the files, for example because a file changed after the review, because the drive has
no room for the temporary file or because you canceled, says that nothing was sent instead. The
title of such a result is "PodWin didn't copy this", except for a cancel.

Files and folders that OneDrive or another Windows cloud service keeps are copied like any other.
A file that is only online isn't on this PC yet. The review says how many files are only online, for
example "3 files are only online. Windows downloads them while PodWin copies.", and the copy takes
as long as those downloads, which need a connection. **Cancel copy** can take a moment to stop
while a file downloads. If Windows can't download a file, PodWin can't read it, and the copy stops
before anything is sent to the container.

While a copy runs, the page shows its progress and **Cancel copy**, and **Refresh** and the row
actions stay off until it ends. A copy into a container shows **Getting the files ready** while PodWin packs the
temporary file, and then how much of it WSLc has taken. The result appears in the same place as the result of any other
action. A copy doesn't change a list, so its result has no **Refresh inventory**. PodWin's
diagnostic log records a copy only as a fixed event name for its direction and how it ended, like
every other event. It never records a name, a path, a size, a count or any content.

Volumes and networks
--------------------

**Volumes** is an inventory for the connected WSLc session. In your PodWin session it is also the place to create a
volume. Visiting the page does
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
   :alt: PodWin title bar reading "WSLc container manager"; Volumes page in light theme with the Filter volumes field, Sort: Name (A-Z), Refresh, Create volume…, Snapshot · 4 of 4 volumes, and four rows (backups, pgdata, redis-data, and web-content) with their driver, scope, mountpoint, size, Details, and More actions.
   :width: 100%

Refresh and inspect errors are shown as failures, never as successful empty inventories.
If a refresh fails after a successful read, PodWin keeps the last snapshot visibly marked as
stale and disables details until another successful refresh.

**Create a volume**

Choose **Create volume…** next to **Refresh**. PodWin creates a volume only in your PodWin session, the session that it
created, and only while that session runs and is connected. In any other session the button is off, and the page says
why: **Creating a volume needs a running session that PodWin created. Create or connect it in session controls.**
Reading the list doesn't change that. In your PodWin session the button is on while the volume list is
current and PodWin isn't busy, because PodWin checks the name against that list. It needs
WSLc 3.1.0 or later. With an older version the button is off, and the page says why.

The form asks for:

* **Volume name**: 1 to 255 letters (a to z and A to Z), digits, underscores, periods and hyphens,
  starting with a letter or digit. PodWin checks the name as you type. It refuses a name that the list
  already holds, including one that differs only by capital letters.
* **Type**: **Guest (recommended)** keeps the data inside the session's disk. **VHD** makes a separate
  virtual disk on this PC.
* **Maximum size (GB)**, for a VHD volume only: a whole number from 1 to 1,024. The disk can grow
  up to this size.

When **Review** is off, the reason is shown once, beside the field, in place of the field's help. The line next to the
buttons names the field, and **Go to field** takes you there. Choose **Review**
to see **Create volume {name}?** with the session, the exact name, the type and, for a VHD volume, the maximum
size in GB and in bytes. It also shows the free space on the session's drive, and it says so when the size is
larger. When PodWin can't read the free space it shows **Not known**. **Cancel**
is the default button.

After you confirm, PodWin reads the volume list again and checks the name once more. If the name is still free,
it runs one command, ``wslc --session <exact session> volume create --driver guest <name>``, or for a VHD volume
``wslc --session <exact session> volume create --driver vhd --opt SizeBytes=<bytes> <name>``. PodWin never
repeats it by itself. Then it reads the list once and shows one result:

* **Volume {name} created**, with the new row selected and in view.
* **Volume not created**, because a program was faster and the name exists now. Nothing changed.
* When PodWin ran no command because a check just before it stopped it, the result is also **Volume not created**: the
  connection or the session changed, this PC or WSLc no longer meets a requirement, or PodWin couldn't check the
  session. The text says which, and that nothing was changed. PodWin doesn't read the list again, because nothing ran.
* When WSLc didn't answer or the answer wasn't clear, the result is **Result unknown**, and it says whether the
  refreshed list shows the volume.
* **Volume {name} created. The list doesn't show it yet.** Choose **Refresh inventory** to read the list again.
* **Volume {name} created. Inventory refresh failed.** Choose **Refresh inventory** to read the list again.

When that read shows the volume, the result changes to **Volume {name} created**, and the new row is selected and in
view, as when the list was read at once. If you filtered or sorted the list, or chose another volume, after the result
appeared, the list stays as you left it.

**Delete an unused volume**

Each volume row has an actions menu with **Delete**, and the volume details dialog
has a **Delete volume** button. Delete is offered only for an unused volume. PodWin
disables it with a reason when containers use the volume (``Delete is unavailable
because N container(s) use this volume.``), when usage cannot be verified, or when
the device or WSLc capability does not allow it.

Before anything runs, PodWin shows **Delete volume {name}?** with the volume,
driver, session, and **Containers using it** (0). The dialog states that the data
will be permanently deleted and cannot be undone. **Cancel** is the default
button. Right before removal, PodWin re-reads a fresh volume inventory and refuses
to remove the volume if it is now in use or usage cannot be verified. It then runs
``wslc --session <exact session> volume remove <name>`` without force removal. After
removal, PodWin refreshes the inventory. The result is deleted, not deleted, unknown,
or deleted with a failed refresh. When a check just before the command stops it (the connection or the session
changed, this PC or WSLc no longer meets a requirement, or PodWin couldn't check the session), the result is
**Volume not deleted**. Its text says which, and that PodWin ran no command and nothing was changed, and PodWin
doesn't read the list again, because nothing ran. PodWin never removes in-use volumes. Force removal and
pruning are unavailable.
Stopping a sandbox does not delete its disk or prove that a volume is unused or safe
to remove.

**Networks** reads only your PodWin session, only while it is confirmed running, and asks before
each read. If another session is connected, **Networks** says that it needs the PodWin session
and offers **Switch to PodWin session**. If PodWin can't offer the switch, it offers **Open
session controls** instead. After a read, **Delete** is available
for an unused, non-reserved network. A container uses a network when the network lists its endpoint or the
container lists the network, whether the container runs or not. A container that was disconnected from the
network no longer uses it, although WSLc keeps the network mode that the container was made with. PodWin shows
**Delete network {name}?** with the exact network name, short ID, driver, and session, and
makes **Cancel** the default. PodWin must re-read the network inventory and confirm the exact
name immediately before removal; no force option is used. **Refresh inventory** in a network
result asks for the same read confirmation first. When a check just before the command stops the removal, the result is
**Network not deleted**: its text says that PodWin ran no command, why (the reasons that **Delete an unused volume**
lists), and that nothing was changed, and PodWin doesn't read the list again, because nothing ran. The actions menu of a
network also has **Connect container…** and
**Disconnect container…**; see **Connect or disconnect a container** below. Network prune is not available. Host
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
   :alt: PodWin title bar reading "WSLc container manager"; Networks page in light theme with the Filter networks field, Sort: Name (A-Z), Refresh, Create network…, Snapshot · 3 of 3 networks, and three rows (app-net, backend, and bridge) with their driver and scope, short ID, endpoint count, Copy ID, and More actions.
   :width: 100%

**Create a network**

Choose **Create network…** next to **Refresh**. PodWin creates networks only in the session that it created.
The button is on while PodWin has a current list of that session's networks and isn't busy, because PodWin
checks the name against that list. It needs WSLc 3.1.0 or later. With an older version the button is off, and
the page says why. While another session is connected, or none is, the button is off and the page tells you to connect your
PodWin session instead.

The form asks for:

* **Network name**: 1 to 255 letters (a to z and A to Z), digits, underscores, periods and hyphens,
  starting with a letter or digit. PodWin checks the name as you type. It refuses ``bridge``, ``host``, ``none`` and
  ``default``, which WSLc and Docker keep for their own use, and a name that the list already holds. Capital letters
  count, so ``Web`` and ``web`` are two names, and ``Default`` is not ``default``.
* **Driver**: always ``bridge``. WSLc accepts no other driver for a new network, so there is nothing to choose.
* **Advanced settings**, closed until you open them or until a message needs them:
  **Internal only** (containers on the network can't reach other networks), **Subnet (optional)**, **Gateway
  (optional)**, **Enable IPv6** and **Driver options (optional)**.

The subnet is an IPv4 or IPv6 address with a prefix length, such as ``10.20.0.0/24`` or ``fd00:1::/64``,
and must name the network itself, with no host bits set. The gateway is an address inside that subnet,
so it needs a subnet. A subnet that is IPv6 needs **Enable IPv6**. Driver options are one ``key=value`` per
line, at most 10. PodWin removes the white space at the start and end of each line, skips empty lines and passes the rest
to WSLc unchanged. It trims the subnet and the gateway the same way, and never the name. When you leave the subnet
empty, WSLc chooses
one. Each message appears right beside the field it describes, in place of the field's help, and names the line of a
driver option. When **Review** is off, the line next to the buttons names the field that needs attention, and
**Go to field** takes you there. It opens **Advanced settings** when the field is in that group.

PodWin checks only what the form shows: the name, the shape of the subnet and of the gateway, that the gateway lies
inside the subnet, and the shape of each option. PodWin refuses ``bridge``, ``host``, ``none`` and ``default`` itself:
WSLc reserves the first three, and Docker under it predefines all four, so that the form can say so before the review.
WSLc, and Docker under it, make the other checks,
and PodWin doesn't repeat them: a gateway that is the network address or the broadcast address, a subnet that is too
small for a gateway and a container, a subnet that another network already uses, and what an option means. If one of
them fails, WSLc refuses the command, and the result says **Network not created** and that WSLc reported a failure.

Choose **Review** to see **Create network {name}?** with the session, the exact name, the driver, the subnet and
gateway (or **Chosen by WSLc**), **Internal only**, **IPv6** and every driver option. It says what a network that
isn't internal can reach: your network and the internet. **Cancel** is the default button.

After you confirm, PodWin reads the network list again and checks the name once more. If the name is still free,
it runs one command, ``wslc --session <exact session> network create`` followed by only the settings that you
chose (``--subnet``, ``--gateway``, ``--internal``, ``--ipv6`` and one ``--opt key=value`` for each driver option)
and the name. PodWin never repeats it by itself. Then it reads the list once and shows one result:

* **Network {name} created**, with the new row in view.
* **Network not created**, because a program was faster and the name exists now. Nothing changed.
* When PodWin ran no command because a check just before it stopped it, the result is also **Network not created**, for
  the reasons that **Create a volume** lists. The text says which, and that nothing was changed.
* When WSLc didn't answer or the answer wasn't clear, the result is **Result unknown**, and it says whether the
  refreshed list shows the network.
* **Network {name} created. The list doesn't show it yet.** Choose **Refresh inventory** to read the list again.
* **Network {name} created. Inventory refresh failed.** Choose **Refresh inventory** to read the list again.

When that read shows the network, the result changes to **Network {name} created**, and the new row is in view, as when
the list was read at once. If you filtered or sorted the list after the result appeared, the list stays as you left it.

**Connect or disconnect a container**

Each network row has an actions menu with **Connect container…** and **Disconnect container…**. The list that
opens from the endpoint-count button of a network has a **Disconnect…** button for each container, with the
container already chosen. PodWin changes networks only in the session that it created, one container at a time.
A network read lists and inspects the containers of that session as well, so that PodWin knows which containers
are on which network. A container is on a network when the network lists its endpoint or the container lists the
network. The network mode that a container was made with doesn't count: WSLc keeps it when the container is
disconnected, so a container can leave the network that it was made on and join it again. These actions are on while
PodWin has a current list of the session's networks and containers
and isn't busy, and they need WSLc 3.1.0 or later. When one is off, the reason is shown beside it, in the menu or in
the endpoint list. They are off for the ``host`` and ``none`` networks, which WSLc keeps for its own use. While
another operation of the window runs, they are off without a reason of their own, because the whole window waits.

**Connect container…** opens a list of the containers of the session that aren't on the network yet, each with its
state. A container that can't join another network stays in the list with its reason, and **Review** stays off for
it: it uses the host network, no network, or the network of another container. The dialog asks for:

* **Container**: the one to connect. The list shows its name, the first 12 characters of its ID and its state.
* **Network alias (optional)**: 1 to 63 letters (a to z and A to Z), digits and hyphens, starting and ending with a
  letter or digit. Other containers on the network can use it as a name for this container. The default ``bridge``
  network takes no alias, so the dialog says so there instead of showing the field. When an alias can't be used, the
  reason is beside the field, and **Go to field** next to the buttons takes you there.

**Disconnect container…** in the menu opens a list of the containers that are on the network. In the endpoint list
the container is already chosen, and the list closes before the review opens.

Both dialogs have the same title for every network, **Connect container** or **Disconnect container**. Their first line
says which network they change (**Network: {name}**). A long name wraps there, so it never pushes **Review**, **Cancel**
or the reason that **Review** is off out of view.

Choose **Review** to see **Connect container {container} to network {network}?** or **Disconnect container
{container} from network {network}?** with the session, the network and its full ID, the container and its full ID,
its state, and the alias (connect) or the published ports (disconnect). It says what the change does: a connected
container can reach the other containers on the network, and they can reach it, and a disconnected container can't.
A connect also says what the network opens up: containers on a network that isn't internal can reach your network and
the internet, and containers on an internal network can't reach other networks. A container that is only on an
internal network can reach your network and the internet once it joins an open one.
When PodWin knows that the network is the only one of the container, the first line of the review, above the session and
the IDs, says that the container loses all network access. When the container publishes ports, the review names those
that may stop answering. **Cancel** is the default button, and it changes nothing and leaves no result.

After you confirm, PodWin reads the networks and the containers again and compares the session, both IDs, both names,
the state of the container and what the review said. If anything differs, nothing runs and the result says so.
Otherwise it runs one command, ``wslc --session <exact session> network connect`` followed by ``--network-alias
<alias>`` when you gave one, the full network ID and the full container ID, or ``wslc --session <exact session>
network disconnect <network ID> <container ID>``. PodWin never repeats it by itself, sets no IP address or link, and
never forces a disconnect. Then it reads the list once and shows one result:

* **Container {container} connected to {network}** or **Container {container} disconnected from {network}**, when
  the refreshed list shows the change.
* **Container not connected** or **Container not disconnected**, when WSLc reported a failure, or when PodWin ran no
  command because the network list wasn't current, a list had changed, or a check just before the command stopped it
  (the connection or the session changed, this PC or WSLc no longer meets a requirement, or PodWin couldn't check the
  session). Its text says which.
* **Container {container} connected to {network}. The list doesn't show it yet.** or **Container {container}
  disconnected from {network}. The list still shows it.** Choose **Refresh inventory** to read the list again.
* **Container {container} connected to {network}. Inventory refresh failed.** or the same for a disconnect. Choose
  **Refresh inventory** to read the list again.
* When WSLc didn't answer or the answer wasn't clear, the result is **Result unknown**. It says whether the refreshed
  list shows the container on the network. If the list could not be read, the next read of it says that.

Settings, navigation and keyboard
---------------------------------

**Settings** keeps **Appearance** visible and groups the other choices into collapsed,
keyboard-accessible sections:

* **Appearance**: **Use Windows setting**, **Light**, or **Dark**. The dialog shown when
  PodWin must close after an unexpected error is a standard Windows dialog and always
  uses the light style. See `Startup errors and recovery
  <troubleshooting.rst#startup-errors-and-recovery>`_.
* **Updates and startup**: the Microsoft Store updates PodWin, so there is nothing to do here.
  The section also has the `Start at sign-in`_ switch.
* **Agent sandbox defaults**: **Sandbox CPUs**, **Sandbox memory (MiB)**,
  and **Sandbox output budget (MiB)** for each new agent sandbox. The output budget is
  a cumulative output allowance in MiB. It accepts whole-number values from 1 through
  64 MiB. These defaults apply to new agent sandboxes only; changes do not resize or
  alter running sandboxes or the PodWin session. Saved preferences do not enable
  an MCP server, start a sandbox runtime, or authorize agent actions.
* **Privacy and diagnostics**: diagnostics logs and privacy. See `Settings and local
  diagnostics <troubleshooting.rst#settings-and-local-diagnostics>`_ for storage warnings
  and **Open logs folder**. PodWin sends no telemetry and uploads no diagnostic files. It
  looks up images at a registry only when you ask it to, after it names that registry,
  as `What PodWin sends`_ explains.
  The file ``diagnostics.log`` has fixed event names from a closed list and numeric HRESULTs
  only. Event names cover discovery, crashes, startup and shutdown, sandboxes,
  placement, settings migration, and retained-sandbox storage. They contain no
  IDs, paths, file sizes, or event content. Open shell adds one event name for each way
  that a shell launch can end, for example ``ShellOpened``; the number in those lines is a
  reason code, not a Windows result, and no container name, path or command is written.
  The files ``podwin-<date>.log`` are fuller, stay on this PC for up to 14 days, and say what WSLc
  answered when something failed. PodWin first takes out environment values, credentials, the
  arguments of a Run, email addresses and your Windows user name. Folder paths, IDs and the names of
  containers, images and registries stay, because they help to find the cause, so read a line before
  you share it. The **Logs and diagnostics** button at the lower right of the window shows this log
  with a search, a filter by level, **Copy details** and **Export**. See `Settings and local
  diagnostics <troubleshooting.rst#settings-and-local-diagnostics>`__.
  WSLc and workloads have their own storage, networking, and data handling. The in-app
  WSLc privacy note is under **Release notes** in **About PodWin**.
* **About PodWin**: the app version appears beside the **Copy version** button.
  **Help** contains **User guide**, **Release notes**, and **Microsoft WSLc setup**.
  **Resources** contains **podwin.app**, **Privacy and support**, **Report a problem**,
  and the **Microsoft Store** link. **Legal** contains **License**,
  **Attribution**, and **Third-party notices**, which open bundled legal texts through
  Windows. **Release notes** is a collapsed expander with runtime activation,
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

* Open **Agent Sandboxes** (Ctrl+6, access key A). Only sandboxes that PodWin created appear
  here. Opening the page doesn't turn on the MCP listener.
* **Refresh registry** reads the cached registry of PodWin-owned sandbox records held by
  the shared manager. It does not read the runtime or native WSLc inventory.
* Navigation never enables MCP, reads native inventory, or starts a VM. The panel and the MCP
  tools share one retained manager. A page-level caption says: Kill Switch: Stops now. Keeps data. Its help button explains all three actions.
* Each sandbox card labels the short **Sandbox** ID (the first eight hex digits of the sandbox
  GUID), followed by its copy-sandbox-ID button, then labels the short **Container** ID and its copy-container-ID button.
* Under its **Kill Switch** button, each card shows that action's tag: Stops now. Keeps data.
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
  registry. This message never shows error numbers or runtime text.

.. figure:: images/synthetic/agentsandboxes-light.png
   :alt: PodWin title bar reading "WSLc container manager"; Agent Sandboxes page in light theme. The description is Local agents, sandboxes, and MCP. The Owned sandboxes heading has Refresh registry and the line Kill Switch: Stops now. Keeps data. Below are cards for three sandboxes: two Running ones, each with its short Sandbox and Container IDs and copy buttons, the time left, a Kill Switch button, and its TTL deadline, output and token use, and a Stopped one under them.
   :width: 100%

* The MCP listener is off by default. **Enable MCP for this launch** requires a disclosure and
  your confirmation. A saved preference never opens the pipe at startup.
* While the listener is serving, the client configuration box shows what the last copy action
  copies. **Copy JSON config** copies the server entry as JSON. **Copy raw command** copies the
  command line, quoted so that Command Prompt and PowerShell run it as one command. If a
  character in it can't be quoted for both, the message says which shell it is for.
* **Copy for** copies the complete configuration for GitHub Copilot, Visual Studio Code or Claude
  Desktop, and the message says which file it belongs in. If that file already lists other
  servers, add only the ``podwin`` entry to them. For GitHub Copilot and Visual Studio Code, that
  file is ``mcp-config.json`` in the folder that ``COPILOT_HOME`` names when that variable is set
  in PodWin's environment, and in ``%USERPROFILE%\.copilot`` when it isn't. If the variable
  doesn't hold a full path, PodWin shows ``%COPILOT_HOME%\mcp-config.json`` instead. PodWin only
  shows the path. It never opens it, and it never writes to another app's files.
* The copy buttons are off while MCP is off, and say why. Copying changes nothing: it doesn't
  turn MCP on, and PodWin saves nothing about it.
* A copied configuration is valid until you turn off MCP or close PodWin. Each time MCP starts,
  PodWin issues a new connection, so a configuration that you copied before no longer works.
  Whenever you turn on MCP, the page says that earlier configurations no longer work: one from
  an earlier launch or, if you copied one in this launch, one from before MCP started again.
  A notice on the connection card says it, and the result line doesn't repeat it. The notice
  also appears when PodWin starts after it closed with MCP on. PodWin saves nothing for this
  except the MCP preference that it already keeps, and it never saves the connection name.
* Any program that has this configuration can ask for sandboxes while MCP is on. Creating a
  sandbox, running a command in it and destroying it still need your approval. Listing
  sandboxes doesn't. For each sandbox, a list shows its ID, its container ID, its state, when
  it was created, when it expires and its token count, and nothing else.
* The copied command is the full path of an alias that comes with PodWin:
  ``%LOCALAPPDATA%\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe``.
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
  means the listener is unavailable or the endpoint is stale. A copied configuration goes stale
  when you turn off MCP, when PodWin closes, and when MCP starts again. Open PodWin,
  enable MCP for this launch, and copy fresh client configuration.

* Create, execute, and destroy requests each need a fresh confirmation in the UI for their
  exact request. A canceled dialog, a missing window, a canceled request, or a changed listener
  refuses the operation.
* With WSLc 3.1.0 or later, PodWin removes every Linux capability from an agent sandbox and a
  sandbox trial. An older WSLc can't do that, so there the sandbox keeps the default ones. The
  review says which applies before you agree. Without them, root in the sandbox can't, for
  example, change the owner of a file, open a file that its permissions deny, or switch to
  another user, so some commands, such as a package installation, can fail. This makes a
  sandbox tighter. It doesn't prove isolation.
* Creation discloses automatic TTL and budget stopping. The create-sandbox consent dialog
  lists the **Cumulative output budget** before you confirm.
* When the output budget is spent, later commands are refused; the sandbox keeps running until
  TTL, Kill Switch, or Destroy.

Three actions on this page sound alike, but they stop and erase different things. The page, the
dialogs and this guide give each one the same short tag:

* **Kill Switch**: Stops now. Keeps data. It is a one-click row action that stops that exact owned
  workload without a second dialog. It works during execution and while MCP is disabled or faulted,
  and it never deletes disks.
* **Destroy**: Deletes the container. Keeps its disk. It is a separate consent-gated MCP action.
  Only an agent can request it, and the page has no Destroy button. MCP exposes no reclaim,
  compaction, or removal tool.
* **Remove retained data**: Deletes files for good. It is a separate action for you only, with its
  own confirmation.

* After you use Kill Switch, the row shows **Stopping** until WSLc confirms that the container ended,
  and then **Stopped**. Kill Switch is off for that row. If PodWin can't confirm the stop, it says
  that it couldn't stop the sandbox and that the sandbox may still be running. Kill Switch is then
  on again, so that you can try once more.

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
* Only an empty allowlist (deny all) is accepted. Token metering is unavailable.
* Destroy deletes the container, then releases the retained sandbox owner; it does not delete the
  sandbox directory, ownership record, or VHDX.
* TTL expiry and Kill Switch stop the container without deleting storage.
* Closing PodWin releases the manager's retained owners and clears the in-memory registry, but it
  does not delete sandbox storage or prove that native cleanup happened. The next launch does not
  scan, reconnect, or remove those stale per-sandbox directories.

Sandbox disks are in ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. PodWin creates a
sandbox's folder only after you confirm the sandbox, and only your Windows account can open
it. The folders stay when you uninstall or reset PodWin.

Retained sandbox data
~~~~~~~~~~~~~~~~~~~~~

The **Retained sandbox data** section is always shown on the Agent Sandboxes
page. It shows an empty state when no retained data is available. If the storage
folder is unavailable on this launch, it shows an unavailable notice. For
example, Windows may have no local user profile. If the folder exists
but PodWin can't read it, it shows the read-failure error instead. Stopped
sandboxes keep their disk and ownership record on this PC. This list reads only
PodWin's sandbox storage folder. Opening the page does not read WSLc, start a VM, or
enable MCP. The **Storage** card on the **Environment** page shows the same sizes with a
total (see `Storage use`_).

Each item shows a short sandbox ID, status, disk space, and last-used time. Under
**Remove retained data**, a removable item shows that action's tag: Deletes files for good.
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

For a removable item, PodWin shows a confirmation dialog with the full sandbox ID, folder, existing files, exact disk space, and last-used time.
**Cancel** is the default. Pressing Enter or Escape cancels. Choose **Remove permanently** to continue.

After confirmation, PodWin deletes only the listed record and disk files, then
the exact sandbox folder. The files don't go to the Recycle Bin, and this can't be undone. It does not change your PodWin session, another sandbox, or
the sandbox storage folder itself. Agents can't request this action, and no MCP tool removes retained data.

While checking, the card shows **Checking…** and offers **Cancel**. Once deletion
starts, the card shows **Removing… This can't be canceled.** PodWin reports only
verified bytes removed. If removal stops partway, the notice identifies verified
removed bytes and any measured bytes that remain. A partial item keeps **Partially
removed** status when the remaining objects still pass verification, so you can
try again. If unexpected content or another verification problem appears, the
item changes to **Can't verify** instead and is not removed.

To remove several items after one review, use the check boxes. Every item that PodWin
offers to remove has one. Selecting it runs the same checks as **Remove retained data**:
that the sandbox is not active in this launch, that nothing is using its files, and that
WSLc no longer lists it. One question to WSLc covers all the items that a check looks at.
An item that fails a check stays unselected, and the reason appears beside it. The check
boxes and the removal buttons are off while a check or a removal runs, and also while the
**Environment** page measures, so that two of these actions never run at once.

* **Select all** checks every item that PodWin offers to remove and selects those that pass.
  It says how many it selected and how many it left out, for example "4 sandboxes selected.
  3 sandboxes were left out. PodWin can't remove them now."
* **Clear selection** clears every check box.
* **Remove selected…** checks the selected items again and opens one review for all of
  them. For each sandbox, the review lists its full ID, folder, files, exact disk space, and
  last-used time. It ends with the total disk space. Its tag is the one of **Remove retained
  data**: Deletes files for good. **Cancel** is the default. Pressing Enter or Escape cancels,
  and the items stay selected. Choose **Remove permanently** to continue.

After confirmation, PodWin removes the sandboxes one after the other, in the order of the
list. It does for each of them what **Remove retained data** does for one: it checks again,
right before it deletes anything, that PodWin created the data, that nothing is using it, and
that WSLc no longer lists the sandbox. A sandbox that fails one of those checks at that
moment, for example because it changed after the review, is skipped on its own, and PodWin
goes on with the others. The card shows which sandbox is being removed, for example
**Removing sandbox 2 of 4.** **Cancel** stops after the sandbox that is being removed. Deleting
itself can't be canceled, so that sandbox finishes, and PodWin doesn't touch the ones after it.

When PodWin is done, **Removal results** lists one line for each selected sandbox: removed,
not removed with the reason, only partly removed, or not removed because you canceled. The
notice above it says how many sandboxes PodWin removed and how much disk space it verified
as removed in total. Nothing is selected afterward, so that you decide again after you
read the results. Agents can't request any of this, and no MCP tool removes retained data.

The **Kill Switch** action stops a running sandbox container. It
never deletes retained storage. Destroy is separate and also retains the
sandbox disk and ownership record. **Remove retained data** is the only action
that deletes them, and its tag is: Deletes files for good.

PodWin does not automatically remove retained data at startup, shutdown, update,
uninstall, or Reset.

If PodWin can't verify an item, you can remove its folder yourself:

1. Close or uninstall PodWin.
2. Run ``wslc info`` in a terminal. It lists the registered WSLc sessions and changes
   nothing. Confirm that the sandbox's exact ``<32-hex ID>`` is not in the list. If it is
   still registered, do not remove any files. Restart Windows and run ``wslc info`` again.
   A restart clears the list, because WSLc keeps it in memory.
3. If the ID is still listed after the restart, keep the folder and `ask for help
   <https://podwin.app/privacy#support>`__. Keeping it costs only disk space.
4. After that exact ID is absent, remove only the exact
   ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<32-hex ID>`` folder. If the folder is a
   link, don't follow it. Never remove the whole ``.podwin`` directory.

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

Command line
------------

PodWin comes with a small command line for a terminal, such as Windows Terminal or Command Prompt. It only
reads. It starts no session, changes nothing, sends nothing, and works while PodWin is closed. Its text is in
English.

* ``podwin help`` shows all commands.
* ``podwin version`` shows the version of PodWin.
* ``podwin diagnostics list`` lists the log of PodWin, newest entry first. It shows 50 entries, and
  ``--limit 200`` shows up to 200. Add ``--errors`` to see only errors.
* ``podwin diagnostics latest`` shows the newest entry with all its details, such as what WSLc said. With
  ``--errors``, it shows the newest error.

This is the same log that the **Logs and diagnostics** button shows, with the same private parts taken out. It
can name your folders, images and containers, so read it before you share it. Times are in UTC.

For scripts, ``--json`` writes one JSON document. ``schemaVersion`` stays 1 as long as the fields keep their
meaning. Results go to the standard output, and messages go to the standard error. The exit code is 0 when the
command worked, also when the log is empty, 1 after an unexpected error, 2 when the command isn't valid, and 3
when the log can't be read.

If Windows says that it can't find ``podwin``, open **Windows Settings > Apps > Advanced app settings > App
execution aliases**, turn on ``podwin.exe`` for PodWin, and open a new terminal. If another app has an alias with
the same name, only one of the two can be on.

Start at sign-in
----------------

**Settings > Updates and startup > Start at sign-in** starts PodWin when you sign in to
Windows. It is off until you turn it on and confirm. A sign-in launch does the same checks as
opening PodWin yourself, and nothing more.

Windows stores this choice, so Settings shows what Windows reports. If the switch is off in
Windows, turn it on in **Windows Settings > Apps > Startup** or in **Task Manager > Startup
apps**, because PodWin can't override it. `Troubleshooting
<troubleshooting.rst#start-at-sign-in>`__ explains each state.

Compatibility
-------------

You don't need this section to use PodWin. It lists what was tested and which version each
feature needs. PodWin is built with WSLc SDK 3.1.0.

* **Tested WSLc versions:** 3.0.3, 3.0.4, 3.0.5 and 3.1.0.
* **Tested PCs:** x64 PCs with Windows 11 builds 26100, 26200 and 26300, and one Arm64 PC (a
  Snapdragon X2 Elite with build 28000 and WSLc 3.1.0). On Arm64, these were tested by hand:
  image pull and removal, Run, Start, Stop, Restart, Delete, inspect, logs, resource usage,
  session events and Agent Sandbox.
* **WSLc 3.0.5 or later:** Every feature is available on every supported Windows build, unless
  this guide names another limit.
* **WSLc 3.1.0 or later for volumes and networks:** Creating a volume or a network, and connecting or disconnecting a
  container, need it. With
  an older version the **Create volume…**, **Create network…**, **Connect container…** and **Disconnect container…**
  actions are off, and the page says so.
* **WSLc 3.0.3 and 3.0.4 on builds 26100 and 26200:** You can connect to existing sessions, read
  their containers, images, volumes and logs, and remove images and volumes. Your PodWin
  session, image pull, networks, Run, container actions and agent sandboxes need 3.0.5 or
  later.
* **WSLc 3.0.3 and 3.0.4 on build 26300 or later:** Only streaming output from agent sandboxes
  is missing. It needs 3.0.5 or later.
* **WSLc 3.1.0 or later for fewer sandbox privileges:** With an older version, agent sandboxes and
  **Try in sandbox…** work, but PodWin can't remove their Linux capabilities, and the review says so.
* **WSLc 3.1.0 or later:** A restart policy for Run needs it on the WSLc client and in the
  installed runtime. Without it, the other Run settings work, and the restart choices are off
  with the reason.
* **Copying files:** It works only in your PodWin session, so it needs what that session needs.
  With WSLc 3.0.3 the container must be running, because 3.0.3 doesn't mount the volumes of a
  container that isn't running. WSLc 3.0.4 and later have no such limit.
* **Newer versions:** PodWin does not block newer WSLc versions or newer Windows builds. After
  discovery, a "Newer than tested" notice appears when the WSLc client is newer than 3.1.0, or
  when the Windows build is 26100 or later and not one of the tested ones.
* **Older or unreadable versions:** PodWin refuses a WSLc version that is older than 3.0.3,
  missing, or malformed, and shows the reason.
* **Load archive… and Try in sandbox…:** Both are on for x64 and Arm64 PCs, from Windows 11
  build 26100 on. Load archive was tested on an x64 PC with build 26300, and the sandbox trial on
  x64 PCs with builds 26100, 26200 and 26300. The other builds and Arm64 are on because WSLc
  supports them in the same way. They had not been tested when this version was released.

Limits
------

* PodWin is not a Docker Engine client and provides no Docker API, Kubernetes, or Compose
  compatibility. It does not load or run Compose files.
* Volumes can be listed, inspected, created and deleted when they are unused. Networks can be
  listed, inspected, created and deleted when they are unused. Removing a volume or
  network that is in use, force removal, and pruning are unavailable.
  Creating a volume or a network needs WSLc 3.1.0 or later. PodWin creates a volume or a network only in your
  PodWin session, and it creates networks only with the
  ``bridge`` driver.
* A container can be connected to a network, with an optional alias, and disconnected from it, one container at a
  time, in your PodWin session only. It needs WSLc 3.1.0 or later. PodWin sets no IP address, link or driver option
  for a connection, never forces a disconnect, and offers neither for the ``host`` and ``none`` networks or for a
  container that uses the host network, no network, or the network of another container.
* PodWin has no stats stream. **Read resource usage** takes one snapshot of the running
  containers when you ask, and **Live usage** repeats that read about every 2 or 5 seconds while you
  keep it on. It keeps only the last 60 readings of a run, has no alerts, and cannot export a
  chart. No list of containers, images, volumes, or networks refreshes on a timer.
* Health shows what the runtime reported at the last read. It doesn't update by itself.
* Copying files handles one file or one folder at a time, and only in the session that PodWin
  created. PodWin refuses links, junctions and special files, and it doesn't copy owners or
  permissions. A copy into a container replaces files with the same names. If a folder there has
  the name of a file that you send, the folder is deleted with everything in it. A folder with
  the same name as yours keeps its other files, and its owner becomes root. WSLc can't ask first,
  and PodWin can't undo it. A copy into a container first packs the files into a private temporary
  file on this PC, and the container stores them once more, so the drive needs twice their size
  plus 1 GB. A copy into a
  container that is canceled or stops can leave the file that
  it was sending cut off, in place of a complete file with the same name; the result names it.
  `Copy files to and from a container`_ lists every limit.
* **Open shell…** is turned off in this version of PodWin. When it is on, it uses Windows
  Terminal, not a terminal inside PodWin. PodWin doesn't record or limit what you do in the
  shell, can't end programs that you started in it, and can't stop Windows Terminal from
  writing to the clipboard when a program asks it to. To stop this, set
  ``"compatibility.allowOSC52": false`` for the default profile in Windows Terminal's settings
  file. It opens a shell only in a running container of your PodWin session.
* Registry sign-in and pulls from private registries are not available. Search covers the
  public lists of the three registries under **From**; PodWin keeps no mirror of any registry.
  Docker Hub has no search for apps, so you type the exact repository name, and its tag list
  ends after 1,000 tags. A digest that PodWin shows is what the registry reported when you
  looked: PodWin pulls the tag, and a tag can move.
* PodWin shows three of your organization's WSL policies and can't change them. It reads them
  only when **Environment** opens, when you select **Refresh** in **Managed by your
  organization**, when you open **Pull image**, and when it checks for sessions.
* Run has no TTY, standard input, entry point, user, label, CPU or memory limit, health check,
  environment file, UDP port, port range, or network choice.
* Pull & run is offered only for a starter of **Safe starters** that keeps running. A typed
  reference, a search result, an image with no build for this PC, and a starter that stops by
  itself have **Review pull…** only. PodWin finds the pulled image by repository and tag in
  the one list that it reads after the pull, and starts nothing if it finds no row, more
  than one, or cannot read the list. Its **Open in browser** link follows only a web port of the
  starter, never a database port, and PodWin never opens the browser by itself.
* Run can share a Windows folder only on a local drive, and never through a link, a whole
  drive, a folder that belongs to Windows, or PodWin's own data, by any name that Windows
  gives the folder. A restart policy can't be changed after the container is created, and a
  preset doesn't hold a hidden value unless you choose to save it.
* MCP is opt-in for each launch and uses only a local named pipe.
* A copied MCP configuration works for one launch at most: it stops when you turn off MCP or
  close PodWin. PodWin never writes into another app's files. You paste the configuration
  yourself.
* Network allowlisting is deny-all only: any listed host is refused.
* **Try in sandbox…** runs one of five fixed, read-only commands with networking off. You can't
  type a command, mount a folder, set an environment value or publish a port.
* A trial starts its sandbox with the image's own ``sleep`` program. An image without it
  can't run a trial, and PodWin shows a general failure message.
* Token metering is unavailable. Compacting a virtual disk is off until it has been proven on a
  real PC (see `Compacting a disk`_), and it never runs for a disk that PodWin doesn't own.
* If a setup request fails after PodWin took its session folder, PodWin keeps the attempt
  until you close it, because it can't prove that WSLc has finished with the disk. Closing and
  reopening PodWin is the only way to check what the attempt kept. A request that fails before
  PodWin took the folder holds nothing.
* PodWin runs on x64 and Arm64. If PodWin cannot recognize the processor architecture,
  every WSLc runtime operation is unavailable. `Compatibility`_ lists what was tested.

For planned features, see the README roadmap.

Source and related guides
-------------------------

* `Official PodWin website <https://podwin.app>`_: product information.
* `Microsoft Store listing <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_: install PodWin and
  get updates.
* **Setup troubleshooting:** If discovery is blocked, read each item in the checklist, check your
  Windows and WSLc versions, and select **Check again**.
* **Session troubleshooting:** If PodWin reports a problem with its private folder, select
  **Repair access** in the message. Do not delete ``owner-v2.json`` or the session disk unless
  you follow the steps in `Stored data`_.
* **Support information:** When you report a problem, include your PodWin and Windows versions
  and what you did. Do not include environment values, registry credentials, logs, or private
  session details.
