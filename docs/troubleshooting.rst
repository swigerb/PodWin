Troubleshooting PodWin
======================

This page explains PodWin's messages. The `User guide <user-guide.rst>`_ explains the app.

An error means that PodWin doesn't know the current state. It never means that your
containers are gone or that a VM stopped.

Discovery and prerequisites
---------------------------

PodWin runs these checks when it opens, and again when you select **Check again** or **Retry
discovery** (Alt+D). They only read. A failed check never means that you have no containers.

PodWin looks for ``%PROGRAMFILES%\WSL\wslc.exe``. It does not search other folders, and it never
installs, updates, or repairs WSL or asks for administrator rights. See `Compatibility
<user-guide.rst#compatibility>`_ for the versions that each feature needs.

**Missing prerequisites**

The checklist names each problem and, where there is one, shows an error number:
**Runtime configuration is not qualified**,
**WSLc was not found**, **Windows WSL was not found**, **WSL version could not
be read**, **WSL is below the required version**, **Virtual Machine Platform is
missing**, **Microsoft WSL package is missing**, **PodWin needs an update**,
**WSLc reported an unknown missing component**, **Windows or WSLc details could
not be checked**, **WSL version check failed**, and **WSLc component check
failed**. Most of them link to Microsoft's instructions. Fix the first item, then select **Check
again**. If you don't manage this PC, ask your administrator.

**Other messages**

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
* **WSLc version is not supported:** PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3,
  3.0.4, 3.0.5 and 3.1.0. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and
  runtime versions, with the reason shown. Run ``wsl --update`` in a terminal, then retry.
* **Newer than tested:** This notice is only for your information. PodWin does not block newer
  WSLc versions or a newer Windows build. After successful discovery, PodWin shows the notice
  when the WSLc client is newer than 3.1.0, or when the Windows build is 26100 or later and not
  one of the tested builds (26100, 26200, 26300 and 28000).
* **SDK execution on this OS build requires the installed WSLc runtime 3.0.5 or later:** On
  Windows builds 26100 and 26200, your PodWin session, image pull, Run, container actions and
  agent sandboxes need WSLc 3.0.5 or later. Run ``wsl --update`` in a terminal, then retry.
* **PodWin needs an update:** This version of PodWin does not support the WSL
  version on this PC. Check the Microsoft Store for a PodWin update, then choose
  **Check again**. The notice links to PodWin in the Store. **Create session**,
  **Reconnect**, **Pull image** and **Run** show the same advice when the SDK that PodWin
  is built with refuses the request.
* **The installed version of WSL is too old for this action:** **Create session**,
  **Reconnect**, **Pull image** and **Run** show this when the installed WSL does not
  support the request. Run ``wsl --update`` in a terminal, then try again. PodWin never
  updates WSL for you.
* **WSL containers are turned off:** A Windows policy (``AllowWSLContainer``) turns
  off WSL containers on this PC, so the WSLc client stops before it lists anything.
  **Create session** and **Reconnect** show the same reason. So do a container action, opening
  a shell, the removal of an image, creating or deleting a volume or a network, connecting a
  container to a network or disconnecting it, and the details, logs and resource usage views
  (live usage too), and the networks view of the PodWin session while it is the connection,
  when your administrator turns containers off while PodWin is open: nothing changed, and the
  result names the policy and your administrator. **Set up PodWin** says so
  first and offers no **Create session**, and **Environment** shows **WSL containers** as
  **Blocked** under **Managed by your organization**. PodWin cannot change the
  policy. Ask your administrator, then choose **Retry discovery** or, on **Set up PodWin**,
  **Check again**. **Pull & run** shows the reason in its pull and in its run. The watch of
  session events still says only that its stream failed.
* **Your organization does not allow images from a registry:** A policy on this PC
  limits which registries WSLc may use, so an image pull from another registry stops
  with this reason. Use an allowed registry or ask your administrator.
* **Couldn't read under Managed by your organization:** PodWin couldn't read one of the
  policies, and its row says why: Windows refused access to it, or its value has the wrong type
  or isn't 0 or 1. This is not a block, and PodWin turns nothing off because of it. WSLc still
  decides what happens. Ask your administrator, then choose **Refresh** in the section.
* **No existing WSLc sessions:** Discovery worked but found none. Select **Create session** to
  create your PodWin session. Containers from Docker Desktop, Podman, or Rancher Desktop never
  appear in PodWin.

PodWin session storage
----------------------

**A retained PodWin session already exists on this PC. Choose Reconnect to use
it. To start a new session instead, first remove the retained session; see the
Stored data section of the user guide.**

PodWin found the session that it created before, and nothing was changed. Choose **Reconnect**
to open it. To start over instead, follow the steps in `Stored data
<user-guide.rst#stored-data>`_.

**PodWin found retained session data or an incomplete session folder on this PC
that it can't reuse. PodWin never deletes it. To start over, close PodWin and
follow the Stored data section of the user guide for removal steps. Removing the
folder permanently deletes every container, image, and volume in it.**

The session folder is there, but its ownership record, settings, or disk can't be used safely.
This can happen after an interrupted **Create session**. PodWin hides **Create session** and
**Reconnect**, because neither can use or replace the data. If you might need the data, keep a
copy of the folder. To start over, follow the steps in `Stored data
<user-guide.rst#stored-data>`_.

