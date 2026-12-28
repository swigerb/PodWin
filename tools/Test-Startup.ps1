<#
.SYNOPSIS
Runs native UIA checks against a compiled, fake-only NativeSmoke payload.
.DESCRIPTION
ContainerDetails selects a bounded Light-theme details check instead of the
general startup checks, including the exact three-tab set and visible text of
published-port rows. Its container list also carries one container for each
health state. After the general checks it opens the details of each of them and
checks the Health, Failures in a row and Last health check values, and that no
health command output reaches the inspect JSON.
ContainerActions selects a full-ID, running synthetic container in Dark theme,
opens and cancels Stop and Delete confirmations, verifies their exact target and
default-off Delete options, and requires zero container mutations. Its list also
carries the health containers. Before the confirmations it checks that three
rows show Healthy, Unhealthy and Starting as an icon and a word, and that two
rows show nothing.
ContainerStart selects a full-ID, exited synthetic container, verifies Start is
offered in row and details actions, accepts exact-target consent, and requires one
Start and a refresh that observes Running.
ContainerShell drives Open shell against a fake launcher that starts no terminal and no process. In the connected PodWin
session it checks the row menu (the access key, pressed in the access key mode of the open menu, on a running container, and the reason on an
exited one), the same item in Container details (by its key and by choosing it, with the focus back on the Details
button), the review (exact session, container, full ID and user, the choice of shell, Cancel as the default, the review
whole inside its dialog with the longest reason of a path showing, and a path
that can't be used, with its own reason for a space at an end and for a control character), Esc and Cancel with no
launch, a shell that is not found, a container that stopped after the list was read, a shell that opens with its status
line, Windows Terminal that goes missing, Disconnect with a shell open (it asks, Cancel keeps PodWin connected, and
Disconnect leaves the shell open), and the question on closing PodWin with a shell open. It is the scenario for
-ExpectTextScale 2 and -ExpectHighContrast.
Copy buttons use a fixture-whitelisted in-memory sink; the Windows clipboard is
neither read nor changed. Close/reopen resets reveal.
EvidenceDirectory, when supplied, must already exist and receives only images
of this synthetic process via PrintWindow, never whole-desktop captures.
PrerequisiteRetry selects a separate fake-only scenario. Startup is ready and
disconnected; the harness selects the fake session, then an explicit Discover
reports PlatformMissing once. It verifies the checklist and its contextual
Microsoft WSL setup link (without the legacy single-cause NoticeHelpLink), Retry discovery
in the session flyout, blocked controls, Light and Dark captures, and keyboard
activation of Check again for prerequisites. Recovery adds exactly one discovery
dispatch, clears the checklist, and restores Discover without opening a help link.
While blocked, Containers, Images and Volumes omit their Connect action and keep
the prerequisite notice to page title spacing at least 12 DIP.
Disconnected mutation and refresh controls must remain disabled or absent.
OwnedSession drives the opt-in owned-session fixture through the create, check,
and terminate consent dialogs and asserts the exact per-operation dispatch. While
the owner runs detached it also opens Networks, declines the read confirmation with no
dispatch, then confirms and checks the synthetic owned network list. The endpoint button
opens a keyboard-focusable text flyout and returns focus on Escape. On x64 it then
connects, re-reads through the mutation-inventory path, and cancels the Delete dialog.
AgentSandboxes selects a populated fake MCP snapshot and checks the three
sandbox deadline captions, container-ID copy buttons, copy-button adjacency to
the container ID without overlapping the TTL pill or Kill Switch, each card's
Kill Switch tag, and keyboard tab order in Light and Dark without invoking Copy
or Kill Switch.
RetainedStorage selects five fake retained-data cards. It checks the verified and
can't-verify inventory in Light and Dark, default-cancel consent, exact in-memory
removal dispatch, a registered refusal, and an honest partial result. Then the
fake lists three more sandboxes, and the scenario selects several of them (a check
box that refuses one that WSLc still lists, Select all that says how many it left
out), declines the one review of all of them, confirms it, and checks one result
for each sandbox, among them one that changed after the review and is refused
alone. It runs alone at the minimum window size.
StorageInsights opens the Environment page on fake storage: the PodWin session
and five retained sandboxes. It checks their sizes, the reason for an item that
could not be measured, and the total that says so, in Light and Dark. It then
checks Measure again, Cancel of a measurement that runs, and Enter on the
button, and requires that nothing but the measurements is recorded. It runs
alone at the minimum window size.
AgentSandboxKill drives the shipped row stop authority, its observable failure,
and its stop-only dispatch. AgentSandboxMcpEnable drives the shipped listener
consent dialog through decline, confirmation, serving, and disable.
AgentOperationConsent drives synthetic Create, Execute, and Destroy requests
through the shipped per-operation dialog and records only an accepted fake operation.
OwnedStartFailure drives the same fixture with a failing start and asserts the
unknown-state status, recovery text, and disabled follow-up controls, then that
declining the unknown-outcome close keeps PodWin running with no owner release.
The finalizer then confirms that same close and requires a clean exit.
LateTermination creates and checks the same fake owner, then confirms Terminate
and waits for the confirmation timeout to expire. It requires the unknown
outcome and recovery hint before an automatic background-thread Terminated event
closes the warning bar, changes the flyout state to Stopped, and removes the
hint. A confirmed Check state must reuse that authoritative stop without
another runtime dispatch.
These scenarios are fake-only, never touch real WSL or the clipboard, and cannot be
combined with ContainerDetails or PrerequisiteRetry.
The default connected Images journey opens the image-usage flyout by keyboard,
checks its exact text, and verifies Escape restores focus to the opener.
LargeInventory serves 1,000 synthetic containers and images on every read. It
times three filters as a UIA-observed upper bound, proves the pinned headers and
column bounds, checks compact unknown image usage, and verifies that an unchanged
refresh keeps the list scroll offset, keyboard focus, and selection on Containers
and Images. With -MinimumSize, the same retention check runs at the effective
900 x 640 minimum. It starts and stops only the process it launched.
SecondInstance launches the payload twice with the fixed smoke key and requires the
second process to exit without a visible window while the first window is restored,
ready, and foreground.
MinimumSize resizes the window to the app's 900 x 640 effective minimum, visits every destination with the default fake runtime, measures the page region with the WSLc session flyout closed, and checks that the flyout fits the window when opened.
Run with Windows PowerShell in a coordinator-approved exclusive desktop slot.
.PARAMETER CommandPalette
Drives the command palette by keyboard only, using SendInput into the PodWin window this script launched after verifying it is foreground
(if Windows declines the foreground request the scenario fails instead of injecting). Ctrl+K opens the palette, typing narrows
the seven available page results, Enter navigates to Volumes, then Ctrl+K and Escape close it and restore focus to the prior element. It also checks the
hidden Compose destination and verifies that Ctrl+5 selects Environment before checking the
Pages group header, the Ctrl+1 shortcut name on the first page result, the Ctrl+3 shortcut name on the filtered Volumes result, and that Down
moves keyboard focus to the Images result after reopening. The runtime trace must stay at the
startup trace with zero dispatch. It uses the default fake runtime, passes no launch argument, and cannot be combined with other scenarios.
.PARAMETER AccessKeyTips
Uses foreground-gated SendInput and Win32 EnumWindows to press Alt, identify the process's visible access-key popup windows, and require
their rectangles to stay inside PodWin. It checks every visible destination in Light and Dark at 1280 x 800, 900 x 640, and maximized,
dismisses each set with Esc, proves the stable C, I, V, N, E, 8, and S destination access keys, and requires zero runtime dispatch.
The scenario is run again by -TitleBar after its --native-smoke-rtl launch to check the mirrored Left placement.
.PARAMETER MinimumSize
Resizes the window to the app minimum (the app clamps the request) and, on every
destination, measures the page region from the bottom of the page header (PageDescription, or an open ShellActionNotices block) to the top of the status row (the Frame is not exposed to UIA). The session controls are in the title-bar **WSLc session** flyout, so the page region is measured with the flyout closed and must exceed half the window height. The script then opens the flyout and requires its bounds to lie inside the window and its picker and Connect button to fit. With the flyout closed, it also enumerates every enabled Button, ComboBox, Edit, CheckBox, Hyperlink, ListItem, DataItem andRadioButton (toggle buttons and switches surface as Button/CheckBox) and requires each to have nonzero bounds fully inside the window and every ancestor scroll viewport (an unreadable control or an enumeration above 5000 fails),
trying ScrollItemPattern.ScrollIntoView (no focus, no input) first; every failure prints its AutomationId, Name, ControlType and rectangles. -PseudoLocale runs the same check.
It uses the default fake runtime, passes no launch
argument, and can be combined with -LargeInventory or -Volumes but not with Maximize.
.PARAMETER DialogGeometry
Resizes the window to the app minimum, then in Light and again in Dark (chosen through Settings) opens every dialog the default fake runtime
reaches without mutation consent: the command palette (Ctrl+K, SendInput only after the launched window is verified foreground), the user guide three times per theme (initial selected-item focus, 500 ms stability, Tab, Shift+Tab, and Right),
the read-only connection consent, container details on Overview, Inspect, and Logs, View logs, and image details on all five tabs
(opened from the smoke row, with one image-inspect trace per open). Owned-session dialogs are measured by the OwnedSession, ImagePull and OwnedStartFailure scenarios, which run them in the Light and Dark themes they select. For each it asserts through UIA bounds that the dialog
root lies inside the window, that the primary/close buttons and key content (text boxes, tabs, lists, buttons) are on screen and horizontally inside the dialog
content area, that container and image detail headers remain pinned through a work-area-clamped resize and return, and that the external-session Pull unavailable warning is titled, disabled, cancelable, and dispatch-free. It then closes each dialog and confirms focus returns to the opener. It also samples the dialog's left padding strip from a PrintWindow capture of the launched
window only and requires a bright background in Light and a dark one in Dark. The same captures verify that the Container details, Image details,
and user guide footer Close fill differs from the command palette's accent Primary Open fill in each theme. The runtime trace must show only the expected reads. It uses the default fake runtime,
passes no launch argument, and cannot be combined with other scenarios or Maximize.
.PARAMETER PseudoLocale
Launches the NativeSmoke payload with --native-smoke-pseudo-locale, which applies the generated qps-ploc resources (accented, about 40 percent longer, bracketed)
before any UI. At the app minimum window size it visits every destination and requires bracketed pseudo navigation item and page title names (proof the
resources loaded), then reuses the page-layout and bounds helpers so the navigation item, status row, page sentinel and key controls stay visible inside the
window, with the session panel expanded and collapsed. The runtime trace must stay at the startup trace with zero dispatch. It uses the default fake runtime
and cannot be combined with other scenarios or Maximize.
.PARAMETER TitleBar
Proves the custom title bar natively. With PodWin foreground it captures the title text region through PrintWindow and records its contrast against the title bar
background, then activates a small harness-owned WinForms window (closed afterward), requires PodWin to lose the foreground, and requires the title contrast to drop
measurably (inactive dimming) and to return when PodWin is reactivated. After a clean close it launches a second run with --native-smoke-rtl (NativeSmoke only; sets the
window content FlowDirection to RightToLeft) and requires, through UI Automation, that the back button, pane toggle, icon and title mirror in order, that none overlaps
the system caption buttons, and that the measured geometry is reported. It uses the default fake runtime and cannot be combined with other scenarios or Maximize.
.PARAMETER ExpectHighContrast
Requires the native status line to report HighContrast=True. The harness never changes high contrast or text scale; set them in Windows Settings before running. Like -ExpectDisplayScale it does not apply to -CrashPreview. Under high contrast the theme luminance and caption glyph contrast checks are skipped and reported as SKIPPED.

.PARAMETER ExpectTextScale
Requires the native TextScale to match this value within 0.01 (for example 2.0 for the 200% text size). The harness never changes high contrast or text scale; set them in Windows Settings before running. It does not apply to -CrashPreview.

.PARAMETER ExpectDisplayScale
Requires the native window's RasterizationScale (from the PageTitle ItemStatus smoke line) to match this value within 0.01. It applies to every scenario except -CrashPreview (which ignores it), and it fails right after launch, before the scenario checks, when the scale differs. Owners record title bar and caption evidence at 1.0, 1.25, 1.5, 1.75 and 2.0, for example: tools\Test-Startup.ps1 -TitleBar -ExpectDisplayScale 1.5 -EvidenceDirectory <dir>.
.PARAMETER FailureRecordPath
Names the new UTF-8 JSON file that receives a local, redacted record of a failed run (exception chain with stack traces, script stack trace, phase, the last handled or unhandled wait timeout with observations and completed payload stderr). The record includes the foreground window class and process name (possibly from another application), but no window title. Console output is unchanged apart from one constant FailureRecord line. When omitted, the record goes under %LOCALAPPDATA%\PodWin.NativeSmoke\failures. An existing file is never overwritten.
.PARAMETER PrerequisiteRetry
Opts into prerequisite failure/recovery in an already compiled NativeSmoke
payload. The argument cannot enable the fixture in a production build; the
metadata-only preflight still rejects production payloads before launch.
.PARAMETER UnknownArchitecture
Opts into the NativeSmoke-only UnsupportedArchitecture prerequisite result for an
unrecognized processor architecture.
The journey visits every runtime page, verifies no Connect or MCP Enable action,
and opens the offline Limits guide with zero runtime dispatch. It is fake-only.
.PARAMETER RightToLeft
Launches the selected NativeSmoke journey with the test-only mirrored flow
direction. It runs standalone; combined scenarios are not covered by this
smoke contract.
The test-only switch mirrors content while system caption buttons remain unmirrored.
.PARAMETER CrashPreview
Shows the NativeSmoke-only Saved or Unavailable crash dialog before WinUI
startup, captures its guidance, dismisses Saved with Cancel so Explorer never
opens, and requires the synthetic crash to exit with code 1.
.PARAMETER CrashPreviewAppearance
Seeds the crash fixture with Dark (owner-drawn dialog) or Light (TaskDialog).
.PARAMETER OwnedSession
Opts into the owned-session lifecycle fixture in an already compiled
NativeSmoke payload. The argument cannot enable the fixture in a production
build; the metadata-only preflight still rejects production payloads before
launch. Its detached read keeps the production owned-network reader coverage.
On x64 it reconnects, re-reads through the production mutation-inventory path,
then opens the unused synthetic network's Dark Delete confirmation, verifies
Cancel is the default, and requires zero network mutations. Non-x64 hosts skip
the network read and Delete step with an explicit log line.
.PARAMETER SessionSwitch
Drives Switch to PodWin session against fake-only fixtures, one process per journey. It connects to the external session,
then checks that the flyout, Networks, Images and the Pull dialog all offer the same switch. It cancels at the settings form
(Networks, Pull dialog) and at the review (Images) and requires the exact trace of the connection (no new call) and the
connection to the external session to stay. It accepts from the flyout: the review names the connection that closes and the
PodWin session and opens on Cancel, the PodWin session is created and checked while the external connection is open, and then
PodWin connects to it. The picker lists the PodWin session as the connection and the external session after it. A second launch
(--native-smoke-session-switch-connect-failure) fails the read of the PodWin session after the external connection closed. The
notice says that the connection closed and offers one action that connects again. A third launch (--native-smoke-retained-reusable)
reviews reopening a kept session that cannot be opened. The switch fails before the connection closes, and PodWin stays connected.
No journey stops, ends, or changes the external session. It cannot be combined with other scenarios or Maximize.
.PARAMETER EmptyPicker
Uses a NativeSmoke runtime with no external WSLc sessions. With -OwnedSession,
also verifies that the picker with only the connected PodWin session stays disabled and shows that session.
.PARAMETER AltF4Close
Starts without an owned session, opens and dismisses the session flyout with
Escape, then closes with SendInput Alt+F4 and requires a clean exit. It relaunches
with the owned-session fixture, drives it to Stopped, proves Alt+F4 opens the
release consent, cancels once while PodWin remains running, then accepts a
second Alt+F4 close and requires a clean exit.
.PARAMETER CloseWithDialog
Opens UserGuideDialog, ContainerDetailsDialog, ImageDetailsDialog, CommandPaletteDialog, or
ConsentDialog, then closes the window through WM_CLOSE, Alt+F4, or the UIA title-bar Close action.
-CloseDialog and -CloseDialogPath select one case or All. -CloseDialog ConsentDialog
requires -CloseDialogOwnedSession. -CloseDialogRepeatCount defaults to 1 and is set to 10
by the serialized acceptance gate. -CloseDialogOwnedSession creates an owned session before the close.
-CloseDialogFast closes before waiting for the opened dialog to become fully observable. ConsentDialog first creates a PodWin-owned session,
then opens its Terminate consent and closes PodWin while that consent is still visible. The
harness captures the fake runtime trace and proves that closing the pending consent dispatches
no new owner termination, owner release, or storage mutation.
.PARAMETER ImagePull
Drives the shipped Images pull journey against the owned-session fixture (it reuses the owned-session launch argument). It creates and observes the owner,
rediscovers and connects to the exact PodWin session, then on Images enters one synthetic reference and declines the pull confirmation with no dispatch. It confirms
the second attempt and requires the completion status, the exact fake dispatch (owned:image-pull), and, after the Refresh the status asks for, the synthetic pulled image
on screen inside the inventory list. It then pulls a synthetic failing reference (owned:image-pull-fail) and requires the single shell Operation failed notice with the exact failure message, no page failure banner, and no completion text, then pulls a synthetic cancelable reference, invokes Cancel pull, and requires the exact cancellation status (owned:image-pull-cancel). After a final Refresh neither reference may be listed. The owner is released by the normal-close consent. Fake-only; it never touches real WSL or a registry.
.PARAMETER ImagePicker
Drives the Pull image dialog against the owned-session fixture. The launch starts the dialog's lists file damaged, lets policy block Quay.io and makes this PC ARM64, all from memory: no file, registry key or network is touched, and the three registries answer from memory. It opens the dialog and checks the Safe starters list, its pills, the filter, the reading order of a row, the damaged-file notice with Start a new list, and that every one of these dispatches nothing (the exact fake trace stays as it was). It chooses a starter with Down and Enter, reviews it and declines the confirmation with no dispatch, then chooses an x64-only starter and requires the short architecture notice in the line above the buttons, not the sentence in full, and the sentence in full in the confirmation. Under Type a reference it requires the reason for an empty, an invalid and a blocked reference and the notice for a typed starter. It requires a blocked row that cannot be chosen. Under Microsoft Artifact Registry it requires that choosing it and typing ask nothing, that Search shows the first-use notice with Not now focused, that Not now asks nothing, and that Allow asks once; then it opens a repository with Enter, filters and looks up a tag, chooses one, and requires that the line above the buttons does not carry the digest, and that the review does, with the sentence of the architecture notice for a tag of another architecture. It requires the answers for no results, offline, a rate limit with the time to try again, a canceled search (Cancel search and Escape, with no retry) and a second page. Under Docker Hub it requires Look up instead of Search, the three hosts in the notice, the remaining anonymous pulls, a permission that is remembered, Take back, and a tag of another architecture. It requires that policy disables Quay.io and that leaving the choice cancels a running search. Every lookup is a lookup: entry in the exact fake trace, so the run proves that nothing asked a registry before Allow. After Start a new list it requires the focus back in the filter box, pins and unpins, confirms one synthetic pull (owned:image-pull) and requires it under Recent. In Light and Dark it requires the line above the buttons and both buttons fully visible and at least one whole row. The short notice about the architecture is in the line above the buttons, or at the top of the list when the window leaves the list less than one whole row, and it is in the line at the default window with the usual text size. Add -MinimumSize, and run it at 200 percent text size with -ExpectTextScale 2, for the 900 x 640 requirement. Fake-only.
.PARAMETER ManagedPolicy
Launches --native-smoke-managed-policy, a NativeSmoke-only fixture of an organization that turned off WSL containers. The policy key is a fake in memory (containers Blocked, the privileged policy a text value, 200 allowed registries and the first of them 253 characters long), and the fake WSLc accepts the first discovery and refuses every later call with WSLC_E_CONTAINER_DISABLED, as WSLc refuses once the policy took effect. Nothing real is read, asked or changed. The harness requires that the setup card offers Create session while WSLc accepts, although the policy says Blocked. It opens Environment and requires Managed by your organization with the exact name of each row (Blocked, Couldn't read and Allowed), a list of 200 registries that has no scroll bar of its own and continues down the page, which scrolls to its last name, the longest name wrapped inside the list, and that Copy list and Refresh say what they did and dispatch nothing, in Light and Dark. Reading the policy again must leave Create session in place. A Refresh followed by an explicit discovery must take away the line that said when Refresh read the policy, because discovery reads the policy too. That discovery is refused: the notice names the policy plainly, the first step of the setup card says first that containers are turned off, no session or storage action remains and Check again is the one action, and Check again is refused again with the same result. It needs English and runs alone or with -MinimumSize. It reads the page as UI Automation sees it at 200 percent text in 900 x 640: an element that is off screen has no rectangle, so it reads down the page a screen at a time, and a text that is taller than the viewport is read by name. Run it at 200 percent text size with -ExpectTextScale 2 and with -ExpectHighContrast. Fake-only. The -ImagePicker journey ends with a visit to Environment, where its fixture (only a list of registries is set) shows Not configured for the two switches and Allowed for the list.
.PARAMETER PullAndRun
Drives "Pull & run" against the owned-session fixture (launch argument --native-smoke-pull-and-run, which runs alone and takes no -Language, -RightToLeft or -UnknownArchitecture). It creates and connects the PodWin-owned session and checks, on the Images page, that Pull & run and Pull only are offered only for a starter that keeps running, and Review pull only for any other starter and for a typed reference; that the review of Pull only has no second step; that declining the review of step 1 pulls nothing; and that declining the form of step 2, or declining its review, keeps the image and creates nothing. Nine synthetic starters then end in their own ways: one runs and shows its link, one exits at once, one is created and cannot start, one has its ID changed before the run, one cannot be pulled, one has a pull that ends without an answer, one is pulled but is not in the list, one is pulled and its list cannot be read, and PostgreSQL needs a password that the harness types with the keyboard. Each launch must end in one banner that names what happened to the image and to the container. The exact fake trace is the oracle: owned:image-pull, owned:image-pull-fail and owned:image-pull-unknown count the pulls, and owned:run-create and owned:run-start must stay as they were for every exit before the second confirmation. The port 8080 is in use on the fixture's PC, so the forms move to 8081 and say so. Last, at the 900 x 640 minimum window, the three buttons of the dialog and the line above them must be whole and not overlap. Run it once at 100 percent text, once with -ExpectTextScale 2, and once with -ExpectHighContrast. It rejects -Maximize. Fake-only.
.PARAMETER ImageLoad
Drives the dark Load archive journey against the owned-session fixture with a fake file picker and fake staging (no real picker, disk copy or WSLc). One dialog with the steps of the load: the file, the check and the facts with the consent. It declines the dialog at its first step (nothing is read), checks a synthetic archive and cancels at the facts (the file is read and the space measured once and the file is let go of), and shows a refusal with Choose another file, an archive for another architecture (Load stays on), an archive that does not fit on the drive (the reason is the one line above the buttons and Load is off), and Stop while the file is read followed by a second check. The first button of a step is off for the double-click time of Windows after the step changed, so the journey waits for Load and reads it off only after the hold. Then it loads a synthetic archive that fails (owned:image-load-fail), one that is canceled with Cancel load (owned:image-load-cancel), and one that succeeds (owned:image-load), and requires the exact outcome text each time, one owned:image-load-cleanup per dispatched load, and one automatic inventory read per settled load. It shows the facts of an archive with a tag that the list has, and a load whose automatic read fails, with Refresh inventory that never loads again. The journey runs at the default window, at the smallest window with -MinimumSize and with -PseudoLocale, where every name that it looks for is the transformed text. Fake-only.
.PARAMETER Cleanup
Launches --native-smoke-cleanup, a fixture with one session that has something unused of every kind, and drives Clean up… on the Environment page. It requires that nothing is selected at first, that an image with two names can't be selected and says why, that volumes have their own warning and no Select all, and that Cancel removes nothing. It then selects two containers, two images and a volume, and requires a review with every exact item and the focus on Cancel. The fake lets one container run after the first removal and refuses one image, so the results must say removed, skipped and refused, and the exact fake trace must hold the four removals that were due and no other. It runs alone and rejects -Language, -RightToLeft and -UnknownArchitecture. Fake-only.
.PARAMETER ImageTag
Drives the Add a local tag journey against the owned-session fixture (--native-smoke-image-tag, which runs alone). It opens the dialog from the More button of the smoke image, and requires the review with the exact image, the exact name and the session, with Cancel in focus. The first button of the review is off for the double-click time of Windows after the step changed and then comes on: the journey looks at it right after the click and says so with a NOTE when the PC is too slow to see it. Cancel, Back, and Enter (in the name box it reviews, in the review it presses Cancel) add nothing (the exact trace of owned:image-tag stays). A name that another image has is refused beside the field with the short ID of that image; the image that has the name already reports Already tagged; a free name is added, one list read follows, and the list shows it. Docker reads docker.io/library/nginx:mine as nginx:mine, so the journey types the long spellings of a name that another image has (refused), of one that this image has (Already tagged) and of a free one (added), and requires that the review names the listed name, says so in one line, and that exactly that name goes out and appears in the list. A list that changed after the review sends nothing, and a tag whose check fails is reported as unknown and never repeated. It runs at the default window, at the smallest window with -MinimumSize and with -PseudoLocale. Fake-only.
.PARAMETER Volumes
Launches --native-smoke-volumes, a fixture that never fails an inventory read
and can run alone or with -MinimumSize or -Maximize. It connects to the fake session, opens Volumes, proves
navigation performs no read, refreshes a scrollable fake inventory, proves the
pinned headers remain aligned, selects the smoke row, and opens volume details. It verifies list and inspect commands use
the production parsers, sensitive option, label, and status values are redacted
until the explicit Reveal action, and that a reopened dialog starts redacted.
It then disconnects, verifies the list and details clear, and reconnects
without accepting a stale row before Refresh. It is fake-only and dispatches no
mutation.
.PARAMETER AgentSandboxes
Uses the populated Agent Sandboxes NativeSmoke snapshot. The scenario never
creates, copies, kills, or dispatches; it verifies the three fixed cards,
including copy-button adjacency to the container ID and no overlap with the TTL
pill or Kill Switch, in Light and Dark.
.PARAMETER SandboxDestinations
Opens the NativeSmoke-only sandbox destinations card, adds one fixed preset
through its confirmation dialog, verifies the item, removes it, and requires
the fake settings-store trace to record the confirmed add and removal.
.PARAMETER RetainedStorage
Launches the NativeSmoke-only retained sandbox storage fixture and checks the
read-only list, each Remove tag, consent (with the tag above the fields and in
the description of the primary action), exact fake dispatch, refusal, and
partial-result journey. After that journey the fake lists three more sandboxes,
and the scenario checks the selection of several, the one review of the removal of
all of them and one result for each sandbox. It rejects Maximize and any other
native-smoke fixture argument.
.PARAMETER StorageInsights
Launches the NativeSmoke-only storage fixture (a PodWin session disk of 5 GB
that can grow to 1 TB, and five fake retained sandboxes) and checks the Storage
card on the Environment page in Light and Dark. It then measures again, cancels
a measurement while it runs, and measures by keyboard. The fake records only the
measurements, and the scenario requires that no discovery, inventory read or
mutation happens. It then compacts fake disks by keyboard: a declined review, a
canceled compaction, one that gives space back, one that frees nothing, and a
disk that is in use. The fake compactor opens nothing, and the scenario requires
the exact trace after every step. It rejects Maximize and any other native-smoke
fixture argument.
.PARAMETER AgentSandboxKill
Uses two fixed Agent Sandbox cards. It verifies that leaving the focused Kill
Switch uninvoked dispatches nothing, then confirms one exact stop by keyboard.
The stopped card disappears. A second synthetic stop fails visibly, leaves its
card in place, and never dispatches Destroy.
.PARAMETER AgentSandboxMcpEnable
Uses a fresh Disabled Agent Sandboxes listener snapshot. Light declines the
per-launch enable dialog without dispatch. Dark confirms it, requires the
synthetic client configuration, requires the result line and the notice to say
that earlier configurations no longer work, and then disables the listener
again, which closes the notice. A fresh process always starts Disabled because
this fake stores no consent across launches.
.PARAMETER AgentOperationConsent
Dispatches synthetic Create, Execute, and Destroy requests through the shipped
AgentSandboxConsent and WinUiSandboxConsent path. It cancels every request,
checks the exact command and sandbox summary, requires the Destroy tag above the
fields and in the description of the primary action (and no tag on Cancel, Create
or Execute), proves Close is the safe default,
then confirms one Create and requires exactly one fake operation. No sandbox,
listener, WSLc session, or network is created.
.PARAMETER OwnedStartFailure
Opts into the owned-session fixture with a failing start in an already
compiled NativeSmoke payload. The argument cannot enable the fixture in a
production build; the metadata-only preflight still rejects production
payloads before launch.
.PARAMETER LateTermination
Opts into the owned-session fixture with a Terminated event raised on a
background thread after the default termination confirmation wait. The harness
proves the transient unknown outcome, automatic Stopped transition, cleared
recovery hint, and a dispatch-free Check state. The argument cannot enable the
fixture in a production build.
.PARAMETER RetainedReusablePlainClose
Waits for the fake retained PodWin state, then closes without opening the session
flyout. It cannot be combined with Maximize.
.PARAMETER RetainedReusableClose
Mirrors the retained-session Alt+M and Alt+F paths, cancels reconnect, then
closes immediately. It cannot be combined with Maximize.
.PARAMETER RetainedReusableSettingsClose
Runs the retained-session reconnect/cancel journey from the minimum-size Settings
page after selecting Light. It cannot be combined with Maximize.
.PARAMETER RetainedReusableCancelRaceClose
Cancels the retained-session reconnect dialog and requests close immediately,
before that operation settles. The close must be remembered, resume after the
operation settles, and exit within 10 seconds. It cannot be combined with Maximize.
.PARAMETER OffscreenPlacement
Seeds the in-memory settings of an already compiled NativeSmoke payload with a
saved window placement on a nonexistent monitor at (20000, 15000), then
asserts through Win32 that the window opens fully inside one monitor's work
area at no less than the effective minimum size (900 x 640 at the window's
DPI). It simulates a monitor change without touching display settings. The
argument cannot enable the fixture in a production build; the metadata-only
preflight still rejects production payloads before launch.
.PARAMETER LargeInventory
Opts into the 1,000-row inventory fixture in an already compiled NativeSmoke
payload. It never fails a read. The argument cannot enable the fixture in a
production build; the metadata-only preflight still rejects production
payloads before launch.
.PARAMETER LongSessionName
Opts into the NativeSmoke-only long session name fixture (a session whose
unbroken name ends in TAIL). It launches alone, at minimum window size, and
opens the Connect consent for that session without confirming it. The harness
asserts the exact value wraps at character boundaries and that TAIL stays inside
the dialog content viewport, then cancels. Any runtime read against it throws.
.PARAMETER ConsentPreview
Opts into the NativeSmoke-only consent preview fixture. It checks what the build's
channel really has. In a Store build there is one confirmation, Start at sign-in through
the Windows startup task. The harness opens it in Light and Dark, checks its labels,
values, geometry, tone and focus, and always declines, so the in-memory startup task is
never asked to enable. A Direct build is a legacy check of code that is not distributed.
Its fake update feed reports version 1.2.3 and
records only check and download calls. The harness opens the update download, restart,
and startup confirmations, checks their labels, badges, and command text, then declines
restart and startup. Only the download is confirmed. It never applies an update, never
writes the Windows Run key, and never touches Velopack or the network. It launches alone
and at minimum window size.
.PARAMETER UpdateRestart
Legacy check of code that is not distributed: the Direct updater. It runs only against a
Direct NativeSmoke build and refuses a Store build before launch. It opts into a synthetic
pending Direct update and accepts "Restart and apply".
The NativeSmoke fake records one apply-on-exit request, while the production
close and shutdown path must exit with code zero, no crash dialog, and no
remaining top-level windows. It never runs Velopack or uses the network, runs
alone, and cannot be combined with Maximize.
.PARAMETER UpdateRestartFailure
Legacy check of code that is not distributed: the Direct updater. It runs only against a
Direct NativeSmoke build and refuses a Store build before launch. It opts into the
NativeSmoke-only Direct update apply failure after an accepted
restart. The harness reaches the dark restart-failed dialog, verifies its
resource text and close button, captures it through PrintWindow when evidence
is requested, and requires a clean exit after Close. It runs alone and cannot
be combined with Maximize.
.PARAMETER ExpectChannel
Direct or Store. Fails the run when the NativeSmoke build is the other channel. Without it
the harness drives whichever channel the build compiles. Either way the harness reads the
channel from the running app (the smoke status line) and checks the footer label and the
Settings update controls against it. A Store build shows the Microsoft Store retained-storage
folder text; a Direct build shows the Direct one. Both name a new owned session PodWin.
.PARAMETER MissingGuide
Copies the already compiled NativeSmoke payload into a fresh, exclusively
acquired PodWinMissingGuide-<id> directory under the user's temporary folder,
deletes only the copy's docs\user-guide.rst, reruns the payload gate on the
copy, and launches the copy with no launch argument. In Light and Dark it opens
the user guide, requires the read-failure status inside the dialog, initial
keyboard focus on the footer Close button, and Tab and Shift+Tab stops that
stay inside the dialog and never land on the empty guide panes. It then closes
with Esc and requires focus back on the opener and no runtime dispatch. The
source payload is never modified; only the owned copy is removed afterward.
.EXAMPLE
powershell -NoProfile -File .\tools\Test-Startup.ps1 -Executable .\artifacts\native-smoke\PodWin.exe -PrerequisiteRetry -Maximize
.NOTES
The -Language parameter and Assert-LanguageResources are implemented in this script,
but they are not currently invoked by GitHub Actions or the native VM lane.
#>
[CmdletBinding(DefaultParameterSetName = 'Startup')]
# Scenario switches stay plain: add a switch for a new scenario, then add any
# allowed pair to Resolve-NativeSmokeScenario; unrelated pairs are rejected.
# Shared modifiers and scoped options belong in the resolver's exclusion list.
param(
    [Parameter(Mandatory)]
    [string] $Executable,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 30,
    [ValidatePattern('^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$')]
    [string] $Language,
    [switch] $Maximize,
    [switch] $ContainerDetails,
    [switch] $ContainerActions,
    [switch] $ContainerStart,
    [switch] $ContainerRun,
    [switch] $ContainerCopy,
    [switch] $PullAndRun,
    [switch] $ContainerShell,
    [switch] $PrerequisiteRetry,
    [switch] $UnknownArchitecture,
    [switch] $RightToLeft,
    [ValidateSet('Saved', 'Unavailable')]
    [string] $CrashPreview,
    [ValidateSet('Dark', 'Light')]
    [string] $CrashPreviewAppearance = 'Dark',
    [switch] $OwnedSession,
    [switch] $SessionSwitch,
    [switch] $EmptyPicker,
    [switch] $Events,
    [switch] $AltF4Close,
    [switch] $CloseWithDialog,
    [ValidateSet('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog', 'All')]
    [string] $CloseDialog = 'All',
    [ValidateSet('WmClose', 'AltF4', 'TitleBar', 'All')]
    [string] $CloseDialogPath = 'All',
    [ValidateRange(1, 100)]
    [int] $CloseDialogRepeatCount = 1,
    [switch] $CloseDialogOwnedSession,
    [switch] $CloseDialogFast,
    [switch] $ImagePull,
    [switch] $ImagePicker,
    [switch] $ManagedPolicy,
    [switch] $ImageTag,
    [switch] $ImageLoad,
    [switch] $Volumes,
    [switch] $ImageRemove,
    [switch] $ImagePrune,
    [switch] $AgentSandboxes,
    [switch] $SandboxDestinations,
    [switch] $RetainedStorage,
    [switch] $StorageInsights,
    [switch] $Cleanup,
    [switch] $AgentSandboxKill,
    [switch] $AgentSandboxMcpEnable,
    [switch] $AgentOperationConsent,
    [switch] $HumanTrialFull,
    [switch] $HumanTrialDecline,
    [switch] $HumanTrialBusy,
    [switch] $HumanTrialTimeout,
    [switch] $HumanTrialStop,
    [switch] $HumanTrialListenerOff,
    [switch] $HumanTrialProbes,
    [switch] $OwnedStartFailure,
    [switch] $LateTermination,
    [switch] $RetainedReusablePlainClose,
    [switch] $RetainedReusableClose,
    [switch] $RetainedReusableSettingsClose,
    [switch] $RetainedReusableCancelRaceClose,
    [switch] $LargeInventory,
    [switch] $LongSessionName,
    [switch] $SecondInstance,
    [switch] $MinimumSize,
    [switch] $CommandPalette,
    [switch] $AccessKeyTips,
    [switch] $DialogGeometry,
    [switch] $PseudoLocale,
    [switch] $OffscreenPlacement,
    [switch] $TitleBar,
    [ValidateRange(1.0, 4.0)]
    [double] $ExpectDisplayScale,
    [switch] $ExpectHighContrast,
    [ValidateRange(1.0, 4.0)]
    [double] $ExpectTextScale,
    [switch] $ConsentPreview,
    [switch] $UpdateRestart,
    [switch] $UpdateRestartFailure,
    [switch] $MissingGuide,
    [ValidateSet('Direct', 'Store')]
    [string] $ExpectChannel,
    [string] $EvidenceDirectory,
    [string] $FailureRecordPath
)

function Resolve-NativeSmokeScenario([System.Collections.IDictionary] $BoundParameters) {
    $nonScenarioParameters = @(
        'Executable', 'TimeoutSeconds', 'Language', 'Maximize', 'UnknownArchitecture', 'RightToLeft',
        'ExpectDisplayScale', 'ExpectHighContrast', 'ExpectTextScale', 'ExpectChannel', 'EvidenceDirectory',
        'FailureRecordPath',
        'CrashPreviewAppearance', 'CloseDialog', 'CloseDialogPath',
        'CloseDialogRepeatCount', 'CloseDialogOwnedSession', 'CloseDialogFast')
    $boundScenarios = @(
        $BoundParameters.Keys |
            Where-Object { $_ -notin $nonScenarioParameters } |
            Sort-Object)

    $closeOptions = @(
        'CloseDialog', 'CloseDialogPath', 'CloseDialogRepeatCount',
        'CloseDialogOwnedSession', 'CloseDialogFast')
    $boundCloseOptions = @(
        $closeOptions | Where-Object { $BoundParameters.ContainsKey($_) })
    if ($boundCloseOptions.Count -gt 0 -and
        -not $BoundParameters.ContainsKey('CloseWithDialog')) {
        throw ("-{0} requires -CloseWithDialog." -f ($boundCloseOptions -join ', -'))
    }
    if ($BoundParameters.ContainsKey('CrashPreviewAppearance') -and
        -not $BoundParameters.ContainsKey('CrashPreview')) {
        throw '-CrashPreviewAppearance requires -CrashPreview.'
    }

    $scenarioKey = $boundScenarios -join '+'
    # The app accepts --native-smoke-container-run alone, so it cannot also carry --native-smoke-unknown-architecture.
    if ($boundScenarios -contains 'ContainerRun' -and $BoundParameters.ContainsKey('UnknownArchitecture')) {
        throw 'Invalid native smoke scenario combination: -ContainerRun -UnknownArchitecture.'
    }
    foreach ($option in @('RightToLeft', 'Language')) {
        if ($boundScenarios -contains 'ContainerRun' -and $BoundParameters.ContainsKey($option)) {
            throw ("Invalid native smoke scenario combination: -ContainerRun -{0}." -f $option)
        }
    }
    # The app accepts --native-smoke-container-copy with the folder of its scenario. A language or the pseudo-locale only
    # changes the text that it shows. Another architecture and right-to-left layout are not part of this scenario.
    foreach ($option in @('UnknownArchitecture', 'RightToLeft')) {
        if ($boundScenarios -contains 'ContainerCopy' -and $BoundParameters.ContainsKey($option)) {
            throw ("Invalid native smoke scenario combination: -ContainerCopy -{0}." -f $option)
        }
    }
    # The app accepts --native-smoke-pull-and-run alone as well, and compares the English text of its dialogs.
    if ($boundScenarios -contains 'PullAndRun' -and $BoundParameters.ContainsKey('UnknownArchitecture')) {
        throw 'Invalid native smoke scenario combination: -PullAndRun -UnknownArchitecture.'
    }
    foreach ($option in @('RightToLeft', 'Language')) {
        if ($boundScenarios -contains 'PullAndRun' -and $BoundParameters.ContainsKey($option)) {
            throw ("Invalid native smoke scenario combination: -PullAndRun -{0}." -f $option)
        }
    }
    # The same holds for --native-smoke-container-shell.
    foreach ($option in @('UnknownArchitecture', 'RightToLeft', 'Language')) {
        if ($boundScenarios -contains 'ContainerShell' -and $BoundParameters.ContainsKey($option)) {
            throw ("Invalid native smoke scenario combination: -ContainerShell -{0}." -f $option)
        }
    }
    if ($boundScenarios -contains 'SandboxDestinations') {
        if ($BoundParameters.ContainsKey('UnknownArchitecture')) {
            throw 'Invalid native smoke scenario combination: -SandboxDestinations -UnknownArchitecture.'
        }
        foreach ($option in @('RightToLeft', 'Language')) {
            if ($BoundParameters.ContainsKey($option)) {
                throw ("Invalid native smoke scenario combination: -SandboxDestinations -{0}." -f $option)
            }
        }
    }
    # The app accepts --native-smoke-storage-insights alone, so no other native-smoke argument can go with it.
    if ($boundScenarios -contains 'StorageInsights') {
        foreach ($option in @('UnknownArchitecture', 'RightToLeft', 'Language')) {
            if ($BoundParameters.ContainsKey($option)) {
                throw ("Invalid native smoke scenario combination: -StorageInsights -{0}." -f $option)
            }
        }
    }
    # The same holds for --native-smoke-cleanup.
    if ($boundScenarios -contains 'Cleanup') {
        foreach ($option in @('UnknownArchitecture', 'RightToLeft', 'Language')) {
            if ($BoundParameters.ContainsKey($option)) {
                throw ("Invalid native smoke scenario combination: -Cleanup -{0}." -f $option)
            }
        }
    }
    $boundHumanTrials = @(
        $boundScenarios | Where-Object {
            $_.StartsWith('HumanTrial', [StringComparison]::Ordinal)
        })
    if ($boundHumanTrials.Count -gt 0) {
        foreach ($option in @('UnknownArchitecture', 'RightToLeft', 'Language')) {
            if ($BoundParameters.ContainsKey($option)) {
                throw ("Invalid native smoke scenario combination: -{0} -{1}." -f
                    ($boundHumanTrials -join ' -'), $option)
            }
        }
        if ($boundScenarios -contains 'SandboxDestinations') {
            throw ("Invalid native smoke scenario combination: -{0} -SandboxDestinations." -f
                ($boundHumanTrials -join ' -'))
        }
    }
    $combinedScenarios = @{
        'AgentSandboxes+MinimumSize' = 'AgentSandboxesMinimumSize'
        'LargeInventory+MinimumSize' = 'LargeInventoryMinimumSize'
        'AgentSandboxes+PseudoLocale' = 'AgentSandboxesPseudoLocale'
        'CommandPalette+PseudoLocale' = 'CommandPalettePseudoLocale'
        'ContainerActions+PseudoLocale' = 'ContainerActions'
        'ContainerCopy+PseudoLocale' = 'ContainerCopy'
        'ContainerDetails+PseudoLocale' = 'ContainerDetailsPseudoLocale'
        'EmptyPicker+OwnedSession' = 'OwnedSessionEmptyPicker'
        'ImagePull+PseudoLocale' = 'ImagePull'
        'ImagePicker+MinimumSize' = 'ImagePicker'
        'ImagePicker+PseudoLocale' = 'ImagePicker'
        'ImageLoad+MinimumSize' = 'ImageLoad'
        'ImageLoad+PseudoLocale' = 'ImageLoad'
        'ImageTag+MinimumSize' = 'ImageTag'
        'ImageTag+PseudoLocale' = 'ImageTag'
        'ManagedPolicy+MinimumSize' = 'ManagedPolicy'
        'MinimumSize+Volumes' = 'Volumes'
        'PseudoLocale+Volumes' = 'Volumes'
    }
    if ($combinedScenarios.ContainsKey($scenarioKey)) {
        return $combinedScenarios[$scenarioKey]
    }
    if ($boundScenarios.Count -eq 0) {
        return 'Startup'
    }
    if ($boundScenarios.Count -eq 1) {
        return $boundScenarios[0]
    }
    throw ("Invalid native smoke scenario combination: -{0}." -f
        ($boundScenarios -join ' -'))
}

$resolvedScenario = Resolve-NativeSmokeScenario $PSBoundParameters
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Language -ieq 'qps-ploc') { $PseudoLocale = $true }
if ($Language -and $Language -ine 'qps-ploc') {
    [xml]$projectXml = Get-Content -LiteralPath (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\src\PodWin.App\PodWin.App.csproj')).Path -Raw
    $approvedLocales = @(
        ($projectXml.SelectNodes('/Project/PropertyGroup/PodWinApprovedLocales') |
            ForEach-Object InnerText) -join ';' -split ';' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
    if ($approvedLocales -notcontains $Language) {
        throw "-Language '$Language' is not approved by PodWinApprovedLocales."
    }
}
if ($EvidenceDirectory -and -not [IO.Directory]::Exists($EvidenceDirectory)) {
    [Console]::Error.WriteLine(
        "-EvidenceDirectory '$EvidenceDirectory' does not exist; create it before running the harness.")
    exit 1
}
. (Join-Path $PSScriptRoot 'StartupDiagnostics.ps1')
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$process = $null
$window = $null
$stderr = $null
$lastWaitTimeoutDetails = $null
$secondProcess = $null
$failed = $false
$phase = 'compiled runtime preflight'
$crashPreviewDirectory = $null
$crashPreviewOwned = $false
$missingGuideDirectory = $null
$missingGuideOwned = $false
$containerCopyOwned = $false
$script:ContainerCopyRoot = $null
# Set from the running app once the shell is ready.
$script:NativeSmokeChannel = $null
# Set by a journey that puts a value on screen that must not be saved, until the value is gone (Suspend-FailureCapture).
$script:failureCaptureHold = $null
# A crash of the NativeSmoke build leaves a record in the file that this run names in PODWIN_SMOKE_CRASH_RECORD: the exception
# type, its HRESULT, message and stack. The crash dialog keeps the process alive, so without the record a run would go on and fail
# with whatever it finds next. The path is new for each run, so a record is always this run's.
$script:PodWinCrashRecordPath = $null
function Enable-PodWinCrashRecord {
    $script:PodWinCrashRecordPath = Join-Path ([IO.Path]::GetTempPath()) ('podwin-smoke-crash-{0}.txt' -f [Guid]::NewGuid().ToString('N'))
    $env:PODWIN_SMOKE_CRASH_RECORD = $script:PodWinCrashRecordPath
    # A UI thread that doesn't answer leaves the stacks of all threads beside the evidence (Write-UiThreadProbe).
    $env:PODWIN_SMOKE_HANG_DUMP = if ($EvidenceDirectory) {
        Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).ProviderPath 'hang.dmp'
    } else { $null }
}

function Remove-PodWinCrashRecord {
    $path = Get-PodWinCrashRecordPath
    if ($path) {
        try { [IO.File]::Delete($path) } catch { }
    }
    $script:PodWinCrashRecordPath = $null
    $env:PODWIN_SMOKE_CRASH_RECORD = $null
    $env:PODWIN_SMOKE_HANG_DUMP = $null
}

# Strict mode refuses a variable that was never set, so a run that did not start the record asks like this.
function Get-PodWinCrashRecordPath {
    $variable = Get-Variable -Name PodWinCrashRecordPath -Scope Script -ErrorAction SilentlyContinue
    if ($variable -and $variable.Value) { return [string] $variable.Value }
    ''
}

# The record of a crash, or nothing while the app has not crashed. A file that is not complete yet is nothing either.
function Get-PodWinCrashRecord {
    $path = Get-PodWinCrashRecordPath
    if (-not $path) { return $null }
    try {
        if (-not [IO.File]::Exists($path)) { return $null }
        $text = ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)).Trim()
    }
    catch { return $null }
    if ($text.StartsWith('NativeSmokeCrash; ', [StringComparison]::Ordinal)) { return $text }
    $null
}

