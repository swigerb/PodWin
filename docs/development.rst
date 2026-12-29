=================
Developing PodWin
=================

This document covers building, testing, packaging, and validating PodWin. For
the product overview and user documentation, see `README.rst <../README.rst>`_.

Requirements
--------------

Windows 11 22H2 or later; .NET SDK 11.0.101 for development. ``global.json``
disables roll-forward, so a newer SDK patch is not used silently: the
self-contained runtime recorded in the committed third-party notices must match
the one the build ships. The .NET 11
runtime and Microsoft.Extensions 11 dependencies do not widen native WSLc,
Store, or ARM64 qualification. See the `official .NET 11.0.1 release notes
<https://github.com/dotnet/core/blob/main/release-notes/11.0/11.0.1/11.0.1.md>`_.
PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0.
PodWin does not block newer WSLc versions. After successful discovery, PodWin shows
the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0; it never blocks.
PodWin shows the same notice, with a separate Windows-build sentence, when the Windows build is 26100 or later and not one of the reviewed builds (26100, 26200, 26300 and 28000); it never blocks.
PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions,
with the reason shown. Host and Direct/Store channel gates apply. PodWin runs on x64 and Arm64. Hands-on verification covers x64 on Windows 11 builds 26100, 26200 and 26300 and one Arm64 device (a Snapdragon X2 Elite PC on build 28000 with WSLc 3.1.0: image pull and removal, Run, Start, Stop, Restart, Delete, inspect, logs, resource usage, session events and Agent Sandbox). Newer Windows builds run with an informational notice. The human sandbox trial is on for x64 and Arm64: ``RuntimeCapabilities.HumanSandboxTrialPcs`` is a table of architecture and Windows build pairs, and the oldest row of a processor is its floor, so every build from 26100 on is allowed, also between the rows and newer than 26300. The x64 rows (builds 26100, 26200 and 26300) have a recorded real-host result. The Arm64 row is there because WSLc supports Arm64; no real-host result is recorded for it.

