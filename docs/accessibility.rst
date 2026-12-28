Accessibility checklist
========================

PodWin treats accessibility as part of page implementation, not a final polish
pass. Use this checklist when adding or changing WinUI controls. Source-contract
tests are useful guardrails, but they do not prove native accessibility behavior.

Automated source-contract coverage
----------------------------------

The Core test project inspects embedded production XAML and localization
resources without starting WinUI or WSLc. The source contracts cover the shell
and command palette and, for this slice, the Volumes, Compose, Environment,
Settings, and About pages. They check:

* Interactive controls have localized AutomationProperties names and stable,
  unique AutomationIds. Names may come from ``x:Uid`` resources or localized
  view-model strings, following the existing project pattern.
* Across every app XAML file, including Images, Networks, and Containers, an
  explicit accessible name contains each visible label of its control, including
  label text inside a button, ignoring case and punctuation (WCAG 2.5.3 Label in
  Name). Names bound to view-model strings are checked through their resource
  formats.
* The expected control sequence matches the order of the covered controls in
  XAML. Controls remain keyboard reachable; if explicit tab indices are used,
  each covered control must have a distinct nonnegative index in ascending
  order. This does not establish native reading or tab order, including for
  dynamically hosted content. Access keys are present and distinct from shell
  shortcuts and the other covered controls on Settings.
* Status messages include a visible title/message rather than
  relying on severity color alone.
* Inline color properties use theme resources rather than literal colors that
  can fail in high contrast.
* The command palette exposes the Ctrl+K shell shortcut, localized search and
  result labels, stable AutomationIds, and keyboard event handlers for moving
  through and activating results. These source checks do not prove actual
  focus behavior, UI Automation exposure, or Narrator announcements.

These are source assertions, not a UI Automation tree inspection or UIA smoke
test. Across all app XAML, every interactive control (buttons, text inputs,
selectors, toggles, sliders, list and tree views, tabs, expanders, navigation
items, and menu items) must set a stable AutomationId, and every icon-only
button must also have an accessible name and a tooltip. UIA name/ID smoke
coverage remains an open acceptance criterion until an authorized native
smoke test is run.

The Images toolbar's icon-only qualifier control uses ``ImagesUsageInfo``.
Network endpoint disclosures use ``NetworkEndpoints_<suffix>``, paired with the
existing ``NetworkCopyId_<suffix>`` buttons; ``<suffix>`` is the 12-character ID
plus a numeric suffix when visible prefixes collide. The text-only disclosures
open a shared ``PodWinInfoFlyout`` presenter.