# The record with the first frames of each stack: what a line of a failure has room for.
function Get-PodWinCrashSummary([string] $Record) {
    $parts = [regex]::Match(
        $Record, '^(?<head>.*?)(?:; Stack=(?<stack>.*?))?(?:; InnerStack=(?<inner>.*))?$',
        [System.Text.RegularExpressions.RegexOptions]::Singleline)
    if (-not $parts.Success -or -not $parts.Groups['stack'].Success) { return $Record }
    $frames = { param([string] $Text) ($Text -split ' \| ' | Select-Object -First 4) -join ' | ' }
    $summary = $parts.Groups['head'].Value + '; Stack=' + (& $frames $parts.Groups['stack'].Value)
    if ($parts.Groups['inner'].Success) { $summary += '; InnerStack=' + (& $frames $parts.Groups['inner'].Value) }
    $summary
}

function Assert-Running {
    $process.Refresh()
    $crash = Get-PodWinCrashRecord
    if ($crash) {
        throw "PodWin crashed during $phase. $(Get-PodWinCrashSummary $crash)"
    }
    if ($process.HasExited) {
        throw "PodWin exited during $phase (exit code $($process.ExitCode))."
    }
}

function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
    $waitDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $waitStarted = [DateTime]::UtcNow
    while ([DateTime]::UtcNow -lt $waitDeadline) {
        Assert-Running
        $probeResult = & $Condition
        if ($probeResult) { return $probeResult }
        Start-Sleep -Milliseconds 200
    }
    $windowVariable = Get-Variable window -Scope Script -ErrorAction SilentlyContinue
    $observedWindow = if ($windowVariable) { $windowVariable.Value } else { $null }
    $timeoutObservation = [ordered]@{
        ObservedElements = @()
        Truncated = $false
        TruncationReason = ''
        PopupPresent = $null
        SessionFlyoutPresent = $null
    }
    if (Get-Command Get-WaitTimeoutElements -ErrorAction SilentlyContinue) {
        try {
            $timeoutObservation = Get-WaitTimeoutElements $observedWindow
        }
        catch [System.Management.Automation.PipelineStoppedException] { throw }
        catch {
            $timeoutObservation.Truncated = $true
            $timeoutObservation.TruncationReason = 'observation unavailable'
        }
    }
    $script:lastWaitTimeoutDetails = [ordered]@{
        TimestampUtc = [DateTime]::UtcNow.ToString(
            'o', [System.Globalization.CultureInfo]::InvariantCulture)
        Description = $Description
        WatchdogPhase = if (Get-Variable lastCloseWithDialogStep -Scope Script -ErrorAction SilentlyContinue) {
            [string] $script:lastCloseWithDialogStep
        } else { 'before-start' }
        ElapsedMilliseconds = [int] ([DateTime]::UtcNow - $waitStarted).TotalMilliseconds
        WindowAvailable = $null -ne $observedWindow
        ObservedElements = @($timeoutObservation.ObservedElements)
        ObservedElementsTruncated = [bool] $timeoutObservation.Truncated
        ObservedElementsTruncationReason = [string] $timeoutObservation.TruncationReason
    }
    [Console]::Error.WriteLine("Timed out waiting for $Description during $phase.")
    throw 'Native UI assertion timed out.'
}