PodWin is built with WSLc SDK 3.1.0. On builds 26100 and 26200, owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later. On build 26300 and later, installed runtimes 3.0.3 or later work for those routes.
Agent Sandbox streaming requires installed WSLc runtime 3.0.5 or later on every build.
Ordinary container actions use ``ContainerCreateStartStopDelete`` and keep every SDK gate:
a recognized architecture, Direct or Store channel, Windows build 26100 or later, the exact SDK package 3.1.0, and the runtime and client floors.
CLI-route reads, file copies and image, network and volume removal require Windows 11 build 22621 or later,
and WSLc client 3.0.3 or later.
Creating a volume or a network, and connecting or disconnecting a container, use the same route and host gates, and need
WSLc client 3.1.0 or later:
``ResourceCreationCapability`` adds that floor on top of the removal capability and adds no
``RuntimeOperation`` member. The option names that PodWin sends were checked against the WSLc 3.1.0
source only. PodWin sends ``--driver`` only for a volume, never ``--driver``, ``--label`` or ``--ip-range``
for a network, and never ``--force`` or a prune command. For a connection it sends only ``--network-alias``,
before the two full IDs, and never ``--ip``, ``--link``, ``--link-local-ip`` or ``--driver-opt``.
``ConnectionService`` checks the connection, the prerequisites and the identity of the session before each of these
four commands, and before the removal of a volume or a network, in one step. A stop in that step throws
``CommandNotStartedException`` with a reason (connection, session, requirements, or a check that couldn't be made). The
view models of all six changes show "not started" with that reason and read no list, because no command ran. An
exception from the command itself stays an unknown result.
The route table also lists GPU and VHD volumes as SdkOwner operations, but neither
has an SDK product path: no UI or App caller exists, ``EnableGpu`` is false, and
``RuntimeOperation.VhdVolumes`` is only a route-table entry. PodWin creates VHD volumes
only through the CLI route above (``volume create --driver vhd``). Consent and ownership
gates remain unchanged.
PodWin can read one on-demand, session-wide resource usage snapshot of the running
containers in the exact PodWin session after consent. Live usage is a
separate switch in that dialog. It is off by default, asks its own consent, and
repeats the same read about every 2 or 5 seconds only until you stop it, close the
dialog, minimize the window, change the session or give no input for 10 minutes, or until
a reading fails; runtime metrics that are not reported are shown as "Not reported". WSLc has no
stats stream, so live usage repeats the finite read: the next one starts one
interval after the previous one ended, a turn that finds another owner operation
running is skipped, and a reading that
takes longer than 30 seconds fails. Open Watch
session events from the session status flyout in the title bar. Choose Start
watching in the dialog to start the stream; events from before Start are not
available. Pause stops showing events, not reading them: the stream keeps
running, new events are held (the same 100-event limit applies, and dropped
events are counted and named) and counted on the Resume button. Stop, a stream
that ends, or a changed session ends the pause and shows what was read. If the
stream ends or fails, or the PodWin session or owner changes, the dialog
marks the watch disconnected and the timeline incomplete.
An installed CLI alone does not guarantee healthy WSL components.

Core's ``RuntimeCapabilities.Evaluate`` returns operation routes (CLI or SDK owner)
and all unavailable reasons for view models, without probing or changing runtime
state. CLI client and installed runtime versions are accepted at floor 3.0.3 or later,
including zero-revision forms. Only missing, malformed, prerelease-shaped or
older-than-3.0.3 versions fail closed. Newer client versions do not block CLI reads,
mutations or discovery. On builds 26100 and 26200, SDK-owner operations require
installed runtime 3.0.5 or later; on build 26300 and later, installed runtime 3.0.3 or later
works for those routes. The exact SDK package pin is 3.1.0. Ordinary container
actions use ``ContainerCreateStartStopDelete`` and keep every SDK gate, plus the
WSLc client 3.0.3 or later floor. CLI-route reads, file copies and image, network and volume
removal require Windows 11 build 22621 or later and WSLc client 3.0.3 or later.
Callers supply ``InstalledRuntimeVersion`` from independently established installed
service/runtime version evidence (for example, previously obtained session-manager
version metadata), never by copying the client or package version. Pass ``null``
when unknown; the evaluator performs no probes or SDK compatibility negotiation.
This allowlist does not replace the SDK's runtime negotiation or prove runtime health.
JSON stats/events use CLI; GPU, VHD volumes, environment creation,
pull, container create/start/stop/delete, and non-TTY process APIs use the SDK owner.
Restart policies, HostLoopback, SDK network inventory, and SDK TTY are unavailable; there is
no route substitution. External Terminal (Open shell) uses the CLI route when the WSLc client and
the installed runtime are both 3.1.0 or later (``ShellQualification``); a newer version never
turns it off.
Windows build 22621 is the Direct app and code-policy floor, not a verified SDK
minimum. The Store manifest requires Windows 11 24H2 (build 26100). Store
packaged SDK activation and PodWin-owned sessions are qualified on Windows 11
24H2, 25H2 or 26H2 (builds 26100, 26200 or 26300), x64 with WSLc 3.0.5, and on
one Arm64 device (build 28000, WSLc 3.1.0). CLI
read capabilities are independently available on those reviewed hosts.
Other SDK OS builds from 26100 run with an informational notice and remain unverified.
Arm64 verification covers only that device and its tested operations: image pull and removal,
Run, Start, Stop, Restart, Delete, inspect, logs, resource usage, session events and Agent
Sandbox. It does not cover Load archive, the human sandbox trial or anything that is new in 2.0.
This models reviewed API coverage, not completed SDK integration, runtime health,
GPU hardware qualification, or consent to start a VM or mutate resources.
Owner-only qualification is still required before treating other
Windows builds or Arm64 devices as verified. Fake-backed tests do not prove native qualification.

Feature evidence: WSL 3.0.3 commit ``15ea3b3846c5f18318722d1381186b2ff6ed72eb``
(``src/windows/wslc/tasks/ContainerTasks.cpp``, ``services/SessionService.cpp``,
``commands/ContainerCreateCommand.cpp``, and ``src/windows/WslcSDK/winrt/wslcsdk.idl``);
CLI contracts also checked at 3.0.4 commit ``ce886386d3093e339593e2729a0721972546fa69``.

The app remains usable for dependency diagnosis without a WSLc session.
Discovery does not create sessions. Connecting can activate an existing
session's VM. Docker Desktop containers are not WSLc containers and will not
appear in PodWin. PodWin does not connect to Docker Desktop's Docker Engine
endpoint; WSLc itself still uses guest engines and internal sockets.

Build and run
-------------

From a Windows PowerShell terminal in this repository::

    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj
    dotnet build src\PodWin.App\PodWin.App.csproj
    & .\src\PodWin.App\bin\Debug\net11.0-windows10.0.26100.0\win-x64\PodWin.exe

The NuGet configuration intentionally uses only public nuget.org, never an
internal organizational package source. No Visual Studio extension is needed.
Package versions for every project are centralized in Directory.Packages.props.
The pinned .NET 11 SDK supplies C# 14 and the latest recommended analyzers;
.editorconfig defines naming, file-scoped namespaces, and using placement.
Nullable analysis and build-time code style are enabled. Release and CI builds
treat warnings as errors, including NuGet auditing of direct and transitive
dependencies at all advisory severity levels. Validate these gates with::

    dotnet build src\PodWin.App\PodWin.App.csproj -c Release
    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release

The standard test command above includes production presentation-assembly tests,
not linked source copies, without building or loading WinUI. The existing test
project hosts both Core and presentation coverage; fake command runners and
settings stores exercise discovery, cancellation, observability, and save failure.

The test project explicitly declares ``IsTestProject`` so ``--no-restore`` fails
with the missing-assets error in an unrestored checkout instead of silently
skipping execution. Restore first when assets are missing. Exit 0 alone is not
test-execution evidence: require a fresh TRX with positive executed counts.
The CI step invalidates only its previous ``core-x64.trx`` before running tests,
preserves a nonzero test exit as failure, and validates the new report before
proceeding. The gate checks successful summary/counters and matching result
entries; explicit skips are allowed only alongside executed, passing tests.
The CI step also runs with ``--blame-hang`` using a 15-minute inactivity
timeout and no dump: a hung test host is terminated, the step fails, and the
log lists the tests that were still running.
Run its synthetic artifact and production-caller regressions without restore,
packages, or runtime operations::

    .\tools\Test-CoreTestResultsGate.ps1

User guide markup
~~~~~~~~~~~~~~~~~

PodWin ships ``docs/user-guide.rst`` and reads it with its own parser. GitHub and other tools
convert it, so the ``User guide`` workflow converts it with a pinned docutils and fails on any
message, including INFO messages such as a duplicate link target. Give a link whose label
repeats another link or a heading two underscores at the end. Python and docutils are needed
only for this check, and the Store package contains neither. Run it with::

    python -m pip install --require-hashes --only-binary :all: -r tools\user-guide-requirements.txt
    python tools\check_user_guide.py

UI smoke source contracts
~~~~~~~~~~~~~~~~~~~~~~~~~

``UiSourceContractTests`` embeds the production App, shell, and seven page XAML
files at test build time. It uses XML, not WinUI activation, and works independently
of the test process's working directory or a checkout beside the test binaries.
The existing x64 CI test step includes these tests without an app launch job.
Run just this slice with::

    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release --filter FullyQualifiedName~UiSourceContractTests

Contracts cover page class declarations aligned with navigation destinations,
menu tags/order/labels, Settings visibility, keyboard accelerator declarations,
disabled Frame history, selected automation IDs/names, WinUI resource dictionary
inclusion, a shell theme brush, and system/light/dark choices. Negative cases
mutate freshly loaded production XAML in memory and require the specific broken
contract's diagnostic. No production source is changed by the tests.

These are source prerequisites, not native UI Automation or startup validation.
They do not resolve compiled resources, instantiate pages, execute event handlers,
verify actual page routing, or prove runtime isolation/accessibility/theme behavior.
They complement, and must not replace, the seven-page startup smoke described
below. No startup or runtime composition changes are made by these source tests.

Native UI Automation uses a separate ``NativeSmoke`` configuration, not the Release
executable. Production startup automatically discovers WSLc, so merely avoiding
the Connect button is not runtime isolation. Do not automate a production launch
on a shared host without separate runtime authorization.

``NativeSmoke`` compiles an in-memory command/settings/owner/storage/updater and
runtime-prerequisite fake. The production ``SdkPrerequisiteProbe``,
``RuntimePrerequisites``, and their ``wsl.exe`` ``CommandRunner`` are compiled
out, so the startup and inventory prerequisite gates never probe the host.
Only exact discovery and scoped synthetic inventory arguments are accepted; no
WSLc process, SDK owner, settings/diagnostic file, or update request is created.
The smoke has its own process-specific instance key and skips Velopack startup
hooks. The fake source is excluded from all other configurations, with no command
line or environment opt-in.

``NativeSmoke`` builds for either channel. The channel is chosen when the app is
built and never at run time, so a production build cannot show another channel's
screens.

* The Store smoke build is the main one. ``-c NativeSmoke -p:PodWinChannel=Store``
  compiles the real Store screens: the Microsoft Store footer label, the Store
  updates card, and the Store **Start at sign-in** section. It is unpackaged and
  test-only. It has no package identity, ``WindowsPackageType`` is ``None``, and
  ``ValidatePodWinChannel`` fails a NativeSmoke build that would package or sign
  anything. The Store startup task is an in-memory fake that starts Disabled and
  records what the app asks of it. The build never calls ``Package.Current``,
  ``StartupTask`` or ``ApplicationData``, takes its version from the assembly,
  and does not reference Velopack.
* The Direct smoke build, ``-c NativeSmoke`` without a channel, is legacy. Only
  ``-UpdateRestart`` and ``-UpdateRestartFailure`` use it. They are legacy checks
  of the Direct updater, which is not distributed, and they refuse a Store build.

Compiled payload gates keep each build to its own channel. They reject fake
types, the fake startup task and smoke launch arguments in the Direct and Store
production assemblies, and production adapters, Windows package calls and
Velopack startup references in either smoke assembly.
``tools\Test-UiSmokePayloadGate.ps1`` runs them for both pairs of builds. The
gates read metadata type definitions and references without loading the app; they
do not rely on raw string boundaries, which can miss shared metadata string-heap
suffixes.

By default, the fake refuses every owned-session request. Inside ``NativeSmoke``
only, ``--native-smoke-owned-session`` lets the shipped ``PodWin`` request (two
CPUs, 2048 MB) create, check, and stop one in-memory owner. New sessions are named
``PodWin`` in both channels unless the person types another name, so one fake
answers both. ``--native-smoke-owned-start-failure`` makes that start fail so the
unknown-outcome recovery text appears. ``--native-smoke-late-termination``
creates and checks that same owner but raises ``Terminated`` on a background
thread only after the default 10-second termination confirmation timeout plus a
margin. The native harness requires the transient unknown-outcome notice and
Check state recovery hint, then requires that warning notice to close, the
owned-session flyout state and session status to show Stopped, and the hint to
disappear. Its final Check state confirmation must return Stopped without a new
runtime dispatch or read. The release consent at normal close also requires the
session flyout to be absent when the dialog's primary button first appears.
Each step still needs its confirmation.
While that owner is confirmed Running, a separately confirmed network read
returns one synthetic network with no endpoints. The scenario also declines, then
confirms, the owned network read and checks the synthetic ``podwin-smoke`` network.
Its endpoint button is checked in the row's keyboard order, opens the
``PodWinInfoFlyout`` with the endpoint title, no-endpoints text, and help text,
and Escape returns focus to the button.
The decline runs under the Light appearance and the confirmation under Dark; each
network read dialog's background luminance is measured to prove it follows the
in-app Appearance.
The fake rejects any other request, storage path, or read, cannot reconnect, and
refuses the owned-session scenario arguments together. Core tests drive all
three scenarios and the network read through the production view models; the
native harness drives all three through their consent dialogs, including the
declined and confirmed network read in ``-OwnedSession``. The owned network read
keeps a confirmed detached read through the owned-network reader. On x64, the
harness then reconnects, re-reads through the production mutation-inventory
reader, and opens Delete for the unused synthetic network. In Dark it verifies
the exact network, short ID, driver, and session, makes Cancel the default, and
captures ``network-delete-confirm-dark.png`` when evidence is requested. It
requires that Cancel records no network mutation. Non-x64 hosts skip the network
read and Delete step with a clear log line.
On x64, the ``-OwnedSession`` run reports WSLc client 3.1.0 (the first version that creates a network) and
then creates networks through **Create network…**, with ``zz-`` names. The form check runs again at 900 x 640
and puts the window back. The form refuses a taken name, ``bridge``, ``-bad``, a subnet with host bits, a subnet
that is no address, a gateway outside the subnet, an IPv6 subnet without IPv6 and a driver option without an
equals sign, and dispatches nothing. Each reason has to be in the form once, beside its field and in place of the
field's help. The line next to **Review** names the field, and its link, chosen with Enter after the form was scrolled away,
has to focus the field and show it with its reason (``Assert-FormFieldRefused``, for all three forms). Where the
two together are taller than the form, the whole reason is enough. At 900 x 640 the
line that says why **Review** is off, its link, **Review** and **Cancel** lie inside the window with the advanced settings
open. Cancel is the
focused default in each review, the review of a network with every option and of a plain network name every
value that is sent, and Cancel dispatches nothing and leaves no result. Then it creates ``zz-net`` with a subnet,
a gateway, **Internal only** and one driver option, and requires the success result, the exact ordered trace with
one ``owned:network-create:zz-net`` dispatch, and the new row in view with a **Delete** action that is on. The
other names give the other results: ``zz-race`` exists in WSLc but not in the list (already exists, nothing
changed), ``zz-unknown`` gets no answer (unknown, and the list is read once), ``zz-lag`` is left out of the
first list read (the warning that the list doesn't show it yet, and one **Refresh inventory** settles it) and
``zz-refresh-fails`` fails the first list read (the failed-refresh warning, which is also checked at 900 x 640,
and one **Refresh inventory** settles it). The read that settles the result is the first time that the list shows the
row, and the page brings it into view as it does when the list was read at once, so the harness requires the row in view
after both of these reads. At 200% text the list shows three rows, and the fourth is below the visible part until the
page scrolls to it. ``NativeSmokeNetworkCreateTests`` runs the same services on the same
fake and pins each of these traces and read counts in the script.
The same run then connects and disconnects containers. In this launch only, the owned fake holds seven more
containers: ``smoke-web`` (running on the bridge, publishing ``127.0.0.1:8081`` to ``80/tcp``), ``smoke-stopped``
(exited), ``smoke-host`` (host network) and ``smoke-fails``, ``smoke-unknown``, ``smoke-lag`` and
``smoke-refresh-fails``, which give the other results. The fake accepts ``network connect`` and ``network disconnect``
only for a network that the run created or ``podwin-smoke``, for a container that it holds, and with the exact argument list that PodWin
sends (``--network-alias`` before the two full IDs when there is an alias). It throws on any other list, so a wrong
list fails the run. Like Docker, it keeps for each container the network mode that the container was made with and the
entry of each network that it is on: a connect adds an entry, a disconnect removes one and the mode never changes, so a
container can leave the network that it was made on. It refuses a connect to a network that the container is on and a
disconnect from one that it is not on. The journey opens the Connect dialog of ``zz-net``, requires the title that every
network shares and the first line that names the network (**Network: zz-net**), and requires the reason that ``smoke-host``
can't be chosen, with **Review** off. It requires an alias of ``-bad``, ``bad-`` or ``a b`` to be refused beside its
field, with the link to it next to **Review**, and it puts the window at 900 x 640 to require the reason, **Review** and
**Cancel** inside it. Cancel is the focused default in each review, dispatches nothing and leaves no result: the Connect review of
``smoke-web`` with the alias ``web-1``, which says that ``zz-net`` is internal only, the Disconnect review from the
endpoint list, which names the published port and
does not say that this is the container's last network, and the Disconnect review of the endpoint container of
``podwin-smoke``, which does, in the line above the fields. At 900 x 640 that whole line has to be in view before
anything scrolls, above the full IDs. Then it connects ``smoke-web`` (one ``owned:network-connect:zz-net:smoke-web`` dispatch,
one list read and the success result) and disconnects it from the endpoint list (one
``owned:network-disconnect:zz-net:smoke-web``). The other containers give the other results: ``smoke-fails`` (WSLc
reported a failure), ``smoke-unknown`` (unknown), ``smoke-lag`` (the warning that the list doesn't show it yet, and one
**Refresh inventory** settles it) and ``smoke-refresh-fails`` (the failed-refresh warning, which is also checked at
900 x 640, and one **Refresh inventory** settles it). The journey ends with ``smoke-endpoint``, which was made on
``podwin-smoke``: it disconnects it from that network and requires the success result (the list shows it off the
network, although its mode still names ``podwin-smoke``), requires the Connect review of ``podwin-smoke``, which is not
internal only, to say that the container can reach your network and the internet (Cancel dispatches nothing), then
connects it to ``podwin-smoke`` again, with one
``owned:network-disconnect:podwin-smoke:smoke-endpoint`` and one ``owned:network-connect:podwin-smoke:smoke-endpoint``
dispatch. ``NativeSmokeNetworkAttachTests`` runs the same services on the
same fake and pins each trace, read count and argument list in the script. The old-client state (WSLc older than
3.1.0) has no harness path, because the fake reports 3.1.0 for the whole run; the unit tests and the XAML tests cover
it. Only a confirmed Delete, Create network, Connect or Disconnect review dispatches a network mutation: the
``network remove``, ``network create``, ``network connect`` and ``network disconnect`` commands above, each once.
``--native-smoke-large-inventory`` serves the same 1,000 synthetic containers and
images on every read, never fails a read, and can be used with ``-MinimumSize``.
``tools\Test-Startup.ps1 -LargeInventory`` times three filters (a UIA-observed
upper bound) and checks that an unchanged refresh keeps the list scroll offset,
keyboard focus, and selection on Containers and Images. When a list loses its
offset, it prints the height of the list before and after, what the page showed
before and after (the frame, the scrollers, the row and the footer) and what
changed in it while the refresh ran. On Images it also compares
the heights of two different rows that show unknown usage. Where the list shows
only about one row at a time, as at 200% text in the smallest window, it scrolls
the list in steps of 10% and looks again until it has seen two different rows
whole. A row that the edge of the list cuts off is never measured.
At the smallest window the selection area that opens under the Containers list
makes the list lower and leaves its scroll offset, so the selected row could
slide below the visible part. The page looks at the list before the selection
changes. When the list got lower and the row that holds the person's place (the
row that has the focus, selected or not, or else the one selected row) was
wholly in view and is not now, the page scrolls it back without animation, as
late work (ContainerListPlace in src\PodWin.Presentation). A click that deselects
a row leaves the focus on it, so that row holds the place and not the one that
stays selected. A row that the person had scrolled out of view stays where it is.
When the refresh check of the large inventory scenario times out, its message
says whether the row is missing from the UI Automation tree or is not selected or
focused. It then needs the row in view, selected and focused at the same moment,
and when that times out it prints which of the three was missing at its last look
(RefreshRetentionRowFailed).
After the failing start, closing PodWin asks for explicit consent because the
session outcome is unknown. Declining keeps PodWin open and releases nothing.
Confirming releases only PodWin's retained owner handle for that exact request;
the WSLc registration is released, the disk and ownership record are retained,
external sessions are not terminated, and the session is not confirmed stopped.
The default scenario (default 1200 x 800 effective-pixel window) also asserts, on every destination, that the wrapped page description matches its resource text and is fully visible. On Images it opens the image-usage text flyout by keyboard, checks the exact usage note, and requires Escape to restore focus. The separate ``-ContainerDetails`` journey checks the exact visible text and accessible names of the published-port rows, not only their bounds. The default scenario then opens the **WSLc session** flyout from the title-bar **SessionStatusButton**, checks that the flyout lies inside the window with its session picker and every visible flyout action button fitting inside it, and closes the flyout. After connecting to the external fake session, it also verifies the **External · Read-only** capability pill and the create-session guidance; ``-OwnedSession`` verifies the owned pill after an explicit connect and ``-ImagePull`` verifies the held-owner guidance and then the **PodWin-owned** state after switching. With ``-EvidenceDirectory`` the default run saves ``shell-status-<disconnected|connected|owned|unknown>-<light|dark>.png`` for each session state it reaches, ``environment-disconnected-<theme>.png``, and ``prerequisite-checklist-<theme>.png``. Networks also checks its subtitle and saves ``networks-subtitle-<default|minimum>.png``. Agent Sandboxes requires the status beside the **Agent connection** heading to be drawn whole: the NativeSmoke build publishes how its text was laid out (``NativeSmokeTextLayoutProbe``), and the text must not be trimmed at any window or text size. The harness scrolls the status into view first, without moving the focus, because the page stands where the last step left it and UI Automation gives an element that is scrolled out of view an empty rectangle.
The Default, ``-Maximize``, ``-LargeInventory``, and ``-ContainerDetails`` scenarios require an effective display work area of at least 1920 x 1080, measured from the monitor owning PodWin at its native rasterization scale. The harness fails before scenario checks with ``DisplayTooSmall`` when that minimum is unavailable; qualification covers a clean 1920 x 1080 display at 100% and the 2560 x 1440 effective-pixel runner.
``-ContainerDetails`` runs alone except with ``-PseudoLocale`` or ``-Language <locale>``. A run with a language, or with the pseudo-locale, also reads the health value of a container in the details card: it has to sit inside the card, with its icon in a column of its own beside the text. The icon is text in the icon font, so it grows with the text size as the word does (a ``FontIcon`` keeps its size, and at 200 percent text a tiny icon stood high beside a large word). The harness reads the width of the icon from where the word starts, less the gap that the app leaves behind the icon, and requires at least 12 DIP times the text scale, in ``Get-HealthIconProblem``.

``-OwnedSession`` checks where Networks leaves its list at 900 x 640 in three cases, each by itself and each with the offset,
the viewport, the scrollable height and the row in the log (``MEASURED: Networks at 900 x 640``). On the first open the list
has to start at offset 0 with its first row whole, and the session button has to say the whole session state in its name when
the title bar shortens it. After a dialog closes, and after a refresh, the row that has the focus has to be whole. The last
row is scrolled partly out of view before the dialog opens, so a list that only keeps its offset fails the check.

The scenario switches are ``-OwnedSession``, ``-SessionSwitch``, ``-AltF4Close``, ``-OwnedStartFailure``,
``-LateTermination``, ``-MinimumSize``, ``-LargeInventory``, ``-ImagePull``, ``-ImagePicker``, ``-ManagedPolicy``, ``-Volumes``,
``-AgentSandboxes``, ``-AgentSandboxKill``, ``-AgentSandboxMcpEnable``,
``-AgentOperationConsent``, ``-SandboxDestinations``,
``-RetainedStorage``, ``-StorageInsights``,
``-RetainedReusablePlainClose``, ``-RetainedReusableClose``,
``-RetainedReusableSettingsClose``, ``-RetainedReusableCancelRaceClose``,
``-CommandPalette``, ``-DialogGeometry``, ``-PseudoLocale``,
``-OffscreenPlacement``, ``-TitleBar``, ``-ConsentPreview``, ``-UpdateRestart``, ``-UpdateRestartFailure``, ``-MissingGuide``,
``-CrashPreview``, ``-Maximize``, ``-ExpectDisplayScale``, ``-ExpectTextScale``,
and ``-ExpectHighContrast``.

Scenario switches are plain switches: the harness resolves the selected scenario at
runtime and rejects incompatible combinations before launching PodWin. Allowed
combinations are ``-AgentSandboxes -MinimumSize``,
``-LargeInventory -MinimumSize``, ``-AgentSandboxes -PseudoLocale``,
``-CommandPalette -PseudoLocale``, ``-ContainerCopy -PseudoLocale``, ``-ContainerDetails -PseudoLocale``,
``-ImagePicker -MinimumSize``, ``-ManagedPolicy -MinimumSize``, and
``-Volumes -MinimumSize``. Shared modifiers and scoped options are excluded from
scenario resolution. Maintainers must never add ``ParameterSetName`` to
``tools\Test-Startup.ps1`` because Windows PowerShell 5.1 has a 32-parameter-set
limit. Add new scenarios as plain switches. For generic runs-alone enforcement,
add an allowed pair to ``$combinedScenarios`` or a new modifier or option to
``$nonScenarioParameters``.

``-AltF4Close`` first starts the default fake runtime, restores focus by
dismissing the session flyout with Escape, and sends Alt+F4 to require a clean
exit with no remaining windows. It then relaunches with
``--native-smoke-owned-session``, creates, observes, and terminates that owner.
The first Alt+F4 opens **Close PodWin and release its session?**; Cancel must
leave PodWin running. A second Alt+F4 and **Release and close** must exit cleanly.

``-SessionSwitch`` checks Switch to PodWin session with three fake-only launches.
``--native-smoke-session-switch`` connects to the external fake session and cancels the
switch from Networks and the Pull dialog at the settings form and from Images at the
review. It also opens Load and Run, which explain that the connected session belongs to
another program, offer the same action, and change nothing on Cancel or at the settings
form (a channel or fixture that offers neither prints ``SKIP:``). Each cancel adds no fake
call and leaves the connection to the external session.
It then accepts from the flyout. One review names the connection that closes and the
PodWin session and opens on Cancel. PodWin creates and checks the session while the
external connection remains connected, and only then connects. The picker lists the PodWin
session first, then the external session. The scenario repeats the switch to a PodWin
session that already runs. ``--native-smoke-session-switch-connect-failure`` fails the
read of the PodWin session after the external connection closed. The notice says that
the connection closed, and one action connects again. ``--native-smoke-retained-reusable``
reviews reopening a kept session that cannot be opened and requires the switch to fail
before the connection closes. No launch stops or changes the external session. With
``-EvidenceDirectory`` it saves ``networks-external-session-switch.png``,
``session-switch-networks-light.png``, ``session-switch-images-bar-light.png``,
``session-switch-review-light.png``, ``session-switch-closed-light.png``,
``session-flyout-switched-podwin-light.png`` and ``session-picker-podwin-only-light.png``.
``-EmptyPicker`` with ``-OwnedSession`` checks that the disabled picker names the PodWin
session once, keeps its help text, header and empty list, and does the same in Dark.
``-OwnedStartFailure`` saves ``owned-start-failure-card-check-again.png`` and
``owned-start-failure-card-reported.png``. The start fails after PodWin took its storage, so
PodWin holds the attempt. The fake storage keeps what real storage keeps: while the lease is
held, the kept-session folder is locked and its probe answers Unknown, and a lease that never
became ready leaves a folder that is unusable once it is released. The scenario checks that
the notice, the flyout and the card say that PodWin holds the attempt and say to close and
reopen PodWin, that **Check again** reads discovery only, says what it found each time and
cannot bring **Create session** back, and that closing still asks for the unknown-outcome
consent.

``SessionJourneyTests`` is the table of the ways into the PodWin session: Create, Reconnect over
a kept disk, Reconnect of a session that is still registered, Check & connect, Check state
followed by a separate Connect, Switch to PodWin session (creating, reopening, checking, or using
the session that runs), and opening PodWin with something kept (a half-made folder, a folder that
another program holds, an empty private folder). A row names a failure, what the card and the
flyout say and offer right after it, and the cards that the person passes until PodWin is
connected. It runs the real service and flow, and the real preparation of the switch
(``SessionSwitchPreparation``), on the real private storage in a scratch folder, with a fake that
behaves like WSLc and the other programs: a lock stays held until PodWin closes, and a session
that another program keeps open stays registered while the sessions that PodWin started do not.
It fails on a state that offers nothing and says nothing to do, on a button that changes nothing
and reports nothing, and on a text that names a button that is not offered. A new way into the
session or a new failure needs a row. **Repair access** at startup is not in the table, because
it needs a folder whose access list PodWin may repair. ``SessionSpokenMomentsTests`` does the
same for what a screen reader hears while the card runs, and in the title bar when the card is
not on screen.

``-RetainedReusablePlainClose`` launches the retained-reusable fixture and closes
from the normal shell without opening the session flyout.
``-RetainedReusableClose`` checks the retained flyout, cancels the reconnect
operation, and closes immediately without confirming a release dialog.
``-RetainedReusableSettingsClose`` uses the minimum-size Settings page with Light
appearance, then runs the retained reconnect/cancel and close sequence.
``-RetainedReusableCancelRaceClose`` cancels reconnect and requests close
immediately before the operation settles, exercising close deferral and resume.
Each retained-reusable close requires launch-handle integrity and exit with code
zero within 10 seconds, and no release dialog is shown.

``-UpdateRestart`` is a legacy check of the Direct updater, which is not
distributed. It runs only against the Direct smoke build and refuses a Store build
before launch. It launches with ``--native-smoke-update-restart`` (NativeSmoke build only).
It accepts the synthetic Direct download and **Restart and apply** confirmations, then
requires the production restart shutdown path to exit within the harness timeout with
code zero, no crash dialog, and no remaining top-level windows. The fake update
backend records exactly one ``update:apply`` call and writes one fixed stderr marker.
Compiled payload preflight excludes ``VelopackUpdateBackend`` and the real
network/runtime adapters, so this scenario performs zero real Velopack or network
activity. It runs alone and rejects ``-Maximize``.

``-UpdateRestartFailure`` is the same kind of legacy check: Direct smoke build only,
refused for a Store build. It launches with ``--native-smoke-update-restart-failure``
(NativeSmoke build only). Its picture is never part of the Store evidence: CI gives
it no evidence folder and fails when that folder holds one. In Dark mode it accepts the synthetic Direct download
and **Restart and apply** confirmations, then verifies the restart-failed dialog's
localized title, message, and Close button while PodWin remains running. The
scenario captures only the PodWin window when evidence is requested, invokes
**Close PodWin**, and requires one apply-refusal marker, zero successful-apply
markers, exit code zero, no crash dialog, and no remaining windows. It runs alone
and rejects ``-Maximize``.

``-MinimumSize`` resizes the window to the app's 900 x 640 effective minimum and visits every destination. On each one it measures the page region from the bottom of the page header (the wrapped page description, or an open shell notice block) to the top of the status row. The **WSLc session** flyout is closed for this measurement, and the page region must exceed half the window height. Every line that the page description wraps to takes room from that region, and the pseudo-locale at 200% text wraps a description of 104 English characters to four lines, because its closing run of tildes can't break, so the shell descriptions stay short (``LocalizationTests`` caps them). The script then opens the flyout, requires its bounds to lie inside the window, and requires the session picker and every visible flyout action button to fit inside it. Hidden actions are skipped, and at least one action button must be visible. With the flyout closed, every enabled interactive control (buttons, combo boxes, edit boxes, check boxes, links, tabs, list and data items, radio buttons, toggles) must have nonzero bounds fully inside the window and its scroll viewport, scrolling into view where possible. ``-PseudoLocale`` runs the same check. When evidence is requested it also requires, in Light and in Dark, the empty-state title of Agent Sandboxes: on the first screen at normal text; at larger text the card **Agent connection** fills the window, so the harness scrolls to the title, as a person does, and requires it whole in the window.
It runs alone except with ``-AgentSandboxes``, ``-LargeInventory``, or ``-Volumes``.
It rejects ``-Maximize``.
``-ImagePull`` reuses ``--native-smoke-owned-session``: after create and observe it rediscovers and connects to ``UI smoke``, proves picking ``PodWin`` keeps that connection and inventory with no dispatch, declines **Switch session**, and then confirms the switch to ``PodWin``. The selected switch target is restored after Cancel, and both switch dialogs require the session flyout to be absent. It opens **Pull image…** on Images and cancels that dialog with no dispatch. It then reopens the dialog, enters one synthetic reference, and continues. The consent dialog that follows is declined with no dispatch, then confirmed. It requires the completion status, the exact ``owned:image-pull`` dispatch, and, after the Refresh the status asks for, the synthetic image on screen inside the list. The fake stands in for the SDK pull owner and accepts only a few fixed references. It then pulls a synthetic reference whose next list read fails once, and requires the failed-refresh result described below. It pulls a synthetic failing reference and requires the exact error result, the exact ``owned:image-pull-fail`` dispatch and no completion text, and pulls a synthetic cancelable reference, invokes Cancel pull and requires the exact cancellation result and the ``owned:image-pull-cancel`` dispatch; after a final Refresh neither image is listed. It runs alone.

``-ImagePicker`` launches ``--native-smoke-owned-session --native-smoke-image-picker`` and drives the **Pull image…** dialog. The dialog's sources are fakes in the smoke build: the file of the recent and pinned lists lives in memory and starts damaged, policy comes from a fake registry key that allows only Microsoft Artifact Registry, Docker Hub and the host of the one image that the smoke runtime pulls (so Quay.io is blocked), this PC is ARM64, and the three registries answer from memory. The catalog is the file that ships in the package. Nothing reads the real file, the real registry or the network, there is no HTTP client in the smoke build, and the smoke payload gate refuses the real adapters and the real lookups. Every time that it opens the dialog it waits five seconds for the list, and when the dialog has not come it presses **Pull image…** once more, as a person does, and prints a ``NOTE: ImagePickerOpenRetry`` line with what the dialog and the page showed, among it how far the opening of the dialog got (the smoke build writes ``created``, ``opened``, ``loaded`` and ``closed`` to the status of the dialog); a dialog that still does not come fails with an ``ImagePickerOpenFailed`` line that says the same. After it creates and connects the owned session, it opens the dialog on **Safe starters** and requires the first focus in the filter box, every starter of the catalog in the list, the five category pills and no **Pinned** or **Recent** pill, the damaged-file notice with **Start a new list**, pin buttons that are off, and the accessible name of a row in the order name, publisher, architectures, reference. It filters, changes pills through UI Automation and with the Right arrow, requires the pills to be one group with the name **Starter categories** and one tab stop (Tab from the filter box reaches **Start a new list** in the damaged-file notice, which has to be whole in the first view, or after scrolling in the smallest window at larger text, the next Tab reaches the chosen pill, and the one after it reaches the first row), chooses a row with Down and Enter, and requires the line above the buttons to name the exact reference while the dialog remains open. **Review pull…** then opens the confirmation, which names the same reference, takes its first focus on **Cancel** and, when declined, dispatches nothing. An x64-only starter on this ARM64 PC must show the short architecture notice in the line above the buttons, not the sentence in full, and the sentence in full in the confirmation. Under **Type a reference** it requires the reason for an empty, an invalid and a blocked reference and the notice for a typed starter. A blocked row cannot be chosen. Under **Microsoft Artifact Registry** it requires that choosing the registry and typing in its search box dispatch nothing, that **Search** shows the first-use notice instead of asking, with **Not now** focused and the damaged file's note that the choice can't be saved, that **Not now** asks nothing and that **Allow and search** asks exactly once. It opens a repository with Enter, filters and looks up a tag, chooses one with Enter, and requires that the line above the buttons does not carry the digest, shows the short notice for a tag of another architecture, and that the confirmation has the digest and the sentence of the notice in full. It requires the plain answer for no results, for offline, for a rate limit with the time to try again, for a search that is canceled with **Cancel search** and with Escape and is never retried, and for a second page with **Show more**. It presses Escape with the focus in the search box, on **Cancel search** and on **From**, requires the search to stop and the dialog to stay open each time, and requires the next Escape to close the dialog. It holds Enter in the search box and Space on **Show more** the way a person does, a key-down every 30 ms with no key-up, and requires one search and one page, because a repeat of a held key is not another press. Under **Docker Hub** it requires **Look up** in place of **Search**, the three hosts in the notice, that a held Enter in the box shows the first-use notice and leaves **Not now** unpressed, the remaining anonymous pulls with what they count and the window, no tag filter, that a held Enter in the box looks up once, and a permission that the dialog remembers until **Take back**. It requires that policy disables **Quay.io** and that leaving the choice cancels a search that waits. Every call of a registry fake adds a ``lookup:`` entry to the exact fake trace, so each step also proves what was and was not asked. After **Start a new list** it requires the notice gone and the focus back in the filter box, pins and unpins a row and requires the **Pinned** pill to come and go. Before the pull it checks the link to the sandbox trial: the owned session lists one image, the image of Alpine Linux, which the catalog marks for the trial, so that starter and no other has **Try in sandbox…**, named after the starter and keeping the words of its text. Choosing it has to close the dialog, open the review of the trial and, when declined, leave the fake calls grown by the reads of that image only, with no pull. Then it opens **Check for updates…**, whose dialog has to name Docker Hub before anything is asked, with the focus on **Cancel**: canceling asks nothing, and **Check** reads that image and asks for its tag once. The fake offers another digest, so the results say **Update available**, and **Pull…** opens the usual review, which it declines. The journey then confirms one synthetic pull (``owned:image-pull``) and requires that image under **Recent**. In Light and Dark it requires the line above the buttons and both buttons fully visible, not overlapping, and at least one whole row inside the scrolling area. The short notice is in the line above the buttons, or at the top of the list when the window leaves the list less than one whole row, and the harness requires it in the line at the default window with the usual text size. Every step that must dispatch nothing asserts the exact fake trace. Run it with ``-MinimumSize`` at 200 percent text size (``-ExpectTextScale 2``) for the 900 x 640 requirement. It writes ``image-picker-starters``, ``image-picker-direct``, ``image-picker-pinned``, ``image-picker-registry-notice``, ``image-picker-registry-tags``, ``image-picker-registry-error``, ``image-picker-registry-results`` and ``image-picker-<light|dark>`` captures. It runs alone except with ``-MinimumSize``, and those two runs need English. With ``-PseudoLocale`` or ``-Language de-DE``, which the push run of ``UI journeys`` leaves out for want of room, it does a shorter part: it requires **Start a new list** and the buttons of the session flyout to show their whole text, chooses a starter, searches offline, and requires the whole message drawn inside the scrolling area, the line above the buttons calling the starter the earlier choice, and **Review pull…** on for it, and then the same steps of **Check for updates…**. The English run requires the same after its own offline search.

``-ManagedPolicy`` launches ``--native-smoke-managed-policy`` (NativeSmoke build only) and drives **Managed by your organization**. The fixture is an organization that turned off WSL containers, and all of it is fake: the policy key is a registry fake in memory (``AllowWSLContainer`` is 0, the value of the privileged policy is text and so can't be read, and 200 registries are allowed, the first of them 253 characters long), the clipboard of **Copy list** takes only that list and only with the private options, and the fake WSLc accepts the first ``info`` and refuses every later call with ``WSLC_E_CONTAINER_DISABLED``, as WSLc refuses once the policy took effect. The registry key behind ``IWslPolicyRegistry`` is what the smoke build replaces: the production build reads it through ``WindowsPolicyRegistry``, and the smoke payload gate refuses ``NativeSmokePolicy`` and its fakes in every production assembly. Without a scenario argument the smoke build has no policy, so the default scenario proves that the section is hidden, and ``-ImagePicker`` shares its fake key with Environment, so the page and the dialog never disagree about the organization. The harness requires that the setup card offers **Create session** while WSLc accepts, although the policy says **Blocked**, and that opening Environment, **Copy list** and **Refresh** leave that as it is and dispatch nothing (the exact fake trace stays ``gate:Discover,info``). It requires the exact accessible name of each row (**Blocked**, **Couldn't read** and **Allowed**), a list of 200 registries that has no scroll bar of its own and continues down the page, which scrolls to its last name, the longest name wrapped inside the list and not past its edge (measured on the text of the name, because the list item around it has a minimum height and, at 100 percent text, an item of three lines is only about 1.4 times as tall as an item of one line), and the status line after **Copy list** and **Refresh**, in Light and Dark. After **Refresh**, a discovery from Environment takes away the line that said when **Refresh** read the policy, because discovery reads the policy too. That discovery is refused, and the harness requires the notice with the plain reason, the first step of the setup card saying first that containers are turned off, no **Create session** or storage action, and **Check again** as the one action. **Check again** is refused again. A refused call never reaches the fake runtime, so the trace is ``gate:Discover,info,gate:Discover`` after the first refusal and ``gate:Discover,info,gate:Discover,gate:Discover`` after the second. It writes ``environment-managed-policy-<Light|Dark>`` and ``setup-containers-blocked-<Light|Dark>`` captures. It runs alone except with ``-MinimumSize``, and it needs English. The section is the last card of Environment, below the tiles and the capabilities, so it starts off screen. It reads the page as UI Automation sees it at 200 percent text in 900 x 640: an element that is off screen has no rectangle, so it reads down the page a screen at a time, and a text that is taller than the viewport (the long registry name, the message of the setup card) is read by name and never required to lie wholly inside it. The ``-ImagePicker`` journey ends with a visit to Environment where its fixture, which sets only a list of registries, shows **Not configured** for the two switches and **Allowed** for the list. Both scenarios are in the list that runs after every push, at 100 percent text, at 200 percent text and at 200 percent text in High Contrast. Run it in the VM at 100 percent text, with ``-ExpectTextScale 2`` and with ``-ExpectHighContrast``. The unit tests tie the journey to the page, the fake and the resources, but only a run shows how it looks.

``-ContainerRun`` launches ``--native-smoke-container-run`` (NativeSmoke build only). The fixture reports WSLc 3.1.1 as the client and the installed runtime, so that a restart policy is available, and fakes what the Run form reads from this PC: the folders ``C:\SmokeData`` (a plain folder), ``C:\SmokeMissing``, ``C:\SmokeLink``, ``C:\SMOKED~1`` (a short name that the fixture says is ``C:\SmokeData``) and ``C:\SmokeUnplaced`` (a folder that Windows can't place), a folder picker that returns ``C:\SmokeData``, one host port in use (8090) and one that Windows doesn't let PodWin use (8091), the ``smoke-volume`` volume, and an in-memory preset store. The harness creates and connects the PodWin-owned session, then runs the Run journey against fifteen Runs of synthetic images. For each it checks the exact-target review, that Esc and Cancel change nothing, and the honest outcome with its text, container ID and link. Three of them are a create that fails without a known cause: the list then has no container with the name, has a new one, or can't be read. Each failed create or start must show what the fake WSLc said, whole, and no other result may have such a line. Two of them use an image that joins the catalog as one that starts a shell: the form shows its note only while **Arguments** is empty, and the fixture keeps running only when it gets exactly the arguments that were typed. It then fills in one form with every group, in this order. A new form shows every group closed, and **Add a volume** is off with its note until the Volumes list was read, so the harness closes the form, refreshes Volumes and opens the form again. **More ports** needs the first port, and refuses a host port that another program uses and one that Windows doesn't let PodWin use, each with its own message, the second with its number. It also adds and removes port rows to prove where the keyboard goes: after **Add a port** into the new row's host port and never to its **Remove** button, and after a removal into the row that took its place, else the row before it, else back to **Add a port**. The same focus check follows **Add an environment value**, **Add a folder** and **Add a volume**. **Environment values** refuses a name that starts with a digit and, when the value box keeps the character, a value with Ctrl+Z (U+001A), then takes a plain value and a value whose name makes it start hidden, which the harness types into the password box with the keyboard after it has the focus. **Folders and volumes** takes the picker's folder, which starts read-only, refuses a folder that does not exist and a folder that Windows can't place, then takes the short name of the picker's folder, which the review must show as the real path, as a read-write folder, and the volume. **Advanced** refuses a relative working directory and takes the restart policy Always. **Presets** saves the form, and the result of saving comes into view, with the button that made it when both fit. Applying a preset shows its result the same way, and no longer scrolls to the first message: the reason why **Review** is off is next to **Review**. Applying that preset in the same form must empty the hidden value and name it next to **Review** until it is typed again. Each refusal is checked in three places: the message beside the field, the same words next to **Review**, and **Review** off; fixing the field clears all three. The message beside the field has to be on screen when it appears, because the form brings it into view itself (``ScrollReveal``); the harness does not scroll to it. When it does not come, the failure carries the reading that the NativeSmoke build publishes in the ``ItemStatus`` of the scrolling part of the form (``ContainerRunScroll``, ``RevealTrace``): how many reveals were asked for and began, the offset that each look saw and the scroll that it asked for, and why the last one ended. The result of saving or applying a preset is waited for the same way. The harness works in the form like a person: it scrolls the fields and buttons of the rows into view before it uses them, and it gives a number box the keyboard through the text box inside it, because the number box itself can't take the focus. The review must list every group, name the hidden value without showing it, and carry the write warning, the restart note and the command line note, and the Run then goes to the fixture. After the hidden value is typed, in the review and after the Run, the harness reads every UI Automation name, id, help text, status and text value of the window, and fails if the hidden value is in one of them. It never prints that value. A second form applies the saved preset, which leaves the hidden value out, so **Review** stays off with a message that names the value until it is typed again, and the review is canceled with no dispatch. A third form is filled in from a pasted ``docker run`` command: an unknown option changes nothing, then a command of several lines fills in the name, a port, two environment values, a volume and the working directory. The harness requires the message that names ``--privileged`` and ``--rm`` as left out, an empty command box, no hidden value in any text of the window, and no dispatch after the review is canceled. Last, at the 900 x 640 minimum window, with every group open and the form scrolled to its end, the reason why **Review** is off, **Review** and **Cancel** must be on screen, because they are outside the part of the form that scrolls and the body of the form follows the window height and the text size (``FormDialogViewport``). It rejects ``-Maximize``. Run it in the VM once at 100 percent text and once with ``-ExpectTextScale 2``, and once with ``-ExpectHighContrast``. It proves the form, the review and the fixture's Run, not the WSLc command line route, a real volume, a real folder picker, a real port list or a real reserved range. Those need a real PC.

``-HumanTrialFull``, ``-HumanTrialDecline``, ``-HumanTrialBusy``, ``-HumanTrialTimeout``, ``-HumanTrialStop`` and ``-HumanTrialListenerOff`` drive **Try in sandbox…** on Images against a fake sandbox manager that never reaches WSLc. Each opens the review, declines or confirms it, and checks the result dialog and its **Stop sandbox** action. The exception is ``-HumanTrialBusy``: the sandbox of the agent is running and holds the one slot, the slot is read before the review, and so the result comes first and the harness requires that no review opens. ``-HumanTrialStop`` stops the sandbox, requires that the result says so and that **Stop sandbox** is off, and then starts a second trial. The stopped sandbox still holds the slot, as on a real PC: its review has to name that sandbox in its last field (**Closes first**, with the first eight hex digits of its ID, from the app's own text), Cancel has to let go of nothing (the next review names the same sandbox), and only the confirmed review runs the new trial. The fake has one slot, so a result proves that the first sandbox was let go of before the second was created. ``-HumanTrialProbes`` checks the list of fixed commands in the review: its name, that it sits above the first field, that the text of the choice lies inside its item at any size of text (the text wraps, and ``Assert-HumanTrialProbeFits`` opens the list at once, right after the review opened, as UI Automation's Expand does for a screen reader or Voice Access, which sends no key and no click, measures the item and closes the list again without choosing anything and with the focus back on **Cancel**, because a closed list that can't be edited shows UI Automation no text, so only a screenshot shows the choice in its box; the review has to keep that list open, as an open control ends its hold on the focus, ``ConsentDialogFocus.OpenControl``, where it once moved the focus back to **Cancel** and closed the list), the five choices, that the exact command in the third field is the command of the choice on screen, that the last choice comes back in the next review, and the plain result of a program that the image does not have. Both reviews of ``-HumanTrialProbes``, the review of ``-ImageRemove`` and the two dialogs of ``-ContainerActions`` are read to their end (``Assert-ConsentReadable``): the keyboard reaches the text and scrolls it, and the explanation ends inside the content area of the dialog. A dialog that puts another control beside the consent view has to give the view a height that ends (``ConsentLayout.Around``), or at 200 percent text the dialog cuts the text off and nothing can scroll it into view. The hosted ``UI journeys`` workflow runs all seven scenarios at 100 percent text, at 200 percent text and in High Contrast, and a test pins that each one is in the list of ``.github/workflows/ui-journeys.yml``, because a scenario that is left out is never run there.

Before and after its Runs, ``-ContainerRun`` also checks the log viewer (``tools\Test-Startup.LogViewer.ps1``, ``NativeSmokeRuntime.Logs.cs``). It opens the viewer from the footer while the synthetic log has no file, then a folder without access, then a damaged line beside a file that can't be opened, and requires the warning of each. It searches, opens an old failure with **Enter** and goes back. After a failed create it chooses **View logs** and requires the whole message of the fake WSLc, the cause and the next step in the entry, a copy, and no trace of a password that the fake WSLc repeats. The link of another failed Run leads to an entry that is gone, and the viewer must say so. It does not open the folder or the save picker of Windows, because UI Automation can't drive them here.

``-PullAndRun`` launches ``--native-smoke-pull-and-run`` (NativeSmoke build only). The fixture reports WSLc 3.1.1, fakes what the Run form reads from this PC as ``-ContainerRun`` does (here only port 8080 is in use), and answers the pull and the lists of the owned session for nine starters of the shipped catalog that each end in their own way: NGINX runs, Caddy exits at once, Apache is created and can't start, Prometheus can't be pulled, the pull of MongoDB ends without an answer (the image is in the list, so a flow that went on would open step 2), Redis is pulled and the next list read fails once, Valkey is pulled and is not in the list, Memcached changes its image ID between the list and the run, and PostgreSQL needs a password. Each ID is a full digest. Once a starter was pulled, a container named ``nginx-web`` is in the list, so the form of NGINX numbers its name, and a tag of the same repository and a base image sit in the list as noise. The harness creates and connects the PodWin-owned session, then requires that **Pull & run…** and **Pull only…** are offered for a starter that keeps running, **Review pull…** only for any other starter and for a typed reference, and that **Pull only…** is the plain review. It declines step 1 and requires that nothing was pulled, declines the form and then the review of step 2 and requires that the image stayed and nothing was created, and then takes each starter to its end. For each it requires the step in the title of the form and of the review, the name, the moved port (8081, with its note), **Cancel** as the default of each review, the run result with its link where there is one, the one result on the Images page with its title and severity, and the exact fake trace: ``owned:image-pull``, ``owned:image-pull-fail`` and ``owned:image-pull-unknown`` count the pulls, and ``owned:run-create`` and ``owned:run-start`` must not change for any exit before the second confirmation. The password of PostgreSQL keeps **Review** off, with the reason beside its field and next to **Review**, until the harness types it into the password box with the keyboard after the box has the focus. The harness reads every UI Automation text of the window for it and never prints it. Last, at the 900 x 640 minimum window, the three buttons of the dialog and the line above them must be whole and must not overlap, and one row of the list must be whole. It runs alone, rejects ``-Maximize``, ``-Language``, ``-RightToLeft`` and ``-UnknownArchitecture``, and needs English. Run it in the VM once at 100 percent text, once with ``-ExpectTextScale 2`` and once with ``-ExpectHighContrast``. It proves the flow, the dialogs and the fixture's pull and run, not a real pull, a real port list, the WSLc command line or a real browser. Those need a real PC.

``-ContainerShell`` launches ``--native-smoke-container-shell`` (NativeSmoke build only). The
fake runtime reports WSLc 3.1.0 with a running, a stopped and a stopping container, and
``NativeSmokeShellLauncher`` stands in for Windows Terminal and ``wslc``: it starts no process,
and the shell that the review picks selects the outcome (``/bin/bash`` is not found,
``/opt/podwin/fails`` fails to start, ``/opt/podwin/no-terminal`` has no Windows Terminal,
``/opt/podwin/slow`` takes four seconds to start, and any other path opens a shell that lasts
until the window closes). In the
connected PodWin session the scenario checks the row menu (its access key, pressed in the access key mode of the open menu, on a running
container, and the reason on an exited one), the same item in Container details (by its key and by choosing it, with the
focus back on the Details button), the review (exact session, container, full ID and user, the shell
choice, Cancel as the default, the review whole inside its dialog with the longest reason of a path showing, and a path that can't be used,
with its own reason for a space at an end and for a control character), Esc and Cancel with no launch and
the focus back on the row, a shell that is not found, a container that stopped after the list was
read, a shell that opens with its status line, Windows Terminal that goes missing, Disconnect with a shell open (it asks,
Cancel keeps PodWin connected, and Disconnect leaves the shell open), and the
question on closing PodWin while a shell is open. It runs alone, rejects ``-UnknownArchitecture``,
``-RightToLeft`` and ``-Language``, and is the scenario for ``-ExpectTextScale 2`` and
``-ExpectHighContrast``. The fake's shell is pending for only 150 ms, so the question of Disconnect meets a shell that
is open, never one that is still opening; the sentence for an opening shell is proven by unit tests only. The hosted
``UI journeys`` run starts it on every push to ``dev``, at 100% text, at 200% text, and at 200% text in High Contrast. The
keys of a menu are an access key scope of their own that WinUI enters only in access key mode, for the item that has the focus:
with the menu open, the plain key does nothing and the chord Alt+key reaches only the keys of the main window. So the
journey enters the mode first, as a person taps Alt (the smoke build's ``NativeSmokeAccessKeyToggle``, the same one that
``-AccessKeyTips`` uses), waits for the key tip, and then presses the key.

Seven scenarios check the result of an operation whose list read fails once: ``-ImageLoad``, ``-ImagePull``, ``-ContainerRun``, ``-ContainerActions`` (Delete), ``-ImagePrune``, ``-Volumes`` (Delete and Create volume) and ``-OwnedSession`` (network Delete, Create network, and Connect). Each requires a warning that names both results, with its text and **Refresh inventory** on screen together, then one read and no second operation, then success. Each saves a ``*-refresh-failed*`` capture. ``-ContainerActions`` then requires that the other containers are still listed: it scrolls to the actions button of one of them (``Get-KeptContainerActions``), because the health containers make the list longer than the window at large text, the page leaves the list where the Delete put it, and a row out of view is not one that ``By-IdPrefix`` finds.
``-Volumes`` launches ``--native-smoke-volumes``; the fixture never fails an
inventory read on its own, reports WSLc client 3.1.0 (the first version that creates a volume) and runs alone except with ``-MinimumSize``. It connects to the fake session, verifies
that opening Volumes dispatches nothing, then uses the explicit Refresh to read
the synthetic multirow inventory and its container-usage read.
It then selects the last whole row (UI Automation reports only the part of a row
that shows, so the step takes the last row that is as high as the highest one on
screen and has its actions button in view, not the row that the list cuts off),
puts the keyboard focus on its actions button,
resizes the window to the other row layout and back with the helper that checks
the bounds, and after each change requires that the same row is selected, the
same button has the focus and the row is wholly in view, with no runtime call
made. Wherever the rows are columns after a change, in the window that was tried
and in the one that came back, the step also requires that the column header
lines up with the columns of that row (``Assert-InventoryHeaderColumnsAligned``).
At 100% text a window of 960 DIP stacks the rows once the navigation pane
is open, and the window that began returns the columns. At 150% text and above
no window that the display holds changes the layout, so the step checks the
resize within the stacked rows and prints a note; at smaller text a layout that
never changes fails the step. A maximized window skips it.
Before the layout checks, ``Assert-PinnedInventory`` scrolls the inventory list to its midpoint and takes the row nearest the middle. In a list that shows hardly more than one row, as at 200% text in the smallest window, the edge of the list can cut that row, and UI Automation reports only the part that shows, so the harness scrolls the row into view, as a person does, before it asks for the cells of the row.
It verifies that Delete is disabled with an in-use reason for the referenced
volume. In Dark it opens Delete for an unused volume, verifies the localized
title, exact volume, driver, session, zero container count, and Cancel as the
default, and captures ``volume-delete-confirm-dark.png`` when evidence is
requested.
It checks the stable row name, opens details with one exact inspect dispatch,
verifies option, label, and status values are redacted, then proves the explicit
Reveal action changes only the open dialog by reopening details and requiring
the values to be redacted again. The count line of the page (state and count in one line, one line high, at the edge of
the filter) can lie below the buttons and the notice, outside the area that the page caps for its controls, as at 200%
text in the pseudo-locale in the smallest window. ``Assert-VolumesSnapshotCaption`` reads down that area from its top to its
end, as a person does, where the count line (the last element) is whole, because UI Automation reports only the part of an
element that shows. It measures the line there against the filter and puts the area back. It then disconnects and requires the list and
details action to clear, reconnects, and requires the page to remain not read
without stale rows until the next Refresh. It then deletes ``smoke-volume`` with a list read that
fails once, as described above.
Next it requires **Create volume…** to be off in UI smoke, which PodWin didn't create: the button is disabled, its help
text and the page text ``VolumesCreateNotice`` give the owner reason, and nothing is dispatched. It then disconnects,
creates and connects the PodWin session through the session flyout, as a person does, opens the Volumes page and reads
its list. The fake gives that session the same answers and the same trace names as UI smoke, and the owner is only
registered once the create flow ran. The Create journey counts from the ``Reads`` and ``Trace`` that the page reports
at that point, because making the session adds calls that the script doesn't spell out. That session is still running when the
run ends, so the close at the end asks "Close PodWin and release its session?", and the harness answers it with the primary
button, as it does in the other scenarios that hold an owned session; ``-OwnedSession`` proves that dialog.
The last part of the journey creates volumes in the PodWin session through **Create volume…**, with ``zz-`` names that sort after
the synthetic rows. It runs at the window size of the run, and the form check runs again at 900 x 640 and
puts the window back. The form refuses a taken name, the same name in other capitals and ``-bad``
once beside the field, with the link to it next to **Review**, and dispatches nothing. At 900 x 640 the line that says why
**Review** is off, its link, **Review** and **Cancel** lie inside the window with a VHD form open, and an empty maximum size
is refused the same way. Cancel is the focused default
in each review, the review of a guest volume and of a 10 GB VHD volume name every value that is sent (the session is
``PodWin``, and the VHD
review also names the exact bytes and the fixture's 8 GB of free space), and Cancel dispatches nothing. Then it creates
a guest volume (``zz-guest``) and a 4 GB VHD volume (``zz-vhd``), and requires the success result, one dispatch
each, and the new row selected, in view, with the driver that WSLc lists and a **Delete** action that is on. Where the
list is too narrow for its columns, as at 200% text, the rows stack and show only their name and path, with the driver
behind the button that opens the other fields, so there the driver is read from the accessible name of the row, which
says it at every size (``Assert-NewVolumeRowDriver``).
It creates names for the other results: ``zz-race`` exists in WSLc but not in the list (already exists, nothing
changed), ``zz-unknown`` gets no answer (unknown, and the list is read once), ``zz-lag`` is left out of the first list
read (the warning that the list doesn't show it yet, and one **Refresh inventory** settles it) and ``zz-refresh-fails``
fails the first list read (the failed-refresh warning, which is also checked at 900 x 640, and one **Refresh inventory**
settles it). The read that settles the result is the first time that the list shows the row, and the page selects it and
brings it into view as it does when the list was read at once, so the same row check follows both of these reads. At 200%
text the list shows only a few rows, and a row far down the list is below the visible part until the page scrolls to it.
Every step compares the exact ordered trace, so no command is repeated. ``NativeSmokeVolumeCreateTests``
runs the same services on the same fake, in the PodWin session, and pins each of these traces and read counts in the
script, counted from that baseline. It runs
alone except with ``-MinimumSize``. Only a confirmed Delete or a confirmed Create volume review dispatches a volume mutation:
the ``volume remove`` command and the ``volume create`` commands above, each once.
Four scenarios also listen for ``LiveRegionChanged``, the event a screen reader turns into speech. A ``TextBlock`` never raises it, so ``LiveText`` raises it for a status line (``docs/accessibility.rst``). A PowerShell script block can't run on the thread that delivers the event, so ``tools\Test-Startup.LiveRegions.ps1`` compiles a small UI Automation listener that records the id and name of each event in the window. A journey starts one listener, shares it between its checks, and stops it in a ``finally``; the journey's own announcement is the proof that this listener hears, so a silent check can't pass with a dead one. Each check waits at most ``-TimeoutSeconds`` for the announcement, then 1.5 seconds more to prove that nothing is announced twice. A check for silence waits that long too, before the next button is pressed, so that pressing quickly can't cancel a line that was about to speak. ``-OwnedSession`` leaves Networks and returns, requires that ``NetworksStatus`` and the other Networks status lines, which still show their old text, announce nothing, and then presses the **Copy ID** of a network endpoint on the same listener and requires one announcement of the copy result from ``NetworksCopyStatus``. After the network Delete and its recovery from a failed refresh, it types a filter while the result is still open, on a second listener, and requires one announcement of the changed count from ``NetworksStatus``, because a filter is no read. ``-Volumes`` reads the list and requires one announcement of the snapshot from ``VolumesInventoryCount``, with the text that is on screen, no result banner being open; it then deletes the volume with a failed refresh and requires that the stale and failed texts of ``VolumesInventoryStatus`` and everything from ``VolumesInventoryCount`` stay silent while the result banner reports the read, before **Refresh inventory** is pressed and after it. The listener then stays for the Create volume part, which has its own checks, and the journey ends with a filter that it types while the result of the last Create is still open; it requires one announcement of the changed count from ``VolumesInventoryCount``, and PodWin is closed while that line waits. ``-DialogGeometry`` opens image details in each theme and requires one announcement of the loaded status from the **Overview** tab, none from the two tabs that are not shown, and none when another tab is shown; it passes only if the status is read whichever of ``ContentDialog.Opened`` and the content's ``Loaded`` event comes first. ``-SandboxDestinations`` requires one announcement of the error for a rejected destination. ``-AgentSandboxes`` doesn't listen, but it reads the retained-storage notice from the ``InfoBar`` message instead of a text block. The checks run with the rest of each scenario, so the QA VM runs them at Text200 and HighContrastText200 as well. They show that the event is raised; they don't show what Narrator says, and an ``InfoBar`` announces through a different UI Automation event that they don't listen for.
``-AgentSandboxes`` launches ``--native-smoke-agent-sandboxes-populated`` and visits the three fixed fake cards in Light and Dark. It requires all deadline captions, the exact 64-character container-ID copy names, adjacency between each visible container ID and its copy button at the native rasterization scale without overlapping the TTL pill or Kill Switch, and the focus-only Tab order from sandbox copy to container copy to Kill Switch. It also requires each card's Kill Switch tag as visible text under the button, and the same tag in the button's description. It scrolls to the tag first, as a person would, then measures the tag and the button together; a gap of less than one physical pixel counts as touching, and a failure names each condition that failed (``TagText``, ``ButtonHelp``, ``TagBounds``, ``TagInView``, ``ButtonBounds`` or ``TagBelowButton``). It never invokes Copy or Kill Switch and requires zero runtime dispatch. It also requires that no card shows a network row or a list of destinations (``AgentSandboxNetwork_<id>``, ``AgentSandboxDestinations_<id>``), because those belong to the destinations that are off. It runs alone except with ``-MinimumSize`` or ``-PseudoLocale`` and rejects ``-Maximize``.
``-AgentSandboxKill`` launches ``--native-smoke-agent-sandboxes-kill`` with two fixed fake cards. In Light it requires each row's Kill Switch tag as visible text and in the button description, then leaves the focused Kill Switch action uninvoked or cancels it and verifies that no dispatch occurs. In Dark it confirms exactly that row by keyboard, requires the row to disappear with the shipped stop-only status, and requires the exact ``agent:sandbox:stop:<id>`` trace. It then confirms the second row, whose synthetic stop fails; that card and its honest failure status must remain, and the trace must end in the exact ``agent:sandbox:stop-fail:<id>`` attempt with no Destroy dispatch. It runs alone and rejects ``-Maximize``.
``-AgentSandboxMcpEnable`` launches ``--native-smoke-agent-sandboxes-mcp-enable`` with the listener Disabled and no sandboxes. In Light the harness reads the connection card's three configuration actions without invoking them (off, with the reason in their description and the note), requires the Disabled badge to be drawn whole, declines **Enable MCP for this launch**, and requires no fake dispatch and the Disabled badge to remain. In Dark it confirms the same dialog, requires the synthetic client configuration on screen, the three configuration actions on with the validity note, and the On badge drawn whole, and records exactly ``agent:mcp:enable``. It requires the notice on the connection card to have its title, a period and the sentence that a configuration from an earlier launch no longer works as its accessible name, and the result line to say only that the preference was saved, so that the notice is the one voice for that sentence. It then disables the listener and requires the Disabled badge, no client configuration, no notice, and exactly ``agent:mcp:disable`` as the final dispatch. The fake listener has process-only state: a fresh launch starts Disabled even if an earlier in-memory settings snapshot was Enabled, so saved preferences and prior consent never start it. The clipboard of the NativeSmoke build is a fake that accepts only the synthetic configuration texts, and no journey invokes a configuration action. It runs alone and rejects ``-Maximize``.
``-AgentOperationConsent`` launches ``--native-smoke-agent-operation-consent`` and routes synthetic Create, Execute, and Destroy requests through the shipped presentation consent service. It verifies each operation, exact sandbox configuration summary, and the exact Execute argv, observes Cancel as the default focus, and cancels all but the last request without recording an operation. The Destroy dialog must show its tag above the fields and in the description of the primary action, and Cancel must carry no description; the Create and Execute dialogs must show no tag and no description. A primary action without its description fails with a message that lists what UI Automation shows for each primary button (name, description, and the count that NativeSmoke writes when the app described that button) and for the dialog. The scenario asks for the three dialogs that ship while the switch is off first (a Create with its hosts in one field, Execute, and Destroy): the harness requires the Create to list no destinations, to keep its primary action on at once, and to show exactly the explanation that says that the container has networking disabled. It then asks with destinations available for six Create requests, which show the requested hosts before every other detail: a mixed request (one host allowed, one not), the same mixed request again in Light and in Dark (the harness chooses each theme while the scenario waits for the saved appearance, so that the dialog is built in it), a request for a host that is not allowed, a request without hosts, and an allowed request. The harness requires each host's accessible name to carry its words (``<host>, Allowed by you`` or ``<host>, Not allowed``), the note that the sandbox starts without hosts that are not allowed, ``No network`` for a request without hosts, and no field for the hosts. A Create dialog with hosts keeps its primary action off until the end of its text was in view. The journey runs at the smallest window (900 x 640), where the mixed request is longer than the window, so the harness requires the gated branch there: the primary action off and the hint above the list shown, still off and still shown after one wheel notch that does not reach the end, then, after reading with the mouse wheel, the primary action on, the hint replaced by the line that says so, the last paragraph in view, and every part of the dialog inside it, with Cancel focused throughout. The first mixed request is read with the keyboard instead (Tab to the text, then End), and its Enter shows that Cancel is the default; it is not measured, because UI Automation focuses what it scrolls, and the same request is measured in Light and in Dark; those two dialogs are closed with the Cancel button, because the measurement scrolls the text and so takes the focus. For the other requests, when the text fits, the harness requires the primary action on and no hint. It then confirms the last Create and requires exactly one fake operation. The scenario creates no sandbox, listener, process, or network resource; the recorded count is exposed in the NativeSmoke status text. It runs alone and rejects ``-Maximize``.
``-SandboxDestinations`` launches ``--native-smoke-sandbox-destinations``, which opens Settings on two saved hosts and a saved Package Registries Only choice from before an update. It runs at the smallest window (900 x 640). It requires the preset list (Deny All, Package Registries Only and Custom Approved Hosts, and no GitHub + Docs), the notice that the list changed, and the review of the new list with its new hosts marked in words, in Light and in Dark, with every row, the notice and the dialog inside the window; canceling the review saves nothing and gives the keyboard focus back to the review button. It then adds and removes hosts and checks that invalid entries and canceled confirmations save nothing (a canceled add gives the keyboard focus back to **Add**, and the text stays in the box), that after an add the focus is in the empty box so that the next host can be typed, and that after the last host was removed the focus is on the **Remove** button of the host before it. Then it chooses Package Registries Only (the whole list is shown first, one wheel notch does not open the gate, the primary action stays off until the text was read, and Escape saves nothing and gives the focus back to the button that was pressed). That dialog can fit the smallest window at 100% text, so its gate is required at 200% text only (at a size in between the gate is read when it is there); so is the gate of the dialog of the saved list, which fits at 100% text too, as the hosted run of ``ec41c01e`` showed. Only the dialog of a changed list is longer than the window at every size and always requires its gate. The harness then adds one host to make the choice Custom, and chooses Deny All without a dialog. After each choice the harness requires the keyboard focus to be on the button that was pressed if that is still shown, else on the first preset action that is left. What was just saved is looked for in view before anything scrolls to it (``Assert-SandboxChangeInView``: the new host row and the row of the chosen preset), because the page brings it into view by itself, without moving the focus, unless the person scrolled away meanwhile. The row of a host is shown by the looks of the reveal that the forms use, because WinUI scrolls for the caret of the box that has the focus after the focus went there, and in a long list at 200% text a single request left the view at the box and the row below it; a failure prints what the looks saw (``Reveal=``, the reading that the NativeSmoke build puts on the viewer of the page). The new host row is then required exactly once, with its name and its **Remove** button whole inside the visible part of the window (``Assert-SandboxDestinationShown``: at larger text it scrolls to the row, the way a person does, and leaves the focus where it is; a failure prints how many names it found and how many of them were whole). The host is removed again, and the smoke trace records only the counts 3 and 2 for that add and remove. Deny All keeps the typed list, saved but not in force, so the Custom Approved Hosts row then offers to review it: the harness requires the whole list in the dialog (nine hosts: the eight that were in force, and the wildcard that was saved before, with the note that says what a wildcard allows, which the dialog of a preset must not have), the primary action off until the text was read where the dialog needs scrolling, nothing saved after Escape, and the list back in force only after it was allowed. The smoke trace records only the number of hosts after each confirmed change. A unit test runs the same steps on the real view model over the settings of the smoke runtime and holds the counts, the trace, the hosts of the dialogs and the buttons that the script names to what the view model shows. Last, it visits Agent Sandboxes in Light and in Dark and requires the network row of each fake card inside the window: the preset or Custom Approved Hosts with the number of destinations, a state in words, and the refused count, ``Network: unknown`` without a known configuration, and the full list behind an expander. It runs alone.
``-RetainedStorage`` launches ``--native-smoke-retained-sandbox-storage`` with five fixed retained-data cards at the app's minimum size. In Light and Dark it verifies C, A, B, D, E ordering; exact sizes, paths, actions, and focus order (after **Refresh**, Tab reaches **Select all**, then the check box, **Remove retained data** and **Copy path** of C, A and B in that order, and only **Copy path** of D and E, because the other controls are off or not offered); D (**In use**) and E (**Can't verify**) offer no Remove action and E shows its link detail; each Remove action's tag as visible text inside the window and in its description, and no tag for D or E; and the section screenshots. It verifies that Enter cancels the A consent by default with no removal, with the tag above the fields and in the description of the primary action, and no description on Cancel. A primary action without its description fails with the same message, which lists what UI Automation shows for each primary button and for the dialog. Then Dark confirmation removes only A with the exact ``retained:acquire``/``retained:delete`` trace and a verified 3.00 GB result. It also verifies the registered refusal for C, B's honest partial result, and the exact fake dispatch with no additional calls. The fake then lists three more sandboxes (F and H, which PodWin can remove, and G, which changes after its review), so the list reads C, F, G, B, H, D, E, and the scenario removes several after one review. It requires a check box for each sandbox that PodWin offers to remove and none for D and E; the refusal beside the check box of C (WSLc still lists it); one sandbox selected by keyboard; **Select all** saying "4 sandboxes selected. 3 sandboxes were left out. PodWin can't remove them now."; and **Remove selected** opening one review for F, G, B and H with each ID, folder, files, size and last use, the total 6.50 MB (6,819,840 bytes), the tag above the fields and in the description of the primary action, and Cancel as the default. Enter declines that review with no removal and keeps the four selected. The Dark confirmation removes F and H, refuses G alone, leaves B partly removed, and shows one result line for each sandbox in list order and the summary "Removed 2 of 4 sandboxes. PodWin verified 5.50 MB removed in total." The trace gains one ``gate:Discover``/``info`` pair for each of the six checks, and for F, B and H their ``retained:acquire``, one more pair and ``retained:delete``, and nothing for G. The focus returns to Remove selected after the declined review and goes to Refresh after the removal. The expected texts and the trace come from functions in ``tools\Test-Startup.RetainedBatch.ps1``, and a unit test runs them in Windows PowerShell and compares them with what the real view model shows and the fake records for the same actions. The dialog and page are captured as ``retained-storage-consent-<theme>.png`` and ``retained-storage-<theme>.png``, the reviews as ``retained-storage-batch-review-<theme>.png`` and the results as ``retained-storage-batch-results-Dark.png`` when an evidence directory is supplied. The folder text follows the channel: ``%LOCALAPPDATA%\PodWin.Sandboxes.Direct\<id>`` in the Direct build and ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store\<id>`` in the Store build. The scenario runs alone and rejects ``-Maximize``.
``-StorageInsights`` launches ``--native-smoke-storage-insights`` and opens the **Storage** card of the Environment page on fake storage at the app's minimum size: a PodWin session disk of 5.00 GB that can grow to 1.00 TB, and the five fixed retained sandboxes C, A, B, D and E. In Light and Dark it requires the session first, then C, A, B, D, E, with the sizes 5.00 GB, 1.00 GB, 3.00 GB and 516 KB; each size's accessible name with its item and unit; B's partial-removal detail; **Not measured**, the name "size not measured" and the reason for D (in use) and E (a link), and no caption for them; the heading, the card's description, the time of the measurement, and the total "At least 9.00 GB in total. 2 items couldn't be measured." It then runs **Measure again**: while the third measurement waits (the fake releases it only on Cancel), **Measure again** must be off, **Cancel** on, and the progress text shown; **Cancel** must close the progress, show the warning "Measuring canceled" with the earlier sizes still in place, and turn **Cancel** off again; the next measurement must close that notice; and Enter on the focused button must measure once more. Until it compacts, the fake records only ``storage:measure``, and the scenario requires exactly the expected number of those entries and no discovery, inventory read or mutation. The scenario then compacts fake disks by keyboard. The build counts as proven, and the fake compactor opens nothing, while the shipped build has compaction off. The scenario requires **Compact** for the session and for C and A, each named for its disk and described as deleting nothing, and none for B, D and E; **Cancel compaction** off; and no sign that compaction is off. The review of the session's disk must show the path of its folder (never the user name), its size on disk and its last use, the sentence that PodWin ends nothing, no consequence line, and **Cancel** as the default. Enter takes it and shows "Compaction canceled" with no compaction. The next compaction reports 35 percent and waits: **Measure again** and every **Compact** must be off, **Cancel compaction** on and focused, and the progress bar at 35, until **Cancel compaction** ends it and the warning "Compaction canceled" shows the disk as it was. The next one gives back 1.50 GB, and the card measures again: the session reads 3.50 GB and the total "At least 7.50 GB in total. 2 items couldn't be measured." Then the compaction of C frees nothing and says so, and the compaction of A finds the disk open in another program and says so. The fake records ``compact:session`` or ``compact:<id>`` for each call, and the scenario requires the exact trace after every step: two ``gate:Discover``/``info`` pairs (the review and the check right before the call), the call, and a ``storage:measure`` when the disk may have changed. The expected texts and traces come from functions in ``tools\Test-Startup.StorageInsights.ps1``, and a unit test runs them in Windows PowerShell and compares them with what the real view model shows and the fake records for the same five steps. The pages and the canceled result are captured as ``environment-storage-<theme>.png`` and ``environment-storage-canceled.png``, and the review, the running compaction and the result as ``environment-storage-compact-review.png``, ``environment-storage-compact-running.png`` and ``environment-storage-compact-done.png``, when an evidence directory is supplied. The scenario runs alone and rejects ``-Maximize``, ``-UnknownArchitecture``, ``-RightToLeft`` and ``-Language``.
``-CommandPalette`` drives the default fake runtime by keyboard only, with no launch argument. It sends ``SendInput`` only to the launched PodWin window after verifying it is foreground, and fails if Windows declines the foreground request. Ctrl+K opens the palette, and it checks the Pages group header and the Ctrl+1 shortcut name on the first result. Filtering "Volumes" narrows it to one result with its Ctrl+3 shortcut name, and Enter navigates to Volumes. Focusing the title-bar search button and pressing Space reopens the palette; Down moves keyboard focus to the Images result, and Esc restores focus to that button. It asserts zero runtime dispatch. It runs alone except with ``-PseudoLocale``. Narrator is not covered.
``-AccessKeyTips`` presses Alt only after the launched window is confirmed foreground. It enumerates the process's visible top-level Win32 windows with ``EnumWindows``, excludes tooltips and the main window, and requires each access-key popup for C, I, V, N, E, 8, and S to lie inside the main window. It checks every visible destination in Light and Dark at 1280 x 800 effective pixels, 900 x 640, and maximized, sends Esc to dismiss every set, then proves that those Alt+letter routes still select their destinations. It is also called after the right-to-left launch in ``-TitleBar``. It requires zero runtime dispatch, and high-contrast runs can combine it with ``-ExpectHighContrast``. It runs alone and rejects ``-Maximize``.
``-DialogGeometry`` sizes the window to the app minimum and, in Light and again in Dark (switched through Settings), opens every dialog the default fake runtime reaches without mutation consent: the command palette (Ctrl+K, foreground-gated Esc), the user guide three times per theme, the read-only connection consent, container details on the **Overview**, **Inspect**, and **Logs** tabs, image details on all five tabs, the pull-unavailable warning, and View logs. The connection consent requires the session flyout to be absent when its primary button first appears. In the Dark pass, once connected, it filters the palette for "smoke-web", requires the Containers group header, and captures ``command-palette-groups-Dark.png``. The guide gates selected-item initial focus for 500 ms, Tab to the text, Shift+Tab back, and Down to Getting started. Image details are exercised on all five tabs rather than skipped, and the image-pull check opens the unavailable warning, verifies its visible title and message, requires a disabled Pull button, cancels with focus restoration, and records no dispatch. By UI Automation bounding rectangles it asserts that each dialog lies inside the window client, that its text boxes, tab strip, lists and buttons are on screen and horizontally contained in the dialog content, and that the primary and close buttons are visible. Container and image headers and SelectorBars are checked at minimum size, after resizing to a 1280 x 1000 effective-pixel target scaled by the rasterization scale and clamped to the monitor work area, and after restoring the exact original bounds and position. If no larger size fits, the harness skips the cycle and writes a ``DialogResizeSkipped`` line instead of passing; the scroll check runs only when the dialog host has a vertical range, and either pinned region may move at most 1 px. It then closes each dialog and confirms focus returns to the opener. It also captures the launched window with ``PrintWindow(PW_RENDERFULLCONTENT)`` and requires the dialog background to have mean luminance of at least 0.80 in Light and at most 0.30 in Dark. It does not measure the template itself. WinUI gives its Windows 11 ``ContentDialog`` style to ``ContentDialog`` and not to a class that derives from it, so ``DialogTheme`` gives it to every dialog, and ``DialogStyleContractTests`` pins that no dialog class escapes; the screenshots show it as rounded corners, a content area and a footer band. Session create, terminate, network read, and exit consent are skipped because they need mutation consent or a PodWin-owned session. After View logs in each theme it clears the container selection with its own button, requires the selection area to be gone, and requires the container list not to be lower and to use the room that the area leaves: it is taller, or, at larger text only, it had no room to use, as at 200% text in the smallest window, where the list is one row high before and after and shows all of its rows. A selected row is a little higher than the same row without its selection, so the list of one row follows its row; it is lower only when it cuts a row or is lower by more than its rows are. At 100% text the list must grow. It asserts the expected reads at every step and no other runtime dispatch. It runs alone and rejects ``-Maximize``.
``-PseudoLocale`` launches with ``--native-smoke-pseudo-locale``, which sets ``ApplicationLanguages.PrimaryLanguageOverride`` to ``qps-ploc`` before any UI, only in the NativeSmoke build. NativeSmoke generates ``Strings\qps-ploc\Resources.resw`` from the canonical en-US file with ``tools\New-PseudoLocale.ps1`` (accented letters, about 40 percent longer, ``[...~~~]`` markers, format placeholders such as ``{0}`` kept, ``.AccessKey`` values untouched). The generated file is ignored by git and never enters the Direct or Store PRI. At the minimum window size it visits every destination and asserts that the navigation item and page title carry the markers, that key controls are on screen and inside the window, and that no runtime dispatch occurs beyond the expected reads. The flyout's session picker and every visible action button must fit inside the flyout even under pseudo text, and the wrapped page description must stay fully visible. On Images it also opens the image details from the row menu and, once they are closed, checks the row itself with the pseudo text: name, ID and actions whole and in reading order, no squeezed cell and no overlap, and the other fields opening with their pseudo-localized labels. Volumes checks its rows the same way under ``-Volumes -PseudoLocale``. It runs alone except with ``-AgentSandboxes``, ``-CommandPalette``, ``-ContainerCopy``, or ``-ContainerDetails`` and rejects ``-Maximize``.
``-OffscreenPlacement`` launches with ``--native-smoke-offscreen-placement``, which seeds the in-memory settings (NativeSmoke build only) with a saved window placement at (20000, 15000) on a nonexistent monitor. It simulates a monitor change without touching display settings, and asserts through Win32 (``GetWindowRect`` and ``GetMonitorInfo``, in physical pixels) that the window opens fully inside one monitor's work area at no less than the 900 x 640 effective minimum for its DPI. It runs alone and then requires the normal clean close.
``-TitleBar`` proves the custom title bar natively. With PodWin foreground it captures the title text region with ``PrintWindow`` and records its contrast, then activates a small harness-owned window (closed afterward), requires PodWin to lose the foreground, and requires the title contrast to drop (inactive dimming) and to return on reactivation. After a clean close it launches a second run with ``--native-smoke-rtl`` (NativeSmoke build only; sets the window content ``FlowDirection`` to ``RightToLeft``) and requires, through UI Automation, that the back button, pane toggle, icon and title mirror in order, the session button moves left of search, and neither overlaps the other or the system caption buttons. The RTL pass also runs the access-key-tip bounds check on every visible destination. Both runs require the normal clean close. It runs alone and rejects ``-Maximize``. The title bar alignment gate also runs in the ``-MinimumSize``, ``-PseudoLocale`` and ``-Maximize`` layouts and after each ``-TitleBar`` pass. At 100% text size, it requires the search pill to use its 240–360 DIP label state at 1140 DIP and wider and its 40 DIP icon-only state below 1140; the threshold scales with text size up to 2280 DIP. The search and session centers must be within 3 px of the bar center; the session trailing edge must remain 16 ± 2 DIP before the caption buttons; the native non-client report must place both controls in Passthrough while retaining a Caption region at least 48 DIP wide; and the session flyout right edge must stay at that same caption-relative offset inside the minimum window. The existing bar, caption, back, toggle, icon and title geometry gates still apply (a hidden back button is logged, not silently passed). The default run's theme loop also gates caption glyph contrast: it captures the Minimize caption button through ``PrintWindow`` into ``caption-<theme>.png`` and requires at least four stroke pixels at least 0.25 luminance away from the button background (darker in Light, lighter in Dark), sampled inside a 6 px inset so one window-edge pixel cannot pass. If PrintWindow yields no usable capture, the run fails and reports that native pixel evidence is unsupported on the host. ``-ExpectDisplayScale <s>`` works with every scenario except ``-CrashPreview`` (which ignores it) and, right after launch, fails before the scenario checks unless the native RasterizationScale is within 0.01 of ``<s>``. Owners record title bar evidence at 1.0, 1.25, 1.5, 1.75 and 2.0, for example ``tools\Test-Startup.ps1 -TitleBar -ExpectDisplayScale 1.5 -EvidenceDirectory <dir>``. ``-ExpectTextScale <s>`` (within 0.01) and ``-ExpectHighContrast`` likewise fail right after launch when the native TextScale differs or HighContrast is not True (a missing field fails); the harness never changes either setting, so set them in Windows Settings first. Every run prints a ``MEASURED: environment HighContrast=... TextScale=... RasterizationScale=...`` line, and under high contrast the dialog background luminance and caption glyph contrast checks print ``SKIPPED (high contrast)`` because system colors invalidate them.
``-ConsentPreview`` launches with ``--native-smoke-consent-preview`` (NativeSmoke build only) and checks the confirmations its channel really has. In the Store build there is one, "Start at sign-in" through the Windows startup task. The harness opens it in Light and Dark, checks its labels, values, geometry, tone, and focus, and always declines, so the in-memory startup task is never asked to enable. The Direct build uses fake update and startup services instead. It checks the update check, then opens the download, restart, and "Start at sign-in" confirmation dialogs in Light and Dark and checks their labels, values, and geometry. Only the download is confirmed, and only in the fake service. The restart and startup dialogs are always declined. Neither build applies an update, registers startup, touches the Windows Run key, runs Velopack, or uses the network. It runs alone and rejects ``-Maximize``.
The packaged user guide's external-link gate uses an exact, case-insensitive allowlist:
``podwin.app``, ``apps.microsoft.com``, and ``learn.microsoft.com``. One trailing
dot is normalized before comparison. Only HTTPS with no userinfo and the default
port is accepted; localhost, port 0, other ports, and lookalike suffixes are
rejected. The shipped guide's external targets are inventoried by the user-guide
tests so a new host requires an explicit policy and test update.

``-Cleanup`` launches ``--native-smoke-cleanup`` and drives **Clean up…** on the Environment page against one fake session with something unused of every kind. It requires that nothing is selected at first, that **Cancel** has the focus in both steps, that volumes have no **Select all**, and that an image with two names can't be selected and says why. After Cancel no removal may be in the call trace. It then selects two containers, two images and a volume, requires each exact name, short ID and size in the review, and removes them. The fake lets the second container run after the first removal and refuses the image without a name, so the run must show three removed items, one skipped because it is in use, and one refusal, and the call trace must hold exactly the four removals that were sent. No real WSLc session is touched.

``-MissingGuide`` proves the user guide's read-failure state without a special build or launch argument. It copies the compiled NativeSmoke payload into a fresh ``PodWinMissingGuide-<id>`` directory under the user's temporary folder (acquired by an atomic move; any link or reparse point in the payload is refused), deletes only the copy's ``docs\user-guide.rst``, checks that ``PodWin.dll`` and the executable match the source by SHA-256, reruns the payload gate on the copy, and launches it. In Light and Dark it opens the guide and requires the read-failure status inside the dialog, initial keyboard focus on the footer Close button, and Tab and Shift+Tab stops that stay inside the dialog and never land on the empty section list or guide text. It captures ``user-guide-missing-focus-<theme>.png`` and dialog backgrounds, closes with Esc, requires focus back on the guide link, and asserts no runtime dispatch. The source payload is never modified, and only the owned copy is removed afterward. It runs alone and rejects ``-Maximize``.
``-CrashPreview Saved|Unavailable`` runs the NativeSmoke-only crash dialog before any WinUI startup. ``Saved`` writes a redacted fixture entry, verifies the displayed payload path, the **Open diagnostics folder** and **Close** buttons, and the default-safe copy, captures the dialog, then chooses Close so Explorer never opens. ``Unavailable`` verifies the exact storage remediation and a single Close button, then sends Esc while the dialog is foreground. Both require exit code 1. ``Saved`` acquires a fresh fixture directory by an atomic move and fails closed if ``NativeSmokeCrashPreview`` already exists; ``Unavailable`` never touches it. The compiled payload gate rejects ``NativeSmokeCrashPreview`` from production assemblies.

A crash of the NativeSmoke build says what crashed it. Every run except ``-CrashPreview`` names a new file in ``PODWIN_SMOKE_CRASH_RECORD`` before it launches PodWin, and ``NativeSmokeCrashRecord`` (NativeSmoke build only, rejected from production assemblies by the payload gate) writes one line to it before the crash dialog opens: the exception type, its HRESULT, the inner types, the message that WinUI reports with it, and the stacks. The build runs fakes, so the record holds PodWin's own exception and nothing of a user. The crash dialog keeps the process alive, so the harness checks for the record in every wait (``Assert-Running``) and fails at once with ``PodWin crashed during <phase>`` and the first frames of the stack, instead of waiting for a later symptom. A failure record (``failure.json``) of any run carries the whole redacted record as ``PodWinCrash``, and the run removes the file when it ends.

After restoring the app for ``win-x64``, use built-in Windows PowerShell UIA on an
unlocked interactive Windows desktop. PowerShell 7 (``pwsh`` on PATH) is also
required for the metadata-only preflight; no additional NuGet packages are needed.
The Store channel keeps its own restore assets under ``obj\Store``, so restore it
too. Build both smoke builds and the two production builds the payload gate
compares them with, then run the gate::

    dotnet restore src\PodWin.App\PodWin.App.csproj -r win-x64
    dotnet restore src\PodWin.App\PodWin.App.csproj -r win-x64 -p:PodWinChannel=Store
    dotnet publish src\PodWin.App\PodWin.App.csproj -c Release -r win-x64 --no-restore -o artifacts\qualification\quality-direct
    dotnet build src\PodWin.App\PodWin.App.csproj -c Release -p:PodWinChannel=Store -r win-x64 -p:GenerateAppxPackageOnBuild=false --no-restore -o artifacts\qualification\quality-store
    dotnet publish src\PodWin.App\PodWin.App.csproj -c NativeSmoke -p:PodWinChannel=Store -r win-x64 --no-restore -o artifacts\qualification\native-smoke
    dotnet publish src\PodWin.App\PodWin.App.csproj -c NativeSmoke -r win-x64 --no-restore -o artifacts\qualification\native-smoke-direct
    .\tools\Test-UiSmokePayloadGate.ps1 -SmokeAssembly artifacts\qualification\native-smoke-direct\PodWin.dll -ProductionAssembly artifacts\qualification\quality-direct\PodWin.dll -StoreSmokeAssembly artifacts\qualification\native-smoke\PodWin.dll -StoreProductionAssembly artifacts\qualification\quality-store\PodWin.dll

Run every scenario against the Store smoke build, except ``-UpdateRestart`` and
``-UpdateRestartFailure``, which run against the Direct smoke build::

    powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Test-Startup.ps1 -Executable .\artifacts\qualification\native-smoke\PodWin.exe -ExpectChannel Store
    powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Test-Startup.ps1 -Executable .\artifacts\qualification\native-smoke-direct\PodWin.exe -UpdateRestart -ExpectChannel Direct

The harness learns the channel from the compiled payload and confirms it from the
running app's smoke status line. It then checks that the pane footer shows that
channel's label and that Settings shows only that channel's update and
start-at-sign-in controls. ``-ExpectChannel`` fails the run when the build is the
other channel.

The bounded check verifies native window survival, all seven page titles and
visible content, navigation names/selection, actual light/dark theme changes,
canceling connection consent with zero dispatched inventory calls, confirmed
synthetic inventory, and visible failed-refresh/stale-row behavior. It selects a
successful row and verifies logs become enabled before checking that failure
disables them; it never invokes logs. The native oracle requires positive,
inventory-specific ``ContainerInventory`` and ``ImageInventory`` scroll viewport
widths and heights, with list and synthetic row bounds fully contained inside the
window/list respectively. It rechecks the container row after selection and after
a failed refresh, and checks the failure notice is visible inside the window.
Each inventory check prints its keyed viewport and full native status telemetry,
including the frame, rasterization scale, and text scale, alongside the window
bounds reported at startup. Environment content checks name the actual status,
WSL version/unknown state, WSLc version, and synthetic discovery message rather
than a removed placeholder.
Settings stay in memory. The script refuses a production assembly before process
creation and closes only its own process.
The fake publishes an ordered call trace through UIA: startup must record only
``gate:Discover,info`` with zero inventory reads; canceling consent must leave it
unchanged; confirmation must add ``gate:Inventory,info,containers,images`` (two
reads); and the failed refresh must add ``gate:Inventory,info,containers-fail``.

The default window is 1200 by 800 effective pixels, scaled for DPI. Its preferred
minimum is 900 by 640 effective pixels, updated with DPI. The session controls
live in the title-bar **WSLc session** flyout, not in a collapsible page panel.
The settings and discovery notice bar opens only for warnings and errors.

``-Maximize`` remains a diagnostic option, not default-size acceptance. Omit it
to exercise the normal window. Failure returns nonzero with its phase and safe UIA bounds/scale
evidence. A locked/noninteractive desktop fails rather
than silently skipping. These checks do not prove keyboard/focus behavior,
Narrator announcements, high contrast, 200% text scaling, Accessibility Insights
FastPass, native ARM64, clean-machine installation, or real runtime lifecycle.

If process creation throws, the smoke emits read-only launch diagnostics before
reporting a path-redacted failure summary and returning the same nonzero exit. The
original exception remains internal; its prose is not emitted. Diagnostics include
the native Win32 error code (when present), executable SHA256, PE architecture,
signature status, attributes, redacted resolved executable/CWD markers and their
directory relationship, ACL inheritance/allow/deny rule counts, and administrator
token membership. ACL counts are not an effective-access or security-policy verdict.
Each unavailable probe reports a numeric diagnostic HRESULT without exception prose.
No retry, policy/ACL change, identity, arbitrary path, environment, file-content,
credential, or alternate-stream dump is performed. This is diagnostic evidence,
not a root-cause determination or native launch acceptance.

Validate the diagnostic path without launching an executable or native UI::

    powershell.exe -NoProfile -NonInteractive -File .\tools\Test-StartupDiagnostics.ps1

The same script runs the check of the Agent MCP status against a fake badge that is in view, out of view and never in view, and
requires the check without its scroll to fail as the hosted run did. It runs the footer assertion of the status row against a
fake footer that is late, empty, still an earlier count, wrong or missing. The assertion waits for as long as the other waits of
the harness for the count of its scenario and a time, and a footer that stays wrong fails with the text that was read last. The
assertion that reads the footer once must fail the late footer as the hosted run did. It runs ``Invoke-Button`` against a fake
button that the page scrolls away once, right after the button was seen in the window. The button is scrolled to again and pressed
in view, a button that is cut off or never stays in place fails unpressed, and the two looks that were there before must fail as
the hosted run did.

If nuget.org's v3 host is unreachable from a development machine, restore with
--source https://www.nuget.org/api/v2/ (nuget.org's v2 endpoint) and build with
--no-restore; packaging accepts the same URL through -NuGetSource. Microsoft's
dotnet-public mirror lacks many current packages. Never disable TLS verification.
The v2 fallback does not supply vulnerability metadata; a successful fallback
restore is not evidence of a completed audit. CI uses the v3 source for auditing.

Squad metadata
--------------

The repository coordinator and state MCP declare Squad 1.1.0. Run
``squad health --json`` from the repository root before isolated dispatch;
casting and routing must pass, including in a fresh checkout. The casting
registry, history, and checksum manifest in ``.squad\casting`` are one
transactional unit. Keep all three committed, use the Squad SDK casting writer
for updates, and preserve the LF line endings enforced by ``.gitattributes``;
Windows CRLF conversion otherwise invalidates the manifest's byte hashes.
Do not downgrade the coordinator or overwrite customized workflows to repair
casting metadata.
Cast IDs match their existing charter-directory names, and historical membership
uses the same IDs rather than role labels.

Continuous integration
----------------------

The ``Build and test`` workflow runs on every push and pull request. It uses
GitHub-hosted Windows runners for both architectures: x64 uses
``windows-latest`` and ARM64 uses the native Windows 11 Arm image
``windows-11-vs2026-arm``. Every matrix leg restores, builds with warnings as
errors, runs the Core and presentation tests, publishes the production payload,
checks its WinUI resources, verifies the executable PE machine, and launches
PodWin long enough to prove startup and prerequisite handling do not exit the
process. No self-hosted runner or runner-selection repository variable is used.
The long ``NativeSmoke`` UI journeys are available only through manual
``workflow_dispatch`` runs on those hosted runners; normal push and pull-request
runs use the bounded headless startup smoke. Hosted VMs start at a 1024 x 768
desktop, so the manual UIA job explicitly changes the virtual display to
1920 x 1080 and fails closed if Windows cannot apply that mode. The job remains
manual because the scenarios drive the exclusive desktop with SendInput,
foreground activation, window placement, and UI Automation; their evidence is
not a general-purpose headless PR gate.

Pull-request jobs that restore packages use a job-specific
``NUGET_PACKAGES`` directory under ``runner.temp``. When present, the shared
``%USERPROFILE%\.nuget\packages`` directory is exposed only through
``NUGET_FALLBACK_PACKAGES``: NuGet reads those packages as a fallback and never
writes package changes there. Pull-request jobs restore nothing from the Actions
cache because their per-run primary directory cannot match a saved entry. All
build-workflow jobs also disable MSBuild node reuse. Every job runs on a fresh
GitHub-hosted VM and no self-hosted desktop is used by CI.

The four Squad maintenance workflows (``squad-heartbeat.yml``, ``squad-triage.yml``,
``squad-issue-assign.yml``, and ``sync-squad-labels.yml``) run on
GitHub-hosted ``ubuntu-latest``. Heartbeat provisions
Node.js 24 on its job's ``PATH`` with a full-commit-pinned ``actions/setup-node``
step before triage, with ``package-manager-cache: false`` and no package install.
Node.js need not be installed on the runner's global ``PATH``. The workflows
declare least-privilege permissions and check out only trusted refs. Validate locally with
``actionlint .github/workflows/squad-heartbeat.yml .github/workflows/squad-triage.yml .github/workflows/squad-issue-assign.yml .github/workflows/sync-squad-labels.yml``
and ``pwsh -NoProfile -File .\tools\Test-MaintenanceWorkflows.ps1``. The latter uses
temporary fixtures and a mocked Node command, never GitHub mutations or dispatches.
The same guard runs in the Core test suite as ``MaintenanceWorkflowContractTests``,
including setup order, full action SHA pinning, Node 24, and disabled package-manager
caching. A local contract pass is not proof of a successful live heartbeat run.

Each Release publish explicitly targets its runtime (``win-x64`` or
``win-arm64``), and checks for ``PodWin.pri`` in its architecture-specific
``artifacts\ci`` output. A missing resource fails the check.
``tools\Test-PriResources.ps1`` then dumps the index with ``makepri`` and
fails unless every ``Resources.resw`` key for each approved locale is present
with its exact value and no unapproved language candidate exists. The
``PodWinApprovedLocales`` property in ``src\PodWin.App\PodWin.App.csproj`` is
the release gate; 2.1.0 ships en-US, de-DE, es-ES, fr-FR, and ja-JP. On x64,
``tools\Test-PriResourcesGate.ps1`` proves the check rejects changed, extra,
removed, unapproved-locale, and corrupt input. This does not replace native
ARM64 or clean-machine release acceptance.
Manual runs publish two ``NativeSmoke`` builds for x64 and ARM64: the Store smoke
build in ``artifacts\ci\native-smoke`` and the Direct smoke build in
``artifacts\ci\native-smoke-direct``. The fake-only native functional checks run
against the Store build, including ``-Maximize``, ``-AltF4Close``,
``-PrerequisiteRetry``, ``-UnknownArchitecture``,
``-RetainedReusableCancelRaceClose``, ``-RetainedReusableClose``,
``-RetainedStorage``, ``-AgentSandboxKill``, ``-OwnedSession``,
``-OwnedStartFailure``, and ``-ImagePull``. Only the legacy ``-UpdateRestart`` and
``-UpdateRestartFailure`` checks run against the Direct build. The second smoke
step also runs 20 journeys of ``ui-journeys.yml``, so that a manual run covers
them on ARM64. A few journeys of that workflow don't fit the time limit of the
step and don't run on ARM64; the comment above the step names them and gives
the numbers. ``MaintenanceWorkflowContractTests`` fails when a journey of that
workflow runs in neither smoke step and isn't named in that comment, so a new
journey can't skip ARM64 unnoticed. The job also builds
the Store production assembly without a package, so the payload gate can compare
each smoke build with its production build. Direct Release and Store payloads must
exclude the fake types, the fake startup task, and the smoke launch arguments. The
payload gate proves this with compiled and byte-level rejection cases for both
pairs of builds, and the Store payload gate rejects mutations of the Store package.
Successful compilation/resources alone are not native
XAML proof, and the maximized pass does not close the default-size layout gate.
The job's time limit is 95 minutes; comments in the workflow show how the budget
adds up.
Every push to ``dev`` that changes more than ``.squad``, ``store-submission`` or Markdown
files in the root starts the ``UI journeys`` workflow. It runs the Store smoke build at
100% text, at 200% text, and at 200% text in High Contrast, on hosted x64 desktops of 1920
by 1080 at 100% display scale. One more job runs ``-SandboxDestinations``,
``-AgentOperationConsent``, ``-ConsentPreview`` and ``-DialogGeometry`` at 100% text in High
Contrast. ``-f modes=HighContrast`` runs all of the list there. The layout has the same space as in the test VM with 3840
by 2160 at 200%, and every journey checks the display scale and text size that PodWin
really uses, and the High Contrast journeys check that PodWin sees High Contrast. The run
does not prove 200% display scale with its rounding and images, or Windows 11, because the
runner is a Windows Server. The test VM proves those. Once the workflow file is on
``main``, you can run only some journeys or modes:

.. code-block:: powershell

    gh workflow run ui-journeys.yml --ref dev -f scenarios="-ImagePull; -Volumes -MinimumSize" -f modes=Text200

Each job uploads the captures and failure records of its journeys. A journey has to save at
least one picture after ``001-environment.png``, the picture of the start. One that saves none
fails, although its checks passed.
A journey that fails saves the window as it was, as ``failure.png`` beside its ``failure.json``
(in the evidence directory when the run has no record path), so that a failure such as
"not in view" can be seen. The capture is made in the one catch of ``Test-Startup.ps1`` where a
failure ends, before the line that reports it. It never raises: a capture that fails says only
its type and does not hide the failure. It is left out while a value that must not be saved could
be on screen, and then says ``FailureCaptureSkipped``. ``-ContainerRun`` holds the capture
(``Suspend-FailureCapture``) when it types its hidden value, and gives it back
(``Resume-FailureCapture``) as soon as a scan of the window (``Assert-NoSecretInWindow``, after
each typing) finds the value in no text of UI Automation. The box shows only bullets, as in the
captures that a success saves, so a failure after the scan is captured.

The ``Performance`` workflow measures the Store smoke build on hosted x64 and ARM64 runners:
the time from the start of the process to the first usable window, the first visit to
**Images**, and one refresh of 1,000 containers and 1,000 images from the fake runtime. PodWin
times itself (``NativeSmokeMeasurement.cs``), and only the NativeSmoke build has that code.
``tools\Measure-Performance.ps1`` starts it 15 times after one launch that isn't counted, and
reports the median, the fastest and the slowest value in the summary of the run and in the
``performance-x64`` and ``performance-arm64`` artifacts. A failed run is listed with its reason
and never gives a time, and with fewer than half of the runs there is no result. The fake runtime
answers at once, so the refresh shows PodWin's own work and not the time of WSLc. Hosted runners
vary: compare two builds only by runs of the same day, and look at the spread first. There is no
limit yet, and the draft release doesn't wait for this workflow. To measure on a PC:

.. code-block:: powershell

    dotnet publish src\PodWin.App\PodWin.App.csproj -c NativeSmoke -p:PodWinChannel=Store -r win-x64 -o artifacts\native-smoke
    .\tools\Measure-Performance.ps1 -Executable artifacts\native-smoke\PodWin.exe -Architecture x64 -OutputDirectory artifacts\performance

An online interactive runner is required; a queued or skipped job is not evidence.

Configure these exact required status checks in branch protection:

* ``Native validation (x64)``
* ``Native validation (arm64)``

Require both checks, not just one matrix result. Repository settings are managed
separately; changing the workflow does not enable branch protection. Keep these
job names stable. Do not add path filters that could leave required checks pending.

The architecture-specific ``core-test-results-*`` artifacts contain TRX results
retained for 14 days, including on test failure; missing results fail that
architecture's job. Tests use only
fakes and harmless child processes, never live WSL/WSLc or Docker Desktop.
NuGet packages are cached by Windows, target architecture, SDK, and dependency
inputs; restore still runs on cache hits, using nuget.org and its audit metadata.
The validation workflow has read-only repository permissions, cancels superseded runs of
the same ref, and lets both matrix legs report independently on failure.
Validation produces folder publishes and unsigned Store packages, never releases
or Store submissions.

Create unsigned local preview packages::

    .\tools\Package-Direct.ps1 -AllowUnsignedPreview

The script defaults to product version ``2.1.0`` and accepts ``-Version`` for a
different reviewed preview. The release workflow instead derives its version
from the owner-created tag. The script refuses to reuse an existing publish
folder. Generated outputs live under artifacts and are excluded from Git. Do
not instruct users to bypass SmartScreen for a production release.

Dependency updates and code scanning
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

``.github/dependabot.yml`` lets Dependabot propose NuGet, .NET SDK and GitHub Actions updates
every Monday, as pull requests into ``dev``. GitHub reads the file from ``main``, so a change of
it works only after the next promotion. The checks and the review are those of any other pull
request. An update that needs more than a new number, such as a new WSLc SDK, a new Windows App
SDK or regenerated third-party notices, fails its checks until somebody adds the rest.

Dependabot security updates ignore ``target-branch`` and always open against ``main``. Don't merge
one there: make the same update on ``dev`` and promote it. Dependabot closes its pull request when
``main`` has the fixed version.

Dependabot authors its own commits, so write the squash message of a promotion by hand, without a
Dependabot co-author trailer.

``.github/workflows/codeql.yml`` scans C#, the workflows and the Python helpers with CodeQL. It runs
on a push or a pull request to ``main`` and every Tuesday, and scans ``dev`` when it is dispatched
there. Keep CodeQL default setup off in the repository settings, because GitHub refuses the results of
the workflow while it is on.

Architecture
------------

.. figure:: images/architecture/linux-container-runtime-architectures-on-windows.png
   :alt: Pre-1.0 four-lane conceptual comparison of the WSLc CLI path, Docker Desktop, Podman Machine and Rancher Desktop on Windows; the linked guide provides a text equivalent and scope notes.
   :width: 1000

   Conceptual comparison of Linux container execution models on Windows 11.
   This is a pre-1.0 design snapshot of the PodWin CLI path. Current SDK-owned
   session workflows are implemented outside the diagram's drawn CLI path.

See `Runtime architecture and trade-offs <runtime-architecture.rst>`_
for the accessible text comparison, source references and backend-specific
limits. The diagram shows conceptual pre-1.0 runtime relationships, not current
SDK-owner implementation, comparative
benchmarks or security guarantees.
The `editable SVG source <images/architecture/linux-container-runtime-architectures-on-windows.svg>`_
retains selectable text and vector shapes; the PNG above is its rendered export.
The `owner-supplied conceptual JPG <images/architecture/linux-container-runtime-architectures-on-windows.jpg>`_
is preserved unchanged. The guide includes the current session-selection steps.

src\PodWin.Core is UI-independent: runtime models, strict framing/parsing,
the process boundary and explicit-session command adapter.

src\PodWin.Presentation owns UI-independent view models and settings services.
It references Core, never App or WinUI; Core has no presentation dependency.
App's existing DI registrations resolve these production types unchanged.

src\PodWin.CommandLine is the ``podwin`` command line. It references Presentation for ``LogReader`` and hides
that reference, so the MCP code of src\PodWin.McpServer, whose Program.cs starts it, can't compile against
Presentation. It has no way to start a process, and CommandLineTests hold that. Both aliases start
PodWin.McpServer.exe, because MakeAppx accepts one alias extension per application.

Roadmap: extract consent/dialog and navigation orchestration from MainWindow,
then supply fake dialog/navigation services for those view-model paths. Until
then, those paths are not claimed as unit-tested.

src\PodWin.App owns native presentation and user consent. It uses standard
WinUI controls rather than a web view. The initial shell uses small UI event
handlers; runtime operations stay outside the window. Future lifecycle and
Compose workflows should add independently testable orchestration, not more
runtime logic in the window.

A timer or a queued callback can run after its window has closed, and Unloaded
may not come before the window is gone. WinUI then answers "The object has been
closed", and the process ends with an error. MainWindow calls AppShutdown.Begin
wherever it decides to close. Every callback that a timer or the dispatcher
queue delivers (a result bar's reveal, a focus return, a layout correction)
runs through AppShutdown.Run, or AppShutdown.Tick for a timer that ends itself.
Both are LateWork in src\PodWin.Presentation: nothing runs in a closing window,
and a failure that comes with the close is not an error, while any other failure
is. A routed handler is removed with the delegate that was added, never with a
new one. The native smoke scenarios close PodWin at their end, in some of them
within 1.5 seconds after a result, and require exit code zero. The -Volumes
scenario ends with the check that clears the filter of the count line, so PodWin
is asked to close while that line waits its 400 ms to be read. The session that
its Create journey made is released at that close, and the harness answers the
consent that asks, so the app itself closes a moment after that wait. Every run says how long after
the last result, and after the last marked status line, it closed, and whether that
was inside the wait (a PASS) or after it (a NOTE).

An inventory list keeps a person's place across a refresh. Containers, Images, Volumes
and Networks each own one RefreshPlaceKeeper (src\PodWin.App\Controls) and read through
its KeepAsync, inside the LiveText.Confirming that names the line of the read; no page
has a restore of its own. Before the read, the keeper notes the identity of every row,
how far the list is scrolled and how high its view is, and the row that holds the place
(InventoryRefreshRestore.ChooseAnchor: the row that has the focus, or else the first
selected row, also when several are selected and the focus is on Refresh; a row that has
the focus but is out of view and not selected gives way to the selected row, except on
Networks, where no row can be selected) with where it starts in the view. When the read is
over it runs two
passes as late work through AppShutdown.Run, the first after the
layout and the second after the rows settle, and corrects a change of the height of
the list (it gets lower or higher) for 1.5 seconds, with at most six passes in all. Each
pass remembers the height it saw and the offset where it found the list and where it
left it. After the two passes, a change of the view that leaves the list as high as the
last pass saw it, with an offset that is neither of those two, is taken for the person's
scroll (InventoryRefreshRestore.ObserveView): a screen reader's scroll through UI
Automation raises no key, click or wheel, and no later pass puts the list back against
it. The offset where the pass found the list counts because ChangeView is applied a
little later, and nothing is judged once the list changed its height, because the page
scrolls to keep the row whole in a lower list. The
decision is InventoryRefreshRestore in src\PodWin.Presentation, and InventoryRefreshRestoreTests
pins its rules. Each page gives its keeper a RefreshRowsPolicy, and nothing stands in for
it: Containers say AlsoWhenRowsChange, so the place comes back also when containers
appeared or went (by the row that holds it, else by the old offset), as before the keeper;
Images, Volumes and Networks say SameRowsOnly, so only a refresh that brings the same
rows in the same order restores anything. Create scrolls to the new row on Volumes and
Networks, and the read that shows the row must not pull the list back from it. For every
page: a row that was whole in view stays whole, and a row that the edge had cut off
goes back where it was; a click, a key, the wheel, or a scroll that is still moving ends
it, except the key or click that asked for the read, which is still on its way up the
page when the read begins; the focus goes to the row that holds the place when the
list itself or a row that is not selected has it, whether or not that row had it before
the read (the smallest-window -LargeInventory journey leaves it on a row out of view that
is not selected, and expects the selected row to have it after the refresh, as Containers
always did). The keeper puts the list back with
ChangeView without animation and never calls ScrollIntoView, which would realize a row
far from the view and would scroll for a person who already scrolled.
InventoryRefreshPlaceWiringTests pins the wiring of the four pages.

A result bar owes its result a reveal into view. The window of checks that
follows a new result pays that debt when it ran out with the bar on screen, and
so do the person taking over and the result closing. The bar of a cached page
that was left within the window, or that got its result while the page was
away, keeps the debt and starts the reveal when it is loaded again, never after
the window began to close (PendingReveal in src\PodWin.Presentation).

The window of checks lasts at least 1.5 seconds. A PC that is busy lays the page
out late, and then the layout still changes when that time is over: the window
goes on until the layout has been quiet for half a second, and ends after ten
seconds in any case (RevealWindow in src\PodWin.Presentation). When a native
smoke scenario times out waiting for a result to be in view, it prints what its
last reading saw and where the viewer was scrolled to.

A person who takes over ends the window: a key or a click anywhere in the window,
or the wheel in the viewer. The bar listens for the key and the click at the root of
the window (XamlRoot.Content), also after a control handled them, the way
NetworksPage counts the input of a person. So Tab or Shift+Tab from the navigation
pane or the list, an access key and a click stop it before WinUI scrolls the element
that gets the focus into view, which the bar must not scroll away again. A key or a
click from outside the page that holds the bar, such as the navigation pane, may
take the person to another page, where the result is still owed when they are back.
It only pauses the reveal then (StopReveal) and the bar keeps what it owes; the
input of the page itself takes over for good (TakeOver). The bar does not
listen to GettingFocus. Its InputDevice is the last input device that a
person used, not the device of that move, and WinUI's own moves keep the focus state
of the old focus when the focused element is collapsed, disabled or removed, so a
rule built on it ended the reveal of a result that a refresh had just changed. A
dialog is a popup outside the root and has a viewer of its own. Focus that Narrator,
Voice Access or another tool moves through UI Automation is a programmatic move,
like the Focus() calls that the app makes with FocusState.Programmatic, and it
raises no key or click. Nothing tells the two apart, so those moves keep the reveal
until the window runs out (``docs\accessibility.rst``).

The page that frames a result must not scroll by itself afterwards, and its focus returns after an operation are
the one scroll that it could cause. WinUI scrolls an element that gets keyboard focus (FocusState.Keyboard) into view
with 20 DIP around it, and it does so when the call runs, at low priority, after the bar placed the result. At 200%
text the buttons and the result fit together with no room to spare, so those 20 DIP cut the result off at the bottom,
and a result that comes first in the smallest window was pushed out of view; the scroll landed between two looks of
the bar and nothing explained it, so the bar took it for the person's and stopped (the failures read ``Offset=35``,
the top of **Pull image…** minus 20). Every page with a result bar (Containers, Images, Networks and Volumes) gives
the focus back to the control that started an operation through FocusRestorer.Return, and sets focus in its own
code only with FocusState.Programmatic, which scrolls nothing, and WinUI still draws the focus rectangle when the
last input was the keyboard. A test fails when a focus call of those pages asks for another state.
The Storage card gives the focus back to the Compact button that started a compaction the same way
(StorageCard.ViewModel_CompactionEnded), and a test pins it. The focus that follows the start of a compaction keeps
keyboard focus on purpose: no result is open then, and the scroll brings Cancel compaction into view.

WinUI also moves focus by itself: a focused button that is disabled or collapsed hands it to the next control with the
focus state that it had, and a keyboard state scrolls. The button that made a result is disabled while the page reads
its list, and the result opens right after, so the scroll of that move can land after the first look of the bar. The
look then finds the view moved, with the focus where it had seen it, and no key or click, and takes it for the person's
(a hosted run found the focus in the search box and the controls scrolled to the top, with the result below them). So
for a second after the window began, and for a second after every look that finds the focus elsewhere, a scroll that
nothing else explains is the page's own (RevealWindow.FocusSettle). An assistive technology that scrolls in that second
is corrected, as the one that moves focus is.

The Run form and the dialogs that create a volume or a network and connect a container bring the
message under the field that a person works in, and the result of a preset action, into view in
the same way, with a shorter window (ScrollReveal in src\PodWin.App, and RevealLooks in
src\PodWin.Presentation). A message that has just become visible has no layout until the next
layout pass, and a request to bring it into view before that pass has nothing to bring, so the
first look comes after one (UpdateLayout, at low priority). Five more follow a tenth of a second
apart for a layout that settles late. The looks end when the message is whole in view and the
layout stayed as it was for two looks in a row (QuietLooks), not for one: WinUI scrolls the form
for the caret of the field that a person types in, and a scroll that it worked out before the first
look can arrive a frame or two after it, even after the scroll that the look asked for was applied.
A scroll that is still needed in a layout that keeps changing is asked for again until the
twentieth look. The view moves without animation and the focus never does. A message is
followed only while the focus is in its field, and is shown with its field when both fit. When
they don't, the smallest scroll shows the message, and the lower part of the field stays in view,
where a person who types has the caret. A box that takes several lines is bounded (MaxHeight): Enter in a
long text then scrolls the text inside the box and not the form, so the reveal sees no change of the page. A
test requires the bound for every such box of the Run form. A result is followed only while the focus stays on the
button that made it, and is shown with that button when both fit. After Review is refused, the
first message comes into view wherever it is, while the focus stays where it was.

The looks end when a person takes over, by the rule of the result bar adapted to a form: a click
anywhere in the dialog, the wheel in the form, a key that moves the focus or the view, a view that
moved when nothing explains it (ScrollRevealGuard, applied by RevealLooks), and the dialog closing.
A pan with a touchpad, or a scroll of a screen reader, sends none of those, so the looks see only
the view. In the first three looks (EarlyLooks) a view that moved by itself is excused when it
keeps the field that the person types in whole, or goes toward the message: that is WinUI's own
scroll for the caret or the focus, which comes a frame or two after the first look and can take
the place of what the look asked for, and the looks correct the view again. From the fourth look
on nothing is excused: a view that moved when nothing explains it, or that is where the last look
found it although that look asked for a scroll (a pan holds it, or the viewer takes no request),
ends the looks and is left alone, and is not scrolled back at every look. A dialog is a popup
outside the root of the window, so the dialog is the root of its form: it hears the keys and
clicks of the form, also after a control handled them. Typing is the normal case in a form, and a
message appears because the person typed, so the keys of typing do not end the looks: letters,
digits, Space, Enter, Backspace, Delete, and Shift, Ctrl or Alt alone. The keys that end them are
Tab and Shift+Tab, the arrows (they move through a list, a group of radio buttons or a text), Page
Up and Page Down, Home and End, and Escape (RevealKeys, by Windows virtual-key code). A key ends
the looks that run and cancels no request that has not begun: such a request decides what to show
when it begins, from the focus at that time. The handlers are added only when the looks begin, so
the key that made the message appear is already gone. Like the bar, the
reveal does not listen to GettingFocus (see above); it reads the focus at each look and stops when
it is not where the message belongs, which is also how a focus move by Narrator or Voice Access,
which raises no key or click, ends it. A test fails when the form asks WinUI to bring an element
into view at the moment that it appears (StartBringIntoView), when a message beside a field is
not paired with its field, and when a rule of the reveal is built on the focus events or on the
device that they report.

In the NativeSmoke build each form says how its reveals went in the ItemStatus of its scrolling
part (RevealTrace, written from the constructor of ScrollReveal in a PODWIN_UI_SMOKE region),
in one line::

    NativeSmokeReveal;Asked=2;Began=2;Target=<id of the message>;Looks=72>136,108>-;Ended=Settled;View=524/1420;Message=640..660

A look is the offset that it saw and the scroll that it asked for, "-" for none, with "!" when the
viewer did not take it. The reasons for the end are Settled, Exhausted, ForeignScroll, NotWanted
(with the id of what had the focus), Input (a key code, or Pointer), Closed and Replaced, and
``Missed`` counts the requests that found nothing to show, with the id of what had the focus.
``Moves`` lists the last six moves of the focus (NativeSmokeFocusMoves): from which id to which,
the focus state, the direction, the last input device, ``App`` when a method of PodWin asked for the
move and ``Other`` when WinUI or UI Automation did, and after ``@`` the reveal and the look that the
move followed. The reading holds numbers and ids and no text of the form. The Run journey adds it to the failure of a wait
for a message that the form has to bring into view.

A page that comes back lays itself out before its result bar has loaded, and a
bar that has not loaded can't be measured. So a bar that loads with a result
raises ResultChanged, and the Images page measures the result again and gives
it the room that it needs. The image pull scenario leaves for Settings while the
failed pull is open and requires the same framing when Images is shown again.
A result that opens while the page settles is measured in a layout that is not
final, and the toolbar above it can grow afterwards without the result changing
size. So the bar looks again for as long as it reveals, and raises ResultChanged
whenever what the result needs is no longer what the page was told
(ImagesVerticalBudget.SpaceChanged in src\PodWin.Presentation). The page also
follows the size of the stack that holds everything above its list (the toolbar,
the bar that tells that the session changed, and the result), so that the cap never
stays at what an earlier layout needed: the toolbar wraps, and the bar of a session
switch opens or wraps between the toolbar and the result.

The window can run out before the page has its final layout: the cap of the
controls, a toolbar that wraps, a window that resizes, or a page that is back with
its viewer at the start can change the room of the result afterwards, and then the
result is cut off at a cap that was right for an earlier layout. A page that gives
its result room that it changes later (OutcomeBar.ReframesResult, which the
Images and Volumes pages set) therefore shows the result again when the size of its
controls or of the stack above its list changes, and when the page is back, for as long as the
person has not taken over: a key, a click or the wheel in the page, or a view that
moved by itself (PendingReveal.CanReframe). A key or a click from outside the page
holds that back only until the page is back (PendingReveal.Pause and Return). A
result that opens again after the person took over is shown as any new result.
Such a bar keeps listening for the person for as long as its result is open, also
after its window ran out (PendingReveal.KeepsWatching): someone who scrolls the
controls up to the search box afterwards must not be pulled back by the next change
of room. It stops listening when the result closes, when the person took over, and
when the bar leaves the window.

When the framing of the Images result times out or fails, the run prints what the
page measured for itself, next to the readings of UI Automation: the height of the
viewer of the controls, the height of what it shows, its content, where it is
scrolled, and for each parent up to the page its height, the height of its clip, and
how far the bottom of the viewer reaches past it (``Split=[... Viewer=[...]]``,
reported by ImagesPage.PublishSplit in the smoke build). The numbers of UI Automation
and the page's own can differ, and the failure shows both. The
rectangle that UI Automation gives a scroll viewer can start above it, because WinUI calls a
drop-down list that is scrolled out of sight "on screen": the controls of Volumes at 200% text,
scrolled to a result, started 54 DIP too high, and a title that sat 15 DIP below the top of the
viewer read as 69. The smoke build publishes the height that each viewer really shows, so the
harness measures the view from the lower edge up with that height (``Get-OutcomeView``). A failed
run prints the rectangle of UI Automation as ``UiaView`` where it differs from the view that the
check used.

The header of an inventory list copies the widths of its columns from the first row
that shows columns. A stacked row doesn't lay out its columns, and a row that was
switched to columns a moment ago hasn't laid them out yet: such a row can report an
infinite width, and GridLength refuses it. That exception closed PodWin from a
SizeChanged handler when a window grew wide at 200% text. InventoryColumnHeaders
skips a stacked row, and copies a width only when
InventoryRowLayout.IsUsableColumnWidth (src\PodWin.Presentation) accepts it.

Where that infinite width came from matters more. A list measures a row that it has
not realized without any limit before it scrolls there: Create does that for the
new row, a long way down a list of stacked rows. A MeasureOverride must never answer
such a measure with an infinite width. The stacked InventoryRow returned the width
that it was offered, so the list placed the row at an infinite width, laid it out
with infinite column widths, and failed with an unspecified error (E_FAIL, no
managed stack) that closed PodWin after Create at 200% text. Columns never did
this, because a grid reports the width of its content. A stacked row now reports
the width that its content needs when it has no limit
(InventoryRowLayout.StackedDesiredWidth). Images, Networks and Volumes show their
rows with InventoryRow, so the rule holds in one place for them. The rows of
Containers are a plain Grid, which already reports its content width.

Text that has no limit doesn't wrap, so a row that is measured without a limit is
one line per cell, and the list would scroll for a row that is shorter than it turns
out to be: a long new name could end partly below the list at 200% text. The list
measures the row at its own width right before it measures it without a limit, so
a stacked row that gets no limit measures at the last width that the list gave it,
and reports that width. Only a row that never had one is measured without a limit
(InventoryRowLayout.StackedMeasureWidth). The columns keep their content width.

The status lines that screen readers hear follow the same rule. LiveLine in
src\PodWin.Presentation runs its events and its timer ticks as LateWork, and asks
its host whether the window is closing (ILiveLineHost.WindowIsClosing, which
LiveText answers from AppShutdown). The footer's timer, the Containers lines'
queued callbacks and their wait for a dialog, InfoBarVoice, and the details
dialogs after their wait for their content run through AppShutdown too.
StatusLineClosingTests closes a window while a line's pause runs, while a line
waits behind a dialog, in the middle of the tick and right before the event is
raised, and fails when an element is asked for anything after the close.

EnableMsixTooling remains enabled even in the unpackaged direct build: its
SDK targets include the compiled WinUI resources in folder publishing.
Publishing fails explicitly if PodWin.pri is missing. This tooling flag
does not create a Store package or confer package identity.

tests\PodWin.Core.Tests exercises contract failures, command argument scope,
stopped-container inclusion, stderr semantics, cancellation, timeout, and caps.
Process tests run harmless Windows PowerShell child processes, not WSLc.

Core also exposes single-target typed container and image inspect with strict JSON-array
validation and retained unknown fields; synthetic fixture provenance is in
tests\PodWin.Core.Tests\Fixtures\README.rst. Container details use inspect only
through an explicitly connected session and consented read because it can start
the session VM. Environment values are redacted by default; inspect data stays
in memory and is discarded when the details dialog closes.

No polling, except live usage in the resource usage dialog: the person turns it on,
confirms it, and it stops by itself when they leave it. No telemetry, stored
registry credentials, automatically saved container logs (the Logs tab's Save is
an explicit export to a file the user chooses), automatic runtime installation,
or global WSL configuration changes.

Distribution contract
---------------------

Distribution and release documents are listed in the `documentation index <README.rst>`_.

Direct: unpackaged, .NET and Windows App SDK self-contained, per-user
Velopack installer. SDK and vpk tool versions match. Settings offers an explicit
check against stable GitHub Releases at ``https://github.com/swigerb/PodWin``,
without an account or token. An installed build is required; folder/development
builds cannot update. There is no background check. Download confirmation discloses
the network request, download progress is shown, and a separate **Restart and
apply** confirmation explains workload interruption. Closing normally does not
schedule installation; automatic apply-on-startup remains disabled, including for
a previously downloaded package.

Download progress is scoped to the active transfer. Completion, cancellation, and
failure close that scope before publishing terminal state, so delayed callbacks
cannot overwrite completed progress or affect a later download.

Restart waits until shell CLI reads have finished (otherwise the action fails
visibly), terminates only the exact retained PodWin-owned session after specific
consent and requires an authoritative stopped result, then releases it through
``SessionShutdownCoordinator`` before scheduling the updater and exiting. No
session-name/PID scan, external-session termination, disk deletion, or global WSL
shutdown is used. Failure or cancellation prevents apply/exit; unknown owner state
fails closed. Release gates: a public repository, anonymous endpoint
availability, signed update manifests, and real clean-machine update verification.
A failed/inaccessible feed is not displayed as "no update."

The updater model and shutdown-preparation tests use only fakes and linked
Direct-only sources, without loading Velopack or WinUI, accessing a real feed,
installing an update, or mutating WSLc. Native screenshots, keyboard/Narrator,
light/dark/high-contrast, text scaling, and real installed-update behavior remain
unverified. PodWin applies no Authenticode code signing. Direct builds are
unsigned and Microsoft signs the Store package after certification. The update
manifests carry their own signature.

Installed Direct builds also show **Settings > Updates and startup > Start at sign-in**, using the
existing serialized Run-key registration backend and stable Velopack launcher.
Enabling requires specific confirmation of the command; declining never writes.
Stale registrations show as on; turning the switch off removes them, and turning it
back on registers this installation with consent. Portable,
development, and folder layouts are unavailable. Windows-disabled registration
cannot be overridden; missing/unrecognized startup approval also prevents
enabling, even on a new install. Reopening Settings rereads Windows without WSLc
activity. No resource preferences, tray behavior, reconnect, or update automation
are implied.

Store: an unsigned, build-only MSIX slice from the same source, selected with
``-p:PodWinChannel=Store`` on both restore and build. Direct remains the default,
with unchanged unpackaged/self-contained publishing, early Velopack hooks and
``EnableMsixTooling``. Store defines ``PODWIN_STORE`` instead of ``PODWIN_DIRECT``,
omits the Velopack package reference, startup code, and the entire
``DirectUpdates`` and ``DirectStartup`` code/XAML directories, and uses application-local settings.
Store-managed updates are the only intended update mechanism. The Store payload
gate rejects Direct updater types and the GitHub update endpoint as well as
Velopack references; mutation tests prove those checks reject contaminated payloads.
The test-only ``NativeSmoke`` configuration also accepts ``-p:PodWinChannel=Store``.
That build defines ``PODWIN_STORE`` and ``PODWIN_UI_SMOKE`` and compiles the same
Store screens, but it stays unpackaged: it has no package identity and never
produces an MSIX. See the Native UI Automation notes above.

Store builds also declare one opt-in ``windows.startupTask`` manifest extension
(``TaskId="PodWinStartup"``, ``Enabled="false"``) and show **Settings > Updates and
startup > Start at sign-in**; Direct builds exclude this Store implementation. PodWin shows its own consent dialog first
(Windows shows none for packaged desktop apps), then calls
``StartupTask.RequestEnableAsync``. Windows stores and enforces the choice. PodWin
re-reads it each time Settings opens, reports ``DisabledByUser`` and policy states
without trying to override them, and keeps no copy in ``settings.json``. A sign-in
launch takes the same startup path as any other launch, so it runs that version's
usual checks and nothing extra; a contract test fails if the launch path gains a
sign-in-specific branch. The Store build adds no registry Run key, Startup folder entry,
scheduled task, or separate launcher process. Microsoft's `StartupTask
<https://learn.microsoft.com/uwp/api/windows.applicationmodel.startuptask>`__
documentation says the user must launch the app at least once, or turn it on in
**Settings > Apps > Startup**, before startup can be enabled. Native registration
and enable/disable behavior are release gates (see below) and have no recorded
native verification.

``src\PodWin.App\Package.appxmanifest`` carries the reserved Partner Center
identity (``MightyB.PodWin``, Store ID ``9P48Q1CXZ8KH``) and a four-part package
version whose Revision is ``0``. Its ``MinVersion`` and ``MaxVersionTested`` are
Windows builds 26100 and 26300, respectively; see the `Store submission runbook
<distribution/store-submission-runbook.rst>`_. Microsoft signs Store packages
after certification, so signing is disabled and the build rejects enabling it.
Original package logos, tiles, and the splash screen are linked from
``assets\branding\msix``.
Store App outputs and NuGet assets use separate ``bin\Store`` / ``obj\Store``
directories so restoring/building one channel does not reuse the other's
dependency graph or updater payload.

Build an unsigned package without installing or launching it::

    dotnet restore src\PodWin.App\PodWin.App.csproj -r win-x64 -p:PodWinChannel=Store
    dotnet build src\PodWin.App\PodWin.App.csproj -c Release -r win-x64 -p:PodWinChannel=Store --no-restore

The package is written under ``artifacts\store\win-x64``. Repeat with
``win-arm64`` for cross-compilation. Cross-compilation alone does not qualify
ARM64 runtime behavior, although native install and launch evidence is recorded
in issue 75. Keep generated output directories fresh for payload inspection. The tooling's
``SideloadOnly`` build mode selects standalone package output, not permission
to sideload; temporary certificate generation and test/install scripts are
disabled. Validate each generated package without installing it::

    .\tools\Test-StorePayload.ps1 -Package <path-to-generated-msix> -Architecture x64

The gate requires the placeholder manifest identity, matching architecture,
exactly one opt-in ``PodWinStartup`` startup task on the packaged executable with
the start-at-sign-in view model compiled in, ``resources.pri`` and native
app/WinUI/.NET runtime PE architectures. It rejects
signatures, updater filenames and updater references in compiled binaries and
dependency JSON; package filenames alone do not prove compiled-code exclusion.
Restore/build/publish Direct again using the default commands above to check
channel switching and its unchanged payload. CI also runs
``tools\Test-PriResources.ps1 -Package`` against the package's
``resources.pri``.

CI preserves native x64/ARM64 Direct validation and separately restores/builds
unsigned Store packages for both architectures. Both payloads are
gated and combined with MakeAppx into ``PodWin-unsigned.msixbundle`` on both PRs and
main. The bundle is wrapped once as ``PodWin.msixupload``. Only main pushes
upload the ``store-msixbundle`` artifact, which contains only that upload and
does not retain a second copy of the bundle. Nothing installs or launches the
Store app.
Store package output, artifact staging, and bundle output use fresh runner-temp
directories keyed by run, attempt, architecture/job, and a nonce. Bundle downloads
select exactly ``store-package-x64`` and ``store-package-arm64`` from the current
run; each must contain one package that passes its architecture payload gate again.
Extra files, missing/duplicate packages, and nonempty bundle staging fail closed.
``.\tools\Test-StoreStaging.ps1`` exercises repeat execution and stale-runner-file
isolation using synthetic packages; it does not prove native or Store acceptance.

Architecture artifacts are transport between jobs, with one-day fallback retention.
The separate ``CI artifact retention`` workflow removes them after successful runs
and retains only the newest successful main bundle, for up to 14 days. Failed and
canceled run transports remain available for one day for diagnosis/retry; queued
and running jobs are never cleanup candidates. Retry all jobs if transport expired.
If no successful main bundle is available, cleanup warns and preserves all bundles.
Cleanup runs after validation, nightly, or manually, using trusted maintenance
code on ``windows-latest``, with a separate Actions-write token and without
checking out pull-request code. The workflow supplies ``GH_TOKEN`` from that
token. Hosted execution does not bypass artifact storage quotas or their delayed
usage recalculation.
Test results, releases,
other artifact names/workflows, and caches are outside its scope. Preview with
``.\tools\Remove-CiArtifacts.ps1 -Repository owner/repo``; deletion requires ``-Apply``.
Active runs and retained failure evidence can temporarily exceed the included
storage allowance; this policy is not a spending cap or a billing-history reset.
``.\tools\Test-CiArtifactRetention.ps1`` guards the selection and workflow contract.
Validate workflow syntax with ``actionlint .github/workflows/artifact-retention.yml``.

Release gates: broker packaging/activation topology must be coordinated with the
broker work, including single-project MSIX limitations. Owner reservation must
supply the real identity later; signing,
certificates, installation/sideloading, packaged activation/settings, startup-task
registration and Windows enable/disable behavior, Store symbol packages (local
builds warn that ``mspdbcmf.exe`` is missing and produce none), ARM64 WSLc
runtime operations, clean-machine acceptance, WACK, Store policy and certification
are separate, owner-authorized release gates. Native ARM64 install and launch
evidence is recorded in issue 75. An unsigned build is not runtime or Store acceptance.

Microsoft Store also supports externally hosted EXE/MSI listings, but that
is a different signing and update contract. MSIX is the proposed PodWin
Store route. WSLc dependencies must be disclosed, installation changes
must require consent, and Store acceptance cannot be guaranteed.

Automated and owner-run Windows App Certification Kit validation
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

WACK is an automated release gate on GitHub-hosted Windows runners. The
``release.yml`` ``wack`` job validates the exact ``PodWin.msixupload`` from the
same release run, and the guarded draft cannot run until both package reports
pass. The x64 package runs the selected kit workflow on x64. The ARM64 package
receives the kit's static tests on the x64 host; that is not native ARM64
install, launch, or WSLc evidence. Passing WACK never guarantees Microsoft
Store certification: security, content, policy, and submission review are
separate parts of Microsoft's `MSIX app certification process
<https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-certification-process>`_.
Command syntax and report review follow Microsoft's `Windows App Certification Kit
<https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-app-certification-kit>`_
guidance.

This manual fallback applies only to a release that cannot use the automated
gate. Before any execution, the owner must verify all prerequisites:

* A disposable Windows 11 24H2 (build 26100) or later x64 machine. Run the
  package's static ARM64 checks there; WACK is not a substitute for separate
  physical ARM64 validation.
* Windows SDK WACK already installed, with an existing ``appcert.exe``.
  Microsoft's default directory is
  ``C:\Program Files (x86)\Windows Kits\10\App Certification Kit``;
  verify the actual installed location and version on each machine.
* An active interactive user session and owner-approved administrator elevation;
  do not run in Session 0 or assume CI has a suitable session.
* The exact unsigned Store package extracted from the final
  ``PodWin.msixupload`` by ``tools\Test-StoreUpload.ps1``, its hash-matched
  release asset, a short-lived local signing copy, and the required certificate
  trust. A different build is not a substitute.

Stop and record the blocker if WACK, the signed package, certificate trust,
dependencies, or any other prerequisite is missing or cannot be verified.
This procedure does not install software, sign packages, create/import/trust
certificates, change machine settings, or bypass trust/security warnings.
Those are separate owner-controlled prerequisites, not fallback steps.

WACK may deploy and launch the selected package, and ``reset`` clears prior WACK
state. Before running either command, obtain explicit owner approval naming the
exact signed package (path, identity, and SHA-256), target machine, elevation,
reset of prior WACK state, deployment, and launch. Preserve any previous reports
first. Approval to build or inspect an unsigned artifact is not approval to run
WACK. Do not authorize WSL/WSLc mutations, Docker operations, or Partner Center
submission as part of this procedure.

After prerequisites and approval are recorded, use an elevated command window
in the verified WACK directory, within that active user session. Replace the
placeholders below with the approved signed package's absolute path and a fresh,
absolute XML report path in an existing writable evidence directory; retain the
quotes around paths. Run in this order, stopping if reset fails::

    appcert.exe reset
    appcert.exe test -appxpackagepath "<absolute signed package path>" -reportoutputpath "<fresh absolute report.xml path>"

If execution fails, is interrupted, produces no report, or cannot complete the
intended tests, record it as incomplete/blocked, never as a pass. Manually open
and inspect the XML and accompanying HTML report, including which tests actually
completed. Do not infer success or certification from the process exit code
alone; record every failure, warning, skipped/not-applicable test, and missing
test coverage with its reason. Preserve XML/HTML evidence for each architecture
and rerun separately rather than overwriting a previous run.

Record the run date, approval scope, machine identifier, Windows edition/build,
host and package architectures, source commit SHA, upload and package SHA-256
values, package identity/version/publisher, Windows SDK and WACK versions,
exact commands, exit results, report locations, completed tests, and all
findings/blockers. The ARM64 row must say that static tests ran on x64 and must
not claim native ARM64 deployment.
Keep generated packages and reports outside source control; attach sanitized
evidence to the WACK tracking issue without certificates, keys, credentials, or runtime payloads.
Fix findings in follow-up PRs, then repeat approved validation against the new
signed package and record its new hash/source SHA. Automated WACK does not
replace the separate physical x64 and ARM64 acceptance steps in
``docs\distribution\physical-release-validation.rst``. Fake payload checks
alone cannot fulfill either gate.

Owner-run Store sideload validation
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

This procedure documents the local validation scope for Store sideloading.
It is **not authorization** to create or trust a certificate, sign a package,
install or launch the app. Each of those actions requires separate, specific
owner approval. Use an owner-designated disposable Windows 11 test machine
(build 26100 or later for the Store package), not a shared development machine. Record its OS build,
native architecture, exact source commit, package SHA-256, tool versions, and
the owner's approvals. Cross-building ARM64 alone does not qualify ARM64 WSLc
runtime operations. Native install and launch evidence is recorded in issue 75.

1. Build the unsigned Store package with the commands above. Run
   ``tools\Test-StorePayload.ps1`` before signing and preserve the original
   unsigned artifact. Copy only the selected test package or bundle into a
   private directory outside the repository. Do not change the project's
   unsigned-build guard or the reserved identity to enable signing.
2. After approval to create a local test certificate, follow Microsoft's
   `Create a certificate for package signing
   <https://learn.microsoft.com/windows/msix/package/create-certificate-package-signing>`_.
   Read the **resolved package manifest**: the certificate subject must exactly
   match its ``Identity Publisher`` (currently
   ``CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166``). Use a short-lived, end-entity code-signing
   certificate in the test user's Personal store, with digital-signature usage
   and code-signing EKU. Record only its thumbprint, not its private key.
   Never commit certificates, PFX files, passwords, or signed packages.
3. After separate approval to sign, use the installed Windows SDK SignTool
   against the copied package with SHA-256 and the exact test certificate
   thumbprint. Follow `Sign an app package using SignTool
   <https://learn.microsoft.com/windows/msix/package/sign-app-package-using-signtool>`_.
   Sign the outer bundle when testing a bundle; do not modify it afterward.
   Keep keys in the certificate store where possible; any necessary PFX export
   must be password-protected outside the repository with an interactive secret
   prompt, never a password in source, shell history, or logs.
4. After separate approval to change machine trust, export only the public
   certificate and import it into the disposable machine's **Trusted People**
   store, using the exact thumbprint to verify the intended certificate.
   Do not add a test certificate to Trusted Root Certification Authorities.
   Machine-level trust affects all users; stop if elevation or organizational
   policy prevents the operation. Do not bypass security warnings.
5. After separate approval to install the specific signed test artifact, use
   Windows package deployment (for example ``Add-AppxPackage -Path <signed-path>``).
   Verify deployment reports the expected identity, version, architecture, and
   publisher. Stop on any signing, trust, dependency, or deployment error.
   Do not install the unsigned CI artifact or treat CI success as sideload proof.
6. Only after explicit launch approval, verify packaged activation, visible
   branding and scale resolution, SDK loading, application-local settings, and
   absence of Direct updater behavior. Do not create, terminate, or mutate
   WSL/WSLc sessions or touch Docker Desktop. Record native observations and
   errors; test install/upgrade/uninstall separately with owner approval.
   Exercise **Settings > Updates and startup > Start at sign-in** only with separate
   approval to change the test user's Windows startup preference: check the consent
   dialog, the ``Enabled`` and ``DisabledByUser`` states, and the Task Manager
   Startup apps entry, then restore the original preference.
7. After approval for cleanup, remove only the test package, exact test
   certificate/thumbprint from Personal and Trusted People, and the private
   scratch files created for this run, or discard the disposable test machine.
   Do not remove unrelated certificates, packages, or user data.

Until that evidence exists, local sideload validation is **owner-gated and
native-only**, not passed. A self-signed test certificate is not a reserved Store
identity, production signing, WACK evidence, or Microsoft Store acceptance.

Local diagnostics
-----------------

Settings > Privacy and diagnostics > Open logs folder opens ``%LOCALAPPDATA%\PodWin\logs`` in the Direct build;
the Store composition uses ``logs`` under the package's local application data folder.
Three log files of at most 256 KiB each retain UTC timestamps, fixed event names
from a closed list, and numeric HRESULTs only. Event names cover discovery,
crash, startup and shutdown, sandbox, placement, settings migration, and
retained-sandbox storage. Messages, exception prose, stack traces, paths,
command lines, environment values, credentials, runtime output, container logs,
IDs, file sizes, and event content are excluded by construction from ``diagnostics.log``.
``podwin-<date>.log`` in the same folder is the fuller log (``PodWin.Presentation.Logging``): Serilog,
one JSON line for each event, a file for each day or 2 MB, at most 20 files and 14 days. Every
``ILogger`` of the app goes there, from Debug for ``PodWin.*`` and from Warning for other code, and
``RecentLogEvents`` holds the newest 2,000 events in memory. ``LogReader`` reads both for the log viewer
(``LogViewerDialog``), puts known sentences together again from their fields, cleans every free text once
more, and counts what it can't read. ``PodWinLog.LastRunFailure`` gives the ``LogEntryKey`` (time, process
and number) that **View logs** opens.
``SafeLogFilter`` stands in front of both. It passes on sentences from ``LogTemplates`` with numbers,
enum names, and an exception's type, HRESULT, cleaned message and method names. An exception that can
repeat container output, inspect data or the values of a Run leaves no message. An event with any
other text becomes its source and its number. To log something new, add a sentence to ``LogTemplates`` and a method to
``OperationLog``. The free texts are the message of an exception and what WSLc said about a failure.
``WslcErrorText`` takes out the environment values and arguments of the request, anything that looks
like a credential, the Windows user name in a path or an account, and email addresses, before a text
goes into a result or the log. Real paths, names and IDs stay, because they help to find the cause.
Never pass on raw text of WSLc.
No telemetry or uploads are configured. Logging is best effort when storage is
unavailable or another process holds the local writer lock. Fatal UI, process, and startup
exceptions attempt a crash entry, show a friendly native dialog, and exit;
this is not recovery or a crash dump, and cannot capture fail-fast or OS termination.
When a saved entry has a known, existing folder, the dialog shows the path;
**OK** opens that folder, **Cancel** or **Esc** closes without opening it, and
**Ctrl+C** copies the message including the path. PodWin exits either way. If
the entry cannot be saved, the dialog explains that local storage permissions
and available space should be checked before reopening PodWin.

Third-party notices and legal files
-----------------------------------

PodWin is licensed under the `Apache License 2.0 <../LICENSE>`_.
See `NOTICE <../NOTICE>`_ for attribution. Third-party components retain their own
licenses; PodWin's license does not relicense those components.

Generate or check the committed full-text dependency notices from a restored
App project, using PowerShell 7 from the repository root::

    dotnet tool restore
    dotnet restore src\PodWin.App\PodWin.App.csproj -r win-x64
    .\tools\Generate-ThirdPartyNotices.ps1
    .\tools\Generate-ThirdPartyNotices.ps1 -Check

The pinned ``nuget-license`` tool inventories the complete transitive App
package graph, including conservative build-only entries. The generator rejects
unknown/missing licenses, tool errors, inventory omissions, and missing full
texts. It reads embedded licenses/notices from the exact restored packages,
including Windows App SDK Runtime and WinUI ``NOTICE.txt``. It separately reads
the self-contained .NET runtime's full ``LICENSE.TXT`` and
``THIRD-PARTY-NOTICES.TXT`` from the runtime pack version in
``project.assets.json``, plus the Windows SDK .NET projection pack license.
Unused ASP.NET/WindowsDesktop download packs are not application frameworks.
Versioned package provenance is https://www.nuget.org/packages/ (package ID and
version are recorded in each generated section).

Packages lacking embedded license texts use reviewed, vendored upstream legal
texts in ``tools\licenses``. ``sources.json`` records immutable commit/download
URLs, SHA-256 digests, and the Windows SDK RTF-to-text conversion. The .NET and
Velopack commits match their pinned package nuspec repository commits. Version
changes requiring these fallbacks fail until their provenance is reviewed.
Generation requires no legal-text network fetches, emits UTF-8 without BOM and
LF newlines, normalizes trailing whitespace, and excludes email addresses,
host paths, and timestamps. Package legal-file labels are package-scoped
relative paths rather than restored cache paths. Both CI architectures
regenerate and byte-compare the committed file; stale notices fail the job.

For an independent determinism and stale-negative check (without building)::

    $path = Join-Path $PWD 'src\PodWin.App\Assets\THIRD_PARTY_NOTICES.txt'
    $before = [IO.File]::ReadAllBytes($path)
    .\tools\Generate-ThirdPartyNotices.ps1
    if ([Convert]::ToBase64String($before) -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))) {
        throw 'Regeneration changed committed notices'
    }
    try {
        [IO.File]::AppendAllText($path, 'stale-negative probe')
        $rejected = $false
        try { .\tools\Generate-ThirdPartyNotices.ps1 -Check }
        catch {
            if ($_.Exception.Message -notlike '*THIRD_PARTY_NOTICES.txt is stale*') { throw }
            $rejected = $true
        }
        if (-not $rejected) { throw 'Stale notices were accepted' }
    } finally { [IO.File]::WriteAllBytes($path, $before) }
    .\tools\Generate-ThirdPartyNotices.ps1 -Check