**PodWin could not create or open its private session storage. The session action
did not start a session.**

PodWin couldn't use its session folder at all. It didn't delete or replace anything. Close PodWin
and try again. If the message comes back, report it with the action that you tried. If PodWin
names a path that needs private access, follow `Retained session storage access repair
<user-guide.rst#retained-session-storage-access-repair>`_ instead.

**Step 2 of 3 failed: PodWin couldn't confirm that the session runs. PodWin keeps the
session.**

PodWin created or reopened the session, but the check didn't finish. Select **Check &
connect**. One confirmation covers the check and the connection.

**Step 3 of 3 failed: PodWin couldn't read the session. It runs, and PodWin keeps it.**

Select **Connect** to read its containers, images, and volumes again.

**PodWin can't tell whether a session was created, and it still holds that attempt. Close
PodWin, then open it again.**

After **Reconnect**, the card says that PodWin can't tell whether the session was *opened*, and
the session controls say that PodWin holds an attempt to open it. The rest is the same.

The request failed after PodWin took its private session folder. PodWin keeps that folder
locked until it closes, because nothing proves that WSLc has finished with the disk, and it
never lets go early. While PodWin holds the attempt, no check can read the folder. **Check
again** then reports that nothing changed, and **Create session** and **Reconnect** stay
away. Close PodWin. When it holds an owner, it asks first (see `Closing PodWin`_). Then open
PodWin again. PodWin finds the folder that the attempt left, and the card shows it.

**PodWin found a session folder that it can't reuse, for example after a setup that didn't
finish. PodWin never deletes it. To start over, close PodWin and remove the folder shown
below. That permanently deletes every container, image, and volume in it. The Stored data
section of the user guide has the steps.**

This is the card after PodWin opened again. The folder that a failed setup left has no usable
ownership record or disk. If you might need what is in it, keep a copy. Follow the steps in
`Stored data <user-guide.rst#stored-data>`_, then open PodWin and select **Create session**.

**PodWin can't tell whether a session was created. Check again before you do anything else.**

The request ended without a result, and PodWin holds nothing from it. For example, you
canceled it before PodWin took its folder. PodWin doesn't assume that it created a session,
and it doesn't offer **Create session** yet. Select **Check again**. The check reads the session
folders and the names of the registered sessions, and it doesn't start a VM. Every check says
what it found, also when nothing changed. **Create session** returns only after a check that
began later finds no kept session and no session with the requested name.

**The session {name} is still running, because another program has it open. PodWin still holds
this attempt. Close that program, close PodWin, then open PodWin again.**

WSLc refuses a second session with the same name. This happens when another program still has
the session open after PodWin closed. A shell window that you opened with **Open shell…** is
such a program. End the shell or close its window. WSLc refuses the name when the session
starts, which is after PodWin took its folder, so PodWin holds the attempt, as above. Close
that program and PodWin, then open PodWin again. PodWin never creates a session under another
name, and it never deletes anything. PodWin knows that it did not create a second session, so
this is not an unknown result.

**The session {name} is still running, because another program has it open. Close that program,
then select Check again.** PodWin shows this text when it finds the name taken before it starts
anything, and then it holds nothing. **Create session** and **Reconnect** read the registered
sessions first, and so does a check, so each of them can find it. Close that program, then select
**Check again**. When the name is free, PodWin offers **Create session** or **Reconnect** again,
whichever fits what it finds.

**Couldn't switch to the PodWin session** means that **Switch to PodWin session** did not
finish, and nothing closed. The message names the connection that PodWin has now. Usually that
is **You are still connected to** the session you were using, and that session is untouched.
If the connection changed while PodWin prepared its session, the message says which
connection exists now, or that PodWin isn't connected. On a PC that can't run a PodWin
session, PodWin says so before it asks you anything.

**Connection to {name} closed** means that PodWin closed its connection to the session you
left, then couldn't connect to the PodWin session. The session you left was not stopped and
keeps running. Select **Connect** to try the PodWin session again.

**Nothing was switched** means that the switch wasn't offered when you chose it, or that the
connection or the PodWin session changed while you reviewed. PodWin stopped before it changed
anything. Open the session controls in the title bar to see what is offered now.

**PodWin is busy** means that you chose **Connect** while another operation was still running,
for example while a switch closed one connection and opened the next. PodWin changed nothing.
Try again when that operation finishes.

Pull image: finding an image
----------------------------

**Safe starters**, **Recent**, and **Pinned** come from files on this PC. This dialog contacts
Microsoft Artifact Registry, Docker Hub, or Quay.io only after you allow that registry and ask
it to **Search** or **Look up**. **Type a reference** works whatever a registry answers.

* **PodWin couldn't reach the registry, or it didn't answer in time:** Check your network
  connection, then choose **Search** or **Look up** again. PodWin never repeats a lookup by itself.
* **The registry is limiting requests:** Wait for the time that the message gives, then try
  again. For Docker Hub, the dialog also shows how many anonymous pulls are left.
* **The registry refused the request, sent an answer that PodWin can't use, or sent PodWin to
  another address:** Try again later, or choose **Type a reference** in **From** and enter the
  image.
* **No repository or tag is found:** Check the spelling. Docker Hub needs the exact name of a
  repository, such as ``nginx`` or ``bitnami/redis``.