Repeated Agent Sandboxes card buttons use ``AgentSandboxKill_<id>``,
``AgentSandboxCopyId_<id>``, and ``AgentSandboxCopyContainerId_<id>``, where
``<id>`` is the sandbox's full 32-hex compact GUID, not the 8-hex short ID shown
on the card. Two sandboxes that share a visible prefix therefore still get
distinct IDs. The tag under each Kill Switch button uses
``AgentSandboxKillTag_<id>``, and the tag under each Remove retained data button
uses ``RetainedSandboxRemoveTag_<id>``. Each tag is visible text and is also part
of its button's accessible description, so it is read out with the action. The
**Storage** card on the Environment page uses ``EnvironmentStorageMeasure``,
``EnvironmentStorageCancel``, ``EnvironmentStorageProgress`` (the text that says a
measurement runs; Cancel is off when none runs), ``EnvironmentStorageOutcome`` (the
page's one result banner), ``EnvironmentStorageMeasured`` and ``EnvironmentStorageTotal``.
Each row uses ``EnvironmentStorageTitle_<suffix>``, ``EnvironmentStorageSize_<suffix>``,
``EnvironmentStorageCaption_<suffix>`` and ``EnvironmentStorageDetail_<suffix>``, where
``<suffix>`` is ``Session`` or the sandbox's full 32-hex compact GUID. The size's accessible
name repeats the item and says the unit ("PodWin session: 5.00 GB on disk"). A size that
PodWin could not read says "size not measured", never a number. Each row with a measured
disk has a **Compact** button (``EnvironmentStorageCompact_<suffix>``) whose accessible name
says which disk it compacts ("Compact the disk of your PodWin session") and whose
description says that nothing in the disk is deleted. ``EnvironmentStorageCompactCancel`` is
**Cancel compaction**, ``EnvironmentStorageCompactStatus`` says what the compaction does with
the percentage that Windows reports, and ``EnvironmentStorageCompactProgress`` is the progress
bar ("Compaction progress"). Where compaction is off, the card shows why in
``EnvironmentStorageCompactionOff`` and has no **Compact** button. While a compaction runs,
**Measure again** and every **Compact** button are off, **Cancel compaction** is on, and the
focus is on it. After the review is canceled, after a compaction ends or is canceled, and
after a refusal, the focus returns to the **Compact** button of that disk without a scroll, so
that the result stays where its bar placed it (the focus rectangle shows if the last input was
the keyboard). While the disk of
the PodWin session is compacted, **Create session**, **Reconnect** and **Switch to PodWin
session** are off, and the sentence that says why is the guidance text of the session
controls (``SessionFlyoutGuidance``) and the session line of the setup card
(``FirstRunSessionStatus``). A request that still gets through is refused with the same
sentence in the shell notice, which is the one voice for it. When a compaction of that disk
ends in a way that PodWin can't tell, the three stay off until PodWin closes, and the same
three places say another sentence ("PodWin doesn't know whether Windows is still working on
the disk. Restart Windows before you start the session."). The review is the
shared consent dialog with **Cancel** as the default. It has no consequence line, because
compaction deletes nothing. On Agent Sandboxes,
each retained sandbox that PodWin can remove has a check box named "Select retained data
for sandbox" with its full GUID (``RetainedSandboxSelect_<id>``). The reason that a check
refused a sandbox is the text beside it (``RetainedSandboxSelectionNote_<id>``). The
buttons are ``AgentSandboxesRetainedSelectAll``, ``AgentSandboxesRetainedClearSelection``,
``AgentSandboxesRetainedRemoveSelected`` and ``AgentSandboxesRetainedBatchCancel``. The tag
under Remove selected (``AgentSandboxesRetainedRemoveSelectedTag``) is visible text and part
of its description, as for one sandbox. How many sandboxes are selected, and how many Select
all left out, is ``AgentSandboxesRetainedSelection``, a polite live region. What a running
removal does is ``AgentSandboxesRetainedBatchStatus``. The results are
``AgentSandboxesRetainedResults``, with one ``RetainedBatchResult_<id>`` line for each
sandbox. The progress ring is hidden from screen readers, so that the status is said once.
Tab goes down the section in the order of the page: Refresh, Select all, Clear selection,
Remove selected and Cancel (a button that is off is no stop), and then each sandbox with its
check box, Remove retained data and Copy path. A sandbox that PodWin can't remove has only
Copy path. Select all is on whenever the list holds a sandbox that PodWin can remove.
After a check, the focus returns to the check box that was selected, or to Select all. While
a removal runs it is on Cancel. After a review that was canceled it returns to Remove
selected, and after a removal it goes to Refresh, because nothing is selected then. The
Agent connection card's copy actions use ``AgentMcpCopyJson``,
``AgentMcpCopyRaw`` and ``AgentMcpCopyFor``. The menu items of **Copy for** use
``AgentMcpCopyForGitHubCopilot``, ``AgentMcpCopyForVisualStudioCode`` and
``AgentMcpCopyForClaudeDesktop``. While MCP is off the three buttons are disabled
and their description says why. The notice about earlier configurations
(``AgentMcpEarlierConfigurations``) sets no live region: its bar says it once, when
it opens, and through the shared voice when it stays open and says something else
(MCP turns on while the notice from the start of the launch shows). The result line
(``AgentSandboxesLastAction``) says only that the preference was saved and never
repeats the sentence, and the notice opens or says its new message after the result
line, because the two bars announce that they opened under the same id and a screen
reader keeps only the newest. The notice's accessible name is its title and its
message, with a sentence end after the title so that a screen reader pauses before the
message.

In the Destroy approval and in the retained-data dialog, the tag is also a line
above the fields (``ConsentConsequence``). The review that disconnects a container from its only network has that line
too, so that the loss of all network access comes before the two full IDs and is in view without scrolling. The dialog and its primary button
carry it as their description, and Cancel carries nothing.
``ConsentConsequence`` in ``PodWin.Presentation`` decides which dialogs show the
line and which button carries the text. The dialog describes its primary button
when it opens and again after every layout pass until it closes, so a button that
WinUI creates late or creates again carries it too. The VM scenarios
``-AgentOperationConsent`` and ``-RetainedStorage`` check that UI Automation shows
the tag in the description of the primary button.

Where destinations are available (``SandboxEgressFeature.IsEnabled``, which is
off), the approval dialog for a new sandbox lists the requested hosts before
every other detail. The accessible name of ``ConsentHost<n>`` is the host and its
mark in words, ``<host>, Allowed by you`` or ``<host>, Not allowed``, and the
icon and the mark text are not read a second time. ``ConsentHostsHeading``,
``ConsentHostsNote`` and ``ConsentHostsNone`` name the heading, the note that the
sandbox starts without the hosts that are not allowed, and the text of a request
without hosts. The primary action of that dialog stays off until the end of the
text was in view in every scroll viewer around it, or the text fits. The hint
(``ConsentReadToEnd``) sits above the list and is also the description of the
primary action. It is shown without being read again, because the dialog that opens
is read first, and it names the keyboard route (Tab to the text, then End). When
the end is reached the hint is replaced by the line that says that the primary
action is on, and that line is read once, through ``LiveText`` like every other
status line. A text that asks to be read but has no end to measure keeps the primary
action off, so that only Cancel is left. Cancel keeps its default focus and is never
turned off. The gate sets no timer and moves no focus, so the person can read with
the wheel, with touch, or with the keyboard. The Settings presets use
``SettingsSandboxPresetsList``, ``SettingsSandboxPreset_<name>``,
``SettingsSandboxPresetState_<name>`` and ``SettingsSandboxPresetChoose_<name>``;
the notice that a list changed is ``SettingsSandboxPresetUpdate`` with the action
``SettingsSandboxPresetUpdateReview``. The preset rows are one object each for as
long as the list is shown, and the state, the description and the action change
where they stand. The Custom Approved Hosts row has the action
``SettingsSandboxPresetChoose_Custom`` only while a typed list is saved but not in
force: it reviews that list. The dialog of a choice takes the keyboard focus and
the buttons are off while its question is open, so when it ends the page gives
the focus back: to the button that was pressed if it is still shown (the notice's
button for the review of the notice), else to the first preset action that is
left, else to the input for a destination. The same holds for a host. After a host
was saved the focus goes to the input, which is empty now, so that the next host
can be typed. When the person said no, or the host was not saved, the focus goes
back to the **Add** button and the text stays in the input. A host is removed where
it stands, so the other rows keep their objects and their buttons, and the focus
goes to the **Remove** button of the host that took its place, else of the host
before it, else to the input. A change that was saved is brought into view without
moving the focus, and not when the person scrolled away in the meantime: the row of
the preset that was chosen with ``StartBringIntoView``, the row of a host that was
added by the looks of the reveal that the forms use (``ScrollReveal``). WinUI scrolls
for the caret of the box that has the focus a frame or two after the focus went
there, and in a long list at large text, where the box is far above the new row, a
single request left the view at the box and the row below it. The looks go on a
tenth of a second apart until the view is right, and they show the box together with
the row when both fit. A page that got shorter or longer moves its view by itself,
so a view that moved together with its size is not counted as the scroll of the
person. The card of a sandbox uses
``AgentSandboxNetwork_<id>`` for its network row and
``AgentSandboxDestinations_<id>`` for the expander with the full list. A card names
the preset that a sandbox narrows with the part, for example ``Package Registries
Only, 2 of 7 destinations``, and calls a list Custom Approved Hosts only when it
holds a host that no listed preset has. Verify in the native app, with Narrator, that
each host is read once with its mark, that the primary action turns on when the end
is reached and that this is said once, that the focus is where this text says after
each choice, add and removal, and that the dialog, the presets and the card stay
usable at 200 percent text and in high contrast.

Container rows use the ``ContainerDetails_``, ``ContainerActions_``,
``ContainerCopyIdAction_``, ``ContainerLogsAction_``, ``ContainerShellAction_`` and
``ContainerShellReason_`` prefixes followed by the
full container ID, not the 12-character short ID shown in the row, so two
containers whose IDs share a prefix still get distinct IDs. An ID that is not
1-64 hexadecimal characters uses an ``id-`` suffix followed by 16 lowercase hex
characters of the ID's SHA-256 hash, and a missing ID uses ``none``.

A running container with a health check shows its health in the row as an icon
and a localized word: **Healthy**, **Unhealthy** or **Starting**. The icon is
hidden from assistive technology. The icon and the word sit in one element,
named ``Health: <word>``, with the ``ContainerHealthCell_`` prefix and the same
full-ID suffix. The row's name carries that name once, in place of the engine's
English health word, which the row no longer repeats in its status text. A row
without a word has no such element. In **Details**, the **Overview** rows
``Health``, ``HealthFailures`` and ``HealthLastCheck`` use the property grid's
value and label IDs. An icon beside the value repeats the word and is hidden
from assistive technology, so the state is never conveyed by color or icon
alone. In **Details** the icon is text in the icon font, so at a larger text size
it grows with the word and stays on the first line of the word.

The row menu items **Copy from container…** and **Copy to container…** use the
``ContainerCopyFromAction_`` and ``ContainerCopyToAction_`` prefixes and the same
full-ID suffix, and their accessible names begin with the visible label. An item
that is off keeps its name and carries the reason as its help text and as a
tooltip. The two dialogs are ``ContainerCopyFromDialog`` and
``ContainerCopyToDialog``. Both open with **Cancel** as the default button and
move focus to the path field. Their controls are ``ContainerCopyFromPath``,
``ContainerCopyFromBrowse``, ``ContainerCopyFromLimit``,
``ContainerCopyToChooseFile``, ``ContainerCopyToChooseFolder`` and
``ContainerCopyToFolder``. The two choose buttons sit in a row that wraps, so a
long label or a large text size moves the second one to a new line.
A problem with an entry shows in an assertive error
bar (``ContainerCopyFromIssue`` or ``ContainerCopyToIssue``). After **Review copy…** is refused,
the focus goes to the control that fixes the problem: **Choose folder…**, **Choose file…**, or the field
for the path or the folder in the container. The dialog then brings the bar into view without animation, with the reveal that
the forms share (``ScrollReveal``, as in the Run form): it waits for the layout that opens the bar and never moves the focus. A source that can't be copied is brought into view the same way when it is chosen. The
review is the shared consent dialog, with **Cancel** as the
default. The review of a copy into a container opens with one line, **Can replace or delete items
in the container.** (``ConsentConsequence``), and **Copy** is described with the same words. The question about a name that is already in use is
``ContainerCopyClashDialog`` with ``ContainerCopyClashKeepBoth`` (the default),
``ContainerCopyClashReplace`` (only when it is allowed) and
``ContainerCopyClashCancel``; Esc cancels. The three buttons share one row, and
each wraps its text when the label is long or the text is large. While a copy runs, the inline panel
``ContainerCopyProgress`` shows ``ContainerCopyProgressTitle``,
``ContainerCopyProgressBar``, ``ContainerCopyProgressDetail`` and the button
``ContainerCopyCancel``. The panel is not a live region, so Narrator doesn't
repeat its progress. The result of the copy is announced once, by the page's
result banner, and ``ContainerCopyOpenFolder`` is the button that can follow it.

The shell's PodWin session actions use localized accessible names and
stable IDs: **Create session** (M), **Reconnect** (F), **Check state** (H) and
**Terminate** (Y). The flyout shows only the actions that apply to the current
state. Create session and Reconnect are shown only when discovery shows a
baseline-meeting environment, no session is connected, and no PodWin session is
held; Check state and Terminate are shown only when a PodWin session is held.
Each shown action is disabled while an operation is in progress. The session-state line
is a polite live region and includes the exact session name and ID when
available, as does the separate recovery hint after an unknown outcome. Each
action opens a default-Cancel dialog naming that target and its effects before
any runtime operation. Verify in the native app that the dialog, resulting
state text, focus order, access keys, Narrator announcements, theme variants,
and 200 percent text scaling remain usable.

The Environment section **Managed by your organization** has two buttons, **Refresh**
(``EnvironmentManagedRefresh``, name "Refresh organization policy") and **Copy list**
(``EnvironmentManagedCopyList``, name "Copy list of allowed registries"). Each name contains
its visible label in all five languages (in English, Spanish and French it also starts with
it), and neither button has an access key. The three policy rows are
list items whose accessible name is one sentence, such as "WSL containers: Blocked."
followed by the row's explanation. The list of allowed registries has no scroll bar of its
own: it continues down the page, which is the one place that scrolls. It wraps long names
and keeps its text selectable. The status line under the section
(``EnvironmentManagedStatus``) announces through the shared helper like the other copy status
lines: it says when the policy was read and whether **Copy list** worked, once for each press,
and it is empty when the page opens. The line that says when the policy was read goes when
something else reads the policy, such as **Retry discovery**, so it never names a read that
is not the last one. The section is hidden when no policy is set. It is the last card on
the page, below the tiles and the capabilities, so a long list pushes nothing else down, and
the order of reading and of the Tab key is the order on screen. On the
setup card, the message that containers are turned off replaces the text of the first step
and adds no new live region. When WSLc refuses **Create session** because containers are
turned off, the card says so at once. Verify in the native app that Narrator reads each row, the
list and the status line, and that the section stays usable in high contrast and at 200
percent text scaling.

**Switch to PodWin session** has the same label and accessible name in the
flyout, on Networks, on Images, and in the Pull dialog. It opens one
default-Cancel review (``SessionSwitchReviewDialog``) that names the connection
that closes and the PodWin session. The **Set up PodWin** card keeps a gutter
beside its scroll bar so that the bar never covers the step's button.

The unavailable bar of the Pull dialog opens together with the dialog, so WinUI
never says it, and a screen reader reads what has the focus. The bar's accessible
name is therefore "Pull unavailable." followed by the reason (``SessionSwitch.PullName``,
no fixed ``x:Uid`` name), and its button gives the reason as help text.
The Volumes page's **Create volume…** button (access key L, ``VolumesCreateButton``) sits beside
**Refresh**. While it is off, its help text and tooltip give the reason. A reason that lasts until a person changes
something outside the page, that is, connecting to the session that PodWin created or updating WSLc, is also text on
the page (``VolumesCreateNotice``), because the keyboard
can't reach a disabled button. The form (``VolumeCreateDialog``) follows the pattern of the Run form.
It opens with **Cancel** as the default and the focus in **Volume name**. Each message is a text block right
after its field (``VolumeCreateNameError``, ``VolumeCreateSizeError``) and describes that field. The
line that says why **Review** (``VolumeCreateReview``) is off is the form's one live region
(``VolumeCreateReviewHint``, announced by ``controls:LiveText``), outside the scroll area so that it stays in view. While
a message shows beside a field, the line only names that field (**To continue, check this field: Volume name**), so the
reason is on screen once, and the help of the field gives way to it (``VolumeCreateNameHelp``). The link after the line,
**Go to field** (``VolumeCreateReviewLink``, whose name also says the field), puts the focus in the field and shows it
with its message. Nothing else moves the focus, so it stays put while a person types. The three forms share this pattern
(``FormReviewHint``, ``FormFieldFocus``). Each text is announced once, after typing pauses. The messages beside the fields
are said as one notification, without the text that the hint says (``FormMessageAnnouncer``). The body is kept inside the window at any text size
(``FormDialogViewport``). Verify in the native app, at 200 percent text and 900 x 640, that Narrator reads each
message once and that the reason, **Review** and **Cancel** stay in view.

The Networks page's **Create network…** button (access key K, ``NetworksCreateButton``) sits beside
**Refresh**, and gives its reason the same way (help text, tooltip, and ``NetworksCreateNotice`` for a reason that only
an update of WSLc or a connection to the PodWin session fixes). The form (``NetworkCreateDialog``) opens with **Cancel** as the default and the focus in
**Network name**. **Internal only**, **Subnet (optional)**, **Gateway (optional)**, **Enable IPv6** and
**Driver options (optional)** are in an **Advanced settings** expander that starts closed and opens by itself when
a message needs it, so a message is never hidden in a closed section. Each message is a text block right after its
field (``NetworkCreateNameError``, ``NetworkCreateSubnetError``, ``NetworkCreateGatewayError``,
``NetworkCreateOptionsError``) and a driver option message names its line. The reason that **Review**
(``NetworkCreateReview``) is off is the form's one live region (``NetworkCreateReviewHint``, announced by
``controls:LiveText``), outside the scroll
area. It names the field, and the link after it (``NetworkCreateReviewLink``) goes there and opens
**Advanced settings** when it has to, as in the volume form. A message is announced once, after typing pauses. Verify in the native app, at 200 percent text and
900 x 640, that Narrator reads each message once, that **Advanced settings** reads as expanded after a message
opens it, and that the reason, **Review** and **Cancel** stay in view.

The actions menu of a network row has **Connect container…** (access key C, ``NetworkConnect_<id>``) and
**Disconnect container…** (access key I, ``NetworkDisconnect_<id>``) before **Delete** (access key D). While one is
off for a reason of its own, a disabled item with the reason follows it (``NetworkConnect_<id>_Reason``,
``NetworkDisconnect_<id>_Reason``) and the item's help text carries the same reason. While another operation of the
window runs, the items are off without one, because the whole window waits. The list that opens from the
endpoint-count button has a **Disconnect…**
button for each container (``NetworkEndpointDisconnect_<id>_<container id>``). Its name says the container, the network
and the container's full ID, and the reason is text right below it while it is off. The dialog (``NetworkAttachDialog``)
opens with **Cancel** as the default and the focus in the list of containers (``NetworkAttachList``). Its title is the
same for every network (**Connect container** or **Disconnect container**), because a network name can have 255
characters and a title that wraps takes room from the buttons and the reason. The first line of the scrolling body names
the network (``NetworkAttachNetwork``, **Network: {name}**), and so does the dialog's accessible name. Each row's name says
the container, its short ID, its state and, for a container that can't be chosen, why (``NetworkAttachCandidate_<id>``).
**Network alias (optional)** (``NetworkAttachAlias``) has its message right after it (``NetworkAttachAliasError``). The
reason that **Review** (``NetworkAttachReview``) is off is the dialog's one live region (``NetworkAttachReviewHint``,
announced by ``controls:LiveText``),
outside the scroll area. For an alias it names the field, and the link after it (``NetworkAttachReviewLink``) goes there. A
message is announced once, after typing pauses. In the list of networks, a row that takes the focus is shown whole
(``FocusedRowReveal``), also after a dialog closes, and a click moves nothing. A dialog that is canceled gives the focus back
to the button in the row that opened its menu. After **Refresh**, the row that had the
focus before it gets it back (``RowFocusReturn``), unless the person moved on or had scrolled that row out of view.
Verify in the native app, at 200 percent text and 900 x 640, that Narrator reads each container with its state and
reason, that it reads each message once, that
the reason, **Review** and **Cancel** stay in view (also for a network with a name of 255 characters), and that an open
endpoint list's **Disconnect…** buttons turn off and on again while another operation of the window runs.