``src\PodWin.App\Assets\THIRD_PARTY_NOTICES.txt`` is carried by the existing
``Assets\**\*`` publish contract. Root repository ``LICENSE`` and ``NOTICE`` stay
extensionless for GitHub and Apache 2.0 conventions. The payloads retain those
original names and add byte-identical ``LICENSE.txt`` and ``NOTICE.txt`` aliases.
The shared content entries carry all five legal files into the Direct publish and
Store package layouts. The Settings > About PodWin section opens the ``.txt`` files
so Windows has an associated application for them.
Direct publish CI checks the files against their source bytes.
Launching a legal document from a packaged (Store) build has not been natively
verified. Store payload verification is a release gate.

The Store package leaves out files that PodWin never uses, and
``tools\Test-StorePayload.ps1`` fails if one returns:

* the AI, machine learning, search, widget and DWriteCore parts of the Windows
  App SDK;
* WinUI's texts for languages that PodWin does not offer;
* a second copy of the third-party notices;
* the .NET debugger files (``createdump.exe``, ``mscordbi.dll``,
  ``mscordaccore*.dll`` and ``Microsoft.DiaSymReader.Native.*.dll``).

Without the debugger files, .NET cannot write its own crash dump from an
installed PodWin. To analyze a crash, let Windows Error Reporting or a debugger
write the dump, and let the debugger download the matching files from Microsoft's
symbol server.

