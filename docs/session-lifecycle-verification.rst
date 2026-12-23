Owned session lifecycle manual verification
===========================================

This owner-run procedure verifies the PodWin-owned session lifecycle on a real
WSLc installation. Run it only on a disposable test PC. It supports the native
evidence requirement for the owned-session lifecycle. It does not replace automated
tests, and it does not prove a shipped release.

Purpose and scope
-----------------

The procedure creates, reads, reconnects to, and terminates one PodWin-owned
session created in this run, or retained by PodWin from an earlier run on this
PC. It checks the confirmation dialogs, status text, control enablement, and
close behavior described in the `User guide <user-guide.rst>`_ and
`Troubleshooting <troubleshooting.rst>`_.

Stay within these limits:

* Operate only on the PodWin-owned session created in this run, or retained by
  PodWin from an earlier run on this PC. Never touch the default session, any
  external session, or any other pre-existing session or container.
* Never run ``wsl --shutdown``, change WSL or WSLc configuration, or use Docker
  Desktop.
* Do not record secrets, registry credentials, environment values, inspect
  payloads, container logs, or ``diagnostics.log`` contents beyond the single
  line check in step 13. Record only the outcomes listed in the recording note.

Prerequisites
-------------

* A disposable x64 Windows 11 test PC. Direct can install on build 22621 or
  later; the Store package requires build 26100 or later. Use Windows 11 24H2,
  25H2 or 26H2 (builds 26100, 26200 or 26300), x64 when verifying both channels
  because the SDK-owner route requires one of those builds for reviewed evidence.
  On builds 26100 and 26200, the owned-session and agent-sandbox SDK routes
  require installed WSLc runtime 3.0.5 or later.
* WSL version 2.9.3 or later (the minimum in ``RuntimePrerequisites``).
* PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0.
  PodWin does not block newer WSLc versions. After successful discovery, it
  shows the informational "Newer than tested" notice when the WSLc
  client is newer than 3.1.0 or the Windows build is 26100 or later and not reviewed.
  Missing, malformed or older-than-3.0.3 versions fail closed. The SDK is pinned
  at 3.1.0. On builds 26100 and 26200, SDK routes require installed runtime
  3.0.5 or later; on build 26300, installed runtimes 3.0.3 or later work.
  Qualified hosts can discover sessions and read inventories and details in both
  Direct and Store builds. Ordinary container actions use the SDK-owner route and
  keep every SDK gate: Direct or Store channel, Windows build 26100 or later, exact SDK 3.1.0, runtime
  3.0.5 or later on 26100/26200, runtime 3.0.3 or later on 26300 and later, and WSLc client
  3.0.3 or later. CLI-route reads and removals require Windows 11 build
  22621 or later, Direct or Store, and WSLc client 3.0.3 or later. Consent and
  ownership gates remain unchanged. Arm64 is verified on one device only (build 28000, WSLc 3.1.0).
  PodWin can read one on-demand, session-wide resource usage snapshot of the
  running containers in the exact PodWin-owned session after consent. This is
  a single snapshot with no live, auto-refreshing, or streaming stats; runtime
  metrics that are not reported are shown as "Not reported". Open Watch session
  events from the session status flyout in the title bar. Choose Start watching
  in the dialog to start the stream; events from before Start are not available.
  If the stream ends or fails, or the PodWin-owned session or owner changes,
  the dialog marks the watch disconnected and the timeline incomplete.
* Either a Direct build (unpackaged, Velopack) or a Store build (MSIX). The
  Direct owned session name is ``PodWin`` and the Store owned session name is
  ``PodWinStore``. Both support the full owned-session path; steps marked
  **Direct** or **Store** apply only to that build.
* Confirm that the default session and any external sessions exist before you
  start, so you can show that they are unchanged afterward.
* Use a list of sessions with ``wslc`` as a read-only observation before and
  after the run.

Steps
-----

Record the result of each step as **Pass** or **Fail**, with the observed text.

1. **Start with no retained session.** Start PodWin with no PodWin-owned
   session held. PodWin starts discovery when the window opens, so "WSLc state
   unknown" is normally transient. While discovery runs, the session status
   reads "Checking WSLc…". When discovery succeeds, it reads "No active
   session"; if discovery fails, it reads "WSLc unavailable". The owned-session
   status text is hidden. **Check state** and **Terminate** are hidden. If a
   PodWin-owned session from an earlier run is retained, **Retained PodWin
   session available** with Create hidden means go to step 9. **Retained PodWin
   session data cannot be reused** means stop and report instead; Create and
   Reconnect must both be hidden. The reusable retained-session path (steps 9,
   5, 10, and 13) skips steps 2-4, 6-8, 11, and 12 and verifies Reconnect,
   Check state, Terminate, and clean exit.