Status lines are announced through one helper, ``controls:LiveText.Announces``.
A ``TextBlock`` never raises the live-region event, so ``AutomationProperties.LiveSetting``
alone says how to announce but announces nothing. The helper reads a line once
when it has been still for 400 ms, is shown, and has text that differs from the
last text it read. Text that is already there when a page or dialog opens is not
read, and clearing or hiding a line makes its next text new again. A pull or load
status with a moving byte count names its step in ``controls:LiveText.Phase``
and is read when the phase changes, not for each count. The counts, which arrive
every 200 ms, never move the pause, so "Starting" and then "Pulling" are each
read once while the bytes move. Lines that change by themselves, such as
container state labels, the log match count and the buffer size, are not live
regions. A timer or a callback of a status line that comes after the window began
to close does nothing and stops its timer (``LateWork``, see ``development.rst``).

One voice speaks at each moment. In this order: an open dialog, then a result
banner, then a status line, then the footer. A voice that sits below one that
already says the same thing stays silent, and what it shows then counts as read,
so it does not speak when the louder voice is gone. ``VoiceOrder`` in
``PodWin.Presentation`` holds this rule, and every place that speaks asks it:

* A line behind an open dialog waits and is said when the dialog closes, with the
  text that the page shows then. It speaks only after no dialog has been open for
  400 ms, the pause that every line waits. A dialog that opens another one, such
  as the user guide that the command palette opens, leaves a moment with none
  open, and the line must not talk into the second dialog. The footer and the
  lines that the Containers page raises wait the same way. A line inside the
  dialog speaks. A dialog that gives the result of what finished behind it, the
  result of a **Run** or of **Try in sandbox**, says what the page shows for it,
  so those lines stay silent.
  The dialog loads its data after its content has loaded, because a line takes the
  text it finds at load for old news (``ContentLoadedGate``); the platform raises
  ``ContentDialog.Opened`` first and the content's ``Loaded`` event on the next
  frame, and the dialog does not depend on that order.