The Store build compiles ``PodWin.dll``, ``PodWin.Core.dll``,
``PodWin.Presentation.dll`` and ``Microsoft.WinUI.dll`` to native code ahead of
time (ReadyToRun), so that Windows compiles less at every start. The payload
check reads the packaged files and fails if one of them has no native code or
code for another processor.

To validate the existing contracts and the direct publish asset layout::

    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release
    dotnet build src\PodWin.App\PodWin.App.csproj -c Release -r win-x64 --no-restore
    dotnet publish src\PodWin.App\PodWin.App.csproj -c Release -r win-x64 --no-build --no-restore -o artifacts\verify
    foreach ($file in 'LICENSE', 'LICENSE.txt', 'NOTICE', 'NOTICE.txt', 'Assets\THIRD_PARTY_NOTICES.txt') {
        $source = if ($file -eq 'LICENSE.txt') {
            'LICENSE'
        } elseif ($file -eq 'NOTICE.txt') {
            'NOTICE'
        } elseif ($file -like 'Assets\*') {
            Join-Path 'src\PodWin.App' $file
        } else {
            $file
        }
        if ((Get-FileHash $source).Hash -ne (Get-FileHash (Join-Path 'artifacts\verify' $file)).Hash) {
            throw "Published legal text differs: $file"
        }
    }