function Get-FilterEdit([string] $HostId, [string] $Name) {
    $filterHost = By-Id $HostId
    if (-not $filterHost) { return }
    if ($filterHost.GetSupportedPatterns() -contains [System.Windows.Automation.ValuePattern]::Pattern) {
        return $filterHost
    }
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $filterHost.FindAll([System.Windows.Automation.TreeScope]::Descendants, $editCondition) |
        Where-Object {
            $_.Current.Name -eq $Name -and
            $_.GetSupportedPatterns() -contains [System.Windows.Automation.ValuePattern]::Pattern
        } | Select-Object -First 1
}

function Test-UiElementUnavailable([System.Exception] $Exception) {
    $current = $Exception
    while ($current) {
        if ($current -is [System.Windows.Automation.ElementNotAvailableException]) { return $true }
        $current = $current.InnerException
    }
    $false
}

function Get-UiWindowProcessId([long] $WindowHandle) {
    $ownerProcessId = 0
    [void] [PodWinSmoke.ElementOwner]::GetWindowThreadProcessId(
        [System.IntPtr]::new($WindowHandle), [ref] $ownerProcessId)
    $ownerProcessId
}

function Get-UiRootElement {
    [System.Windows.Automation.AutomationElement]::RootElement
}

function Get-UiParentElement($Element) {
    [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)
}