* A result banner is the one exception to "dialog first". It speaks at once, also
  while a dialog is open: a person who waits for the result of a pull hears it while
  the user guide is open. Nothing that speaks for the banner asks whether a dialog
  is open (``OutcomeBar``, ``InfoBarVoice``). The lines that the banner covers stay
  silent behind the dialog, and do not say the result again when the dialog closes.
* A result banner covers the status and count lines of its page while it says that
  the list was read again or that it must be read. A pull or load covers them
  while it runs. A read that fails after the banner confirmed the list is news
  again, and the status line says it. So is a read that is newer than the one the
  banner reported: an error or a warning stays open after it, and a pressed
  **Refresh** under it is confirmed by the line that reports the read, or by the
  footer on Containers, until the next result. A count that the person's filter
  changed is no read, so its line says it, also while a result is open. Lines bind
  ``controls:LiveText.Page`` and name their kind in ``controls:LiveText.Subject``
  (``Read`` or ``Count``) for this.
* The footer waits while a dialog is open and is silent when that dialog gives the
  result or when the page under it shows its own read line, a transfer or a result
  that reports the read. The footer waits until no operation runs and then for the
  same pause, so a dialog or a result that the operation ends in speaks first. The
  count caption of the Containers page is a live line that the page raises from
  code: the footer says a read of that page, and the page says only the count that
  filtering changed.
* A pressed **Refresh** or **Read** is confirmed once by whichever voice reports
  the read, also when the read looks the same as the last one: the page asks its
  read line to confirm for as long as the request lasts, and the shell does the
  same for the footer. A request that ran no read, because the person refused it
  or the app was busy, leaves nothing behind. A read that nobody pressed and that
  looks the same says nothing.
* A result that a dialog already gave, such as the result of **Try in sandbox**,
  is shown on the page without being said again.

The dialog of **Load archive** has two lines that can speak, the status and the reason.
They are never on screen together, so a moment has one voice: the status is cleared before
a reason is set, and a step that has a reason has no status. The status says what is going
on, then that the check is done or stopped. Its byte count moves, so it names its step in
``controls:LiveText.Phase`` and is read when the step changes, not for every count. The
reason sits in the line above the buttons, which never scrolls away, and is read when it
appears. It says why **Load** is off or why PodWin does not load the file. **Cancel** is the
default button of every step and gets the focus after each change of step, and while the
file is read the same button is **Stop**. After each change of step the first button
(**Check file**, then **Load**) stays off for the double-click time of Windows, at most one
second, so the second click of a double click cannot press the button of the next step; the
focus is on **Cancel** meanwhile. The facts, the notes and the consent are plain
text in an area that takes the focus, so the keyboard can scroll it at large text. The
dialog of **Add local tag** has one line that speaks, the reason beside the name field. It
says the same reason again when the person selects **Review tag…** again, or presses Enter
in the name box, which does the same. The reason is not also the description of the field
(``AutomationProperties.DescribedBy`` holds only the help of the field), so it is read once
when it appears and not again when the focus comes back to the field. Whether Narrator
treats a description this way, and whether Enter in the name box reaches **Review tag…**
inside a ``ContentDialog`` on every build of Windows, only a real PC proves. In the first
step of that dialog **Review tag…** is the default button, and Enter in the name box is
handled by the box itself, so a name that was typed is never lost to a closed dialog. In the
second step **Cancel** is the default button and has the focus. The consent names the listed
name, and a line of the review says so when the typed name was longer. A late tick of the
timer that samples the progress, and the timer that turns the first button on again, do
nothing once the window began to close (``AppShutdown``).

Setting up and switching the PodWin session add no rule of their own. They add
these rows to the voices above:

==================  ======================  ==============================================  ==============================================
Line                Voice                   Speaks when                                     Stays silent when
==================  ======================  ==============================================  ==============================================
Setup card line     status line             A step that has lasted the pause (one phase     A dialog is open: it waits for the dialog.
                    (``LiveText``)          per step), a state that only offers something   The step is over within the pause.
                                            appears, or a **Check again** finishes (its     The notice says the failure.
                                            phase is the number of the check).              The card is gone.
Shell notice        result banner           A failure or an unknown result opens it.        Nothing covers it.
                    (``InfoBarVoice``)      A result that replaces an open one is said
                                            as a notification.