Microsoft.WSL.Containers 3.1.0 is an App dependency. Its full MIT license text
and package ``NOTICE.txt`` are included from the restored package. The pinned
version is checked by the generator; a version change requires a new legal-text
review and notice update before publishing.
WSL itself and an embedded terminal emulator are not bundled.

The About PodWin section reports the app name and channel-appropriate version, and
provides access to the PodWin license and attribution plus the full third-party
notices. An unavailable version is reported as ``Not reported``.

Implementation notes
--------------------

Runtime and owned sessions
~~~~~~~~~~~~~~~~~~~~~~~~~~

``SessionLifecycle`` starts in the Unknown state. Each Start or Terminate requires
exact name-and-ID confirmation, and overlapping operations are rejected.

``OwnedSessionService`` takes a private channel root after matching creation
consent. A successful Start is not proof that the VM is running.

Owned-session storage is under ``%LOCALAPPDATA%\PodWin.Sessions.Direct``. The Store
build uses ``%USERPROFILE%\.podwin\PodWin.Sessions.Store``, outside AppData, so
uninstall and Reset cannot remove session ownership records or VHDX storage.
Store settings, cache, exports and diagnostics remain in the package LocalFolder
and are removed with package data. Both channels use a protected current-user ACL
and versioned ownership records. The Store ``.podwin`` ancestor is created only
when retained storage is first used, and an existing ancestor must pass the same
owner and ACL validation. Reparse-point ancestry is rejected. Agent sandbox
storage uses a separate sibling root:
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` or
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. Session and sandbox roots never
overlap.

Reconnect requires matching settings and an unchanged VHD. Otherwise it fails
closed. The retained ownership record and VHD are the persistent resources;
releasing an owner on exit or package lifecycle releases the WSLc registration.
Reconnect re-registers that retained disk. WSLc 3.0.3 has no nonconnecting
running-state query.
``ExternalSessionDiscovery`` is nonconnecting.

``OwnedSessionHelperLease`` scopes reads with ``--session <exact name>``. Reads
require a confirmed Running state.

``SessionShutdownCoordinator`` terminates only the exact retained, PodWin-owned
session, after consent.

Containers, details, and logs
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Environment values are redacted by default.

Container health comes from two places and costs no extra runtime call.
``ContainerHealth.FromListStatus`` reads the word that WSLc passes on at the end of
the list's ``Status`` text (" (healthy)", " (unhealthy)" or " (health: starting)"),
only for a running container, with an exact match at the end of the text. The
``container list --format json`` output of 3.0.3 and of 3.1.0 also carries a ``HealthStatus`` field, but
WSLc derives it from the same text (``ContainerService::FormatHealthStatus``, in
``src/windows/wslc/services/ContainerService.cpp``), so PodWin reads the text, once, for both
versions. Text that says nothing shows nothing, because the list can't
tell "no health check" from "not reported". ``ContainerHealth.FromInspect`` reads
``State.Health`` and ``Config.Healthcheck``. A container has no health check only
when it has neither object, or when the test is exactly ``["NONE"]``. A result of a
stopped container reads "not running". The parser checks that the output of a health
command is text and drops it, and the JSON views hide it, also after the environment
values are revealed.

Container logs keep at most 2,000 lines of 4,096 characters each. ANSI escape
sequences are stripped, and each line is labeled ``[stdout]`` or ``[stderr]``.

The **stdout** and **stderr** toggles of the logs view filter the lines that the view
model already holds. ``ContainerLogsViewModel`` keeps one stream on, builds ``Lines``
from the buffer snapshot, and uses ``Lines`` for the search count, **Copy** and
**Save**, so the filter changes nothing that PodWin keeps. ``-ContainerDetails``
proves each toggle through the UI Automation toggle pattern, which raises no Click, and
proves with the fake that a stdout-only stream (the ``StdoutOnlyLogSince`` value) shows
the terminal hint when stderr is shown alone. ``-ContainerDetails`` brings the search box into
view before it types in it, and waits for the match count to be on screen, because a dialog that
scrolls to a box that was out of view is still moving when the count appears.

The rows of the Overview cards of Container details come from an ``ItemsRepeater``, which holds only the
rows near the part that shows, and UI Automation does not see the others. After the published ports the
dialog shows a part far from the first rows, and a plain wait for the **Created** row can look for the
whole timeout and never find it, most often at 200 percent text with High Contrast. ``-ContainerDetails``
finds that row through ``Find-RuntimeImageRow``: while the row is missing and the Overview is away from its
top, the lookup asks the Overview to go to its top, as a person scrolls up, and the wait that called it
looks again until the row is on screen and has settled. A row that the card holds is returned without
moving anything, and the checks that follow, the localized text, the raw timestamp and the bounds, are the
same as before. Tests run the lookup and the wait against fake elements in Windows PowerShell and pin the
order of those checks.

``ContainerLogsViewModel.StartAsync`` replaces a stream that ended by itself or whose source failed, so
**Follow** works after **Log stream ended** and after **Log following failed**, when **Stop** is off.
PodWin never reads again by itself: **Follow** is the person's own request, and it goes through the
factory, which checks the prerequisites and the exact session again. A stream that still goes is not
started twice. A stop that timed out (``StopTimedOut``) keeps its stream, and the old process may still
run, so **Follow** starts nothing while the view model holds that stream. ``ContainerLogsView`` hands the
start to ``LiveText.Confirming`` for the state line, so that a second failure, which reads like the
first, is said once. The lines, counters and caches of the old stream stay until the new stream
exists, so a check that fails, and a stop or a close during the start, leave the lines to read and
copy. ``StartAsync`` clears them in the lock that installs the new stream, with ``Lines`` last,
because the view refreshes from inside the change of ``Lines`` while a stream is read, and that
refresh must not bring the old lines back. The view model tests prove the restart after a failure,
the second failure with the old lines still shown, the old lines and counters during a pending
start, the refresh from inside the change of ``Lines`` and the timed-out stop; no ``-ContainerDetails``
step fails a stream yet. ``-ContainerDetails`` follows once more after the natural end, for the
terminal-style stream, and the trace then holds three reads of the logs.

The logs view moves the focus by code, for example to **Follow** after **Stop**, and WinUI does
not scroll a dialog to such a focus. At 200 percent text the focused button and the state line
("Log following stopped") were out of view. So ``ContainerLogsView`` asks for the view
(``FocusAndReveal``): ``FocusReveal.Choose`` brings the region around the focused control, such
as the row of **Follow**, **Stop** and the state line, when its height fits the viewport of the
scrolled part, and the focused control alone when it does not. The focus moves by code in four
places in the view. Stop, the end of a stream and the idle prompt use that helper. The two invalid
options make the request through the status of the option instead of one of their own, so two
requests never compete. The export note brings the acknowledgment into view itself. A test counts
the four places, so a fifth has to decide how it is shown. ``-ContainerDetails`` asks, after the keyboard
**Stop** and after the natural end, that the focused **Follow** button and the state line are in
view (``Assert-LogFollowAndStateInView``). The verdict (``Get-LogRevealVerdict``) fails when the
button is out of view, or when the state line is out of view although both fit. Only when both
could not fit does the script scroll to the state line once, with a note. Tests run the function
against fake elements in Windows PowerShell.

Copy and Save are available only after the user acknowledges that the output may
contain secrets. Open in browser is limited to exact loopback URLs. Multi-select
supports copying full container IDs.

Copying files
~~~~~~~~~~~~~

Copying one file or folder to or from a container lives in ``PodWin.Core.ContainerCopy``.
It uses only the two stream forms of ``container cp``, so that PodWin reads and writes every
entry itself and WSLc never writes to a folder of this PC. After ``--session <name>`` the
arguments are ``container cp <full id>:<path> -`` (a TAR on standard output) and
``container cp - <full id>:<folder>`` (a TAR on standard input, which has to be a file). The published WSL source at
tag 3.1.0 shows that a bare ``-`` is a positional argument
(``src/windows/wslc/arguments/ArgumentParser.cpp``, lines 253 to 274), that a ``-`` source means standard input and that a
colon after the first character marks a container path
(``src/windows/wslc/services/ContainerService.cpp``: ``IsCopyingToContainer``,
``ParseContainerPath``, ``CopyStdinToContainer``, ``CopyContainerPathToStdout``), and that every
failure exits with 1 while a declined prompt exits with 0. An exit code of 0 with an archive
that isn't whole is therefore not a copy. The operation is a CLI route like Logs.
``WslcCopyProcess`` is the one class that starts ``wslc`` with binary standard streams;
``CommandRunner`` is unchanged.

The TAR for a copy into a container has to be a file, because ``CopyStdinToContainer`` calls ``GetFileSizeEx`` on its standard
input and sends that number to the engine as the ``Content-Length`` of the upload (``UploadArchive`` in
``src/windows/wslcsession/WSLCContainer.cpp`` and ``PutArchive`` in ``src/windows/wslcsession/DockerHTTPClient.cpp``). For a
pipe Windows answers with the bytes that happen to wait in the pipe at that moment, so WSLc cut the copy off there: a 5 MB file
arrived with 81,920 bytes, and WSLc failed with "unexpected EOF". When the pipe was still empty, WSLc sent no body and exited with
0 although nothing was copied. For a file the size is right. ``ContainerCopyStreams.Input`` is therefore a
``ContainerCopyInput``: a complete file, opened for reading only and standing at its start, so that a pipe is impossible by type.
The copy out is unchanged and reads the standard output of the process.

The container is untrusted. ``TarReader`` reads USTAR with PAX extended names, bounds every
size and count, and refuses links, devices, ``..`` and absolute names. ``ContainerCopyNames``
refuses every name that Windows can't store as it is, and the archive must hold exactly one
top-level name, the one that was reviewed (``ContainerCopyRefusal`` lists every reason).
``ContainerFileDownloader`` writes into a ``.podwin-copy-<16 hex digits>`` folder inside the
chosen folder, created with a private access list in one call (``StagingFolder``), and renames
the result into place only after the process ended with 0 and the archive ended in order. A name
that exists is resolved by the person (``ContainerCopyClashChoice``). The mark of the web is written
into the ``Zone.Identifier`` stream while the file is held open and before its first byte of data, and
is checked to belong to that file, and the modification time is set through its handle. A mark that
can't be written is tried again three times, and then the copy is refused
(``ContainerCopyRefusal.MarkNotSaved``), so a file that has data never exists without its mark on a
drive that keeps it. A drive that has no named streams, such as FAT and exFAT, is found out before
the review (``InspectTargetAsync`` reads the volume flags through the held folder). The review says
so, and the files are counted in the result (``MarksMissing``).

PodWin keeps no record of a copy that is in progress. A power failure or the end of the process
leaves the ``.podwin-copy-`` folder in the chosen folder, and nothing looks for it at the next start:
the guide and the troubleshooting page tell the person that it holds only part of a copy and can be
deleted. A copy that ends any other way removes the folder or names it in the result.

Nothing on disk is trusted after it was checked, because another program that writes in the chosen
folder, for example a container with a bind mount of it, can exchange a folder between a check and
its use. ``PinnedFolder`` opens a folder itself and never through a link, checks it (a folder, no
link, the file ID that PodWin recorded, and the real place that ``GetFinalPathNameByHandleW``
returns, not the text of the path) and keeps it open without delete sharing. A held folder can't be
renamed or deleted, and neither can the folders above it. The chosen folder is held from the first
check until the copy has ended, the staging folder from its creation until it is removed, and each
folder of the tree while a file is written in it. A folder that is used again later has to be the one
that PodWin created. Every file is created with ``CREATE_NEW`` and every folder with a call that
fails when the name exists, and both are opened with the right to delete. Windows has to say that
they are in the folder that is held; otherwise they are marked for deletion again and the copy is
refused (``ContainerCopyRefusal.FolderChanged``). Before the rename, the finished tree is walked: it has to
hold exactly what PodWin created, so nothing may be a link, nothing may be missing and nothing else
may be there. A reparse point is a link only when it isn't a cloud tag (``IsLink``): a sync client
such as OneDrive can turn a file that PodWin wrote into a placeholder before the copy ends, and that
file is still the file. The rename goes through the handle of the staged item, and a name that exists is never
replaced without the person's answer. A scanner or an indexer can hold a new file for a moment, and
Windows then answers access denied or a sharing violation; the rename is tried again after 100, 250,
500 and 1000 ms, checks the target before each try and ends with the cancel, and any other answer is
final. **Replace** needs the real long name of the file that is there
to be the name of the copy, so a name that only matches a short name such as ``REPORT~1.PDF`` is
offered **Keep both** only.

The review says whether the drive can keep the mark of the web, and the copy takes that answer with
it (``ContainerDownloadRequest.ReviewedCanMarkFiles``). A drive that says yes at the review and no
when the copy starts is refused with ``ContainerCopyRefusal.DriveChangedSinceReview``, before wslc
starts, so that the person never gets files without a mark after a review that promised it.

The cleanup opens every item with ``FILE_FLAG_OPEN_REPARSE_POINT``, never enters a link and deletes by
handle. It says that the folder is gone only when Windows answers "file not found" or "path not
found" and the folder around it still answers (``ContainerCopyDisk.ProbeFolder``). Every other answer
names the folder in the result.

Plain Win32 has two limits here. A held folder can still be changed into a link where it stands when it
is empty, and there is no call to create a file "below this handle" without ``NtCreateFile``, which the
Store package avoids. So a folder is asked again what it is before something is created in it, and
the place of every new file is checked afterwards. The reset of the access list of the moved item
(``InheritedAccess``) also works on a path: Windows passes the new list on to the files only through
the path, and only when no handle with the right to delete the folder is open, so the item is let go
first.

``ContainerFileUploader`` plans the source once (``ContainerUploadPlanner``
and ``ContainerUploadRefusal``) and checks the identity and size of every file again when it
opens it. The walk holds each folder open from its check until the folder has been listed and its
items have been opened, and so every folder above it. An item has to be at exactly the place of the
folder that is held and its name, and a folder that is exchanged meanwhile ends the plan
(``ContainerUploadRefusal.SourceChanged``). ``PodWinStorageGuard`` keeps copies out of PodWin's own
storage. The plan also adds up the UTF-8 bytes of every name that it keeps and refuses a source whose
names take more than 64 MiB together (``ContainerUploadLimits.MaxTotalNameBytes``,
``ContainerUploadRefusal.NamesTooLong``), because a plan holds all its names in memory.
``ContainerUploadWriter`` writes the TAR of the plan, and reads each file once, when it is written: a file that is not
the one of the plan, that changed its size or that can't be read ends the copy before WSLc starts. ``ContainerUploadArchive``
writes it into a new file ``copy-<32 hex digits>.tar`` in the private run files folder (``ChannelStoragePaths.RunFilesDirectory``,
where the environment files of Run live, too). The folder and the file follow the rules of
``PrivateRunEnvironmentFiles`` (``EnsurePrivateDirectory`` and ``PrivateFileSecurity``): owned by the current user, a protected
access list with that one rule, no link. The file is made with ``CREATE_NEW`` and ``FILE_FLAG_DELETE_ON_CLOSE``, so that Windows
deletes it when the last handle to it closes, in every outcome and also when PodWin ends without a chance to clean up. What a
power failure leaves is deleted at the next start (``PrivateRunEnvironmentFiles.DeleteLeftovers``), as it is, without the
overwrite that an environment file gets, because a TAR can be many gigabytes. PodWin keeps its handle for writing open until
the copy has ended, so that nobody else can write to the file, and opens a second one for WSLc that can only read and is
synchronous: the processes that hold duplicates of a handle share its read position only when the handle is a synchronous one.
Before anything is written, the exact length of the TAR is worked out from the plan, and the drive of the folder has to have
room for it twice and keep at least 1 GB free (``ContainerUploadRefusal.NotEnoughSpace``): the virtual disk of the session
grows on the same drive while WSLc unpacks the files into the container. A full disk while the file is written is the same reason,
and any other failure to make or write it is ``ContainerUploadRefusal.TemporaryFileFailed``.

WSLc starts to read the file at its position and reads with explicit offsets from there (``InitializeFileOffset`` in
``src/windows/common/relay.cpp`` takes the position of the handle first), and a synchronous handle takes the end of each read
as its position. So the position of PodWin's handle follows what WSLc has read, as measured with WSLc 3.1.0, where a file of
1.5 GB arrived whole. ``WslcCopyProcess`` reads it about every 100 ms and tells ``ContainerCopyInput.Taken``: 0 as soon as the
process has started, each change, and once more after the process has ended or was stopped, so that the caller knows closely
where a canceled or failed copy ended. WSLc's session process stops only when it notices that ``wslc`` is gone, so it can read
a little more. The position is read with
``NtQueryInformationFile`` and not with ``SetFilePointerEx``: that call reads the position and writes it back, and a write that
comes after a read of WSLc puts the position back to where it was. A copy has no limit for the whole of it, but WSLc has to make
progress: a copy that does not move the position for two minutes, and one that has taken the last byte and does not end within
two minutes, end with a ``TimeoutException``. ``ContainerCopyProcessResult.InputEndedEarly`` is true when the position at the end
is above 0 and below the length: WSLc took a part of the file, and its exit code of 0 is no copy. A position of 0 says nothing,
because another WSLc might read the file in another way.

So the files are read while they are packed, before WSLc starts. A source that changes, a file that can't be read, a cancel while
packing and a full disk end the copy with nothing sent (the result says "PodWin didn't copy this" and that nothing was sent), and
``PartialCopyMayRemain`` is true only when ``Taken`` was told at all, that is, when the process started. The progress has two
parts: ``ContainerCopyProgress.Preparing`` while PodWin packs the files ("Getting the files ready"), and then the bytes that WSLc
has taken. ``ContainerUploadLayout``, which the writer fills, knows where each file lies in the TAR, and
``ContainerUploadArchive.ProgressAt`` and ``UnfinishedAt`` turn a number of taken bytes into bytes of file data and complete
files, and into the file that can be cut off: the one with data whose header was at least partly taken and whose end, with its
padding, was not. For a copy that is canceled or fails after WSLc started, ``ContainerUploadResult.IncompleteEntry`` holds that
path. The extractor in the container replaces a file when it reads its header and keeps what arrived, so the container can hold a
cut-off file where a complete one was, and the result says that it may be incomplete. A file without data is never named.

A file or folder that OneDrive or another Cloud Files provider keeps is a reparse point whose tag
is ``IO_REPARSE_TAG_CLOUD`` (0x9000001A, with the provider's number in the bits 12 to 15). It is
a normal file or folder for a person, so ``LocalSources`` reads the tag from the open handle and
accepts that tag for files and folders; every other tag is a link and is refused. A cloud file is
opened as a reparse point for the checks, and to be read it is opened again by its name without
``FILE_FLAG_OPEN_REPARSE_POINT``, which is what makes Windows download it. The second handle has to
have the file ID of the first. A file with ``FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS`` or
``FILE_ATTRIBUTE_OFFLINE`` is only online: ``ContainerUploadPlan.OnlineOnlyFiles`` counts them, and
the review says how many. No test machine runs a cloud service. The tests give a file the tag by hand
(``FolderSwap.SetReparseTag``) and replace the second open (``CloudReader``), and a real OneDrive file
is a check on a real PC.

``RuntimeOperation.ContainerCopy`` is a CLI operation, and
``ContainerCopyCommandBuilder.CanCopyWhileStopped`` adds one rule. WSLc 3.0.3 doesn't mount the
volumes of a container for ``UploadArchive`` and ``DownloadArchive``
(``src/windows/wslcsession/WSLCContainer.cpp`` at tag 3.0.3, lines 1836 and 1898), and 3.0.4
does (``AcquireArchiveVolumeMounts``). A container that isn't running is therefore copied only
with 3.0.4 or later. The row menu and ``ContainerCopyFlow`` ask the same question, the flow after
it has read the container again.

``ContainerCopyFlow`` in ``PodWin.Presentation`` is the one order of a copy: the session is
ready, the review, the session is ready again, the container is read again by its full ID, and
only then the copier runs. ``ContainerCopyText`` holds the review, the progress and every
result, and no text repeats a name that came out of a container. The diagnostic events
``ContainerCopyFromCompleted`` to ``ContainerCopyToCanceled`` (46 to 53, after the events of the shell) record the direction and
the result as fixed event names, like every other event: no name, path, size or count is logged,
so the published promise of event names and HRESULTs only holds. ``ContainerCopyHost``
is what the shell provides: the dialogs, the pickers (``WindowContainerCopyPicker``) and the
inline progress panel. A copy holds the shell's operation gate, so **Refresh** and the row
actions stay off until it ends.

The ``-ContainerCopy`` harness scenario runs alone, except with ``-PseudoLocale`` or ``-Language <locale>``, which
only change the texts that it expects (the sizes and the progress text are built from the resources of that language, too).
Every step reads its texts in the language of the run: ``Get-ResourceValue`` names no language by itself and reads the one of
``-Language`` (English for the default run and for the pseudo-locale, which ``Get-ExpectedUiText`` makes out of the English text), so
the steps that every journey shares (the setup of the session, its create consent, the badge of the connected session, the consent
at the close) need no copy of their own. The name of the icon of a result is WinUI's text in that language, so a run in another
language asks only for the result, and the English runs ask for the icon.
The hosted list of ``ui-journeys.yml`` runs it in English and in ``fr-FR``, the longest language, in each of its three modes.
It launches the NativeSmoke build with
``--native-smoke-container-copy`` and exactly one ``--native-smoke-copy-root=<existing absolute
folder>``. ``NativeSmokeRuntime.ContainerCopy.cs`` provides a fake ``wslc`` that accepts only the
two exact argument lists, a fake picker that reads its choices from files under the scenario
folder, and three disk hooks: a target folder named ``full`` reports 4 MiB free, removing the
staging folder fails in a folder named ``locked``, and the drive of a folder named ``nomarks`` can't
keep the mark of the web. A copy into the container packs its temporary file in ``private\`` below the scenario folder, and the
fake reads that file the way WSLc does, from its start, piece by piece, and says after each piece how much it has taken. The slow
copies (``slow.bin`` from the container, ``/slow`` into it) hand on
their header and then wait after their first data, until the copy is canceled or two minutes have
passed (``SlowCopy``), so that no step of the journey depends on how fast the PC is. The scenario covers the review (also with a
path of about 290 characters that must wrap inside the dialog), a name that
exists (Esc, **Keep both** and **Replace**), Cancel in the middle of a copy, a path that doesn't
exist, a link from the container, the size limit, a full drive, a folder that vanishes after the
review, a folder that can't be cleaned, a drive that can't keep the mark, and the same for a copy
into the container, where a file that is only online (the offline attribute) is counted in the review, and a
source that changes after the review, in the only file or in a later one, ends the copy as "PodWin didn't copy this" with
nothing sent and without starting the fake ``wslc``, because PodWin reads the files while it packs them. A cancel into the
container waits for the progress of the second part of the copy, what WSLc has taken (``Get-ContainerCopyProgressOfPattern``,
which does not fit the "Getting the files ready" text of the first part), and names the file that may be cut off. The review of
a copy into the container opens with its one line (``ConsentConsequence``), and **Copy** carries it as its description.
Every review is scrolled to its end and its explanation is read there, with its last line in view; only the long
value of a field is measured whole, because the explanation can be taller than the view in a long language. A button or a
list in the scrolling part of a dialog is brought into view before it is used, a menu that the PC dismisses is opened again
(at most three times), and the problem that a dialog finds when **Review copy…** is refused is read through the id of its bar, has
to be in view without a scroll from the harness (the dialog brings it there with the reveal that the forms share, ``ScrollReveal``),
and has the focus on the control that fixes it. When the message does not come, the failure carries the reading that the NativeSmoke
build publishes in the ``ItemStatus`` of the scrolling part of the dialog (``ContainerCopyToScroll``, ``RevealTrace``).
The three buttons of
the name clash must each lie inside the dialog, show their text whole and not overlap, and the **Copy to** dialog, with
its two choose buttons in a row that wraps, must lie inside the window; both checks run in every language and at every text size. With
``-EvidenceDirectory`` it saves ``container-copy-<step>.png`` for the dialogs and reviews
(``from-dialog``, ``from-review``, ``from-review-long-path``, ``from-review-no-marks``,
``to-dialog``, ``to-review``, ``to-review-online``), the
name clash (``clash``), the progress (``from-progress``) and the results (``from-done``,
``from-refused``, ``from-leftover``, ``to-refused-source``, ``to-no-source``, ``to-done``, ``to-canceled``).