* **Blocked by your organization:** A Windows policy limits the registries that WSLc may use.
  PodWin turns off the search of a blocked registry and its rows, and **Review pull…** stays off
  for a typed reference to it. Choose an image from an allowed registry, or ask your
  administrator.
* **A notice about recent and pinned images:** PodWin can't read, or can't save, the small file
  that keeps them. It leaves the file as it is and saves nothing until you choose **Start a new
  list**, which also forgets the registries that you allowed. If PodWin couldn't save, your lists
  and your choices stay until you close PodWin.
* **PodWin couldn't save this. It will ask again until you close PodWin:** You took a permission
  back, and PodWin couldn't write its list file, for example because another copy of PodWin was
  writing it. PodWin asks again in this run, but the file still allows the registry, so a
  restart would search without asking. Choose **Take back** again to save it. The row beside
  **Take back** stays until the save works.
* **PodWin asks before it contacts a registry again:** You took the permission back, started a
  new list, or reset PodWin. Choose **Allow** in the notice to continue.

Clean up: an item wasn't removed
--------------------------------

**Clean up…** shows a result for each item. PodWin never repeats a removal by itself.

* **Skipped, because it is in use now:** A container started, or a container uses the image or
  volume, since you opened the dialog. Nothing was changed.
* **Skipped, because its name changed after the review:** The name now belongs to something else, or
  the item got another name. Open **Clean up…** again to review what is there now.
* **Skipped, because it was already gone:** Something else removed it since you opened the dialog.
* **Not removed, because PodWin couldn't check it right before:** PodWin couldn't read the list again,
  or couldn't tell whether something uses the item. Nothing was changed. Open **Clean up…** again.
* **WSLc refused to remove it:** Choose **Logs and diagnostics** at the lower right of the
  window to read the reason that WSLc gave.
* **PodWin couldn't confirm whether it was removed:** The removal didn't report its end. Check the
  page of the item before you try again.
* **PodWin couldn't read this list, or couldn't tell which items are in use:** PodWin offers nothing
  from that list, because it can't be sure that nothing uses it. Close the dialog, choose
  **Refresh** on the page of that list, then open **Clean up…** again.

Images: checking for updates
----------------------------

**Check for updates…** asks a registry only after you select **Check**, and never repeats a check
by itself.

* **Can't tell, because the registry can't be reached or limits requests:** PodWin doesn't ask
  that registry again in the same check, so its other images show the same reason. Check your
  network, or wait for the time that the message gives, then check again.
* **Can't tell, because the image was built, loaded or tagged on this PC:** WSLc has no digest
  from a registry for it, so there is nothing to compare.
* **Can't tell, because there is no such public image or tag:** The image may be private or was
  removed. PodWin asks without an account.
* **Can't tell, because the registry refused the request or has a problem:** Quay.io answers this
  way for a private image and for one that was removed. A registry that is down, and a proxy that
  changes the secure connection, give the same message.
* **Update available, but not whether it changed for this processor type:** The registry reports
  that the tag changed, which can also be a change for another processor type. PodWin can't look
  closer for Docker Hub, and for the others when the earlier version can't be read. A pull may
  then download little or nothing.

Pull & run: when no container started
-------------------------------------

**Pull & run…** pulls the image, reads the list of images once, and asks again before it creates
a container. The result on the Images page says what happened to the image and to the container.
No container is created before you confirm step 2.

* **Pull & run… isn't in the dialog:** It is offered only for a starter in **Safe starters** that
  keeps running, on a PC where PodWin knows that the runtime can create and start a container.
  A typed reference, a search result, an image with no build for this PC and a starter that stops
  by itself, such as a language runtime, have **Review pull…** only. Run such an image from its
  row once it is pulled.
* **Image pulled. No container was started, because PodWin couldn't identify the image:** PodWin
  takes the one row of the list whose repository and tag are the pulled reference and whose ID is
  a full digest. It found no such row, more than one, or couldn't read the list. Choose **Refresh
  inventory**, find the image in the list, and run it from its row.
* **Image pulled. No container was started, because the session or its image list changed:** The
  environment that you chose stopped or was replaced, or you asked to close PodWin, while the
  image was pulled, so PodWin never read the list. Or the pulled image was no longer in the list
  when step 2 was about to open. Nothing was started. Refresh the list and run the image from its
  row.
* **Review is off in step 2:** A value that the starter leaves for you, such as a password, or a
  license that you haven't accepted, is named beside its field and next to **Review**. Enter the
  value or accept the license. PodWin never fills in a password for you.
* **Image pulled. The container didn't start:** The result gives the reason, for example that
  another PodWin operation was running. If the container was created, it stays in place, and
  PodWin never deletes it or tries again. Check **Containers** before you run the image again.
* **Image pulled. PodWin can't tell whether the container started:** PodWin lost contact with the
  operation. Check **Containers** before you try another action.
* **Image pulled. The container started and ended right away:** Open its logs from **Containers**
  to see why.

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
its own, and keeps the lines already received on screen. After this message or
**Log stream ended**, **Stop** is off: choose **Follow** to start a new stream. That is
your own request, so PodWin rechecks the prerequisites and the exact session first, and
the same message comes back if the recheck fails again. The previous lines and counters
stay on screen while PodWin rechecks, and also when the recheck fails again. A new stream
clears them when it starts. Lines labeled ``[stderr]`` are container output, not by
themselves a CLI failure.
Other Logs tab messages:

* **Stopping logs timed out. The process may still be stopping; close the dialog
  and check runtime status.** means PodWin waited five seconds for the log
  process to end. **Follow** does nothing then, because the old process may still run.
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

**Pull unavailable** in the pull dialog, the bar above the **Images** list, or **PodWin session
required** on **Networks** means that PodWin hasn't confirmed that your PodWin session is
running. Select **Switch to PodWin session**. If nothing is connected, select **Create
session**, **Reconnect**, or **Check & connect** on the setup card instead. Connecting to a
session that PodWin didn't create doesn't enable them.

**Create volume…** is off in these cases. The connected session isn't the one that PodWin created: PodWin creates
volumes only in your PodWin session, so create or connect it in session controls. The page says so, and reading the list
doesn't turn the button on in another session. PodWin hasn't read the volume list yet, or the last read
failed: choose **Read volume inventory** or **Refresh**, because PodWin checks the name against a current
list. PodWin is busy with another operation: wait for it to finish. Your WSLc is older than 3.1.0: the page
says so, and updating WSLc turns the button on. This PC or WSLc doesn't meet another requirement of the
create command, for example when PodWin can't recognize the processor architecture: the page says so. If a result
says **Result unknown**, PodWin has read the list once and says whether it shows the volume. It never runs the
command again by itself. If you still want the volume, check the list and create it again.

**Create network…** is off in these cases. Another session than your PodWin session is connected, or none is: Networks
reads and creates only in the session that PodWin created, so connect that one. While your PodWin session runs and
another is connected, the page says **Connect to the exact session before creating a network.**, and a list that PodWin
reads there is only an observation. PodWin hasn't read the network list yet,
or the last read failed: choose **Read networks** or **Refresh**, because PodWin checks the name against a current
list. PodWin is busy with another operation: wait for it to finish. Your WSLc is older than 3.1.0: the page says so,
and updating WSLc turns the button on. If a result says **Result unknown**, PodWin has read the list once and says
whether it shows the network. It never runs the command again by itself. If you still want the network, check the
list and create it again. If a result says that the list doesn't show the network yet, choose **Refresh inventory**.
If a result says **Network not created** and that WSLc reported a failure, WSLc refused the command. PodWin doesn't
show WSLc's own message, so check the settings, for example a gateway that is the network address or the broadcast
address, a subnet that is too small for a gateway and a container, or a subnet that another network already uses,
and try again.

**Connect container…** and **Disconnect container…** (in the actions menu of a network, and **Disconnect…** in its
endpoint list) are off in these cases. Unless PodWin is only busy, the menu or the endpoint list shows the reason.
Another session than your PodWin session is
connected: Networks reads and changes only the session that PodWin created, so connect that one. PodWin hasn't read
the network list yet, the last read failed, or it couldn't read the containers: choose **Read networks** or
**Refresh**. PodWin is busy with another operation: wait for it to finish. Your WSLc is older than 3.1.0: updating
WSLc turns them on. The network is ``host`` or ``none``, which WSLc keeps for its own use. Every container is already
on the network, or uses the host network, no network or the network of another container, so none can join it, or no
container is on the network, so none can leave it. If a result says **Container not connected** or **Container not
disconnected** and that WSLc reported a failure, WSLc refused the command. PodWin doesn't show WSLc's own message, so
check the container, for example whether it still exists, and try again. If a result says that PodWin ran no command,
nothing was changed: the network or the container had changed since the review, or a check just before the command
failed (see below). Read the list again and start over. If a result says that the list doesn't show the change yet, or
still shows it, choose **Refresh inventory**. If a
result says **Result unknown**, PodWin has read the list once and says whether it shows the container on the network.
It never runs the command again by itself, so check the list before you try again.

**Volume not created**, **Network not created**, **Container not connected**, **Container not disconnected**, **Volume not
deleted** and **Network not deleted** say that PodWin ran no command when a check just before the command stopped it.
Nothing was changed, and PodWin doesn't read the list again, because nothing ran. The text names the reason:

* The connection to the session changed: connect to the exact session again.
* The session changed or is gone: choose **Discover**, then connect to the exact session again.
* This PC or WSLc no longer meets a requirement: fix it, for example by updating WSLc, and try again.
* PodWin couldn't check the session first: try again, and choose **Discover** if it keeps happening.

An empty list belongs only to the connected session. PodWin cannot show containers from Docker
Desktop.

A container row shows no **Healthy**, **Unhealthy** or **Starting** word when the container
isn't running, when it has no health check, or when the runtime's status text has no health
word. **Details** reads the container again and tells these cases apart: **No health check**,
**Not running** or **Not reported**. PodWin reads health only when it reads the list or the
inspect data, so a word that looks out of date needs **Refresh** or a new **Details** dialog.

**Copy from container…** and **Copy to container…** are off in the **More** menu when the connected
session isn't the running session that PodWin created, when Agent Sandboxes manages the
container, or when the row has no unique full ID. With WSLc 3.0.3 they are also off for a
container that isn't running, because that version doesn't mount a stopped container's volumes.
Start the container, or update WSLc to 3.0.4 or later with ``wsl --update``. A tooltip names the
reason.