Title-bar status    status line             The session status changes while the card       The setup card is on screen: it is the
                    (peer event)            is not on screen, such as on another page.      status line then. The status shows a new
                                            A step on its way and a success that has        failure while an operation runs or while
                                            no notice are said, too.                        the notice is open as a warning or an
                                                                                            error: the notice says it (``VoiceOrder``).
==================  ======================  ==============================================  ==============================================

A failure that ends an operation is said by the notice, which opens as a warning or an error,
and not again by the card or the title bar. The card shows the same failure in its own words,
and what it shows counts as read (``LiveText.ShowQuietly``), so the last step and a closing
result never speak together. The title bar sets its new name without raising its event while
an operation runs, because the notice comes when the operation ends, and while the notice is
open as a warning or an error. A failure that was already there when the status changed for
another reason, such as a connection to another session, is not new, so the title bar says
that change. A failure that the notice does not open for is not covered, so the title bar
says it. This holds also when a switch fails, because the card is not on screen during a
switch. A second failed check that finds the same as before is said again by the notice, because the bar stays open and ``InfoBarVoice`` says
the new result. The card has nothing new then and stays silent.

Every press of a copy button is confirmed, also a second press for the same
item: the status line is cleared first and then set, because the same text again
is not a change. Five bars show a result that can change while they are open: the
result banner, the result of an Agent Sandboxes action, the retained-storage notice,
the notice about earlier configurations and the notice of the shell. Their ``InfoBar``
gets its automation peer when it has loaded (``InfoBarVoice``), so a result that opens
it is read. A result that the page still holds when it is visited again is not read
again: the bar opens while the page is built, and WinUI says that a bar opened when it
applies its template if the peer exists by then. A result that replaces an open one is
said through the peer as a notification, also when the text is the same, and the bar
stays open, so WinUI does not say that it was dismissed in between.

A contract test pins the list of lines that announce, with the mode, the phase
and the subject of each. It reads the C# without comments and string literals, so
a call that is commented out does not count, and it checks that a line which
raises the event from code is reached by a real call and that a line which code
creates is listed. It fails when a ``TextBlock`` sets ``LiveSetting`` and neither
uses the helper nor raises the event itself, and when code raises the event for an
element that sets no ``LiveSetting``, because a screen reader does not treat that
element as a live region.

A result banner scrolls itself into view when it opens, and keeps correcting the
view for a moment while the page around it settles (``OutcomeBar``, see
``development.rst``): 1.5 seconds on an idle PC, and up to 10 seconds on a slow PC
whose layout keeps changing. The correction stops when a person takes over: a key or
a click anywhere in the window, or the wheel in the scroll viewer. That covers Tab
and Shift+Tab from the navigation pane or the list and an access key, which put the
focus into the viewer. A key or a click from outside the page, such as the navigation
pane, only pauses the correction: if that took you to another page, the result is
shown when you are back. A key or a click in the page ends it for good. On the Images
page the result is also brought into view again when its room changes after the
correction ended (the controls get another height, the toolbar or the bar of a session
switch wraps differently) and when you come back to the page with its viewer at the
start, for as long as you have not taken over by a key, a click or the wheel in the
page; the page keeps listening for them while the result is open, so scrolling the
controls up to the search box is not undone by a later change of room. It
does not stop for focus that assistive technology moves
through UI Automation. UI Automation calls ``Focus(FocusState.Programmatic)``, like
the page's own programmatic focus moves, and raises no key or click, so the app
cannot tell the two apart. So while a result is being shown, an element that
Narrator or Voice Access focuses inside the viewer can be scrolled out of view again
by the correction, until the window runs out or a key, a click or the wheel ends it.
On the Images page that also holds after the window ran out: a change of room can
bring the result back into view until a key, a click or the wheel in the page ends it.
A scroll that an assistive technology makes in the first second of the correction, or in the second after the focus
moved, is corrected too, because WinUI scrolls the control that gets the focus into view a moment later. That can go on
until the window runs out while a screen reader moves the focus as it reads. A key, a click or the wheel ends it at once.
No automated check covers Narrator.

When a pull or a load ends, the focus returns to **Pull image…** or **Load archive…** without a scroll, so the
result stays where the banner put it. The focus rectangle shows if the last input was the keyboard. In the smallest
window a long result comes first and its button can be out of view; it keeps the focus, and Tab or Shift+Tab
scrolls to the next control.

A refresh keeps the place of a person in the list of Containers, Images, Volumes and Networks
(``RefreshPlaceKeeper``, see ``development.rst``). When the read is over, the list goes back to where it
was, without animation, and the row that had the keyboard focus, or else the first selected row,
stays whole in view if it was. A focus that a scroll left on a row out of view that is not selected goes to the
first selected row. A row that the edge of the list had cut off goes back as it was and is not
made whole. Each page says whether that also holds when the refresh brought other rows
(``RefreshRowsPolicy``). Containers restore then too: the row keeps its place in the view, and when the row
is gone the list keeps its scroll offset. Images, Volumes and Networks restore only when the rows are the same,
so that a refresh that brings the row that **Create** just added leaves the list where the page scrolled it,
to the new row. If the list itself or a row that is not selected has the focus when the read is over, the focus
goes to the row that holds the place. A button, the search box or a
selected row keeps it. Nothing moves for a person who clicked, pressed a key, used the wheel or dragged the scroll bar
while it read, except the key or the click that asked for the read, and nothing runs after the window began
to close. Only the two passes that follow the read, and a change of the height of the list in the 1.5 seconds
after them, move the list. A scroll that assistive technology makes in between is left alone: after the passes,
a change of the view that leaves the list as high as the last pass saw it, with an offset that is neither where
that pass found the list nor where it left it, is taken for the person's, like a click, and ends the restore. A
scroll that the page makes while the list is lower or higher is the page's own and is corrected. Like the
correction of a result banner above, the passes cannot tell the focus that assistive technology moves through UI
Automation from the page's own, and no automated check covers Narrator.

The Run form, and the dialogs that create a volume or a network and connect a container, bring a
message into view when it appears (``ScrollReveal``, see ``development.rst``): the message under
the field that you work in, with the field when both fit (when they don't, by the smallest scroll,
so that the lower part of the field, where you type, stays in view), and the result of a preset
action, with the button that made it. It looks again for a fraction of a second while the layout
settles, scrolls without animation and never moves the focus. It ends when you click in the
dialog, turn the wheel over the form, press a key that moves the focus or the view (Tab and
Shift+Tab, the arrows, Page Up and Page Down, Home, End and Escape), and when the view moves in a
way that nothing explains, such as a pan with a touchpad or a scroll of a screen reader, which
send no key, click or wheel. A scroll that WinUI makes by itself to keep the field that you type
in on screen comes in the first moments, a frame or two after the message, and the reveal goes
on for it; after that, a view that moves, or that a pan holds where it was, is left alone and is
not scrolled back at every look. Typing does not end it, because the message appears
since you typed. A message is followed only while the focus is in its field, a result only while
the focus stays on its button, and the first message after a refused Review only while the focus
stays where it was. So focus that Narrator or Voice Access moves, which raises no key or click,
ends it at the next look.