Live resource usage
~~~~~~~~~~~~~~~~~~~

``LiveStatsSession`` in ``PodWin.Presentation`` is the only timer of live usage. It
takes a ``TimeProvider``, one read function and the stop signals, so the tests move
time by hand and never sleep. The next reading starts one interval after the previous
one ended, a turn that finds the owner busy is skipped, a failed reading ends the run,
and ten minutes without input stop it. Core drops its Running evidence for a failed
admitted read, so after a failed reading the session is no longer confirmed and another
reading could not get in. A read that its caller cancels keeps that evidence, because
stopping a read says nothing about the session. An ordinary stop still doesn't cancel a
reading in flight: it ends by itself within a second or two and its result is dropped, so
no WSLc process is stopped without need. ``ReadingCancellation`` says when a reading is
canceled: ``Now`` once the person has confirmed closing PodWin, when the window is gone
and when the session no longer runs, and ``AfterGrace`` when PodWin is asked to close and
the person has not decided yet. A close waits for the owner gate before it asks anything,
and a reading stuck in ``wsl --version`` holds that gate. A normal reading ends within a
second or two, so it gets ``LiveStatsSession.ReadingGrace`` (2 seconds on the injected
``TimeProvider``, counted from the first request) and only one that hangs is canceled.
A reading can outlive its run, because the dialog closes first and ends the run. So the
view model keeps the last run, and ``StopLive`` reaches its reading when the caller asks
for a cancel. The window asks for the grace in ``ReadResourceUsageAsync`` when PodWin is
closing, and in ``SealDialogPresentation`` for a close that comes after the dialog went.
``ResumeDialogPresentation``, which the close coordinator calls whenever a close does
not go on, takes the grace back with ``KeepLiveReading``: the person stayed, so a slow
but healthy reading ends by itself. A close that is asked again starts a new grace.
A canceled reading leaves the session confirmed, so a person who then declines to close
finds everything as it was.
A reading belongs to the run that began it. ``ContainerResourceUsageViewModel`` passes
the session into the reading, and a reading that ends after its run stopped, after a
newer run began, or while its run is paused is dropped.
The status line of a live run announces through ``controls:LiveText.Announces``, and a
line takes the text that it finds when its dialog opens for old news. So the window
confirms live usage and starts nothing: ``ConfirmLiveAsync`` returns the exact confirmed
session, the next ``ContainerResourceUsageDialog`` gets it, and the dialog calls
``StartLive`` after its content has loaded (``ContentLoadedGate``), while it is still
open and the window is not closing. The **Old values** label has no ``LiveSetting``, so a failed reading is said once, by the status line. The reading
that fails calls ``RefreshContext``, which the window runs as ``AppShutdown`` late work.
``ContainerResourceUsageViewModel`` owns the decisions (the switch, Pause, the
confirmation, the stop reasons and the one status line), and ``UsageSeries`` keeps the
60 readings of each chart. The fake owner of the unit tests does what Core does: a
failed reading drops its Running evidence, and the window-like refresh finds the session
unconfirmed. One test uses the real ``OwnedSessionService``, its helper lease and a
harmless child process. ``-OwnedSession`` proves the journey against a scripted
fake: run 1 has three busy turns, run 2 has a failed reading that ends it with the text
that says how to go on, with **Details** opened and closed by Space and a whole row at the
900 x 640 window, run 3 is stopped by a
minimized window and run 4 by closing the dialog. One live-region listener serves the
runs. It must hear the start, pause, resume and stop of run 1, and the start and the failed
reading of run 2, from ``ContainerResourceUsageStatus``, once each and in order, and
nothing for a reading. That fake does not drop Running
evidence after a failed reading, as Core does, so that the journey can go on with the
next run. The real host decides what a failed reading does to the session.