**PodWin refused what the container sent** means that the archive from WSLc held something that
PodWin won't keep, such as a link, a device, a name that Windows can't store, more than 100,000
files and folders, or more than the size limit that you chose. The result names the reason.
Nothing was saved, and the folder that you chose is the way it was. Copy a more specific path, or
make a single archive file in the container with ``tar`` and copy that file, which PodWin saves
as one file without unpacking it. **PodWin didn't start the copy** means that PodWin refused before
it asked WSLc for anything: the folder that you chose is gone or is inside PodWin's own storage,
the drive would keep less than 1 GB free, the name that you asked for can't be stored on
Windows, or the drive can no longer mark files as downloaded although the review didn't say so (start
the copy again to see a new review). **PodWin stopped the copy** means that something other than the files of the container
ended it while it ran: the disk filled up, a folder that PodWin was writing to was changed or
removed, or the drive refused the mark of the web. Nothing was saved in either case, and the
folder that you chose is the way it was. For a copy into a container, **PodWin didn't copy this**
means that nothing was sent to the container: the file or folder on this PC holds a link, a
junction, a special file or something else that PodWin won't send, its names add up to more than
64 MB, or a file in it changed or couldn't be read while PodWin packed it. A copy into a container
first packs its files into a private temporary file on this PC and only then starts WSLc, and the
container stores them once more on the same drive. So it also refuses when the drive doesn't have
twice the size of the files plus 1 GB free, or when PodWin couldn't write its temporary file. Nothing was sent in any of these cases. A file that is
only online in OneDrive needs OneDrive to be running and signed in. If Windows can't download
it, PodWin says that it can't read the file or folder, and the result says that nothing was
sent. Choose **Always keep on this device** for it in File Explorer, or try again when
OneDrive works.

**Path not found in the container** and **Folder not found in the container** mean that WSLc
found nothing at the path. Check the path and the container. A copy into a container needs a
folder that already exists. **Copy didn't finish** means WSLc or the disk stopped before the copy
was complete. A copy from a container saved nothing. A copy into a container may have left some
of the files in the folder, and the result says so.

**… may be incomplete** in the result of a copy into a container names a file whose data may not
have arrived whole. The container replaces a file as soon as its first bytes arrive, so a copy
that is canceled or stops while a file is sent can leave a cut-off file where a complete file with
the same name was. PodWin doesn't remove it. Check that file, or send it again.

A folder named ``.podwin-copy-`` followed by 16 characters is the temporary folder of a copy from
a container. PodWin removes it when the copy ends. If it can't, the result gives its path. If
PodWin or Windows stopped in the middle of a copy, the folder can stay in the folder that you
chose. It holds only a partial copy, and you can delete it. **Files without the mark of the web**
in a result means that the drive can't hold the mark, as on a FAT or exFAT drive, and the review
said so before you confirmed. Windows won't warn you before you open those files. The files are
complete. **PodWin couldn't mark a file as downloaded on this drive** means that the drive can hold
the mark but Windows refused it, for example because a program held the file. Nothing was saved.
Try again, or choose another folder.

Resource usage and live usage
-----------------------------

**Live usage stopped because the dialog was closed.**, **Live usage stopped because the window
was minimized.**, **Live usage stopped because the session changed, ended or is no longer
confirmed running.** and **Live usage stopped after 10 minutes without input.** name why live
usage ended. Turn it on again to continue. Live usage never starts again by itself, and it reads
nothing while it is stopped or paused. After a changed, ended or unconfirmed session, follow the
steps under **Details**: close the dialog, use the session button in the title bar to connect or check the session, then choose
**Read resource usage** again.

**Live usage stopped because a reading failed.** means that a reading did not work or took longer
than 30 seconds. PodWin keeps the last values and marks them as old. It does not try again by
itself, because a failed reading also makes PodWin lose track of whether the session is running.
The status line says to check the session and read again, and **Details** has the steps: close the
dialog, use the session button in the title bar to check the session, then choose
**Read resource usage** and turn live usage on again.

**PodWin is busy with another operation, so it skips this reading.** means that a pull, a run, a
stop, or another action holds the session. The skipped reading is not a failure, and live usage
goes on when the action is done.

**Refresh is off while live usage is on.** Turn live usage off to take a snapshot. The interval
cannot change while live usage is on, either.

Open shell
----------

**Open shell…** is turned off in this version of PodWin, so no menu shows it. PodWin shows it
only on a kind of PC (x64 or Arm64) where it has been checked with real WSLc and Windows
Terminal. The rest of this section says what you see when it is on.

**Open shell…** is in the **More** menu of a running container and in the **Actions** menu of
**Container details**. When PodWin can't open a shell, the item is off and the line under it
says why:

* **Open shell needs the connected PodWin session.** Choose **Switch to PodWin session**.
  PodWin opens shells only in the session that it holds.
* **Open shell isn't available for containers that Agent Sandboxes manage.** Agent Sandboxes
  own those containers.
* **Open shell needs a running container.** Start the container and refresh the list.
* **Open shell needs WSLc client and runtime 3.1.0 or later.** Update WSLc. A newer version is
  never a problem.
* **Windows Terminal isn't installed. Get it from the Microsoft Store.** and **Turn on the
  wt.exe app execution alias in Windows Settings.** Install Windows Terminal, or turn on its
  alias in **Settings > Apps > Advanced app settings > App execution aliases**.