**Open shell…** (H) is turned off in this version of PodWin, so no production build shows it; the
interface-test build shows it with a fake launcher. When it is on, it is in each container row's
**More** menu and in the **Actions** menu of **Container details**. When it can't be used, the
item is off, its help text and a visible line under it give the reason, and the line has its own
AutomationId. The review (``ContainerShellReviewDialog``) is a default-Cancel dialog, so the
focus starts on **Cancel**. The choice of shell is a radio group with a labeled path field. A
path that can't be used shows its reason beside the field, linked to it as its description, and
**Open shell** stays off until the path is valid. The reasons are an empty path, a space at an
end, a control character (so is a character that isn't shown or that changes the direction of the
text), and the general rule; a space that came with a paste is taken off when
the field loses the focus. When the review closes, the focus returns to where it came from, or to the
row if that is gone. **Opening shell…** is a status line on Containers that speaks through
``controls:LiveText.Announces`` like the other lines: it is read once when it has been showing for
the pause, it waits while a dialog is open, such as the review that has just closed, and it is not
read at all when the shell opens within the pause. Each shell that starts is read once. No dialog
blocks while a shell opens. The result uses the page's result banner, which speaks at once, as above.
A shell that ends or is lost later shows its report in that banner like any other late result:
the latest result owns the banner. Two reports are the exception: that a shell opened and that it
ended never replace an error, a warning or a result that offers **Refresh inventory**. A shell that
is lost, and one that could not be opened, always show their reports. Verify the menu, the review, the status line and the banner in the native app at 200
percent text scaling and in high contrast, and with Narrator.

Contributor review checklist
----------------------------

For each changed page, review the following:

* **Keyboard and tab order:** Complete every task using only the keyboard.
  Confirm Tab and Shift+Tab follow the visual reading order, controls can be
  reached and activated, and no focus trap or unexpected tab stop is present.
  Prefer the natural XAML order; use ``TabIndex`` only when the layout requires
  a deliberate change, and do not set ``IsTabStop="False"`` on an operable
  control.
* **Access keys:** Provide meaningful, localized access keys for applicable
  controls. Check for collisions with shell shortcuts and other controls on the
  page, then verify that each key focuses or activates the intended control.
* **Visible focus:** Verify the native focus indicator remains visible on
  every interactive control and is not obscured or removed by custom styling.
* **AutomationProperties:** Give interactive controls a concise, localized
  ``AutomationProperties.Name`` and a stable ``AutomationProperties.AutomationId``.
  When a name adds context, start it with the visible label, or at least keep
  every word of that label in order, so the name contains what users see.
  Ensure dynamic row actions identify the affected item; keep status updates
  understandable without relying on color. Do not give a status line that
  announces a fixed ``AutomationProperties.Name`` or ``x:Uid`` name. Narrator
  reads a live region by its name, so a fixed label would be read instead of the
  new text.
* **Theme and high contrast:** Use semantic theme brushes and native control
  states. Check light, dark, and Windows high-contrast themes, including status,
  disabled, selected, and focus states.
* **Text scaling:** At 200 percent text scaling, confirm text wraps, controls
  remain reachable, and no labels, status, or actions are clipped or lost.
* **Narrator and FastPass:** Use Narrator to check names, roles, selection,
  shortcut help, and status announcements. Run Accessibility Insights for
  Windows FastPass, inspect findings, and fix applicable issues.

Native/manual verification and ownership
----------------------------------------

Keyboard-only interaction, actual access-key handling, visible native focus,
light/dark/high-contrast rendering, 200 percent scaling, Narrator, and
Accessibility Insights FastPass all require native verification. They are
owner-gated and must remain unchecked until an authorized owner runs them and
records the evidence. No result for these checks is claimed by passing source
contracts or automated tests.