Images and pull
~~~~~~~~~~~~~~~

Public-image pull is gated behind confirmation. All-tags pull and private-registry
credentials are unavailable.

The SDK cancellation source evidence is microsoft/WSL commit
``42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0``, in ``src/windows/WslcSDK/winrt/Session.cpp``
and ``Helpers.h``: `commit 42efa52 <https://github.com/microsoft/WSL/commit/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0>`_.
SDK 3.1.0 does not establish prompt remote cancellation.

Loading saved images
~~~~~~~~~~~~~~~~~~~~

Saved-image Load is a separate Store SDK-owner operation. Discovery controls
visibility. The SDK adapter checks the versions again and rechecks the exact running
owner immediately before dispatch. The owner and the private archive lease are held
through native settlement, even on cancel.

``ImageLoadQualification`` is a table. A row is a type of PC, the oldest Windows build and a
WSLc SDK version. Load is on only in the Store app, on a PC of that type with that build or a
newer one, with WSLc client and runtime 3.1.0 or later. Parts of different rows do not add up
to a row. Today the table has a row for x64 and one for Arm64, both from build 26100 on with
SDK 3.1.0. Load passed on a real x64 PC with build 26300. It is on for the other PCs because
WSLc 3.1.0 supports x64 and Arm64, looks at no Windows build above 26100, and hands an archive
to its engine without a look at the build or the processor. With the next SDK, Load goes off
everywhere until it passed on a real PC again.
``ImageLoadUnavailableReason`` names the first part that keeps Load off. A newer WSLc version or
a newer Windows build does not turn Load off.

While a feature is off, no Store text and no release note of the version may offer it.
``SwitchedOffFeatureTextTests`` makes that check for Load, tags and every other feature that
ships off; add one row to its table for each new one.

``ImageTagQualification`` is the same kind of table for tagging an image, and it is the only
switch. It is empty, so the tag menu entry stays hidden in production, and only the
interface-test build counts as proven. A row shows the entry and gives the PodWin session
an owner of the SDK route: ``SdkSessionOwnerFactory`` makes ``SdkImageTagOwner`` only on a
PC that has a row, ``OwnedSessionService.ImageTagOwnerFor`` hands it out for the running
PodWin session and for no other connection, and the window makes ``WslcImageMutationPort``
with it. For any other connection there is no owner, and the entry is off, with its reason in
the tooltip and the help text (``ImageTagMenuState``), instead of an action that could not
finish. The owner looks at its session again at the moment of sending, with the owner gate
held through the blocking SDK call, and sends nothing when that session is gone, stopped or
replaced, or when another operation holds the gate.

A tag that was not sent (``ImageTagNotSentReasons``: no owner, the owner of another session,
a session that is gone, a busy owner, a read of the list that failed right before the send)
ends as *Tag not added* with its reason, and no list is read after it. *Unknown* is only for
a call that went out. What follows it is decided by the list alone: the tag must be there with
the reviewed image ID and the old tags must remain, also when the call threw after it was sent,
and what the list cannot show is unknown.

**One name, several spellings.** The engine reads ``nginx:latest``, ``library/nginx:latest``,
``docker.io/library/nginx:latest`` and ``index.docker.io/library/nginx:latest`` as one name and
lists the short one. ``ImageReferenceName.Listed`` writes a reference the way the list shows it
(``docker.io/`` and ``index.docker.io/`` go away, a single ``library/`` goes away, and the
registry host is compared exactly, as Docker does, so ``quay.io/library/nginx`` stays another
name); it rests on ``RegistryServer.Split``, which is the split of Docker for the registry and
the path. Every place that compares a name that a person or a file typed with a name that the
list shows uses it on both sides: ``ImageTagHolder``, ``ImageMutationService.IsMappedTo``, the
"will point to" note of the Load dialog and the tags that its facts show, and the look-up of the
pulled image (``PulledImageIdentity``). Two listed names are compared as they are, because
the list wrote both. A tag plan keeps the listed name, so what the dialog reviews, what
``ImageTagFlow`` sends and what the list shows afterwards are one text, and the flow stops
before the first read if its plan names anything else. A reference that Docker would list as
the name of another registry (``docker.io/localhost/app``) is refused
(``ImageReferenceName.ListsAsItself``). The NativeSmoke fake accepts only a listed name, so a
caller that sends the typed spelling fails a journey instead of passing it.

A usage check that finds the image of a container by its ``Image`` text
(``ImageUsage.ResolveReference``) does not use the function, and does not need to: a spelling
that it does not know ends as *usage unknown*, and never as *not in use*.

**Check, measure and stage.** ``IImageLoadStaging`` has three calls. *Check* reads the file
that the person chose, from its first byte to its last, and returns what the archive holds:
the layout, the tags, the system and the architecture, the number of layers and their
unpacked size. An accepted check keeps the source file open, with a sharing mode that
lets others read it and stops them from changing, renaming or deleting it, until the
check is disposed. *Measure* asks Windows how much space is free on the drive of PodWin's
private folder and on the drive of the data of the session (the storage folder of the
owned session), and returns what the load needs on each (*Disk space*, below). *Stage*
writes PodWin's own archive from that same handle into ``LocalCacheFolder\cache\ImageLoadStaging``,
not the settings folder, and does not open the person's path again. Checking reads only the
person's file; the cache folder is resolved when the space is measured or staging starts.