* **Turn on the podwin-mcp.exe app execution alias in Windows Settings.** PodWin starts its
  shell helper through the same alias that MCP clients use. Turn it on again there.
* **PodWin's shell helper is missing. Reinstall PodWin from the Microsoft Store.** means the
  packaged program isn't where PodWin expects it.

In the review, **Open shell** stays off while a path of your own can't be used, and the line
beside the field says why: **Enter the path of the shell**, **Remove the space at the start or
end of the path**, **Remove control characters, such as a tab or a line break, from the path**,
or the rule that a path starts with ``/`` and has at most 255 characters. PodWin runs exactly
the path that the review shows.

The result of a shell appears as a banner on **Containers**. It says only what PodWin saw:

* **Shell opened for** *name*: the program in the container runs. PodWin can't see that Windows
  Terminal shows it.
* **The shell for** *name* **ended or was detached**: the shell ended, or you detached from it.
  Programs started in it may keep running.
* **The shell didn't start**: the terminal window shows why. **This image may not have**
  the shell that you chose means that the program wasn't found. **The container isn't
  running.** appears only after PodWin read that this is so.
* **PodWin lost contact with the shell window for** *name*: the connection to the window broke,
  or PodWin stopped following it. The shell and programs started in it may keep running.
  Check the terminal window.
* **The shell wasn't opened**: nothing was started in the container. The detail says whether
  Windows Terminal didn't open the shell within 30 seconds or couldn't be started (it may be
  blocked or removed), whether the container or the connection changed since the review, whether
  PodWin couldn't confirm within 15 seconds that it hadn't, or whether PodWin and the terminal
  window don't have the same rights. In that last case, check whether one of them runs as
  administrator. PodWin doesn't say which one, because it can't tell.

PodWin doesn't start a second try, another console, or an elevated process. If a terminal window
says **This shell has ended. Open a new one from PodWin.**, press Enter to close it. Each
confirmation opens exactly one shell, so restarting that window never starts another.

``diagnostics.log`` gets one event for each way that a shell launch ends: ``ShellOpened``,
``ShellEnded``, ``ShellNotFound``, ``ShellStartFailed``, ``ShellConnectionLost``, ``ShellNoBroker``,
``ShellTerminalNotStarted``, ``ShellElevationDiffers``, ``ShellRefused``, ``ShellDeclined``,
``ShellCancelled``, ``ShellAbandoned``, and ``ShellUnavailable``. The number is the reason code
of the launch, not a Windows error, and no name, path, command, input or output is written.

A Run that fails
----------------

The result says at which step a Run failed and whether there is a container. PodWin never
tries again and never removes a container by itself. When WSLc says why, its own words are in the
result after **WSLc said**, and in ``podwin-<date>.log``. ``diagnostics.log`` gets one event for a
Run that did not end with a running container:

* ``ContainerRunRefused``: PodWin refused the Run before it asked WSLc for a container.
* ``ContainerRunImageCheckFailed``: the images could not be read right before the Run.
* ``ContainerRunSettingsRefused``: the settings could not be turned into a request.
* ``ContainerRunCreateFailed``: WSLc refused to create the container.
* ``ContainerRunCreateUnknown``: PodWin lost contact or WSLc stopped waiting, and a container may
  exist.
* ``ContainerRunStartFailed``: the container was created and could not start.
* ``ContainerRunStateUnknown``: the container was created, and its state is not known.
* ``ContainerRunExitedQuickly``: the container started and stopped within two seconds.

The number is the Windows or WSLc error, or ``none`` when there was no readable number. For example, ``-2147024713``
(``0x800700B7``) means that the name is taken. The event holds no name, path, command or value.

Closing PodWin
--------------

If an operation is still running, a close request is remembered rather than
dropped. PodWin shows **Operation in progress**:
**PodWin will close when the current operation finishes. If PodWin holds a
session, you'll be asked before it's released.** The close resumes automatically
when the current operation finishes. No second close request is needed.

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

When a shell from **Open shell…** is open or still opening, PodWin asks before it closes,
whatever else it holds. The question says that the session keeps running until the shell ends,
and that the session and all its containers stop then. **Keep PodWin open** is the default.
With no session of its own to release, PodWin asks only this question. Ending the PodWin
session, switching to another session, and stopping, restarting or deleting the container
already ask first; with a shell open, each question also says what happens to the shell.
Disconnecting asks only while a shell is open or still opening. An open shell stays open, and
a shell that is still opening may not open.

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

One reading of live usage is the exception to waiting for the owner gate. A reading
that does not answer holds that gate, so PodWin gives it two seconds after the close
request and then cancels it. A normal reading ends within those two seconds and is
left alone. If the close does not go on within those two seconds, for example because
you decline it, the reading is left alone too, however long it takes. If you choose
**Cancel** and keep PodWin open, everything stays available, also after a canceled reading.

**Shutdown incomplete** means owner or teardown cleanup failed before the owner
phase completed. It is not an empty or stopped environment. Runtime actions are
disabled once teardown starts. The notice reads **PodWin couldn't finish
releasing what it owns. The window stays open and runtime actions are disabled.
Close again to retry. Workload state is unknown.** Close again to retry an
owner-release or other pre-owner failure. If cleanup fails after the owner phase
completes, PodWin closes the window because no owner remains to release. A
provider-disposal timeout also closes the window and ends the process with an
error status. Do not delete retained disks as a workaround.