Dialog verification (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Source contracts pin that every dialog takes its theme from the window content
(``DialogTheme``) and is shown only through ``ContentDialogPresenter``. They pin
bounded, scrollable content only for the user guide, command palette, container
details, and image details dialogs. They do not prove rendering. The user
guide's section list and text are checked for keyboard navigation by the
dialog-geometry journey (Down arrow moves to the next section; Tab moves into the
text), which does not prove Narrator or theme rendering.
A source contract also pins that every dialog has the Windows 11 template (rounded
corners, a content area and a footer band). WinUI applies that style to ``ContentDialog``
itself and not to a class that derives from it, so ``DialogTheme`` gives it to every
dialog, and a plain ``ContentDialog`` gets the template that its implicit style has
(``DialogStyleContractTests``). The template has 25 DIP more around the content
than the old one. ``DialogBodyLayout`` still allows for it, with little to spare (about 170
of 176 DIP at 100 percent text), and ``DialogTheme`` raises the height at which the
template stops from 756 to 781 DIP for every dialog, so a dialog that filled it, such as
the command palette at 200 percent text, still fits, and a consent dialog may be taller
than before in a window with room for it. Only the owner's check below for a clipped body
at 200 percent text and at the 900 by 640 window proves that.
An authorized owner records, for
each dialog (user guide, command palette, connect confirmation, Pull image, image pull
confirmation, PodWin session confirmation, container details, container logs,
image details, network read confirmation, agent sandbox consent,
launch-at-sign-in confirmation, Open shell review):

* no clipped title, body, or buttons at 100 percent and 200 percent text scale;
* no clipped or unreachable controls at the 900 by 640 minimum window;
* correct System, Light, and Dark Appearance and high-contrast rendering.

These checks stay unchecked until that evidence exists.

The review of a sandbox trial has a **What to run** list as its first control, above the
fields. The list stays out of the Tab order until the dialog is open, so the review opens
on **Cancel**. The review keeps the focus on **Cancel** only until someone uses it: a key, a
click or a tap ends that, and so does a list that is opened by any means, including UI
Automation's Expand, which a screen reader or Voice Access calls and which sends neither a
key nor a click. The list then keeps the focus that it took and stays open. The list keeps
its place and the fields scroll beneath it, as the fields of
the other consent dialogs do. Tab reaches the text after the list, and Home and End move
it. The name and the command of a choice wrap at large text, so the choice on screen and the
choices of the open list are not cut off. The ``-HumanTrialProbes`` scenario drives the list with a fake runtime and reads both
reviews to their end, and it requires the text of the choice in the open list to lie inside its item. The box of the closed list shows UI Automation no text, so only a screenshot shows the choice in it. An authorized owner also records that Narrator reads the list's name
and the chosen command, and that the fields below the list show that command, at 100 percent
and 200 percent text and in high contrast.

Container logs focus (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

WinUI does not scroll a dialog to a focus that code sets. The Logs tab moves the focus by code in
four places: to **Follow** when **Stop** has the focus and the stream stops, ends or fails, to **Stop** or
**Follow** after you start from the idle prompt, to **Tail** or **Since (UTC)** when an option is
invalid, and to the acknowledgment when you copy or save without it. So that you see where the
focus is and what happened, the view brings the focused control into view. For the first two it brings
the row of **Follow**, **Stop** and the state line ("Log following stopped") when the row fits the
visible part of the dialog. For an invalid option it brings the options and the note together when they
fit. When they do not fit, the focused control wins. The announcement does not change: the state line
speaks once, through ``controls:LiveText.Announces``. The decision is ``FocusReveal.Choose``. Source
contracts pin the four places and how each one is shown, and the
``-ContainerDetails`` harness asks, after **Stop** and after a natural end, that the focused **Follow**
button and the state line are in view before it scrolls anything. If the two could not fit together in
the viewport, the button must still be in view, and the script scrolls to the state line once and prints a
note. These checks do not prove what a person sees at 200 percent text in the 900 by 640 window. An
authorized owner confirms that at 100 percent, 200 percent and in high contrast.

Session events Pause (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

The Session events dialog offers **Pause** while a watch runs. Its status line is the only
line of the dialog that announces, through ``controls:LiveText.Announces`` (see above): it
says that the watch is paused or watching once, a moment after you press the button. The
button's accessible name changes only between Pause and Resume, because a
name that counted would be read again for every event. The count is in the visible
label (**Resume (12 new)**) and in the button's description, and a silent note below the
status says how many events were dropped when more than the list holds arrived. The reasons
are behind **Details**, which opens and closes with Space or Enter.
Source contracts and the ``-Events`` harness check these bindings and the order of the
events. They do not prove what Narrator says. An authorized owner confirms with
Narrator what pressing Pause or Resume says, and that events arriving while paused say
nothing. The aim is one message: the status line speaks, and the focused button's own
name change can add a second one. If it does, the status line should stop speaking for Pause
and Resume.

Live resource usage (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

The Resource usage dialog's status line is the only line of a live run that announces, through
``controls:LiveText.Announces`` (see above). It changes when the run starts, pauses, resumes, or
stops, and it names the reason. A failed reading stops the run, so a failure is one change of the
status line like any other stop. It never changes for a reading. A line takes the text that it
finds when its dialog opens for old news, so the run that you confirmed starts after the content
of the reopened dialog has loaded (``ContentLoadedGate``), and "Live usage is on" is a change
that is read. The **Old values** label is plain text without a ``LiveSetting``, so it stays silent
while the status line speaks for the same event. The longer explanations are behind **Details**,
which opens and closes with Space or Enter. The values, the chart texts and the row names are not live regions, and a row keeps
the same name, so Narrator does not read them again for every reading. Each chart is hidden from UI
Automation, because the text under it gives the current, lowest, and highest value and the
scale. Charts use theme colors and never animate, so the Windows animation setting does not
change them. Source contracts and the ``-OwnedSession`` harness check these bindings and the
one-voice rule. They do not prove what Narrator says or how the charts look. An authorized owner
confirms with Narrator what turning live usage on, pausing, resuming, and stopping say, and
that readings say nothing. The aim is one message each: the status line speaks, and the switch
or button also announces its own state.
The owner also records the charts in light, dark, and high contrast at 100 and 200 percent text.

The Resource usage and Session events dialogs show the name and the values of the first row
without scrolling, also at 200 percent text in the 900 by 640 window, unless longer
translations or several notes at once take that room. **Details** stands under the table, and so
does the explanation of session events after the first start. When a whole row does not fit, for
example a row of live usage with its charts, the content of the dialog scrolls
(``DialogRowRoom``). The ``-OwnedSession`` and ``-Events`` journeys check the first row before
any scrolling, scroll a whole row into view, and open and close **Details** with Space.

Pull image dialog verification (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Unit tests pin what the Pull image dialog decides: which key does what in each part
(``ImagePickerKeyboard``), which pill an arrow key reaches, what is said out loud and when
(``ImagePickerAnnouncer`` and the announcement properties of the picker), how tall the body is
(``DialogBodyLayout.Fit``), where the short note about the chosen image goes
(``DialogBodyLayout.PlaceNotice``), where the first focus goes when the dialog opens and which later
moves of the focus stay the person's, also when the dialog opened before a session ran
(``DialogFirstFocus``), and that no lookup starts before the person allowed that registry.
They do not prove focus, speech, or rendering. The ``-ImagePicker`` journey checks the visible
texts, names, and focus that UI Automation reports, and ``-ImagePicker -MinimumSize`` with
``-ExpectTextScale 2`` checks that the line above the buttons, both buttons, and one whole row
stay visible. The ``-PullAndRun`` journey checks the three buttons of a starter that keeps running
(**Pull & run…**, **Pull only…** and **Cancel**) the same way, at the default window and at the
900 by 640 minimum window, so it is run at 100 percent text, with ``-ExpectTextScale 2`` and with
``-ExpectHighContrast``. It also checks the step in the title of each dialog and that **Cancel** is
the default of each review, and at the 900 by 640 window it takes the review of step 1 to the end
of its scroll area and requires that the message ends inside it and that both buttons are inside
the window. The body of the dialog gives up the extra height that wrapped buttons
take (``DialogBodyLayout.Fit`` with ``chromeExtra``). An authorized owner records, for the Store
build:

* [ ] The dialog opens with the focus in the filter box (in the reference box under **Type a
  reference**), and Narrator says that box first, not **From**.
* [ ] Tab reaches **From**, the filter box, the category buttons as one group (once, on the chosen
  button, and Narrator names the group **Starter categories**), **Start a new list** while the
  notice about a damaged list shows, the first row, and each pin
  button. The arrow keys, Home, and End move between the category buttons, and
  Enter on a row chooses it and never starts the review.
* [ ] Narrator reads a starter row as name, publisher, architectures, and reference, and a tag
  row as tag, architectures, size, date, and whether it is chosen. Badges, architectures, and a
  blocked row are said in words.
* [ ] A starter that is good for a trial, and whose image is already on this PC, has **Try in
  sandbox…** under its text. Tab reaches it after the row and before the pin button, and
  Narrator names it with the name of the starter ("Try in sandbox: Alpine Linux"). A row without
  the link has no such stop. Choosing it closes the dialog and opens the review of the trial,
  and nothing is pulled.
* [ ] **Search** or **Look up** shows the first-use notice and moves the focus to **Not now**,
  and Narrator says the notice once. A result count, a failure, a canceled lookup, and a new
  list are each said once, and pressing the same button again says the same words again.
* [ ] While a lookup runs, the first Escape stops it, wherever the focus is in the dialog (the
  search box, **Cancel search**, a row, **From**), and the next Escape closes the dialog. A held
  Escape stops the lookup once and does not close the dialog. An open **From** list takes the
  first Escape.
* [ ] Holding Enter in a search or look-up box, on a repository, in the tag filter or in the
  exact tag box sends one request, and so does holding Enter or Space on **Search**, **Look
  up** or **Show more**. When the first-use notice takes the focus while the key is down,
  **Not now** is not pressed.
* [ ] While another program holds ``image-lists.json.lock`` in the settings folder, **Take back**
  on a registry that you allowed says that PodWin couldn't save it, keeps **Take back** beside
  that text, and makes PodWin ask again. Narrator says it once, and only after the save failed:
  while a save is still running, nothing says that it failed. After the other program lets
  go, choosing **Take back** again says that PodWin will ask before it contacts the registry
  again.
* [ ] At 200 percent text scale, at the 900 by 640 minimum window, and in high contrast, the
  line above the buttons and both buttons stay visible, and the list shows at least one whole
  row. The short note about an image that has no build for this PC is in the line above the
  buttons, or at the top of the list when the window leaves the list less than one whole row,
  and Narrator reads it once, with the reference, when the image is chosen. The digest and the
  sentence in full are in the review. A notice does not rely on its caution glyph alone.
* [ ] For a starter that keeps running, **Pull & run…**, **Pull only…** and **Cancel** share one
  row. At 200 percent text scale, at the 900 by 640 minimum window, in high contrast and in
  every language that PodWin ships, no label is cut off, the three buttons and the line above
  them stay visible, and the list shows at least one whole row. Narrator reads the help of
  **Pull & run…**: the review comes first, and PodWin asks again after the image is pulled.
* [ ] The review of step 1, the Run form of step 2 and its review carry "Step 1 of 2" or "Step 2
  of 2" in their titles, and Narrator reads the title when each one opens. The keyboard focus is
  on **Cancel** in both reviews. The text of the review of step 1 is a scroll area that Tab reaches
  and that the arrow keys and Page Down scroll. At 200 percent text
  scale, at the 900 by 640 minimum window, in German and in French (the longest texts), no part of
  it is cut off, and it scrolls to its end. When a host port was moved, Narrator reads the note
  under the port once when the form opens. After the launch, Narrator reads the result dialog of
  the run once, and then the one result on the Images page once.

These checks stay unchecked until that evidence exists.

Settings verification (owner-gated)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Source contracts pin the Windows Settings card pattern: each setting is one
card with a header, a description, and at most one control on its own row below
the description, and binary choices use toggle switches. The start-at-sign-in
card keeps its toggle in a right-hand column, with its status below. Every
section after **Appearance** is a collapsed expander: **Updates and startup**,
**Agent sandbox defaults**, **Privacy and diagnostics**, and **About PodWin**.
The Microsoft Store build is the one that is distributed. It shows a text-only
**Microsoft Store updates** card with no update action, and one **Start at
sign-in** toggle. The Direct build's update actions and its own start-at-sign-in
toggle belong to legacy code that is not distributed, so the owner run covers
the Store build only. These contracts do not prove native behavior. An
authorized owner records, for the Store build:

* [ ] Tab and Shift+Tab reach the **Appearance** list, each section expander,
  and, with the sections expanded, the start-at-sign-in toggle, the sandbox CPU
  and memory boxes, **Open logs folder**, and the About actions in reading
  order, and each access key reaches its control.
* [ ] Narrator announces each control's role, state, and a name that includes
  its card header or visible label, and announces start-at-sign-in status
  changes.
* [ ] Card borders, toggle on and off states, and focus visuals remain distinct
  in light, dark, and high-contrast themes.
* [ ] At 200 percent text scale and the 900 by 640 minimum window, headers and
  descriptions wrap without clipping, and each control stays visible and
  reachable.

These checks stay unchecked until that evidence exists.

Shell discovery source contract
-------------------------------

=================  ============================================================
Control            Label-in-name and context
=================  ============================================================
DiscoverButton     Name follows the visible **Discover** or **Retry discovery**
                   label; HelpText supplies existing WSLc session context.
                   AutomationId remains ``DiscoverButton`` and access key ``D``.
=================  ============================================================

The initial notice describes discovery only; **Checking WSLc** replaces stale
notice text when the view model starts discovery. Source contracts do not
establish Narrator announcements or native UIA behavior.

Run form rows
-------------

Each row of the Run form (an extra port, an environment value, a folder or a volume) has a
name, its fields, one message beside each field, and a **Remove** button. The button is the
last control of its row in the tab order and in the order that a screen reader reads, and it
sits in the top right corner of the row. A new row takes the focus in its first input, which
the dialog finds by name (``RunRowFocus``), so Narrator reads the field and not "Remove
additional port 1". After **Remove**, the focus goes to the first input of the row that took
its place, else of the row before it, else to the **Add** button of that group, so another
press of Space can't remove a second row. Source contracts pin the order of the controls in
the row templates and the names that the dialog looks up, and ``RunRowFocusTests`` pin the
decisions. The ``-ContainerRun`` journey checks the focus after each add and removal in the
QA VM. None of this proves what Narrator says.

High-contrast and text-scale owner run book
-------------------------------------------

Owner-only NativeSmoke run against the Store smoke build. A pass proves only what each ``run.log`` marker line prints. Automation and
Accessibility Insights FastPass find some failures; neither proves accessibility, speech, announcement
timing, or usable high-contrast visuals, and a clean run is not an accessibility claim.

Precheck; stop on any failure. From the repo root on an unlocked, exclusive desktop,
``(Get-Command .\tools\Test-Startup.ps1).Parameters.Keys`` must include ``MinimumSize``, ``ContainerDetails``,
``DialogGeometry``, ``ExpectHighContrast``, ``ExpectTextScale``, and ``EvidenceDirectory``, and the harness must
print the marker names used below. Build and gate the Store smoke payload as the "Native UI Automation" section of
the development guide (``docs/development.rst``) describes; the harness refuses a wrong payload. Record Contrast themes, Text size, Narrator, and display scale
(Settings > System > Display > Scale) before run A.

Paste once into Windows PowerShell 5.1 at the repo root, with no input during runs. Each run gets a
new evidence directory, tees output to ``run.log``, and throws on a nonzero exit code or when the marker is not
logged. The helper checks the ``MEASURED: environment`` line that the harness prints: a line-anchored,
case-sensitive match (``Select-String -CaseSensitive``), so a similar line or different casing cannot pass::

    function Invoke-Q65fRun([string]$RunId, [string]$Marker, [string[]]$Flags) {
        $ErrorActionPreference = 'Continue'
        $exe = (Resolve-Path -LiteralPath 'artifacts\qualification\native-smoke\PodWin.exe' -ErrorAction Stop).Path
        $ev = (New-Item -ItemType Directory -Path "artifacts\qualification\q65f\$RunId" -ErrorAction Stop).FullName
        $log = Join-Path $ev 'run.log'
        powershell.exe -NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -File .\tools\Test-Startup.ps1 -Executable $exe -ExpectChannel Store $Flags -EvidenceDirectory $ev 2>&1 | Tee-Object -FilePath $log
        $code = $LASTEXITCODE
        if ($code -ne 0) { throw "${RunId} exited with code $code" }
        if (-not (Get-Content -LiteralPath $log | Select-String -CaseSensitive -Pattern $Marker -Quiet)) { throw "${RunId}: marker $Marker not logged" }
    }

Before run A, set Contrast themes on and Text size 100 percent. Run A, B, C, and D in order, each only after
the previous one returns without a throw. Before C, set Contrast themes off and Text size 200 percent; never change display scale::

    Invoke-Q65fRun -RunId 'A-hc-minimum-size' -Marker '^MEASURED: environment HighContrast=True TextScale=1 RasterizationScale=' -Flags '-MinimumSize','-ExpectHighContrast'
    Invoke-Q65fRun -RunId 'B-hc-container-details' -Marker '^MEASURED: environment HighContrast=True TextScale=1 RasterizationScale=' -Flags '-ContainerDetails','-ExpectHighContrast'
    Invoke-Q65fRun -RunId 'C-text200-minimum-size' -Marker '^MEASURED: environment HighContrast=False TextScale=2 RasterizationScale=' -Flags '-MinimumSize','-ExpectTextScale','2'
    Invoke-Q65fRun -RunId 'D-text200-dialog-geometry' -Marker '^MEASURED: environment HighContrast=False TextScale=2 RasterizationScale=' -Flags '-DialogGeometry','-ExpectTextScale','2'

Read each ``run.log`` marker line yourself; flags alone are not evidence. Never reuse a RunId; a retry takes a new
one, such as ``B-hc-container-details-r2``. Under high contrast, a skipped Light or Dark luminance check is SKIPPED,
not visual proof. Record RunId, exit code, marker line, skipped checks, and sanitized residual failures (AutomationId,
Name, ControlType, rectangle). Share no unredacted logs, absolute paths, account names, or connection identifiers.

Hands-on, owner only, after run D and before restore (still 200 percent, Contrast themes off): start the
NativeSmoke ``PodWin.exe`` with no arguments. For synthetic rows, confirm the connection consent that names the
fake connection, not real WSLc, and cancel unrelated operations (create, terminate, pull, start, stop, remove).
With Narrator on (Windows+Ctrl+Enter if off), check Containers, Images, Settings, container details, and image
details: record announced names, dialog titles, focus, and Escape or Close return. Image details open with
synthetic data. Run Accessibility Insights FastPass on the same surfaces. A dialog the fake cannot populate is
never "passed."

Restore when finished, including after a throw you do not retry: set Contrast themes, Text size, and
Narrator back to the values recorded before run A. Display scale was never changed, so it needs no restore.