function Get-UiFirstChildElement($Element) {
    [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetFirstChild($Element)
}

function Get-UiNextSiblingElement($Element) {
    [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetNextSibling($Element)
}

if ('PodWinSmoke.ElementOwner' -as [type]) { } else {
    Add-Type -Namespace PodWinSmoke -Name ElementOwner -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int GetClassName(
    System.IntPtr hWnd,
    System.Text.StringBuilder className,
    int maximumLength);
'@
}

function Get-UiForegroundWindowHandle {
    [PodWinSmoke.ElementOwner]::GetForegroundWindow()
}

function Get-UiWindowClassName([System.IntPtr] $WindowHandle) {
    if ($WindowHandle -eq [System.IntPtr]::Zero) { return '' }
    $className = [System.Text.StringBuilder]::new(256)
    $length = [PodWinSmoke.ElementOwner]::GetClassName(
        $WindowHandle, $className, $className.Capacity)
    if ($length -le 0) { return '' }
    $className.ToString()
}

# Mirrors RuntimeCapabilities.wslc305OnlySdkWindowsBuilds.
$wslc305OnlySdkHostBuilds = @(26100, 26200)

. (Join-Path $PSScriptRoot 'Test-Startup.UiPrimitives.ps1')

# Controls hosted in the session flyout. They resolve only while the flyout is open (see Open-SessionFlyout).
$SessionFlyoutControlIds = @(
    'SessionPicker', 'DiscoverButton', 'ConnectButton', 'SwitchSessionButton', 'DisconnectButton', 'SessionFlyoutStatusBadge',
    'SessionCapabilityText', 'SessionFlyoutGuidance', 'OwnedSessionStatusText', 'OwnedSessionRecoveryText',
    'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton', 'SwitchToPodWinSessionButton', 'CheckAgainButton',
    'ObserveOwnedSessionButton', 'TerminateOwnedSessionButton', 'RemoveEmptySessionRoot', 'RuntimeText'
)

. (Join-Path $PSScriptRoot 'Test-Startup.SessionPicker.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.SessionFlyoutFit.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ShellLayout.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.AboutSettings.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Environment.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.StorageInsights.ps1')
. (Join-Path $PSScriptRoot 'Test-Startup.Cleanup.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.RetainedBatch.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Prerequisite.ps1')

# Reconnect and Create decline with the same text, which also stays in the shell notice, so a window-wide
# name match can pass on the earlier action. Read only OwnedSessionStatusText (UIA AutomationId from x:Name).
# Resolve it after reopening the flyout because modal dialogs hide the page from tree searches.
. (Join-Path $PSScriptRoot 'Test-Startup.OwnedNetworks.ps1')

function Start-CloseWithDialogWatchdog {
    $script:lastCloseWithDialogStep = 'before-start'
    $watchdogPhaseStarted = [Diagnostics.Stopwatch]::StartNew()
    function Write-WatchdogStep([string] $Step) {
        [Console]::Error.WriteLine("STEP watchdog-$Step elapsed=$([int] $watchdogPhaseStarted.Elapsed.TotalMilliseconds)")
        [Console]::Error.Flush()
    }
    $entryPointArguments = [Environment]::GetCommandLineArgs()
    $isFileEntryPoint = $false
    for ($argumentIndex = 0; $argumentIndex -lt $entryPointArguments.Length - 1; $argumentIndex++) {
        if ($entryPointArguments[$argumentIndex] -ieq '-File') {
            $entryPointPath = [IO.Path]::GetFullPath($entryPointArguments[$argumentIndex + 1])
            $scriptPath = [IO.Path]::GetFullPath($PSCommandPath)
            $isFileEntryPoint = [StringComparer]::OrdinalIgnoreCase.Equals($entryPointPath, $scriptPath)
            break
        }
    }
    if (-not $isFileEntryPoint) {
        Write-Warning 'Close-with-dialog watchdog not armed because the smoke script is not the PowerShell -File entry point.'
        return
    }

    $dialogCount = if ($CloseDialog -ne 'All') { 1 }
    elseif ($UnknownArchitecture) { 2 }
    elseif ($CloseDialogOwnedSession) { 5 }
    else { 4 }
    $pathCount = if ($CloseDialogPath -eq 'All') { 3 } else { 1 }
    $runCount = $dialogCount * $pathCount * $CloseDialogRepeatCount
    $watchdogSeconds = [Math]::Max($TimeoutSeconds * 2, $TimeoutSeconds * ($runCount + 2))
    $script:lastCloseWithDialogStep = 'addtype'
    Write-WatchdogStep 'addtype-begin'
    if (-not ('PodWinNativeSmoke.CloseWithDialogWatchdog' -as [type])) {
        $watchdogTypeDefinition = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace PodWinNativeSmoke
{
    public sealed class CloseWithDialogWatchdog : IDisposable
    {
        private sealed class Target
        {
            internal Target(Process process, Target parent)
            {
                Process = process;
                Id = process.Id;
                StartTime = process.StartTime;
                Parent = parent;
            }

            internal Process Process;
            internal int Id;
            internal DateTime StartTime;
            internal Target Parent;
        }

        private readonly object sync = new object();
        private readonly int seconds;
        private readonly Timer timer;
        private Target current;
        private bool disposed;
        private bool expired;

        public CloseWithDialogWatchdog(Process process, int seconds)
        {
            this.seconds = seconds;
            current = new Target(process, null);
            timer = new Timer(OnElapsed, null, TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
        }

        public void SetTarget(Process process)
        {
            Target replacement = new Target(process, null);
            bool killReplacement = false;
            lock (sync)
            {
                if (disposed)
                {
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (expired)
                {
                    killReplacement = true;
                }
                else
                {
                    current = replacement;
                }
            }

            if (killReplacement)
            {
                KillProcessTree(replacement);
                throw new InvalidOperationException("The close-with-dialog watchdog expired before the replacement process could be registered.");
            }
        }

        private void OnElapsed(object state)
        {
            Target target;
            lock (sync)
            {
                if (disposed || expired)
                {
                    return;
                }

                expired = true;
                target = current;
            }

            Console.Error.WriteLine(
                "Native smoke failed: watchdog expired after " + seconds + " seconds.");
            Console.Error.Flush();
            try
            {
                if (IsCurrent(target))
                {
                    KillProcessTree(target);
                }
            }
            catch
            {
            }

            Environment.Exit(1);
        }

        private static bool IsCurrent(Target target)
        {
            try
            {
                Process process = target.Process;
                process.Refresh();
                return process.Id == target.Id &&
                    process.StartTime == target.StartTime &&
                    !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static void KillProcessTree(Target target)
        {
            MethodInfo killTree = typeof(Process).GetMethod("Kill", new[] { typeof(bool) });
            if (killTree != null)
            {
                if (IsCurrent(target))
                {
                    killTree.Invoke(target.Process, new object[] { true });
                }

                return;
            }

            List<Target> descendants = FindDescendants(target);
            for (int index = descendants.Count - 1; index >= 0; index--)
            {
                KillIfCurrent(descendants[index]);
            }

            KillIfCurrent(target);
        }

        private static List<Target> FindDescendants(Target root)
        {
            Dictionary<int, int> parents = new Dictionary<int, int>();
            IntPtr snapshot = CreateToolhelp32Snapshot(ToolhelpSnapshotProcess, 0);
            if (snapshot == new IntPtr(-1))
            {
                return new List<Target>();
            }

            try
            {
                ProcessEntry entry = new ProcessEntry
                {
                    Size = (uint)Marshal.SizeOf(typeof(ProcessEntry))
                };
                if (Process32First(snapshot, ref entry))
                {
                    do
                    {
                        parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
                    }
                    while (Process32Next(snapshot, ref entry));
                }
            }
            finally
            {
                CloseHandle(snapshot);
            }

            List<Target> descendants = new List<Target>();
            Dictionary<int, Target> targetsById = new Dictionary<int, Target>();
            targetsById.Add(root.Id, root);
            bool found;
            do
            {
                found = false;
                foreach (KeyValuePair<int, int> relation in parents)
                {
                    if (relation.Key != root.Id &&
                        !targetsById.ContainsKey(relation.Key) &&
                        targetsById.ContainsKey(relation.Value))
                    {
                        try
                        {
                            Target parent = targetsById[relation.Value];
                            Target child = new Target(Process.GetProcessById(relation.Key), parent);
                            if (child.StartTime <= parent.StartTime)
                            {
                                continue;
                            }

                            descendants.Add(child);
                            targetsById.Add(relation.Key, child);
                            found = true;
                        }
                        catch
                        {
                        }
                    }
                }
            }
            while (found);

            return descendants;
        }

        private const uint ToolhelpSnapshotProcess = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct ProcessEntry
        {
            internal uint Size;
            internal uint Usage;
            internal uint ProcessId;
            internal UIntPtr DefaultHeapId;
            internal uint ModuleId;
            internal uint Threads;
            internal uint ParentProcessId;
            internal int PriorityClassBase;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            internal string ExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private static void KillIfCurrent(Target target)
        {
            try
            {
                Process process = target.Process;
                process.Refresh();
                if (process.Id == target.Id &&
                    process.StartTime == target.StartTime &&
                    !process.HasExited &&
                    (target.Parent == null ||
                        (IsCurrent(target.Parent) &&
                            process.StartTime > target.Parent.StartTime)))
                {
                    process.Kill();
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
            }

            timer.Dispose();
        }
    }
}
'@
        Add-Type -TypeDefinition $watchdogTypeDefinition
    }
    $script:lastCloseWithDialogStep = 'addtype-end'
    Write-WatchdogStep 'addtype-end'
    $script:lastCloseWithDialogStep = 'arm-begin'
    Write-WatchdogStep 'arm-begin'
    $script:closeWithDialogWatchdog =
        [PodWinNativeSmoke.CloseWithDialogWatchdog]::new($script:process, $watchdogSeconds)
    $script:lastCloseWithDialogStep = 'arm-end'
    Write-WatchdogStep 'arm-end'
}

function Stop-CloseWithDialogWatchdog {
    if (-not $script:closeWithDialogWatchdog) { return }
    try {
        $script:closeWithDialogWatchdog.Dispose()
    }
    finally {
        $script:closeWithDialogWatchdog = $null
    }
}

. (Join-Path $PSScriptRoot 'Test-Startup.OwnedSession.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.LateTermination.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.SessionSwitch.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.SessionFlyoutState.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Images.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ImagePicker.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ManagedPolicy.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ImageLoad.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.WindowPointer.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.CrashPreviewGuide.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.AgentSandboxes.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.SandboxDestinations.ps1')
. (Join-Path $PSScriptRoot 'Test-Startup.HumanTrial.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ContainerActions.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ContainerRun.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.LogViewer.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ContainerCopy.ps1')
. (Join-Path $PSScriptRoot 'Test-Startup.PullAndRun.ps1')
. (Join-Path $PSScriptRoot 'Test-Startup.ContainerShell.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.TextFit.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ContainerDetails.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Inventory.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.MinimumSize.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.PseudoLocale.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.KeyboardPalette.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Volumes.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.LiveRegions.ps1')

$startupTrace = if ($UnknownArchitecture) {
    'gate:Discover,prerequisite:UnsupportedArchitecture'
} else {
    'gate:Discover,info'
}
$connectedTrace = "$startupTrace,gate:Inventory,info,containers,images"
$failedTrace = "$connectedTrace,gate:Inventory,info,containers-fail"

. (Join-Path $PSScriptRoot 'Test-Startup.ImageRemovePrune.ps1')

$dialogTolerance = 4.0
$dialogMargins = [System.Collections.Generic.List[double]]::new()

. (Join-Path $PSScriptRoot 'Test-Startup.DialogPrimitives.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.TitleBar.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.Channel.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.ConsentUpdate.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.UserGuide.ps1')

. (Join-Path $PSScriptRoot 'Test-Startup.DialogGeometryJourney.ps1')

$assertSelectionBesideList = {
    param([AllowNull()] [string] $Expected)
    $layout = Wait-ForUiOptional {
        try {
            $candidateList = By-Id 'ContainerInventory'
            $candidatePane = By-Id 'ContainerInspectorName'
            if (-not $candidateList -or -not $candidatePane) { return }
            $candidateListRect = $candidateList.Current.BoundingRectangle
            $candidatePaneRect = $candidatePane.Current.BoundingRectangle
            if ($candidateListRect.IsEmpty -or $candidatePaneRect.IsEmpty) { return }
            $candidateWindowHeight = $window.Current.BoundingRectangle.Height
            $candidateArrangement = $null
            $paneBesideList = ($candidatePaneRect.Left -ge $candidateListRect.Right) -or
                ($candidatePaneRect.Right -le $candidateListRect.Left)
            if ($paneBesideList -and
                $candidatePaneRect.Top -lt $candidateListRect.Top + $candidateListRect.Height / 2) {
                $candidateArrangement = 'Wide'
            }
            elseif ($candidatePaneRect.Top -ge $candidateListRect.Bottom -and
                $candidatePaneRect.Top -lt $candidateListRect.Bottom + 0.15 * $candidateWindowHeight) {
                $candidateArrangement = 'Narrow'
            }
            if (-not $Expected -or $candidateArrangement -eq $Expected) {
                [pscustomobject]@{
                    List = $candidateList; Pane = $candidatePane
                    ListRect = $candidateListRect; PaneRect = $candidatePaneRect
                    Arrangement = $candidateArrangement
                }
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] {
            return
        }
    } 5000
    if (-not $layout) {
        $listRect = [System.Windows.Rect]::Empty
        $paneRect = [System.Windows.Rect]::Empty
        try {
            $list = By-Id 'ContainerInventory'
            $pane = By-Id 'ContainerInspectorName'
            if ($list) { $listRect = $list.Current.BoundingRectangle }
            if ($pane) { $paneRect = $pane.Current.BoundingRectangle }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
        [Console]::Error.WriteLine("SelectionPaneArrangementFailed; Expected=$Expected; List=$listRect; Pane=$paneRect")
        throw "The container selection pane must settle $Expected beside the container inventory."
    }
    $list = $layout.List
    $listRect = $layout.ListRect
    $paneRect = $layout.PaneRect
    $arrangement = $layout.Arrangement
    if ($Expected -and $arrangement -ne $Expected) {
        throw "The container selection pane must sit $Expected beside the container inventory."
    }
    $null = Wait-ForUi { By-Id 'ContainerInspectorName' } 'one selected container'
    if (By-Id 'ContainerSelectionCount') {
        throw 'ContainerSelectionCount must stay absent for a single selection.'
    }
    # Single selection shows the inspector snapshot; the multi-select summary stays collapsed.
    $ids = @('ContainerClearSelection', 'ContainerInspectorName', 'ContainerInspectorId', 'ContainerInspectorCopyId',
        'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerInspectorLoadHint')
    if ($arrangement -eq 'Wide') { $ids += 'ContainerSelectionHeading' }
    if (By-Id 'ContainerSelectionTarget') {
        throw 'ContainerSelectionTarget must stay absent for the inspector snapshot.'
    }
    foreach ($id in $ids) {
        $null = Wait-InViewport ([scriptblock]::Create("By-Id '$id'")) $id
    }
    foreach ($id in 'ContainerCopyIds', 'ContainerSelectionDetails') {
        $multi = By-Id $id
        if ($multi -and -not $multi.Current.IsOffscreen) { throw "$id is multi-select only and must not show for a single selection." }
    }
    if (($MinimumSize -or $DialogGeometry) -and $arrangement -eq 'Narrow') {
        $scale = Get-NativeScale
        if ($scale.Text -ge 2) {
            $inspectorViewport = Wait-ForUi { By-Id 'ContainerSelectionViewport' } 'the Text200 narrow selection viewport'
            # The checks above scrolled to the pane's last item. An element that is scrolled away has no bounds.
            $inspectorTopElement = Wait-InViewport { By-Id 'ContainerInspectorId' } 'the Text200 narrow container inspector top row'
            $viewportRect = $inspectorViewport.Current.BoundingRectangle
            $inspectorTopRect = $inspectorTopElement.Current.BoundingRectangle
            $visibleTop = [Math]::Max($viewportRect.Top, $inspectorTopRect.Top)
            $visibleBottom = $viewportRect.Bottom
            $inspectorHeight = [Math]::Max(0, $visibleBottom - $visibleTop) / $scale.Rasterization
            if ($inspectorHeight -lt 96) {
                throw ('The visible Text200 narrow ContainerInspector is {0:F1} DIP; required at least 96 DIP.' -f
                    $inspectorHeight)
            }
            Write-Host ('MEASURED: Text200 narrow container inspector visible height={0:F1} DIP required=96 DIP' -f
                $inspectorHeight)
        }
    }
    if ($arrangement -eq 'Wide') {
        # The pane shares the list's star row; details must scroll inside the pane rather than be clipped by the row.
        $viewport = Wait-ForUi { By-Id 'ContainerSelectionViewport' } 'the wide selection details viewport'
        $viewportRect = $viewport.Current.BoundingRectangle
        $metrics = [regex]::Match(
            (Get-UiDiagnosticItemStatus), 'ContainerSelectionViewport:[^|;]*').Value
        Write-Host "MEASURED: wide selection viewport bottom=$($viewportRect.Bottom) list bottom=$($listRect.Bottom) $metrics"
        if ($viewportRect.Height -le 0 -or $viewportRect.Bottom -gt $listRect.Bottom + 2) {
            [Console]::Error.WriteLine("SelectionDetailsClipped; List=$listRect; Viewport=$viewportRect; $metrics")
            throw 'The wide selection details extend past the content row instead of scrolling inside the pane.'
        }
    }
    Write-Host ('MEASURED: selection pane arrangement={0} list={1:F0}x{2:F0} pane={3:F0}x{4:F0}' -f
        $arrangement, $listRect.Width, $listRect.Height, $paneRect.Width, $paneRect.Height)
    $arrangement
}

try {
    $path = (Resolve-Path -LiteralPath $Executable).Path
    $crashPreviewDirectory = Join-Path (Split-Path -Parent $path) 'NativeSmokeCrashPreview'
    $payloadReport = @(& (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path (Split-Path -Parent $path) 'PodWin.dll') -Mode NativeSmoke)
    $payloadReport | ForEach-Object { Write-Host $_ }
    $payloadChannel = Get-PayloadChannel $payloadReport
    Assert-ScenarioSupportsChannel $payloadChannel
    if ($CrashPreview -and $Maximize) { throw 'CrashPreview cannot be combined with Maximize.' }
    if ($MinimumSize -and $Maximize) { throw 'MinimumSize cannot be combined with Maximize.' }
    if ($DialogGeometry -and $Maximize) { throw 'DialogGeometry cannot be combined with Maximize.' }
    if ($AccessKeyTips -and $Maximize) { throw 'AccessKeyTips cannot be combined with Maximize.' }
    if ($LongSessionName -and $Maximize) { throw 'LongSessionName cannot be combined with Maximize.' }
    if ($ContainerRun -and $Maximize) { throw 'ContainerRun cannot be combined with Maximize.' }
    if ($PullAndRun -and $Maximize) { throw 'PullAndRun cannot be combined with Maximize.' }
    if ($PseudoLocale -and $Maximize) { throw 'PseudoLocale cannot be combined with Maximize.' }
    if ($PseudoLocale -and $Language -and $Language -ine 'qps-ploc') {
        throw 'PseudoLocale cannot be combined with a non-qps-ploc -Language override.'
    }
    if ($TitleBar -and $Maximize) { throw 'TitleBar cannot be combined with Maximize.' }
    if ($ConsentPreview -and $Maximize) { throw 'ConsentPreview cannot be combined with Maximize.' }
    if ($UpdateRestart -and $Maximize) { throw 'UpdateRestart cannot be combined with Maximize.' }
    if ($UpdateRestartFailure -and $Maximize) { throw 'UpdateRestartFailure cannot be combined with Maximize.' }
    if ($MissingGuide -and $Maximize) { throw 'MissingGuide cannot be combined with Maximize.' }
    if ($AgentSandboxes -and $Maximize) { throw 'AgentSandboxes cannot be combined with Maximize.' }
    if ($AgentSandboxKill -and $Maximize) { throw 'AgentSandboxKill cannot be combined with Maximize.' }
    if ($AgentSandboxMcpEnable -and $Maximize) { throw 'AgentSandboxMcpEnable cannot be combined with Maximize.' }
    if ($AgentOperationConsent -and $Maximize) { throw 'AgentOperationConsent cannot be combined with Maximize.' }
    if ($RetainedStorage -and $Maximize) { throw 'RetainedStorage cannot be combined with Maximize.' }
    if ($StorageInsights -and $Maximize) { throw 'StorageInsights cannot be combined with Maximize.' }
    if ($SessionSwitch -and $Maximize) { throw 'SessionSwitch cannot be combined with Maximize.' }
    if ($RetainedReusablePlainClose -and $Maximize) { throw 'RetainedReusablePlainClose cannot be combined with Maximize.' }
    if ($RetainedReusableClose -and $Maximize) { throw 'RetainedReusableClose cannot be combined with Maximize.' }
    if ($RetainedReusableSettingsClose -and $Maximize) { throw 'RetainedReusableSettingsClose cannot be combined with Maximize.' }
    if ($RetainedReusableCancelRaceClose -and $Maximize) { throw 'RetainedReusableCancelRaceClose cannot be combined with Maximize.' }
    if ($AltF4Close -and $Maximize) { throw 'AltF4Close cannot be combined with Maximize.' }
    if ($CloseWithDialog -and $Maximize) { throw 'CloseWithDialog cannot be combined with Maximize.' }
    if ($CrashPreview) {
        if (Acquire-CrashPreviewFixture $crashPreviewDirectory) { $crashPreviewOwned = $true }
        [IO.File]::WriteAllText(
            (Join-Path $crashPreviewDirectory 'settings.json'),
            ('{{"SchemaVersion":2,"Appearance":"{0}"}}' -f $CrashPreviewAppearance),
            [Text.UTF8Encoding]::new($false))
    }
    if ($MissingGuide) {
        $phase = 'missing guide payload'
        $path = New-MissingGuidePayload $path
    }
    if ($ContainerCopy) {
        $phase = 'container copy fixture'
        $script:ContainerCopyRoot = New-ContainerCopyFixture
        $containerCopyOwned = $true
    }
    $phase = 'launch'
    # The crash preview crashes on purpose and expects its dialog, so only the other runs ask for a record.
    if (-not $CrashPreview) { Enable-PodWinCrashRecord }
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    Set-HumanTrialLaunchArgument $startInfo $resolvedScenario
    if ($PrerequisiteRetry) { $startInfo.Arguments = '--native-smoke-prerequisite-retry' }
    if ($UnknownArchitecture) { $startInfo.Arguments = '--native-smoke-unknown-architecture' }
    if ($OwnedSession) { $startInfo.Arguments = '--native-smoke-owned-session' }
    if ($SessionSwitch) { $startInfo.Arguments = '--native-smoke-session-switch' }
    if ($EmptyPicker) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-empty-picker').Trim()
    }
    if ($Events) { $startInfo.Arguments = '--native-smoke-events' }
    if ($ImagePull) { $startInfo.Arguments = '--native-smoke-owned-session' }
    if ($ImagePicker) { $startInfo.Arguments = '--native-smoke-owned-session --native-smoke-image-picker' }
    if ($ManagedPolicy) { $startInfo.Arguments = '--native-smoke-managed-policy' }
    if ($resolvedScenario -eq 'ImageTag') { $startInfo.Arguments = '--native-smoke-image-tag' }
    if ($resolvedScenario -eq 'ImageLoad') { $startInfo.Arguments = '--native-smoke-image-load' }
    if ($AgentSandboxes) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-populated' }
    if ($AgentSandboxKill) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-kill' }
    if ($AgentSandboxMcpEnable) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-mcp-enable' }
    if ($AgentOperationConsent) { $startInfo.Arguments = '--native-smoke-agent-operation-consent' }
    if ($RetainedStorage) { $startInfo.Arguments = '--native-smoke-retained-sandbox-storage' }
    if ($StorageInsights) { $startInfo.Arguments = '--native-smoke-storage-insights' }
    if ($Cleanup) { $startInfo.Arguments = '--native-smoke-cleanup' }
    if ($OwnedStartFailure) { $startInfo.Arguments = '--native-smoke-owned-start-failure' }
    if ($LateTermination) { $startInfo.Arguments = '--native-smoke-late-termination' }
    if ($RetainedReusablePlainClose -or $RetainedReusableClose -or $RetainedReusableSettingsClose -or $RetainedReusableCancelRaceClose) { $startInfo.Arguments = '--native-smoke-retained-reusable' }
    if ($LargeInventory) { $startInfo.Arguments = '--native-smoke-large-inventory' }
    if ($ContainerActions) { $startInfo.Arguments = '--native-smoke-container-actions' }
    if ($ContainerDetails -and -not $PseudoLocale) { $startInfo.Arguments = '--native-smoke-container-health' }
    if ($ContainerStart) { $startInfo.Arguments = '--native-smoke-container-start' }
    if ($ContainerRun) { $startInfo.Arguments = '--native-smoke-container-run' }
    if ($ContainerCopy) {
        $startInfo.Arguments = '--native-smoke-container-copy "--native-smoke-copy-root=' + $script:ContainerCopyRoot + '"'
    }
    if ($PullAndRun) { $startInfo.Arguments = '--native-smoke-pull-and-run' }
    if ($ContainerShell) { $startInfo.Arguments = '--native-smoke-container-shell' }
    if ($Volumes) { $startInfo.Arguments = '--native-smoke-volumes' }
    if ($ImageRemove) { $startInfo.Arguments = '--native-smoke-image-remove' }
    if ($ImagePrune) { $startInfo.Arguments = '--native-smoke-image-prune' }
    if ($SandboxDestinations) { $startInfo.Arguments = '--native-smoke-sandbox-destinations' }
    if ($LongSessionName) { $startInfo.Arguments = '--native-smoke-long-session-name' }
    if ($SecondInstance) { $startInfo.Arguments = '--native-smoke-single-instance' }
    if ($PseudoLocale -and -not $UnknownArchitecture) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-pseudo-locale').Trim()
    }
    if ($PseudoLocale -and $UnknownArchitecture) {
        $startInfo.Arguments = '--native-smoke-unknown-architecture --native-smoke-pseudo-locale'
    }
    if ($RightToLeft -and $TitleBar) {
        Write-Host 'NOTE: -RightToLeft is combined with -TitleBar; TitleBar runs its own right-to-left phase.'
    }
    if ($Language) {
        $startInfo.Arguments = ($startInfo.Arguments +
            " --native-smoke-language=$Language").Trim()
    }
    if ($RightToLeft -and -not $TitleBar) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-rtl').Trim()
    }
    if ($OffscreenPlacement) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-offscreen-placement').Trim()
    }
    if ($ConsentPreview) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-consent-preview').Trim()
    }
    if ($UpdateRestart) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart').Trim()
    }
    if ($UpdateRestartFailure) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart-failure').Trim()
    }
    if ($CrashPreview) {
        $startInfo.Arguments = ($startInfo.Arguments +
            " --native-smoke-crash-preview=$($CrashPreview.ToLowerInvariant())").Trim()
    }
    if ($CloseDialogOwnedSession) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-owned-session').Trim()
    }
    if ($CloseWithDialog) { $script:closeWithDialogArguments = $startInfo.Arguments }
    $process = Invoke-StartupProcess $startInfo
    $stderr = $process.StandardError.ReadToEndAsync()
    Write-Host "Started PodWin PID $($process.Id): $path"
    if ($CloseWithDialog) { Start-CloseWithDialogWatchdog }

    $window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the native window'
    if ($CrashPreview) {
        $phase = 'crash preview'
        Assert-CrashPreview
        return
    }
    $phase = 'initial shell readiness'
    $null = Wait-ForInitialShellReadiness
    $phase = 'distribution channel'
    Confirm-NativeSmokeChannel $payloadChannel
    if ($Language) { Assert-LanguageResources $Language }
    Save-DetailsScreenshot '001-environment'
    $phase = 'environment'
    $scale = Get-NativeScale
    $script:highContrast = $scale.HighContrast -eq $true
    Write-Host ('MEASURED: environment HighContrast={0} TextScale={1} RasterizationScale={2}' -f `
        $(if ($null -eq $scale.HighContrast) { 'unreported' } else { $scale.HighContrast }), $scale.TextText, $scale.RasterizationText)
    if ($PSBoundParameters.ContainsKey('ExpectTextScale')) {
        if ([Math]::Abs($scale.Text - $ExpectTextScale) -gt 0.01) {
            throw "Native TextScale $($scale.TextText) does not match -ExpectTextScale $ExpectTextScale."
        }
        Write-Host "PASS: native TextScale $($scale.TextText) matches -ExpectTextScale $ExpectTextScale."
    }
    if ($ExpectHighContrast) {
        if ($scale.HighContrast -ne $true) { throw 'Native HighContrast is not True (or not reported) but -ExpectHighContrast was passed.' }
        Write-Host 'PASS: native HighContrast is True as required by -ExpectHighContrast.'
    }
    if ($PSBoundParameters.ContainsKey('ExpectDisplayScale')) {
        $phase = 'display scale'
        if ([Math]::Abs($scale.Rasterization - $ExpectDisplayScale) -gt 0.01) {
            throw "Native RasterizationScale $($scale.RasterizationText) does not match -ExpectDisplayScale $ExpectDisplayScale."
        }
        Write-Host "PASS: native RasterizationScale $($scale.RasterizationText) matches -ExpectDisplayScale $ExpectDisplayScale."
    }
    $displayScenario = if ($LargeInventory) {
        'LargeInventory'
    }
    elseif ($ContainerDetails) {
        'ContainerDetails'
    }
    elseif ($ContainerActions -or $ContainerStart) {
        'ContainerDetails'
    }
    elseif ($resolvedScenario -eq 'Startup') {
        if ($Maximize) { 'Maximize' } else { 'Default' }
    }
    if ($displayScenario) {
        $phase = 'display preflight'
        Assert-MinimumDisplay $displayScenario $scale.Rasterization $process.MainWindowHandle
    }
    if ($Maximize) {
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).
            SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
    }
    if ($MinimumSize -or $DialogGeometry -or $PseudoLocale -or $LongSessionName -or $UnknownArchitecture) { Set-MinimumWindow }
    if ($RetainedStorage -or $SandboxDestinations) { Set-MinimumWindow }
    # The first request of the agent opens its dialog while PodWin starts.
    if ($AgentOperationConsent) { Set-MinimumWindow -UnderDialog }
    if ($StorageInsights) { Set-MinimumWindow }
    Write-Host "Maximize=$Maximize; Native window bounds: $($window.Current.BoundingRectangle)"
    if ($Maximize) {
        $null = Wait-ForUi { By-Id 'Restore' } 'the maximized caption state'
        Assert-TitleBarCaptionAlignment 'maximized'
    }

    $phase = 'gated startup discovery'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: startup ran the fake Discover gate before info; zero inventory reads."
    # With large text the minimum window closes the navigation pane, and its footer with it.
    if ($resolvedScenario -eq 'Startup' -and -not $UnknownArchitecture) {
        $phase = 'channel footer'
        Assert-PaneFooterChannel
    }

    if ($EmptyPicker) {
        $phase = 'disconnected empty session picker'
        Assert-EmptySessionPicker 'Disconnected with no external sessions'
        Assert-SessionFlyoutButtonTexts 'Disconnected with no external sessions'
        Save-DetailsScreenshot 'session-flyout-button-texts'
        Close-SessionFlyout
        # The guide isn't localized, but the text that says how many topics it has is.
        if ($Language) {
            $phase = 'user guide topics in another language'
            Open-AboutUserGuide
            Assert-UserGuideTopicWhole -Last
            Save-DetailsScreenshot 'user-guide-topics'
            Close-Dialog 'User guide' 'AboutUserGuideLink'
            Close-AboutUserGuide
        }
    }

    if ($EmptyPicker -and -not $OwnedSession) {
        $phase = 'disconnected empty-picker journey complete'
        return
    }

    if ($RetainedReusablePlainClose) {
        $phase = 'retained reusable plain close'
        Assert-RetainedReusableClose 'Plain'
        return
    }

    if ($RetainedReusableClose) {
        $phase = 'retained reusable Alt+F close'
        Assert-RetainedReusableClose 'AltF'
        return
    }

    if ($RetainedReusableSettingsClose) {
        $phase = 'retained reusable Settings close'
        Assert-RetainedReusableClose 'Settings'
        return
    }

    if ($RetainedReusableCancelRaceClose) {
        $phase = 'retained reusable cancel-race close'
        Assert-RetainedReusableClose 'CancelRace'
        return
    }

    if ($CloseWithDialog) {
        $phase = 'close with active ContentDialog'
        Assert-CloseWithDialogJourney
        return
    }

    if ($AltF4Close) {
        $phase = 'Alt+F4 close journeys'
        Assert-AltF4CloseJourney
        return
    }

    if ($PrerequisiteRetry) {
        $phase = 'prerequisite failure and retry'
        Assert-PrerequisiteRetry
        return
    }

    if ($UnknownArchitecture -and -not $MissingGuide) {
        $phase = 'Unrecognized architecture unavailable journey'
        Assert-UnknownArchitectureJourney
        return
    }

    if ($OwnedSession) {
        $phase = 'owned-session lifecycle journey'
        Assert-OwnedSessionJourney
        return
    }

    if ($SessionSwitch) {
        $phase = 'session switch journey'
        Assert-SessionSwitchJourney
        return
    }

    if ($Events) {
        $phase = 'owned-session event watch journey'
        Assert-EventsJourney
        return
    }

    if ($OwnedStartFailure) {
        $phase = 'owned-session start failure'
        Assert-OwnedStartFailure
        return
    }

    if ($LateTermination) {
        $phase = 'owned-session late termination'
        Assert-LateTermination
        return
    }

    if ($ImagePull) {
        $phase = 'owned image pull journey'
        Assert-ImagePullJourney
        return
    }

    if ($ImagePicker) {
        $phase = 'pull image dialog journey'
        Assert-ImagePickerJourney
        return
    }

    if ($ManagedPolicy) {
        $phase = 'managed by your organization journey'
        Assert-ManagedPolicyJourney
        return
    }

    if ($resolvedScenario -eq 'ImageLoad') {
        $phase = 'owned image load journey'
        Assert-ImageLoadJourney
        return
    }

    if ($resolvedScenario -eq 'ImageTag') {
        $phase = 'owned image tag journey'
        Assert-ImageTagJourney
        return
    }

    if ($Volumes) {
        $phase = 'read-only volume inventory and details'
        Assert-VolumesJourney
        return
    }

    if ($Cleanup) {
        $phase = 'cleanup of unused containers, images and volumes'
        Assert-CleanupJourney
        return
    }

    if ($ImageRemove) {
        $phase = 'specific image remove consent'
        Assert-ImageRemoveJourney
        return
    }

    if ($ImagePrune) {
        $phase = 'exact image prune consent'
        Assert-ImagePruneJourney
        return
    }

    if ($AgentSandboxes) {
        $phase = 'populated Agent Sandboxes keyboard journey'
        Assert-AgentSandboxesJourney
        return
    }

    if ($SandboxDestinations) {
        $phase = 'sandbox destinations consent journey'
        Assert-SandboxDestinationsJourney
        return
    }

    if ($RetainedStorage) {
        $phase = 'retained sandbox storage consent journey'
        Assert-RetainedStorageJourney
        return
    }

    if ($StorageInsights) {
        $phase = 'storage insights journey'
        Assert-StorageInsightsJourney
        return
    }

    if ($AgentSandboxKill) {
        $phase = 'Agent Sandbox Kill Switch action journey'
        Assert-AgentSandboxKillJourney
        return
    }

    if ($AgentSandboxMcpEnable) {
        $phase = 'Agent Sandboxes MCP enable consent journey'
        Assert-AgentSandboxMcpEnableJourney
        return
    }

    if ($AgentOperationConsent) {
        $phase = 'Agent sandbox operation consent journey'
        Assert-AgentOperationConsentJourney -SmallestWindow
        return
    }

    if (Test-HumanTrialScenario $resolvedScenario) {
        $phase = 'human sandbox trial journey'
        Assert-HumanSandboxTrialJourney $resolvedScenario
        return
    }

    if ($LargeInventory) {
        $phase = 'large inventory'
        Assert-LargeInventory
        return
    }

    if ($LongSessionName) {
        $phase = 'long session name wrap'
        Assert-LongSessionName
        return
    }

    if ($SecondInstance) {
        $phase = 'second launch redirection'
        Assert-SecondInstance
        return
    }

    if ($OffscreenPlacement) {
        $phase = 'off-screen saved placement'
        Assert-OffscreenPlacement
        return
    }

    if ($TitleBar) {
        $phase = 'title bar dimming and right-to-left'
        Assert-TitleBarJourney
        return
    }

    if ($ConsentPreview) {
        $phase = 'channel consent preview'
        if ($script:NativeSmokeChannel -eq 'Store') { Assert-StoreConsentPreviewJourney }
        else { Assert-ConsentPreviewJourney }
        return
    }

    if ($UpdateRestart) {
        $phase = 'accepted Direct update restart'
        Assert-UpdateRestartJourney
        return
    }

    if ($UpdateRestartFailure) {
        $phase = 'Direct update restart failure dialog'
        Assert-UpdateRestartFailureJourney
        return
    }

    if ($AccessKeyTips) {
        $phase = 'access-key tip bounds and navigation'
        Assert-AccessKeyTipsJourney
        return
    }

    if ($CommandPalette) {
        $phase = 'command palette keyboard journey'
        if ($PseudoLocale) {
            Assert-CommandPalettePseudoLocale
            return
        }
        Assert-CommandPalette
        return
    }

    if ($DialogGeometry) {
        $phase = 'dialog geometry and theme'
        Assert-DialogGeometryJourney
        return
    }

    if ($ContainerDetails) {
        $phase = 'synthetic container details'
        if ($PseudoLocale) { Assert-PseudoLocaleContainerDetails }
        elseif ($Language) { Assert-ContainerDetailsInLanguage }
        else { Assert-ContainerDetails }
        return
    }

    if ($ContainerActions) {
        $phase = 'synthetic container actions'
        Assert-ContainerActions
        return
    }
    if ($ContainerStart) {
        $phase = 'synthetic container start'
        Assert-ContainerStart
        return
    }
    if ($ContainerRun) {
        $phase = 'synthetic log viewer'
        Assert-LogViewer
        $phase = 'synthetic container run'
        Assert-ContainerRun
        $phase = 'synthetic log viewer from a failed Run'
        Assert-LogViewerFromRun
        return
    }
    if ($ContainerCopy) {
        $phase = 'synthetic container copy'
        Assert-ContainerCopy
        return
    }
    if ($PullAndRun) {
        $phase = 'synthetic pull and run'
        Assert-PullAndRunJourney
        return
    }
    if ($ContainerShell) {
        $phase = 'synthetic container shell'
        Assert-ContainerShell
        return
    }

    if ($MissingGuide) {
        $phase = 'missing user guide'
        Assert-MissingGuideJourney
        return
    }

    # All interactions below require the compiled fake boundary checked before launch.
    $destinations = [ordered]@{
        Containers = 'ContainersPageReady'
        Images = 'ImagesPageReady'
        Volumes = 'VolumesPageReady'
        Networks = 'NetworksPageReady'
        Environment = 'EnvironmentPageReady'
        AgentSandboxes = 'AgentSandboxesPageReady'
        Settings = 'SettingsAppearancePicker'
    }
    $destinationLabels = @{ AgentSandboxes = 'Agent Sandboxes' }
    $composeNavigation = Wait-ForUiOptional { By-Id 'NavigateCompose' } 1000
    if ($composeNavigation) {
        throw 'NavigateCompose must be absent when the Compose capability is unavailable.'
    }
    Write-Host 'PASS: the Compose navigation destination is absent.'
    if ($PseudoLocale) {
        $phase = 'pseudo-localized layout'
        Assert-PseudoLocaleJourney $destinations $destinationLabels
        return
    }
    foreach ($destination in $destinations.Keys) {
        $label = if ($destinationLabels.ContainsKey($destination)) { $destinationLabels[$destination] } else { $destination }
        $phase = "navigation to $destination"
        $item = Wait-ForUi {
            Find-Element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) "Navigate$destination"
        } "the $destination navigation item"
        $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $selection.Select()

        try {
            $null = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $item.Current.Name -eq $label -and $selection.Current.IsSelected -and
                    $title -and $title.Current.Name -eq $label -and
                    (By-Id $destinations[$destination])
            } "the $destination title and ready page"
            $content = Wait-VisiblePageContent $destination $destinations[$destination] `
                "the $destination title and visible page content"
            Assert-VisibleBounds $content $window.Current.BoundingRectangle "$destination page sentinel"
            Assert-InventoryHeaderHidden $destination
            if ($Maximize) {
                $title = Wait-ForUi { By-Id 'PageTitle' } "$destination maximized PageTitle"
                $description = Wait-ForUi { By-Id 'PageDescription' } "$destination maximized first-content PageDescription"
                $scale = Get-NativeScale
                $verticalTitleToDescriptionGapDip = ($description.Current.BoundingRectangle.Top -
                    $title.Current.BoundingRectangle.Bottom) / $scale.Rasterization
                $expectedSmallSpacingDip = 8.0
                $gapToleranceDip = 2.0
                if ([Math]::Abs($verticalTitleToDescriptionGapDip - $expectedSmallSpacingDip) -gt $gapToleranceDip) {
                    throw "$destination maximized vertical PageTitle-to-PageDescription gap $verticalTitleToDescriptionGapDip DIP is outside the 8 ±2 DIP token range."
                }
                Write-Host ('MEASURED: {0} maximize vertical PageTitle-to-PageDescription gap={1:F1} DIP; expected=8 DIP; tolerance=±2 DIP; PASS' -f
                    $destination, $verticalTitleToDescriptionGapDip)
            }
            $disconnectedToolbarIds = switch ($destination) {
                'Containers' { @('ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') }
                'Images' { @('ImagesSearch', 'ImagesRefreshButton', 'ImagesSort', 'ImagesDangling') }
                'Volumes' { @('VolumesSearch', 'VolumesSort', 'VolumesRefreshButton', 'VolumesCreateButton', 'VolumesDetails') }
                'Networks' { @('NetworksSearch', 'NetworksSort', 'NetworksRead') }
                default { @() }
            }
            foreach ($toolbarId in $disconnectedToolbarIds) {
                if (By-Id $toolbarId) {
                    throw "Disconnected $destination exposed toolbar control $toolbarId."
                }
            }
            if ($destination -eq 'Containers') {
                $setupCard = Wait-ForUi {
                    $card = By-Id 'FirstRunSetupCard'
                    if ($card) { $card }
                    elseif ((By-Id 'ContainerInventory') -or (By-Id 'ContainersEmptyStateTitle')) { 'none' }
                } 'Containers setup card or inventory/empty state'
                if ($setupCard -ne 'none') {
                    Assert-VisibleBounds $setupCard $window.Current.BoundingRectangle 'first-run setup card'
                    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the first-run setup card hidden the Containers connect empty state'
                    Write-Host "PASS: the first-run setup card is the single Containers CTA; the connect empty state is hidden."
                    if ($MinimumSize -and $EvidenceDirectory) {
                        Save-DetailsScreenshot 'containers-first-run-minimum-size'
                    }
                    if ($MinimumSize) {
                        $firstFocusable = $null
                        try {
                            $focusableCandidates = @($setupCard.FindAll(
                                [System.Windows.Automation.TreeScope]::Descendants,
                                [System.Windows.Automation.Condition]::TrueCondition))
                            foreach ($candidate in $focusableCandidates) {
                                try {
                                    if ($candidate.Current.IsEnabled -and
                                        $candidate.Current.IsKeyboardFocusable) {
                                        $firstFocusable = $candidate
                                        break
                                    }
                                }
                                catch [System.Windows.Automation.ElementNotAvailableException] { }
                            }
                        }
                        catch [System.Windows.Automation.ElementNotAvailableException] { }
                        if (-not $firstFocusable) {
                            throw 'First-run card keyboard reachability failed: no first focusable control was found under FirstRunSetupCard.'
                        }

                        Initialize-KeyboardInput
                        Assert-ForegroundWindow
                        $firstFocusable.SetFocus()
                        $startingFocus = Wait-ForUi {
                            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                            if ($focused -and
                                (Test-PodWinOwnedElement $focused) -and
                                $focused.Current.HasKeyboardFocus -and
                                [System.Windows.Automation.Automation]::Compare($focused, $firstFocusable)) { $focused }
                        } 'the first-run card first focusable control'
                        $tabPath = [System.Collections.Generic.List[string]]::new()
                        $startingAutomationId = $startingFocus.Current.AutomationId
                        $startingName = $startingFocus.Current.Name
                        $tabPath.Add("Tab0:$startingAutomationId [$startingName]")

                        $createSessionReached = $false
                        for ($tabIndex = 1; $tabIndex -le 8; $tabIndex++) {
                            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                            Start-Sleep -Milliseconds 150
                            try {
                                $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                                $focusedDetails = Format-FocusedElementFailureDetails $focused
                                $tabPath.Add("Tab${tabIndex}:$focusedDetails")
                                if ($focused -and (Test-PodWinOwnedElement $focused)) {
                                    $focusedAutomationId = $focused.Current.AutomationId
                                    $focusedName = $focused.Current.Name
                                    if ($focusedAutomationId -eq 'FirstRunSessionAction' -and
                                        $focusedName -eq 'Create session') {
                                        $createSessionReached = $true
                                        break
                                    }
                                }
                            }
                            catch [System.Windows.Automation.ElementNotAvailableException] { }
                        }

                        if (-not $createSessionReached) {
                            throw "Tab reachability failed: FirstRunSessionAction (Name 'Create session') was not reached within 8 Tab presses from the first-run card's first control. Tab path=$($tabPath -join '>>')"
                        }

                        $createSessionVisible = $false
                        $createSessionBounds = [System.Windows.Rect]::Empty
                        $createSessionViewportRect = [System.Windows.Rect]::Empty
                        $createSessionIsOffscreen = $true
                        $visibilityDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                        while ([DateTime]::UtcNow -lt $visibilityDeadline) {
                            Assert-Running
                            $createSession = By-Id 'FirstRunSessionAction'
                            if ($createSession) {
                                $createSessionViewport = Get-ViewportChain $createSession {
                                    By-Id 'FirstRunSessionAction'
                                } 'Create session after Tab reachability'
                                $createSession = $createSessionViewport.Element
                                $createSessionState = $createSession.Current
                                $createSessionIsOffscreen = $createSessionState.IsOffscreen
                                $createSessionBounds = $createSessionState.BoundingRectangle
                                $createSessionViewportRect = $createSessionViewport.Rect
                                if (-not $createSessionState.IsOffscreen -and
                                    (Test-RectInside $createSessionBounds $createSessionViewportRect)) {
                                    $createSessionVisible = $true
                                    break
                                }
                            }
                            Start-Sleep -Milliseconds 100
                        }
                        if (-not $createSessionVisible) {
                            throw "Create session after Tab reachability must have positive, on-screen bounds wholly inside its card viewport. IsOffscreen=$createSessionIsOffscreen; Bounds=$createSessionBounds; Viewport=$createSessionViewportRect"
                        }

                        Write-Host "PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640."
                        Write-Host "MEASURED: first-run Tab path=$($tabPath -join '>>'); CreateSession bounds=$createSessionBounds; viewport=$createSessionViewportRect"
                        # The card's scroll bar must not draw over the button. The card keeps the same 12 DIP gutter that a
                        # stacked list row keeps, so the button ends at least that far inside the viewport.
                        $scrollBarGutter = 12 * $scale.Rasterization
                        $gutterMeasured = $createSessionViewportRect.Right - $createSessionBounds.Right
                        if ($gutterMeasured -lt $scrollBarGutter - 1) {
                            [Console]::Error.WriteLine("FirstRunScrollBarGutterFailed; CreateSession=$createSessionBounds; Viewport=$createSessionViewportRect; Required=$scrollBarGutter")
                            throw 'The first-run card scroll bar can cover the Create session button.'
                        }
                        Write-Host ('PASS: the first-run card keeps {0:F1}px (at least {1:F1}px) between Create session and the scroll bar edge.' -f
                            $gutterMeasured, $scrollBarGutter)

                        $scrollPattern = $null
                        $scrollSource = $setupCard
                        if (-not $scrollSource.TryGetCurrentPattern(
                            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scrollPattern)) {
                            foreach ($scrollCandidate in @($setupCard.FindAll(
                                [System.Windows.Automation.TreeScope]::Descendants,
                                [System.Windows.Automation.Condition]::TrueCondition))) {
                                try {
                                    if ($scrollCandidate.TryGetCurrentPattern(
                                        [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scrollPattern)) {
                                        $scrollSource = $scrollCandidate
                                        break
                                    }
                                }
                                catch [System.Windows.Automation.ElementNotAvailableException] { }
                            }
                        }
                        if ($scrollPattern) {
                            $verticalScrollable = [bool]$scrollPattern.Current.VerticallyScrollable
                            $verticalPercent = [double]$scrollPattern.Current.VerticalScrollPercent
                            Write-Host ("MEASURED: first-run card VerticallyScrollable={0} VerticalScrollPercent={1}" -f `
                                $verticalScrollable, $verticalPercent.ToString([System.Globalization.CultureInfo]::InvariantCulture))
                        }

                        if ($EvidenceDirectory) {
                            Save-DetailsScreenshot 'containers-first-run-create-session-focused'
                        }
                        try {
                            $firstFocusable.SetFocus()
                        }
                        catch [System.Windows.Automation.ElementNotAvailableException] { }
                    }
                }
                else {
                    $null = Assert-InventoryOrEmptyState 'ContainerInventory' 'ContainersEmptyStateTitle'
                }
            }
            elseif ($destination -eq 'Images') {
                $null = Assert-InventoryOrEmptyState 'ImageInventory' 'ImagesEmptyStateTitle'
            }
            elseif ($destination -eq 'Environment') {
                Assert-EnvironmentContent
            }
            elseif ($destination -eq 'AgentSandboxes') {
                $null = Wait-ForUi { InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).' } 'the Agent Sandboxes MCP status'
                $null = Wait-ForUi {
                    $state = By-Id 'AgentMcpState'
                    $state -and $state.Current.Name -eq 'MCP is unavailable'
                } 'the Agent Sandboxes MCP state reads MCP is unavailable'
                # The status beside the heading wraps below it when they don't fit, so it is whole at every window size and text
                # size. It is asked for before anything that lies below the fold.
                Assert-AgentMcpBadgeWhole (Get-ResourceValue 'AgentSandboxesMcpBadgeUnavailable') 'the Agent Sandboxes MCP unavailable badge'
                if (By-Id 'AgentMcpEndpoint') { throw 'Agent Sandboxes showed the MCP endpoint preview while MCP is unavailable.' }
                if ($MinimumSize -and $EvidenceDirectory) {
                    foreach ($mcpTheme in 'Light', 'Dark') {
                        Set-DialogAppearance $mcpTheme
                        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } 'Agent Sandboxes navigation').
                            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                        $null = Wait-ForUi {
                            $state = By-Id 'AgentMcpState'
                            $state -and $state.Current.Name -eq 'MCP is unavailable' -and -not $state.Current.IsOffscreen
                        } "the $mcpTheme Agent Sandboxes MCP state is visible"
                        $null = Wait-ForUi {
                            $title = By-Id 'PageTitle'
                            $title -and $title.Current.ItemStatus.Contains(";Theme=$mcpTheme;")
                        } "$mcpTheme theme rendering on Agent Sandboxes"
                        Start-Sleep -Milliseconds 300
                        $state = By-Id 'AgentMcpState'
                        Assert-VisibleBounds $state $window.Current.BoundingRectangle "AgentMcpState $mcpTheme"
                        Save-DetailsScreenshot "agentsandboxes-mcp-unavailable-$mcpTheme"
                        Assert-AgentSandboxesEmptyStateTitleReachable $mcpTheme
                    }
                    Set-DialogAppearance 'Light'
                    (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } 'Agent Sandboxes navigation').
                        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $null = Wait-ForUi {
                        $state = By-Id 'AgentMcpState'
                        $state -and $state.Current.Name -eq 'MCP is unavailable'
                    } 'the Agent Sandboxes MCP state after restoring the Light theme'
                }
                Assert-AgentSandboxesSetupGuideJourney
            }
            if ($destination -eq 'Environment' -and -not $MinimumSize) {
                Assert-EnvironmentActions
            }
            if ($destination -eq 'Environment' -and $MinimumSize -and $EvidenceDirectory) {
                foreach ($envTheme in 'Light', 'Dark') {
                    Set-DialogAppearance $envTheme
                    (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation').
                        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $null = Wait-ForUi {
                        $title = By-Id 'PageTitle'
                        $title -and $title.Current.ItemStatus.Contains(";Theme=$envTheme;")
                    } "$envTheme theme rendering on Environment"
                    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } "the $envTheme Environment inventory card is visible"
                    Start-Sleep -Milliseconds 300
                    foreach ($value in 'Not reported', '3.0.4', 'Not read yet') {
                        # Every value fits on screen at 100% text. At larger text the page scrolls to it.
                        if ((Get-NativeScale).Text -gt 1) {
                            $null = Wait-InViewport { By-Name $value } "Environment value '$value' ($envTheme)"
                        }
                        else {
                            Assert-VisibleBounds (Visible-Name $value) $window.Current.BoundingRectangle "Environment value '$value' ($envTheme)"
                        }
                    }
                    Save-DetailsScreenshot "environment-disconnected-$envTheme"
                }
                Set-DialogAppearance 'Light'
                (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'Environment inventory card after restoring the Light theme'
            }
            if ($destination -eq 'Networks' -and $MinimumSize) {
                # Network reads are shown only when an owned target exists, so both entry points must be absent here.
                foreach ($readId in 'NetworksRead', 'NetworksEmptyStateRead') {
                    $hiddenRead = Wait-ForUiOptional { By-Id $readId } 1000
                    if ($hiddenRead) {
                        throw "$readId must be absent before an owned session target exists."
                    }
                }
                foreach ($toolbarId in 'NetworksSearch', 'NetworksSort') {
                    if (By-Id $toolbarId) {
                        throw "Disconnected Networks exposed $toolbarId at the minimum size."
                    }
                }
                Write-Host 'PASS: the disconnected Networks toolbar and read actions are absent at the minimum size.'
            }
            if ($Maximize) {
                $title = Wait-ForUi { By-Id 'PageTitle' } "$destination maximized PageTitle"
                $pane = Wait-ForUi { By-Id 'ShellNavigation' } "$destination maximized navigation pane"
                $scale = Get-NativeScale
                $titleRect = $title.Current.BoundingRectangle
                $paneRect = $pane.Current.BoundingRectangle
                $paneEdgeDip = $paneRect.Left / $scale.Rasterization + $scale.OpenPaneLength
                $gapDip = [Math]::Abs(($titleRect.Left / $scale.Rasterization) - $paneEdgeDip)
                Write-Host "MEASURED: $destination PageTitle-to-pane gap=$($gapDip.ToString('F1')) DIP"
                if ([Math]::Abs($gapDip - 24) -gt 4) {
                    throw "$destination PageTitle-to-pane gap was $($gapDip.ToString('F1')) DIP; expected 24 ± 4 DIP."
                }
                Save-DetailsScreenshot "$destination-maximized-gap"
            }
            if (($MinimumSize -or $Maximize) -and $destination -eq 'Settings') {
                $lastSettingsItem = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'last Settings item'
                try { $lastSettingsItem.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
                $scale = Get-NativeScale
                $clientBottomDip = ($window.Current.BoundingRectangle.Bottom - 4) / $scale.Rasterization
                $lastItemBottomDip = $lastSettingsItem.Current.BoundingRectangle.Bottom / $scale.Rasterization
                $bottomGapDip = $clientBottomDip - $lastItemBottomDip
                Write-Host "MEASURED: Settings last-item bottom clearance=$($bottomGapDip.ToString('F1')) DIP"
                if ($bottomGapDip -lt 8) {
                    throw "The focused last Settings item was only $($bottomGapDip.ToString('F1')) DIP above the window bottom; required at least 8 DIP."
                }
                Save-DetailsScreenshot 'settings-last-item-focus'
            }
            if ($MinimumSize) { Measure-PageLayout $destination $destinations[$destination] }
            if ($MinimumSize -and $destination -eq 'Containers') {
                foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
                    $hiddenToolbarControl = Wait-ForUiOptional { By-Id $toolbarId } 1000
                    if ($hiddenToolbarControl) {
                        throw "Disconnected Containers exposed $toolbarId at the minimum size."
                    }
                }
                Write-Host 'PASS: the disconnected Containers toolbar is absent at the minimum size.'
            }
            elseif (-not $Maximize -and -not $DialogGeometry -and -not $PseudoLocale) {
                Assert-DefaultPageDescription $destination
            }
            $variant = if ($MinimumSize) { 'minimum' } else { 'default' }
            if (-not $MinimumSize) {
                Open-SessionFlyout
                Assert-SessionFlyoutFit "$destination $variant session flyout"
                Close-SessionFlyout
            }
            Assert-SecondarySections $destination
        }
        catch {
            $title = By-Id 'PageTitle'
            $content = By-Id $destinations[$destination]
            [Console]::Error.WriteLine("NameMatches=$($item.Current.Name -eq $label); Selected=$($selection.Current.IsSelected); TitleMatches=$($title -and $title.Current.Name -eq $label); ContentFound=$([bool]$content)")
            [Console]::Error.WriteLine("WindowBounds=$($window.Current.BoundingRectangle); $(Get-UiDiagnosticItemStatus)")
            if ($content) {
                [Console]::Error.WriteLine("ContentAutomationId=$($content.Current.AutomationId); ContentOffscreen=$($content.Current.IsOffscreen); ContentBounds=$($content.Current.BoundingRectangle)")
            }
            throw
        }
        Write-Host "PASS: $destination title and page content are visible."
    }

    if ($MinimumSize) {
        Assert-MinimumSizeContainerToolbar
        Select-Navigation 'NavigateImages' 'minimum-size connected Images toolbar'
        $null = Wait-InViewport { By-Id 'ImagesLoadOpenButton' } 'minimum-size Load archive button' -PreserveFocus
        $scale = Get-NativeScale
        $null = Assert-MinimumSizeImagesScaleAware $scale.Text $scale.HighContrast
        Write-Host 'PASS: minimum-size layout measured on all destinations and the connected Containers toolbar.'
        return
    }

    foreach ($theme in 'Light', 'Dark') {
        $phase = "native $theme theme"
        $picker = Wait-ForUi { By-Id 'SettingsAppearancePicker' } "$theme appearance picker"
        $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $option = Wait-ForUi { By-Id "SettingsAppearance$theme" } "$theme appearance choice"
        $option.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.ItemStatus.StartsWith(
                "NativeSmoke;Reads=0;Trace=$startupTrace;Theme=$theme;CaptionTheme=$theme;", [StringComparison]::Ordinal)
        } "actual native $theme theme"
        Write-Host "PASS: ActualTheme and native caption theme are $theme; settings remain in memory."
        Assert-CaptionGlyph $theme
    }

    $phase = 'selecting the fake session'
    Select-Navigation 'NavigateContainers' 'Containers navigation after the theme loop'
    # The picker is hosted in the session flyout, which the theme loop left closed.
    Open-SessionFlyout
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker'
    if ($picker.Current.Name -ne 'Existing WSLc session') { throw 'Session picker accessible name changed.' }
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-Calls 0 $startupTrace

    Assert-SessionStatusName 'Not connected'
    Save-ShellStatusScreenshots 'shell-status-disconnected' 'Not connected'

    $phase = 'connection consent cancel'
    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Assert-Calls 0 $startupTrace
    Invoke-Button 'CloseButton'
    # Consent hides the flyout; reopen it before reading its controls again.
    Open-SessionFlyout
    $null = Wait-ForUi { $element = By-Id 'ConnectButton'; $element -and $element.Current.IsEnabled } 'canceled connection'
    Assert-Calls 0 $startupTrace
    foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
        $hiddenToolbarControl = Wait-ForUiOptional { By-Id $toolbarId } 1000
        if ($hiddenToolbarControl) {
            throw "Canceling connection consent exposed $toolbarId."
        }
    }
    Write-Host 'PASS: opening and canceling consent ran no gate, info, or inventory read; the Containers toolbar is absent.'

    $phase = 'confirmed fake inventory'
    # A hosted-runner window can light-dismiss the flyout during the probes above; reopen is a no-op while it is open.
    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ForUi {
        $refresh = By-Id 'RefreshButton'
        if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
    } 'enabled RefreshButton after confirming connection consent'
    $null = Wait-ContainerCaption '1 of 1 container' 'successful one-container count'
    $script:phase = 'footer snapshot assertion'
    Assert-FooterSnapshotText 'Default'
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'synthetic container row'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row inside the container inventory'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row'
    Assert-RowAccessibleName $list 'smoke-web' 'smoke-web, Running, Up, image smoke:latest' 'ContainerSummary' 'smoke-web container row'
    if ($Maximize) {
        Assert-H2cSelectedContainerHeaderAlignment 'Maximize'
    }
    Assert-SessionStatusName 'Connected · UI smoke'
    Save-ShellStatusScreenshots 'shell-status-connected' 'Connected · UI smoke'
    Assert-SessionFlyoutCapability `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalCreate') `
        'external connection without an owned target'
    Close-SessionFlyout
    Assert-SessionFlyoutCapabilityInLight `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalCreate') `
        'external connection without an owned target' `
        'session-flyout-capability-light' `
        'NavigateContainers'

    $script:phase = 'external network session action'
    Select-Navigation 'NavigateNetworks' 'Networks navigation for the external session'
    $externalAction = Wait-ForUi { By-Id 'NetworksSwitchToPodWinSession' } 'Networks external-session empty-state action'
    $switchActionName = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchActionName')
    if ($externalAction.Current.Name -cne $switchActionName) {
        throw "Networks external-session action name changed: '$($externalAction.Current.Name)', expected '$switchActionName'."
    }
    Save-DetailsScreenshot 'networks-external-session-switch'
    Invoke-Button 'NetworksSwitchToPodWinSession'
    $setupFormTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    $null = Wait-ForUi { Visible-Name $setupFormTitle } 'the session settings form from the Networks empty state'
    Assert-Calls 2 $connectedTrace
    Invoke-Button 'CloseButton'
    Assert-Calls 2 $connectedTrace
    Write-Host "PASS: Networks external-session action started the switch at its settings form; Cancel dispatched nothing; $connectedTrace"

    $phase = 'synthetic image inventory'
    Select-Navigation 'NavigateImages' 'Images navigation after synthetic connection'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Images'
    } 'Images page after synthetic connection'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $imageRow = Wait-ForUi {
        $row = Find-RowByText $imageList 'smoke'
        if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
    } 'smoke image row inside the image inventory'
    Assert-VisibleBounds $imageRow $imageList.Current.BoundingRectangle 'smoke image row'
    Assert-RowAccessibleName $imageList 'smoke' 'smoke:latest, 1 MB, In use by 1 container' 'ImageListItem' 'smoke image row'
    Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $imageRow
    $shortId = Wait-ForUi { By-Name 'fedcba987654' } 'the image row twelve-character digest ID'
    Assert-VisibleBounds $shortId $imageList.Current.BoundingRectangle 'image row short ID'
    $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions'
    $rowActions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    foreach ($prefix in 'ImageDetailsAction_', 'ImageCopyIdAction_', 'ImageCopyReferenceAction_', 'ImageUsedByAction_') {
        $null = Wait-ForUi { $element = By-IdPrefix $prefix; if ($element -and $element.Current.IsEnabled) { $element } } "$prefix action"
    }
    Initialize-KeyboardInput
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-IdPrefix 'ImageCopyIdAction_') } 'the image row menu closed'

    $phase = 'image row actions name and tooltip'
    $expectedRowActionsTooltip = Get-ExpectedUiText ((Get-ResourceValue 'ImagesRowActionTooltip') -f 'smoke', 'latest')
    $expectedRowActionsName = Get-ExpectedUiText ((Get-ResourceValue 'ImagesRowActionName') -f 'smoke', 'latest', 'fedcba987654')
    # Light and Dark are selected through Settings, so return to Images before each hover. The run ends on Dark, as before.
    foreach ($hoverTheme in 'Light', 'Dark') {
        $phase = "image row actions hover tooltip [$hoverTheme]"
        Set-DialogAppearance $hoverTheme
        Select-Navigation 'NavigateImages' "Images navigation after $hoverTheme appearance"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Images'
        } "Images page after $hoverTheme appearance"
        $hoverInventory = Assert-InventoryViewport 'ImageInventory'
        $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions button'
        if ($rowActions.Current.Name -ne $expectedRowActionsName) {
            throw "Image row actions name was '$($rowActions.Current.Name)', expected '$expectedRowActionsName'."
        }
        Write-Host 'PASS: smoke image row actions button exposes the reference and image ID in its accessible name.'
        Assert-ImagesUsageInfo $hoverTheme 2 $connectedTrace

        # UIA focus does not raise tooltips, so move the real pointer over the button and nudge it to trigger hover.
        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        Assert-ForegroundWindow
        $buttonBounds = $rowActions.Current.BoundingRectangle
        $centerX = [int]($buttonBounds.Left + $buttonBounds.Width / 2)
        $centerY = [int]($buttonBounds.Top + $buttonBounds.Height / 2)
        Set-PointerPosition $centerX $centerY
        $toolTip = Wait-ForUiOptional {
            Find-PodWinToolTip $expectedRowActionsTooltip
        } 5000
        if (-not $toolTip) {
            $windowBounds = $window.Current.BoundingRectangle
            $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
            Set-PointerPosition $resetPoint.X $resetPoint.Y
            $null = Wait-ForUi {
                if (-not (Find-PodWinToolTip $expectedRowActionsTooltip)) { $true }
            } "hover tooltip [$hoverTheme] dismissed before retry"
            Set-PointerPosition $centerX $centerY
            $toolTip = Wait-ForUiOptional {
                Find-PodWinToolTip $expectedRowActionsTooltip
            } 5000
        }
        if (-not $toolTip) {
            $diagnosticTheme = ([string] $hoverTheme) -replace '[\r\n;]', ' '
            $podWinForeground = [PodWinSmoke.Keyboard]::GetForegroundWindow() -eq $process.MainWindowHandle
            [Console]::Error.WriteLine(
                "HoverTooltipFailed; Theme=$diagnosticTheme; Attempts=2; PodWinForeground=$podWinForeground")
            throw 'The exact hover tooltip did not appear after one re-hover.'
        }
        # Find-PodWinToolTip matched the exact text; confirm the captured element still reads it.
        if ((Get-PodWinToolTipText $toolTip) -cne $expectedRowActionsTooltip) { throw "Hover tooltip [$hoverTheme] changed before capture." }
        Write-Host "PASS: hover tooltip [$hoverTheme] equals '$expectedRowActionsTooltip'."
        # Let the tooltip fade-in finish so the capture shows it opaque.
        Start-Sleep -Milliseconds 600
        if ((Get-PodWinToolTipText $toolTip) -cne $expectedRowActionsTooltip) { throw "Hover tooltip [$hoverTheme] closed before capture." }
        Save-HoverTooltipScreenshot "images-row-actions-hover-tooltip-$hoverTheme" $toolTip.Current.BoundingRectangle

        # Move away from the button, then wait for the tooltip to close before the next step.
        $windowBounds = $window.Current.BoundingRectangle
        $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
        Set-PointerPosition $resetPoint.X $resetPoint.Y
        $null = Wait-ForUi { if (-not (Find-PodWinToolTip $expectedRowActionsTooltip)) { $true } } "hover tooltip [$hoverTheme] dismissed"

        # Rest on an empty part of the inventory so no control tooltip is expected.
        $inventoryBounds = $hoverInventory.Current.BoundingRectangle
        $emptyPageX = [int]($inventoryBounds.Left + $inventoryBounds.Width / 2)
        $emptyPageY = [int]($inventoryBounds.Bottom - 12)
        Set-PointerPosition $emptyPageX $emptyPageY
        Start-Sleep -Milliseconds 2000
        if (Find-PodWinToolTip 'Ctrl+1') {
            $diagnosticTheme = ([string] $hoverTheme) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Theme=$diagnosticTheme; Trigger=PointerRest")
            throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip while the pointer rested on the Images page.'
        }
        $windowBounds = $window.Current.BoundingRectangle
        $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
        Set-PointerPosition $resetPoint.X $resetPoint.Y
    }

    $imageRow = Wait-ForUi {
        $row = Find-RowByText $hoverInventory 'smoke'
        if ($row -and (Test-VisibleBounds $row $hoverInventory.Current.BoundingRectangle)) { $row }
    } 'the smoke image row before double-tap'
    $rowBounds = $imageRow.Current.BoundingRectangle
    $inspectBefore = Get-ImageInspectCount
    $imageRowPoint = Get-RowBodyPointerPoint $rowBounds
    Invoke-PointerDoubleClick $imageRowPoint.X $imageRowPoint.Y
    $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'Image details after a row double-tap'
    if ((Get-ImageInspectCount) -ne $inspectBefore + 1) { throw 'Double-tapping an image row did not record exactly one image-inspect.' }
    if ($Maximize) { Assert-MaximizedImageDetailsEnvironmentAndLayers }
    Close-Dialog 'Image details after double-tap' '' -GoneId 'ImageDetailsTabs'
    $imageTrace = "$connectedTrace,gate:Inspect,info,image-inspect"
    Assert-Calls 2 $imageTrace
    $phase = 'image row actions pointer double-click'
    $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions before pointer double-click'
    $actionsBefore = Get-ImageInspectCount
    $actionsBounds = $rowActions.Current.BoundingRectangle
    Invoke-PointerDoubleClick ([int]($actionsBounds.Left + $actionsBounds.Width / 2)) ([int]($actionsBounds.Top + $actionsBounds.Height / 2))
    Start-Sleep -Milliseconds 500
    if (By-Id 'ImageDetailsTabs') { throw 'Pointer double-clicking the image row More button opened Image details.' }
    if ((Get-ImageInspectCount) -ne $actionsBefore) {
        throw 'Pointer double-clicking the image row More button added an image-inspect trace.'
    }
    Assert-Calls 2 $imageTrace
    Save-DetailsScreenshot 'image-row-actions-double-click'
    Write-Host 'PASS: double-clicking the Images row More button opened no dialog and added no image-inspect trace.'
    $failedTrace = "$imageTrace,gate:Inventory,info,containers-fail"

    Select-Navigation 'NavigateContainers' 'Containers navigation after image inventory'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Containers'
    } 'Containers page after image inventory'
    Assert-Calls 2 $imageTrace
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'container row after returning from Images'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row after returning from Images'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row'

    $rows = $list.FindAll([System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))
    if ($rows.Count -ne 1) { throw 'Expected exactly one native container row.' }
    $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $logs = By-Id 'ContainerInspectorLogs'
        $logs -and $logs.Current.IsEnabled
    } 'inspector logs enabled for the successful selected row'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row after selection'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row after selection'
    # Wide toolbar: the filter, page filter, sort, and refresh controls share one row with no header band.
    $toolbarScale = Get-NativeScale
    $toolbarCenters = @{}
    foreach ($id in 'ContainerOnlyRunning', 'ContainerSort', 'ContainerFilter', 'RefreshButton') {
        $toolbarElement = Wait-ForUi { By-Id $id } "toolbar control $id"
        $toolbarRect = $toolbarElement.Current.BoundingRectangle
        $toolbarCenters[$id] = ($toolbarRect.Top + $toolbarRect.Height / 2) / $toolbarScale.Rasterization
        if ($id -in 'ContainerOnlyRunning', 'ContainerSort') {
            $null = Assert-ToolbarControlHeight $id $toolbarElement `
                $toolbarScale.Rasterization $toolbarScale.Text
        }
    }
    $toolbarSpread = ($toolbarCenters.Values | Measure-Object -Maximum).Maximum - ($toolbarCenters.Values | Measure-Object -Minimum).Minimum
    if ($toolbarScale.Text -le 1 -and $toolbarSpread -gt 4) {
        throw ('Wide toolbar controls are not vertically centered on one row (spread {0:F1} DIP): {1}' -f
            $toolbarSpread, (($toolbarCenters.GetEnumerator() | Sort-Object Name | ForEach-Object { '{0}={1:F1}' -f $_.Key, $_.Value }) -join ', '))
    }
    Write-Host ('MEASURED: Toolbar vertical spread={0:F1} DIP (single-row gate={1})' -f
        $toolbarSpread, $($toolbarScale.Text -le 1))

    $expectedSelectionArrangement = if ($toolbarScale.Text -le 1) { 'Wide' } else { $null }
    $null = & $assertSelectionBesideList $expectedSelectionArrangement
    Save-DetailsScreenshot 'containers-selection-main'
    Write-Host 'PASS: confirmation ran the Inventory gate and session check before exact container/image reads.'

    $phase = 'failed refresh retains stale inventory'
    Invoke-Button 'RefreshButton'
    Assert-Calls 3 $failedTrace
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Containers'
    } 'Containers page after the on-page refresh failure'
    $failedWarning = Wait-ForUi {
        $warning = By-Id 'ContainersStaleSnapshotWarning'
        if ($warning -and -not $warning.Current.IsOffscreen -and
            -not [string]::IsNullOrWhiteSpace($warning.Current.Name) -and
            $warning.Current.Name.StartsWith(
                'Last refresh failed',
                [StringComparison]::Ordinal)) {
            $warning
        }
    } 'named stale snapshot InfoBar after the on-page refresh failure'
    $null = Wait-ContainerCaption '1 of 1 container' 'stale retained count' -LastKnown
    $null = Wait-ForUi { Visible-Name 'Operation failed' } 'visible failure notice'
    Assert-VisibleBounds (By-Name 'Operation failed') $window.Current.BoundingRectangle 'failure notice'
    if (By-Id 'ContainerInspectorLogs') { throw 'Failed inventory retained inspector logs.' }
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'retained row after failure'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'retained smoke-web row inside the container inventory'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'retained smoke-web row'
    Write-Host 'PASS: failed refresh is visible, retains stale rows, and disables logs.'

    $phase = 'post-navigation survival'
    $deadline = [DateTime]::UtcNow.AddSeconds(3)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        Start-Sleep -Milliseconds 200
    }
    Write-Host 'PASS: PodWin remained running after all eight destinations loaded.'
}
catch {
    $failed = $true
    $failure = $_
    try { Write-UiThreadProbe } catch { [Console]::Error.WriteLine('UI thread probe unavailable.') }
    if ($window -and $process -and -not $process.HasExited) {
        Write-WindowCloseDiagnostics 'startup smoke failure'
    }
    if ($ContainerDetails -and $window) {
        [Console]::Error.WriteLine((Get-UiDiagnosticItemStatus))
        foreach ($id in 'NavigateSettings', 'SessionPicker', 'ContainerDetailsTabs') {
            $element = By-Id $id
            if ($element) { [Console]::Error.WriteLine("$id offscreen=$($element.Current.IsOffscreen); bounds=$($element.Current.BoundingRectangle)") }
        }
        $rowDetails = By-IdPrefix 'ContainerDetails_'
        if ($rowDetails) { [Console]::Error.WriteLine("ContainerDetails_ row action $($rowDetails.Current.AutomationId) offscreen=$($rowDetails.Current.IsOffscreen); bounds=$($rowDetails.Current.BoundingRectangle)") }
        try { Save-DetailsScreenshot 'details-failure' }
        catch { [Console]::Error.WriteLine('Synthetic window failure capture unavailable.') }
    }
    # The window as it was when the journey failed, for every journey. It never hides the failure that follows.
    try { Save-FailureCapture } catch { [Console]::Error.WriteLine('Failure capture unavailable.') }
    [Console]::Error.WriteLine("Startup smoke failed during ${phase}; exception details were withheld.")
    $innermostException = $failure.Exception
    while ($innermostException.InnerException) {
        $innermostException = $innermostException.InnerException
    }
    [Console]::Error.WriteLine("SmokeScriptLine=$($failure.InvocationInfo.ScriptLineNumber); HResult=$($failure.Exception.HResult); Type=$($failure.Exception.GetType().Name); InnerType=$($innermostException.GetType().FullName)")
        try { Write-LocalFailureRecord $failure } catch { [Console]::Error.WriteLine('Local failure record unavailable.') }
    exit 1
}
finally {
    if (Get-Variable closeWithDialogWatchdog -Scope Script -ErrorAction SilentlyContinue) {
        Stop-CloseWithDialogWatchdog
    }
    if ($script:secondProcess) {
        if (-not $script:secondProcess.HasExited) { $script:secondProcess.Kill() }
        $script:secondProcess.Dispose()
    }
    try {
    if ($process) {
        $closeAfterStatusLineMs = $null
        $closeAfterResultMs = $null
        try {
            if (-not $failed -and -not $CrashPreview) {
                $phase = 'normal close and async teardown'
                if (-not $process.HasExited) {
                    if ($OwnedSession -or $LateTermination) {
                        Write-Host "Final owned-session trace: $(Get-UiDiagnosticItemStatus)"
                        Write-WindowCloseDiagnostics 'before normal close'
                    }
                    if ($OwnedSession -or $LateTermination) {
                        Open-SessionFlyout
                        $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } `
                            'owned-session flyout before normal close'
                    }
                    # How long ago the scenario's last result appeared: a close within its 1.5 second reveal is the worst
                    # moment for a timer or a queued callback of that result.
                    $resultSeen = Get-Variable -Name OutcomeSeenAt -Scope Script -ErrorAction SilentlyContinue
                    $closeAfterResultMs = if ($resultSeen -and $resultSeen.Value) { [long] $resultSeen.Value.ElapsedMilliseconds } else { $null }
                    # The same for a status line, which waits 400 ms before it speaks.
                    $statusLineChanged = Get-Variable -Name StatusLineChangedAt -Scope Script -ErrorAction SilentlyContinue
                    $closeAfterStatusLineMs = if ($statusLineChanged -and $statusLineChanged.Value) { [long] $statusLineChanged.Value.ElapsedMilliseconds } else { $null }
                    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request normal close.' }
                    if ($OwnedStartFailure) {
                        $unknownExitTitle = Get-ExpectedUiText (
                            Get-ResourceValue 'OwnedSessionUnknownExitTitle')
                        $null = Wait-ForUi { Visible-Name $unknownExitTitle } 'unknown-outcome exit consent'
                        Assert-ConsentTone 'Unknown-outcome exit consent' -Caution
                        Invoke-Button 'PrimaryButton'
                    }
                    elseif ($OwnedSession -or $Events -or $ImagePull -or $ImagePicker -or
                            $resolvedScenario -eq 'ImageTag' -or $resolvedScenario -eq 'ImageLoad' -or $LateTermination -or $ContainerRun -or $PullAndRun -or $ContainerShell -or $ContainerCopy) {
                        $exitTitle = Get-ExpectedUiText (
                            Get-ResourceValue 'OwnedSessionExitTitle')
                        $null = Wait-ForUi { Visible-Name $exitTitle } 'owned-session exit consent'
                        if ($OwnedSession -or $LateTermination) {
                            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Owned exit consent'
                            Assert-StoppedOwnedSessionExitConsent 'Owned exit consent'
                        }
                        Assert-ConsentLayout 'Owned exit consent' 'PodWin'
                        Assert-ConsentTone 'Owned exit consent' -Caution
                        if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
                            Assert-DialogGeometry 'Owned exit consent' $script:dialogAppearance -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
                                -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
                        }
                        Invoke-Button 'PrimaryButton'
                    }
                    elseif ($Volumes) {
                        # The Create journey made the PodWin session and left it running, so closing PodWin asks to release it.
                        # That dialog is -OwnedSession's to prove. Here it is answered, as a person does, so that PodWin closes.
                        $exitTitle = Get-ExpectedUiText (
                            Get-ResourceValue 'OwnedSessionExitTitle')
                        $null = Wait-ForUi { Visible-Name $exitTitle } 'owned-session exit consent'
                        Invoke-Button 'PrimaryButton'
                    }
                    $null = $process.WaitForExit($TimeoutSeconds * 1000)
                }
                $hasExited = $process.HasExited
                $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
                $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
                Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
                Write-Host 'PASS: normal close exited with code zero and no remaining top-level windows.'
                $closeAfterResultText = Get-CloseAfterResultText $closeAfterResultMs $true
                if ($closeAfterResultText) { Write-Host $closeAfterResultText }
                $closeAfterStatusLineText = Get-CloseAfterStatusLineText $closeAfterStatusLineMs $true
                if ($closeAfterStatusLineText) { Write-Host $closeAfterStatusLineText }
            }
        }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("Native smoke failed during ${phase}; non-clean exit recorded before cleanup.")
            # The app's own exit code is the only trace of a crash at close: the cleanup below kills a process that is still up.
            [Console]::Error.WriteLine((Get-NativeSmokeExitFailureText $_ $process))
            $closeAfterResultText = Get-CloseAfterResultText $closeAfterResultMs $false
            if ($closeAfterResultText) { [Console]::Error.WriteLine($closeAfterResultText) }
            $closeAfterStatusLineText = Get-CloseAfterStatusLineText $closeAfterStatusLineMs $false
            if ($closeAfterStatusLineText) { [Console]::Error.WriteLine($closeAfterStatusLineText) }
        }
        finally {
            if (-not $process.HasExited) {
                Stop-Process -Id $process.Id -Force -ErrorAction Stop
                if (-not $process.WaitForExit(5000)) {
                    throw "PodWin PID $($process.Id) did not stop after smoke cleanup."
                }
            }
            if ($failed -and $stderr) {
                [Console]::Error.WriteLine($stderr.GetAwaiter().GetResult())
            }
            $process.Dispose()
        }
    }
    }
    finally {
        Remove-PodWinCrashRecord
        if ($crashPreviewOwned) {
            try { Remove-OwnedCrashPreviewFixture $crashPreviewDirectory }
            catch { Write-Warning "Crash preview fixture cleanup failed; inspect and remove it manually: $crashPreviewDirectory" }
        }
        if ($missingGuideOwned) {
            try { Remove-OwnedMissingGuidePayload $missingGuideDirectory }
            catch { Write-Warning "Missing-guide payload cleanup failed; inspect and remove it manually: $missingGuideDirectory" }
        }
        if ($containerCopyOwned) {
            try { Remove-ContainerCopyFixture $script:ContainerCopyRoot }
            catch { Write-Warning "Container copy fixture cleanup failed; inspect and remove it manually: $($script:ContainerCopyRoot)" }
        }
    }
    if ($failed) { exit 1 }
}