A failed cleanup is recorded as ``ShutdownFailed`` with an error number. An error dialog during a
normal close is a defect. Please report it with the PodWin version and what you did.

Agent sandbox retention
-----------------------

Kill Switch and TTL expiry stop a sandbox container but do not delete its disk.
The consent-gated ``destroy_sandbox`` MCP tool deletes the container and releases
the sandbox owner; it still retains the per-sandbox ownership record and VHDX.
Closing PodWin clears the in-memory sandbox registry and releases retained
owners, but does not delete those files or establish that every native artifact
was removed. The next launch does not scan or clean stale sandbox directories.

Sandbox data is under ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. PodWin creates a
folder there only after you confirm a sandbox. Uninstalling or resetting PodWin doesn't remove it.
Compacting a sandbox's disk is a separate action on the **Storage** card, and it is off until it has
been proven on a real PC (see `Compacting a disk <user-guide.rst#compacting-a-disk>`_).

On **Agent Sandboxes**, use **Remove retained data** for one stopped sandbox, or
select several and use **Remove selected**.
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

**WSLc still lists sandbox** means WSLc still has that sandbox registered, so PodWin removed
nothing. Wait a moment and retry. If it stays listed, close PodWin and run ``wslc info``. It
lists the registered WSLc sessions and changes nothing. If the sandbox's ID is listed, restart
Windows and run ``wslc info`` again. If it is still listed after the restart, keep the folder
and ask for help (see `Support <../SUPPORT.rst>`_). Remove the folder only when ``wslc info``
no longer lists the ID.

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
PodWin could not open its sandbox storage folder. No list or removal is
available for this launch. Reopen the app with its usual user profile, then
refresh retained data.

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

For the manual fallback, close PodWin and verify the exact GUID-named directory and its
``owner-v2.json``. Then follow the removal steps in `Retained sandbox data
<user-guide.rst#retained-sandbox-data>`_: run ``wslc info``, restart Windows if it lists the
sandbox, and remove only that one verified directory once ``wslc info`` no longer lists it. If it
is still listed after the restart, keep the folder and ask for help. Never remove the whole
``.podwin`` directory, the ``PodWin.Sessions.Store`` PodWin session root, or another sandbox
directory as a troubleshooting shortcut.

Compacting a disk deletes nothing. These results explain why PodWin didn't compact a disk or how a
compaction ended. In every one, the disk opens as before.

**Compacting a disk is off** means PodWin hasn't proven compaction on this type of PC, this build of
Windows, or with this version of the WSLc SDK. Nothing is wrong with your PC, and no button is
offered.

**PodWin didn't compact the disk, because something is using it** means another program has the disk
open. Close other PodWin windows and programs that may hold it, wait for antivirus or backup scans to
finish, and try again. Do not copy or rename the VHDX while this result is shown.

**... because PodWin still holds the session** means this launch of PodWin has your session, or kept
the folder of an attempt that failed. Close PodWin, open it again, and compact before you connect.

**... because WSLc still lists it**, **... because it couldn't confirm with WSLc**, and
**... because it can't verify that the data is its own** are the same checks as for removing retained
data. Follow the steps for those results above. PodWin compacts nothing until the check passes.

**... because the disk changed after PodWin measured it** means the file was replaced or moved after
you reviewed it. Measure again, review it, and try again.

**Compaction didn't finish** means Windows stopped compacting. The notice shows the code and the sizes
on disk before and after. Nothing was lost. Try again, and if the same code returns, keep the disk and
ask for help (see `Support <../SUPPORT.rst>`_).