2. **Discover the environment.** Choose **Discover** (Alt+D), or **Retry
   discovery** after a failed attempt. **Create session** (Alt+M) and
   **Reconnect** (Alt+F) appear in both the Direct and Store builds after
   **Discover** shows an environment that meets the baseline and no retained
   session is reusable. **None** shows both actions, with **Create session**
   as the accent. A **Reusable** retained session hides **Create session**,
   promotes **Reconnect** as the accent, and shows
   **Retained PodWin session available**. Direct validates ``PodWin`` under
   the Direct root; Store validates ``PodWinStore`` under the Store root and
   never adopts ``PodWin``. If the retained state reads
   **Retained PodWin session data cannot be reused**, both launch actions stay
   hidden and the run stops for reporting. Do not attempt Create or Reconnect
   in that unusable state.

3. **Decline creation.** Choose **Create session** (Alt+M). The dialog title
   is "Create & connect '{0}'?" and the message names the session, its
   CPUs, and its memory in MB. It states that creating does not prove the
   session is running, and that the default and external sessions are not
   used. Choose **Cancel**. The status reads "Confirmation declined. PodWin did
   not start, read, or stop anything." The list of sessions with ``wslc``
   shows no new session.

4. **Create and confirm.** Choose **Create session** (Alt+M) again, then choose
   **Create session** in the dialog. While the request runs, the status reads
   "Setting up the confirmed session. Its state is unknown until you check it."
   That text is transient. When the request finishes, the status reads "The
   session request finished, but PodWin has not read its state. Choose Check
   state to confirm whether it is running." The notice is Informational, or
   Warning when the outcome is unknown ("PodWin could not confirm the outcome.
   The session state is unknown."). It is never Success. When PodWin holds a
   session target, **Check state** and **Terminate** appear. If the
   request left no target, both stay hidden. **Pull image…** on the Images
   page stays hidden until a session is connected.

5. **Check state.** Choose **Check state** (Alt+H). The confirmation title is
   "Check state of {0} (ID {1})?" Choose **Check state**. Only a confirmed Running read
   shows Success. A failed read shows Error. An uncertain read shows Warning.

6. **Rediscover, connect, and check Pull.** Choose **Discover** (Alt+D). The
   session picker (Alt+W) is filled only by discovery, and the new session
   appears only after this rediscovery. Select the PodWin session. **Connect**
   (Alt+T) appears once a session is selected and the environment meets the
   baseline. Choose **Connect**. **Pull image…** appears while PodWin is
   connected and no pull runs. Select it. In either build, after the
   confirmed Running read in step 5 and while connected to this same session,
   the dialog shows no **Pull unavailable** warning and **Review pull…** is enabled.
   Close the dialog with **Cancel**.

7. **Check busy-state gating.** While an action runs, the visible actions
   (**Create session**, **Reconnect**, **Check state**, and **Terminate**) are
   disabled. Hidden actions are not checked.

8. **Close after a successful create.** With the session held, close PodWin.
   The dialog title is "Close PodWin and release its session?" and the fields
   identify the exact session and ID. The message reads "Closing releases
   PodWin's ownership of this session and may interrupt its workloads. Helper reads
   finish before release. Disks are retained. External sessions are not
   terminated. Background workload continuation is not guaranteed." Releasing
   the owner also releases the WSLc session registration while retaining the
   VHDX and ownership record. Choose **Cancel**. The window stays open. Close
   again and choose **Release and close**.

9. **Restart and reconnect.** Restart PodWin. Choose **Discover** (Alt+D).
   Then choose **Reconnect** (Alt+F). **Reconnect** requires the environment
   to meet the baseline. The title is "Reconnect & connect to '{0}'?" and
   the message names the retained session with its CPUs and memory. Reconnect
   opens the retained disk and re-registers the channel-owned session. Choose
   **Reconnect**. The state stays unknown until you choose **Check state**.

10. **Terminate.** Choose **Terminate** (Alt+Y). The title is "Terminate {0}
    (ID {1})?" and the message names the exact session and its ID. It states
    that disks are retained, and that the default and external sessions are not
    affected. Choose **Terminate session**. While PodWin waits, the
    owned-session status reads "Terminating the confirmed session. Its state
    is unknown until the request finishes." PodWin waits up to 10 seconds for
    WSLc to report the termination after the SDK Terminate call returns. The
    elapsed time from choosing **Terminate session** can therefore be
    slightly longer than 10 seconds.

    If termination is confirmed, the owned-session state line in the session
    flyout reads **Stopped** and the notice bar is closed.
    At this disconnected point in the procedure, the session status button and
    footer read "Session stopped"; if the session were connected, the status button
    would read "Session stopped (connection stale)" and the footer would prefix
    that status to the detail with `` · ``, because only a successful connected
    snapshot omits the status prefix. When the session is not connected, the
    flyout badge reads "Detached · Stopped".

    If the wait times out, the owned-session status instead reads "PodWin could
    not confirm the outcome. The session state is unknown." The recovery hint
    reads "PodWin does not assume the session is running or stopped. If a
    session is held, choose Check state to read it again with your
    confirmation. Otherwise restart PodWin and choose Reconnect to inspect the
    retained session before trying again." Record the unknown-outcome text,
    recovery hint, and elapsed time. If WSLc reports termination after the wait
    times out, the "PodWin could not confirm the outcome. The session state is
    unknown." notice bar closes by itself. The owned-session state line in the
    session flyout reads **Stopped**, and the recovery hint disappears. Record
    when **Stopped** appears. The session status button and footer read "Session
    stopped" while disconnected, or "Session stopped (connection stale)" while
    connected. The connected footer keeps that caution status and separates it
    from the snapshot detail with `` · ``. The flyout badge reads "Detached ·
    Stopped" while disconnected. A later **Check state** returns **Stopped**
    without reading the runtime. If WSLc never reports termination, **Check
    state** performs a consented read
    that can start its VM.
    Then list sessions with ``wslc``. The default and external sessions must be
    unchanged.

11. **Close after an unknown outcome.** This case needs a create whose outcome
    is unknown while no session is confirmed, so the owned session has no
    target. Then close PodWin. The dialog title is "Close PodWin and release
    its session after an unknown outcome?" It names the requested session and states that
    this does not confirm that the session stopped. Choose **Cancel**. The
    window stays open. Close again and choose **Release and close** to exit.
    A healthy install may not reach this state. If it cannot be reached, record
    step 11 as "could not be run" with the reason. Do not simulate it.

12. **Store uninstall and Reset retention.** For a Store build, close and
    uninstall the package after step 10. Verify that
    ``%USERPROFILE%\.podwin\PodWin.Sessions.Store`` and its ownership record and
    VHDX remain, while the WSLc registration does not. The package LocalFolder
    settings and diagnostics must be gone. Reinstall, discover, and reconnect
    ``PodWinStore`` to re-register the retained disk. Then Reset PodWin from
    Windows Settings, launch it, and prove the same external storage reconnects
    from its ownership record while LocalFolder settings and diagnostics are gone.
    Record Direct as "not applicable".

13. **Clean close.** When step 11 is skipped, perform this step after step 10
    while PodWin still holds the session owner. Close PodWin. The dialog title
    is "Close PodWin and release its session?" Choose **Release and close**.
    If step 11 already ran, PodWin is closed already; apply this step's exit
    code and ``StartupCrash`` checks to the step 11 exit instead of reopening
    PodWin.
    Use this dialog and choice for both the full sequence and the
    retained-session path. PodWin exits with no crash dialog and exit code 0.
    In a Direct build, search
    ``%LOCALAPPDATA%\PodWin\logs\diagnostics.log`` for ``StartupCrash``. The
    search must find no match.

Recording note
--------------

Record the following in the qualification record. Do not include secrets, environment
values, inspect payloads, or log contents.

* PodWin build (Direct or Store), commit SHA, and build configuration.
* WSL version and WSLc client and runtime versions.
* Windows build number and x64 architecture.
* The pass or fail result for each step, with the observed status text.
* For step 10, record the time from choosing **Terminate session** until the
  result appears. Record either **Stopped**, "Session stopped", and, when not
  connected, "Detached · Stopped", or the exact unknown-outcome text and
  recovery hint. For a late report, record when the notice bar closes, the
  state line changes to **Stopped**, and the recovery hint disappears. Record
  "Session stopped" while disconnected, or "Session stopped (connection stale)"
  while connected, and "Detached · Stopped" while disconnected. The 10-second
  wait starts after the SDK Terminate call returns, so the elapsed time from
  choosing **Terminate session** can be slightly longer than 10 seconds.
* For step 10, whether the default and external sessions were unchanged.
* For Store step 12, the package uninstall and Reset results, the exact external
  storage path, whether the ownership record and VHDX remained, and whether
  Reconnect succeeded after each lifecycle action.
* For step 13, or for step 11 when it performed the close, the exit code and
  whether a ``StartupCrash`` line was found.
* Any step that could not be run, and why.

Cleanup
-------

Terminate only the PodWin-owned session created in this run, or retained by
PodWin from an earlier run on this PC. Use step 10 for this. Confirm that the
list of sessions with ``wslc`` no longer shows it, and that the default and
external sessions are unchanged. Do not run ``wsl --shutdown``. Delete any
evidence files outside the repository.