Nothing is written without the result of the measuring. ``Stage`` asks for it as a
parameter, so that a caller cannot forget it, and writes nothing, not even the private
folder, unless the result was measured for this check and every drive has what it needs.
``OwnedSessionService.LoadImageAsync`` with a check and that result is the only call that
stages. The call that has only a request refuses (``NotChecked``) and checks, writes and
loads nothing. The dialog of Load archive calls the first two steps and shows what they
return before the person can choose the third (*The dialog*, below).
``OwnedSessionService.MeasureDiskSpaceAsync`` asks the staging to measure the folder of the
data of the session that PodWin owns, and returns ``null`` when PodWin owns no session any
more, so that the caller finds out and does not guess. The caller keeps the check and releases
it when the load is over, so that the person's file stays held from the first read to the
end. When Windows cannot say how much space is free, nothing is written, **Load** stays off
and the dialog says so, and never that the disk is full. The reader and the writer are in
``PodWin.Core\Archives`` and work on streams, so they are tested without WinUI and without a
real WSLc session.

**The dialog.** ``ImageLoadDialogViewModel`` is the whole logic of the dialog of Load
archive, and ``ImageLoadDialog`` only shows it. It has four steps: *Choose* (the file, its
size and the session, nothing read), *Checking* (progress in bytes, **Stop**), *Facts* (what
the file holds, the space, the consent) and *Refused* (the reason, and **Choose another
file**). Cancel is the default button in every step. The dialog puts the focus on it after each
change of step, and ``ContentDialogPresenter.ShowOwnedAsync`` holds it there when the dialog
opens (the ``ImageMutation`` kind, as for a consent), because WinUI gives the first focus to
the scrolling area of the content once the dialog has opened. The first button stays off
after each change of step, so that the second click of a double click does not press the
button of the next step: ``StepGuard`` holds it for the double-click time of Windows
(``DoubleClickGuard`` reads it with ``GetDoubleClickTime``, at most one second),
``CanPrimary`` is false while it holds, and ``PrimaryHoldTimer`` turns the button on again.
The guard measures with a ``TimeProvider``, so the tests move the clock by hand, and a test
that does not look at the hold passes ``StepGuard.Off()``. The hold is measured when a click
is handled, and a thread that stood still handles a click late, so a click that a pointer
made is also judged by when it was pressed: ``FirstButtonPresses`` gives the guard the time
that the pointer reports for each press of the first button (also for a press that the
button has handled), and ``StepGuard.AcceptsClick`` refuses a click that was pressed less
than the hold after the step changed, or before it, whenever the thread handles it. That
time is not the clock of the guard, so only the time between two presses is used. A click
from the keyboard or from UI Automation has no press, and only the hold judges it. The
model asks the window for four things through
``ImageLoadDialogPorts``: the check, the measuring of the space for that check, whether the
session that the person chose is still the running one, and the images of the last list. A
test gives it the same calls in the same order as the window.

The model owns the open file. The window makes the model and disposes it after the dialog has
closed, so every way out ends in ``Dispose``: **Cancel**, Escape, **Choose another file**,
an error, and PodWin closing (the lifetime token ends the read, and the window disposes the
model). The one way out that keeps the file is **Load**: ``TryLoad`` hands the check and the
space that were shown to the window, which takes them with ``TakeHandover`` before it
disposes the model, and the window disposes the check when the load is over. A handover that
nobody took is disposed with the model. Nothing is read again from the file name after
**Load**, so what the person saw is what is loaded. The window refuses the load as stale if
the session is not the one that was shown when the dialog closes, and the load refuses it
again at its own start.

**Stop** answers at once: the step is *Choose* again when ``Stop`` returns, and the read
notices the end later. A second check does not start while a read still runs
(``IsScanRunning``), and a check that arrives after a stop is disposed and not measured. The
dialog has two lines that speak, the status and the reason, and no moment has text in both:
the status is cleared before a reason is set, and a step that has a reason has no status.
``LiveText`` reads the status when its phase changes, and not for every count of bytes.

**What PodWin accepts.** Four layouts, each as a plain tar file or as a ``.tar.gz`` or
``.tgz`` of itself:

* the flat layout of go-containerregistry (``crane``) and Jib: ``manifest.json``, the
  config as ``sha256:<hash>``, ``<hash>`` or ``config.json``, and the layers as
  ``<hash>.tar``, ``<hash>.tar.gz`` or ``<hash>.tar.zst``. A layer that is zstd is refused
  with its compression named;
* ``docker save`` since Docker 25 and ``docker buildx build --output type=docker``:
  ``manifest.json`` and every file that it names as ``blobs/sha256/<hash>``. Depending on
  the tool, an ``index.json``, an ``oci-layout`` and a ``repositories`` file sit beside
  them, and PodWin does not read those;
* the older ``docker save``, and ``podman save`` and ``skopeo copy`` to ``docker-archive``:
  ``manifest.json``, the config as ``<hash>.json`` and the layers as ``<id>/layer.tar`` or
  ``<hash>.tar``. A layer ``<id>/layer.tar`` may be a link to the layer file of another
  folder of the same archive, which Docker before 25 writes for a layer that an image
  has twice. The link is followed in one step and has to stay inside the archive. A link
  in the outer archive that a manifest uses in any other place is refused, and one that
  no manifest uses is ignored;
* the OCI layout of ``podman save --format oci-archive``, ``skopeo copy`` to
  ``oci-archive`` and ``docker buildx build --output type=oci``: ``oci-layout``,
  ``index.json`` and the blobs. The image is the one that the named descriptors of
  ``index.json`` point to. The names come from ``io.containerd.image.name`` and then from
  ``org.opencontainers.image.ref.name`` when that is a full reference with a tag; a name
  with only a digest is no name. An index of platforms is read without its attestations:
  one image is that image, several give the one for this PC, and none for this PC is
  refused with the list of what the archive holds. A blob has to match the hash and the
  size of its descriptor.

A ``manifest.json`` decides when it is next to an OCI index, so that one archive is read
one way only. A layer is a plain tar or a gzip file, and which one comes from its first
bytes, not from its media type or its name. An archive holds one image with at least one
tag. PodWin refuses, each with its own name in ``ImageArchiveRefusal``, archives with
several images or with an image that has no name, Windows images and other systems,
layers that are fetched from URLs or are missing, layers packed with zstd, bzip2 or xz,
a tar of a whole root file system, and archives that are damaged, cut or over a limit.
An image for another type of PC is accepted; the facts say whether it can run on this PC.

**Reading safely.** PodWin reads tar headers with its own code, because ``TarReader``
reads a PAX or GNU extension record whole before PodWin can compare its size with a
limit. It decodes gzip with its own code, because the library stream reads several members
as one and shows neither the trailer nor what follows it, and PodWin has to check the CRC-32
and the length of the member and to require that nothing follows it.

The first pass reads the whole file once. It reports how far it got in the file after
every MiB, or after 250 ms when that comes first, also while it reads one big layer. It
keeps only small JSON documents in memory, records the name, size and SHA-256 of each
file, and reads each file that can be a layer as a tar archive, through gzip when it is
one, to count its entries, check its structure and hash the unpacked bytes. A layer that
is damaged is not an error of the archive until a manifest names it. The outer archive
holds regular files and folders (and the layer links above), no absolute name, no ``..``
part, no backslash, no colon except in ``sha256:``, and
no two names that differ only by upper and lower case. One leading ``./``, as
``tar -C folder .`` writes it, is taken off before a name is judged and compared, and the
entry for the folder itself, ``./``, is skipped. A name that is a hash has to match
the SHA-256 of the file as it is stored; the folder of a layer ``<id>/layer.tar`` is an ID
and not such a hash. In a layer, links, long names and device entries are normal, as in
real images, and WSLc unpacks them inside the session as after a pull. PodWin checks
structure, sizes and end markers of a layer, refuses a name with a ``..`` part and counts
the entries. It reads a tar as Go does: a header with the magic ``ustar`` and any version
is USTAR, and one empty block and the end of the file end an archive as two do. A size
that cannot be added to the padding of its last block in 63 bits is refused, because a
skip of it would skip nothing and the data would be read as headers.

In the objects that PodWin reads, no name is repeated, no two names differ
only by letter case, and every name is plain ASCII: Go folds a few other letters (the
long s and the Kelvin sign) to ASCII letters that .NET keeps apart, so a name like
``digeſt`` could be read by WSLc as ``digest`` and not by PodWin. A map of text, such as
the annotations of a descriptor, is read by the exact name, as Go does, so only a name
that repeats by letter case is refused there.
The config lists the hash of every unpacked layer, and the reader compares it with the
hash that it computed.

The limits are the values of ``ImageArchiveLimits``, which tests lower so that no test
needs a big file:

* the file: 16 GiB;
* all layers together, unpacked: 32 GiB, which counts what a layer gave out before it
  failed, also when no manifest names it; one layer: less than 8 GiB, because PodWin
  writes USTAR headers; 128 layers; 1,000,000 entries in all layers together; 4,096
  members of the outer archive; 8 tags;
* a PAX or GNU extension record: 1 MiB, checked before it is read;
* the names and link targets of the members of the outer archive: 8 MiB together in
  memory, two bytes for each character. A link target of more than 4,096 bytes is not
  kept, because nothing can follow it;
* JSON: 1 MiB for one document, 8 MiB for all documents held in memory together, and
  32 levels;
* lists in a JSON document: the parser knows how long an array is before it reads an
  element, so a list of layers of more than 128 names (in a ``manifest.json``, a config
  or an OCI manifest) and a list of entries of an OCI index of more than 4,096 (the
  limit of members of the outer archive) are refused by their length, before one element
  is read or kept, with ``TooManyLayers`` and ``TooManyMembers``. A list of tags may
  repeat a tag, so its length proves nothing: the loop stops at the ninth different tag
  and does not check or keep the rest;
* gzip: a stream is stopped when it gave out more than 1 GiB and that is more than 200
  times its input, so that a layer with a file of 300 MiB of zeros is read. A gzip file
  may unpack to at most 33 GiB. A check may have 1,024 blocks of any kind that give out
  nothing, and after that each further block has to bring 1 KiB of output on average.
  The count is one for the whole check: the outer gzip file and every gzip layer share
  it, and the output of all of them is credit for the blocks that come after it. A count
  for each stream would give each of thousands of streams an allowance of its own. The
  second pass, the copy, starts a count of its own, because it reads a part of the same
  streams. A block costs the work of its header, a block of dynamic codes also the work
  for its code tables, and a block of the fixed code or a stored block can be a few bits
  or five bytes long. Without this rule a file of 16 GiB could keep a check busy for
  hours without giving out a byte. With it, the blocks of a check are at most one for each
  KiB that all its streams gave out, which is about 68 million and a few minutes of work.
  The code tables have two levels, a root of ten bits and small tables for longer codes,
  so that a block of 31 bytes does not cost 32,768 entries.

The limits for all layers together (32 GiB and 1,000,000 entries) count the layers of every
platform that an OCI index lists and the archive holds, also those that PodWin would not
load, because reading them costs the same time and memory. When one of them is reached and
the archive holds an index with images for several platforms, the refusal is
``SeveralPlatformsTooLarge``: each image may fit alone, and together they do not. The
first pass then goes on without reading a layer, only to see what the index lists, so that
the reason is the same whatever the order of the members. Otherwise the refusal is the
limit itself, ``UnpackedTooLarge`` or ``TooManyEntries``.

These limits keep the memory of a check below 64 MiB for any input. Until the check is
over, at most 20 MiB stay: 4 MiB of records for 4,096 members, 8 MiB of names and link
targets and 8 MiB of JSON. For a moment more is in use: while a layer is read, the
extension records of one entry and the copies of them, and while the manifest is
resolved, the three documents that are open at once in an OCI layout with the arrays that
the JSON parser keeps for them. That is at most 34 MiB, and 54 MiB with what stays. A
test adds this up from the values of ``ImageArchiveLimits``, so that a limit that is
raised cannot break it without a test failing.

The second pass is staging. It reads the source from its start once more and writes the
private archive in the order below: the config, each layer unpacked, and the manifest
last. It hashes every layer again while it writes it and stops at the first difference to
the first pass. Staging then fails with ``SourceChanged`` and deletes the output. After
the write, the staged file is opened again and held open with a sharing mode that denies
writing and deleting (it is not made read-only). It is read back once more and compared
with the plan: the headers, the config, the manifest, the hash of every layer and the
end. Only that pinned file is given to WSLc. A format check is not a trust check.

The write and the read back are two steps with a count each, from nothing to the length of
the file (``ArchiveCopyProgress.ReadingBack`` tells them apart). The page says **Preparing
archive… {0} copied** and then **Checking the copy… {0} read**, so a file of 1 GiB never
reads as 2 GB copied, and the second step is announced once like the first.

**The private archive.** PodWin hands WSLc neither the person's file nor a plain copy of
it. WSLc sees one layout whatever came in:

* ``sha256:<config hash>``, with the bytes of the config unchanged;
* one ``<layer hash>.tar`` for each distinct layer in image order, with the unpacked
  bytes unchanged; the hash is the one that the config lists;
* ``manifest.json`` last: ``[{"Config":"sha256:<hash>","RepoTags":[...],"Layers":
  ["<layer hash>.tar",...]}]``, compact, with the tags sorted and without repeats and
  the layers in image order, a layer that comes twice listed twice.

The headers are plain USTAR with mode 0644, user and group 0 and the time 0. Two empty
blocks end the archive, and nothing follows them. An image with the same config, layers
and tags therefore gives the same file, byte for byte, whichever of the layouts above it
came in, and a test checks this for each layout. Because PodWin writes the archive, WSLc
does not read the outer part of the file that the person chose (its names, links and
compression); it reads the one layout above, whose parts PodWin has hashed. The inside of
a layer goes to WSLc as it is.

The real-host check that adds a row to ``ImageLoadQualification`` loads an image with
several layers and several tags, because the private archive can hold both. The ID that
WSLc shows for the loaded image may differ from the ID of the source image when its
engine uses the containerd image store, which names an image by the digest of its
manifest and not by the hash of its config. The check records what it sees, and no text
of PodWin promises that the ID stays the same.

**Disk space.** ``ImageLoadDiskSpace`` is a pure function of the unpacked size and the
two volumes with their free bytes. PodWin's private copy needs the unpacked size on the
volume of the private folder. The session needs twice that on the volume of its data,
because Docker unpacks the archive into a temporary folder before it applies the layers,
and holds both for a while; the real-host check confirms or corrects this factor. When
both are on one volume that volume needs all three. Each volume also needs 2 GiB
that the load does not use. The function returns what each volume needs and has, and
remembers the unpacked size that it was calculated for. Only ``Calculate`` makes one, so
there is no result without a drive. ``Calculate`` is internal, and the one code that calls
it is ``ImageArchiveStaging.MeasureDiskSpaceAsync`` (the fake runtime of the harness makes
its own, because only the NativeSmoke build of ``PodWin.Core`` shows its internals to the
app). No public code makes a result, so nothing that stages can take a result that nobody
measured, and a test lists the public methods that return one. The load compares the size
with that of its own check: a result for another archive is not used, also when it says
that there is room.
``VolumeProbe.Measure`` measures the volume that holds a folder: its root, the bytes free
for the person, and its identity. It asks Windows, so a junction that leads to another
drive gives that drive, and the spellings of one path that a test tries (letter case, a
closing backslash, ``..`` and the ``\\?\`` form) give one volume. When both volumes have
an identity, it decides whether they are one; the text of two paths does not. A folder
that does not exist yet is measured on the nearest folder above it, and a failure is an
``IOException`` and not a volume with no space.

Turning Load and local tags on for a check on a real PC
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Load is off on each kind of PC that has no row with the SDK that PodWin is built with, and tags
are off because their table is empty. The check on a real PC needs a build of your own,
made on the PC where you check. It is never committed, shipped or uploaded.

* **Load.** In ``ImageLoadQualification``, add a row with the type of the PC, its Windows
  build and ``WslcSdk.PackageVersion`` of that build. The Store app is the only channel
  that shows Load, so check with the Store build, which has the package identity. The tests
  that pin the table fail for the new row. That is on purpose: a row is added only with
  its proof.
* **Tags.** One change. Add a row to ``ImageTagQualification``, with the type of the PC, its
  Windows build and ``WslcSdk.PackageVersion`` of that build. The row shows the menu entry
  and gives the PodWin session its owner of the SDK route, so nothing else is wired. The
  tests that pin the empty table fail for the new row. That is on purpose: a row is added
  only with its proof.

The check that proves a row loads an archive of each tool that the guide names, packed and
unpacked, with one layer and with several, and an archive for another architecture. It
reads the dialog's facts against the file, presses **Stop** during a check of a large file,
and closes PodWin during one, and then deletes the file: it must be free at once. It fills
the drive of the session's data until the dialog refuses, and confirms the factor of two
for that drive. It records the ID that WSLc shows for the loaded image, and checks that the
list shows the tags of the archive. For tags it adds a tag, repeats it (the result says
that nothing changed), asks for a name that another image has (the dialog refuses it and
names that image), and checks the list after each. It also connects to the session of
another program and requires the entry to be off, with its reason in the tooltip. The
synthetic journeys ``-ImageLoad`` and ``-ImageTag`` run in the NativeSmoke build and prove
the dialogs, not WSLc; they run at 100% and 200% text and at 200% High Contrast on the
hosted runners. ``-ImageTag -PseudoLocale`` is supported, with every name that it looks for
transformed, and the list of the workflow does not run it yet. They wait for the first button
of a step to come on, and the check that Load
stays off for a drive that is short waits the hold out. They also type the long spellings of
a name (``docker.io/library/podwin-long:latest``) and require the listed name in the review,
in the one line, in what is sent and in the list. The hold of the first button is looked at
right after the click that changes the step, and a PC that is too slow to see it is told so
with a NOTE and not failed. What only a real PC proves: how Narrator reads the dialogs, that
Enter in the name box reaches the review inside a ``ContentDialog``, and what WSLc does with
the long spellings of Docker Hub names.

Networks
~~~~~~~~

The Networks page reads the owned session after a consented Check state read.
Delete requires the exact target name to be confirmed and WSLc CLI
3.0.3 or later (the supported floor). Network creation and pruning
remain unavailable. A connected read supplies fresh attachment evidence immediately
before the Delete plan is executed.

Open shell
~~~~~~~~~~

Open shell starts a shell in Windows Terminal for one running container. Three layers
share the work:

* ``PodWin.Core.Shells`` holds the token, the pipe, the identity checks of both ends, the typed
  messages, the argument builders for ``wslc`` and ``wt.exe``, the launcher that finds Windows
  Terminal through its package, and ``ShellLaunchCoordinator``, which runs one launch and
  always reports one end state. The broker is a mode of the packaged MCP program
  (``podwin-mcp.exe --shell-broker <token>``), because MakeAppx accepts one execution alias per
  application.
* ``PodWin.Presentation`` holds ``OpenShellList`` (the open and pending shells, names and a state
  only), ``OpenShellText`` (every sentence of the feature, in one place),
  ``ContainersViewModel.Shell.cs`` (when the action is offered, the review, the checks after it
  and the launch) and ``ShellLaunchDiagnostics``. It uses only the pure Core types, and a
  source test enforces that.
* ``PodWin.App`` holds the row and Details items, ``ShellReviewDialog`` and
  ``ContainerShells\WindowsContainerShellLauncher``, the only app code that uses the Windows
  implementations. The NativeSmoke configuration leaves that folder out and compiles
  ``NativeSmokeShellLauncher`` instead, so the interface-test build can't start a terminal.

Where the action is shown is a separate switch from the capability, like Load:
``ShellQualification.IsHostQualified`` lists the architectures that the owner proved on real
hardware. The list is empty, so the action is hidden in production. Add a row only with the
owner's result for that architecture. A Direct build never qualifies.

The page gives one reason, in one fixed order: not offered, list not current, not the PodWin
session, managed by Agent Sandboxes, not running, WSLc version, another capability, and then what
Windows needs (the shell helper, its alias, Windows Terminal and its alias). After the review the
same checks run again, and the row is compared by reference. That is sound because only a connect
and an operation replace the list, and the review is a part of one; live usage and the events
dialog read other data and never apply a list. If anything ever replaces the list while a review is
open, look the container up by its full ID instead, as Start, Stop and Delete would then need
too. Just before the request goes out, the launch's guard reads the container
again by its full ID on the same connection and requires it running with the reviewed user. The
launch is not an operation in the page's gate, so other actions stay available. Its result comes
back through the page's banner, and only while PodWin is still connected to the session of the
shell. A pending shell counts as open in every question that asks about shells. Every end state
removes the shell from the list.

Turning Open shell on for a check on a real PC
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

No build that people can get shows Open shell. The checks on a real PC (the item **Shell. Off
until checked.** in the list of checks on real PCs before the release) need a build that does.
The owner makes it for the PC under test:

#. In ``src\PodWin.Core\Shells\ShellQualification.cs``, change the one line
   ``provenArchitectures = [];`` to the architecture of that PC, for example
   ``provenArchitectures = [RuntimeArchitecture.X64];`` (or ``Arm64``). Only the Store channel
   qualifies, because PodWin is Store only.
#. Build the unsigned Store package for the architecture of that PC, as *Build an unsigned
   package* above describes (``-p:PodWinChannel=Store`` with ``-r win-x64`` or ``-r win-arm64``).
   Windows refuses an unsigned package that is given to ``Add-AppxPackage -Path``, so install it
   as Phase A of ``docs\distribution\physical-release-validation.rst`` does, as the current user
   and with Developer Mode on: ``makeappx.exe unpack /p <package> /d <directory> /o``, then
   ``Add-AppxPackage -Register <directory>\AppxManifest.xml``. The other way is to sign a copy with
   your own test certificate and trust it, as *Owner-run Store sideload validation* above
   describes. The Store package and this build share the identity ``MightyB.PodWin``, so install
   one of them at a time: run ``Get-AppxPackage MightyB.PodWin`` first, and remove a registered
   copy only after its name, architecture, version and location are checked. The unpacked
   directory is the installed app, so keep it until the check is done, then remove the package
   with ``Get-AppxPackage MightyB.PodWin | Remove-AppxPackage``.
#. Work through that item there: ``sh`` in Alpine and ``bash`` in Ubuntu, typing, Ctrl+C,
   resizing, Unicode, a full-screen program, closing the window while the container keeps
   running, and an image without a shell.

Such a build is never shipped. Don't commit the changed line, push it, tag it, upload the package or
give it to anyone. Put the line back when the check is done. While it is changed,
``ShellQualificationTests.NoArchitectureIsProvenYetSoTheActionStaysHiddenInProduction`` fails.
That is its job: it keeps the change out of the repository.

When the result for an architecture is in, the change is made for good, in one pull request:

* the line in ``ShellQualification.cs`` gets that architecture;
* in ``NoArchitectureIsProvenYetSoTheActionStaysHiddenInProduction``, the ``(Store, X64)`` or
  ``(Store, Arm64)`` row goes, and the test asserts that ``IsHostQualified`` is true for it, and
  false for Direct and for the other architecture;
* the guide (*Open a shell* and *Limits*) and the troubleshooting page replace the sentence that
  Open shell is turned off with the kind of PC where it is on;
* the Store texts change at the release. The Open shell row of ``SwitchedOffFeatureTextTests`` is on only
  when both architectures are proven; with one proven, a text that offers Open shell for that architecture
  needs a change to that row.

Nothing else changes: ``AppServices.SupportsOpenShell`` reads the qualification, and both menus
and the view model follow it.

Navigation, keyboard, and localization
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

Pages are hosted in a Frame. Ctrl+1 through Ctrl+6 open Containers, Images, Volumes,
Networks, Environment, and Agent Sandboxes. Ctrl+, opens Settings. Alt+Left and the
title-bar back button go back. The command palette opens with Ctrl+K.

Access keys are C, I, V, N, E, A, S, G, W, D, T, 3, 4, and 5.

Localization uses the MRT Core ``ResourceLoader``, which is wired only in the App
project. Strings are exposed through ``IUiStrings``, the English resources are in
``Strings\en-US\Resources.resw``, and XAML binds them with ``x:Uid``. The crash
dialog in ``CrashReporter.cs`` legitimately stays English-only. Resources for
de-DE, es-ES, fr-FR, and ja-JP are machine-verified and agent-reviewed, not
native-speaker reviewed, and enter the Direct and Store PRIs with en-US.

To add an approved locale, first complete and verify its ``Resources.resw``
file. Then add its locale name to the semicolon-separated
``PodWinApprovedLocales`` property, add the matching ``Resource Language`` to
``Package.appxmanifest``, and update the Microsoft Store listing language
selection and localized copy under ``store-submission``. Keep the project
property and manifest list in sync; the ``StoreBundleContractTests`` test
enforces that contract and that locale resources enter PRIs only through the
unconditional ``IncludePodWinApprovedLocales`` target.

Organization policy
~~~~~~~~~~~~~~~~~~~

An organization can turn off WSL containers, block privileged containers or limit the
registries through Group Policy or Intune. ``PodWin.Core.Policy`` reads the three policies
under ``HKLM\Software\Policies\WSL`` through ``IWslPolicyRegistry``. The real registry opens the
key for reading only and needs no administrator rights, and no test reads it: tests use a fake
key. ``ManagedPolicy`` in ``PodWin.Presentation`` holds the latest reading and what WSLc last
answered about containers. It reads only on demand: when **Environment** opens, on **Refresh**
and at the start of discovery. It has no timer and no watcher. WSLc's answer wins. The reading
only explains early, and no reading replaces an answer of WSLc, so the setup card never turns a
refusal into a success or the other way round. ``ManagedSetupNotice`` decides and words the
first step of the setup card in two places of the shell (``ApplyFirstRunSetup`` and the binding
of that step's text). Diagnostics get one state line for each policy and never a registry name.
The smoke build replaces only the registry key and WSLc's answer with fakes (``NativeSmokePolicy``).

Compose library
~~~~~~~~~~~~~~~

The Compose library in ``src\PodWin.Compose`` is a UI-independent Core-only foundation
that uses YamlDotNet. It is not wired into PodWin, and the app does not load or run
Compose files. See `compose-supported-subset.rst <compose-supported-subset.rst>`_ for
the parser, interpolation, and environment-file rules. The Compose section of
`runtime-architecture.rst <runtime-architecture.rst>`_ records what stays switched off and
which tests hold it, including the test that keeps the app from referencing the library.

Container run configuration
~~~~~~~~~~~~~~~~~~~~~~~~~~~

See `run-configuration.rst <run-configuration.rst>`_.

Presentation architecture
~~~~~~~~~~~~~~~~~~~~~~~~~

See `fluent-presentation.rst <fluent-presentation.rst>`_.