**Compaction result unknown** means Windows couldn't report how far the compaction was, so PodWin
couldn't tell whether Windows finished. PodWin asked Windows to end it and waited for it. Nothing was
lost, and the disk keeps its data. Choose **Measure again**. If the disk then shows as in use, close
PodWin and open it again: when Windows may still be working on a disk, PodWin keeps that disk open until
it closes. If it was the disk of your PodWin session, restart Windows before you start that session. Until
PodWin closes, it also keeps **Create session**, **Reconnect**, and **Switch to PodWin session** off (see
**PodWin doesn't know whether Windows is still working on the disk** below).

**Nothing could be freed** means Windows found no unused space to give back. It releases only parts of
the disk that hold nothing but zeros, so a disk can stay as large as it is even when the files inside
it are small.

**Compaction canceled** means you chose **Cancel compaction**, or you chose **Cancel** in the review. If
a compaction was running, Windows ended it safely, and you can run it again.

**PodWin is compacting the disk of your PodWin session** means you started that compaction, and PodWin
doesn't start the session while Windows works on its disk. **Create session**, **Reconnect**, and
**Switch to PodWin session** wait. Wait until the compaction ends, or choose **Cancel compaction** on the
**Storage** card. Nothing was changed, and the buttons come back when the compaction ends.

**PodWin doesn't know whether Windows is still working on the disk** means that the compaction of your
PodWin session's disk ended with **Compaction result unknown**, so PodWin can't tell whether Windows still
has that disk open. **Create session**, **Reconnect**, and **Switch to PodWin session** stay off until
PodWin closes, and a request for one of them is refused with this sentence. Restart Windows, and then
start the session. Nothing was changed, and the disk keeps its data. PodWin doesn't remember this after it
closes, so restart Windows first.

Settings and local diagnostics
------------------------------

PodWin keeps ``settings.json`` and its ``logs`` folder in the app package's local folder. Windows
removes both when you uninstall or reset PodWin. The settings file holds your appearance, window
placement, session, and sandbox choices. It contains no command output, credentials, or runtime
state, and it never enables a sandbox by itself.

* **Appearance changed for this launch only** means that saving failed and the existing file was
  kept. If saving keeps failing, check the free space and permissions of your user profile.
* If a saved value isn't valid, PodWin uses the default for that value, warns you, and keeps the
  other settings. Choose an appearance to save the repaired file.
* PodWin keeps a file from a newer version and doesn't overwrite it.

To reset the settings, use **Windows Settings > Apps > Installed apps > PodWin > Advanced options >
Reset**. Your session and sandbox disks are not affected. Do not delete
``%USERPROFILE%\.podwin`` as a settings reset, because it holds those disks.

To see the logs, choose **Settings > Privacy and diagnostics > Open logs folder**. PodWin keeps
``diagnostics.log`` and up to two rotations (``.1`` and ``.2``), each bounded at 256 KiB. Records contain UTC
timestamps, fixed event names from a closed list, and numeric HRESULTs. Event
names cover discovery, crash, startup and shutdown, sandbox, placement,
settings-migration, and retained-sandbox-storage events. The retained-storage
events are ``SandboxStorageInventoryFailed``, ``SandboxStorageRemoved``,
``SandboxStorageRemovalIncomplete``, and ``SandboxStorageRemovalFailed``. These entries never
include sandbox or session IDs, folder or file paths, file sizes, settings
values, command or log content, or other payload data. Records contain no raw
exception messages or inspect payloads. Nothing is uploaded. This is limited
diagnostic evidence, not a complete operation trace or a full crash dump.

The same folder has a fuller log, ``podwin-<date>.log``, with one JSON line for each event. PodWin
starts a new file each day, or when a file reaches 2 MB, and removes files that are older than 14
days or beyond the newest 20. This log also has the lines of ``diagnostics.log``. PodWin shows it in
a window of its own, so to find out why something failed:

1. Choose the **Logs and diagnostics** button at the lower right of the window. A number on it counts
   the errors that are new since you last looked. After a failed Run, **View logs** in the result
   opens the entry of that failure.
2. Search the log, or choose **Errors** in the list of levels.
3. Choose an entry to see its time, step, cause, code and next step, and what WSLc said. PodWin says so
   when it doesn't know the cause or the code.
4. **Copy details** copies the entry. **Export** saves the entries that the list shows as a text file.

The window only reads the log. A warning in it says when the folder, a file or a line can't be read,
and then an empty list does not mean that there were no errors. The list has the newest 5,000 entries;
**Open log folder** leads to the files. **This entry is no longer in the log** means that PodWin has
deleted the old file with that entry, or that the file can't be read.

Folder paths, IDs and the names of containers, images, networks, volumes and registries are the real
ones, so that you can find the cause. PodWin takes out what is secret or personal before it writes a
line: environment values and credentials are ``[hidden]``, an argument of a Run is ``[argument]``,
your Windows user name in a path is ``[user]``, and an email address is ``[email]``. Read a line
before you share it. For an error of PodWin itself, the log has its type, its message and the names of
the code that it went through. It has no message when that could repeat container output, inspect data
or the values of a Run.

**Logs folder unavailable** asks you to check local storage permissions and
File Explorer. An absent log does not prove no failure: startup or storage
problems can prevent recording.

For a non-security report, follow `Support <../SUPPORT.rst>`_. Include the About
version, the action you attempted, and a fixed app error label/code or sanitized
summary, not copied runtime output. Remove sensitive content from screenshots.
Do not upload credentials, environment files/values, inspect payloads,
application/container logs, or personal data.

Start at sign-in
~~~~~~~~~~~~~~~~

**Settings > Updates and startup > Start at sign-in** is off until you turn it on and confirm.
Windows stores the choice and can decline it, so PodWin shows what Windows reports each time
Settings opens:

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

Open PodWin at least once, or turn it on in **Settings > Apps > Startup**, before Windows can
start it at sign-in.

Updates
-------

The Microsoft Store updates PodWin. PodWin itself never checks for, downloads, or installs an
update. To look for one yourself, open PodWin's page in the Store: **Settings > About PodWin >
Microsoft Store**. Install PodWin only from the Store.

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

A failure very early in the start can't be recorded. If PodWin doesn't open and leaves no log,
reinstall it from the Microsoft Store. Your session and sandbox disks stay.

Retained session storage access repair
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Choose **Repair access** in PodWin first. PodWin shows the exact path and says
which signed-in account will keep full control before changing anything. It
removes inherited permissions, changes no files, and never starts a session.
For manual fallback and for the complete permission-repair steps, follow the
`Retained session storage access repair
<user-guide.rst#retained-session-storage-access-repair>`_ section in the user
guide. The path in PodWin's message tells you which file or folder to repair. If another account
owns a folder or it is a link, rename the folder in File Explorer, for example by adding ``.old``
to its name, and then choose **Retry**. Don't delete the renamed folder: it can hold your session
or sandbox disks. If Windows won't let you rename it, ask the PC's administrator.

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
