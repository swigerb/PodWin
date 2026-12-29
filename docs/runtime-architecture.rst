Runtime architecture and trade-offs
===================================

.. figure:: images/architecture/linux-container-runtime-architectures-on-windows.png
   :alt: Pre-1.0 design snapshot with four columns comparing the WSLc CLI inspection path, Docker Desktop's engine backend, Podman's named Linux machine and Rancher Desktop's engine selection; the table below describes each path.
   :width: 1000

   Conceptual comparison of Linux container execution models on Windows 11.
   This is a pre-1.0 design snapshot of the PodWin CLI path. Current SDK-owned
   session workflows are implemented outside the diagram's drawn CLI path.

.. note::

   The solid PodWin lane shows the CLI inspection path as designed before
   1.0. The dashed box's **PLANNED** wording is a design-time label, not a
   description of the current Direct build. Current connected operations invoke
   ``wslc.exe --session`` with the exact existing session name.
   Read-only inspection can activate its VM. Discovery itself does not connect.
   Rancher's arrows indicate alternative engine selection, not data migration
   or two simultaneously selected engines. This is a conceptual overview,
   not a complete process, protocol or security-boundary specification.

Choose the intended runtime and session
---------------------------------------

1. Identify where the container was created: Docker Desktop, a named Podman
   machine, Rancher Desktop's selected engine, or a WSLc session. PodWin's
   current foundation inspects only existing WSLc sessions; it does not
   import another runtime's inventory or create an environment for you.
2. In PodWin, choose **Discover** to refresh nonconnecting discovery.
   Choose the intended name in **Existing WSLc session**. Do not select
   a similarly named WSL distribution or assume another tool's VM is WSLc.
3. Choose **Connect**, check the exact name in **Connect to <name>?**, and
   confirm only if you intend to activate that session's VM and read its
   inventory. **Cancel** leaves the connection unconfirmed.
4. Inspect **Containers** or **Images**. An empty successful inventory means
   that selected session has no corresponding items, not that another
   runtime has none. Errors and unsupported runtime versions are not empty
   inventories. While connected, selecting another session keeps the current
   connection and snapshot unchanged. Choose **Switch session**, then confirm
   the exact target and the named connection that PodWin will clear first.
   Cancel restores the current picker selection without a runtime read.
   Acceptance clears the old connection before prerequisite, identity, and
   inventory reads; a failed read therefore leaves PodWin not connected.

The Images page searches repository, tag, or ID and sorts those fields A–Z.
**Dangling only (untagged)** selects rows whose repository and tag are both
``<none>``; it does not mean unused. Usage counts include stopped containers
from the same successful snapshot and require exact full SHA-256 image IDs.
If any container reference cannot prove identity, usage is unknown, not zero.
Failed refreshes retain the prior snapshot under the existing stale warning.
The current list also sorts those fields descending, or by created time, size
and usage. Created timestamps appear in local time when reported; missing
timestamps say **Not reported**. See the `User guide <user-guide.rst#images>`_
for the current Images workflow.

Awaited application shutdown
----------------------------

Direct and Store window close now await the production service lifetime before
closing the dispatcher. When PodWin holds a known owned session, **Release and
close** asks for the exact name and ID and warns that releasing the owner can
interrupt workloads. Cancel leaves the owner and window intact. Normal close
does not call Terminate, delete retained disks, or stop external sessions.
Unknown owner identity fails closed rather than inventing exit consent.
An active shell or owner operation makes the close request deferred: PodWin shows
**Operation in progress** and resumes closing after the operation becomes idle.
The close does not silently drop a repeated request. Owner-gate waits, sandbox
close, and owner release are not time-boxed or skipped. When ownership or an
unknown owner-start request is present after that wait, PodWin still shows its
release confirmation. If a confirmation cannot be shown, PodWin explains it
instead of declining and releasing the owner.

Shutdown closes admission to new owner operations, drains active/queued helper
reads and disposes their leases before releasing the SDK owner and storage lock.
Concurrent and repeated disposal is serialized. A real release failure remains
an error, retains the storage lock until owner release succeeds, and is retriable
before the DI container is disposed. Container disposal failures remain failures
on subsequent attempts; they are not reported as successful cleanup.
The container alone disposes its window/navigation singletons.

Direct **Restart and apply** retains its separate exact-target termination
confirmation and requires observed Stopped before release. It awaits the same
provider teardown before asking the updater to apply on exit. Normal close never
requests update application. An abnormal message-loop exit uses an off-dispatcher
cleanup path; it does not promise workload continuity.

Fake-only tests execute the production session registrations and lifetime with
fake runtime boundaries. NativeSmoke uses the same close wiring; its harness
rejects a nonzero exit, timeout, or remaining top-level window before cleanup
can kill the process. This is not native acceptance: Direct, Store, update
restart, ARM64, and real WSLc owner-exit behavior still require separately
authorized qualification. No such application or runtime launch is part of
these automated regression tests.

Network observation slice
-------------------------

The Networks page wires Presentation consent to the Core ``OwnedNetworkReader``.
Navigation never reads inventory. Only an exact retained PodWin owner with
authoritative Running is eligible; external shell selection is not ownership.
The production path to that gate is **Create session** or **Reconnect** followed
by a consented **Check state**; it has not been natively verified. Until the exact
owner is confirmed Running, the read button remains disabled. There is no
hidden boot, default target, or speculative SDK network API.

After specific exact-session read confirmation, the reader retains an existing
``OwnedSessionHelperLease`` across list and inspect. CLI capability checks apply
to both reads; each network is inspected by its full listed ID. Duplicate
identities and mismatched ID/name/driver/scope observations fail without a
partial result. Cancellation, capability failure, or owner changes clear
displayed observations rather than showing empty success.

Rows show identity, driver/scope, and observed attached endpoint names/IDs,
not a complete container-reference census. Stopped containers, unknown fields,
and concurrent changes can hide references. Zero observed endpoints never
means unused or safe to delete. Metadata stays in memory; no payload logging
or persistence is added. Source-backed framing is not installed-runtime proof.

Create bridge (including optional subnet), remove, and prune stay visibly
disabled. Reviewed mutation contracts, complete conservative reference evidence,
fresh destructive revalidation, previews, specific confirmations, and race
handling remain future network-mutation work. Host networking and other host
modes are unsupported in PodWin; attach/detach is also unsupported.
Fake-backed tests prove only the
read/consent boundary and fail-closed behavior, not native runtime/UI acceptance.

Inspect batching and per-read revalidation
------------------------------------------

PodWin batches container and network inspect IDs in chunks of 32. With ``n``
requested IDs, an inspect operation makes ⌈n/32⌉ launches. The batch parser
requires every requested ID exactly once and rejects omissions, duplicates,
extra IDs and invalid objects without applying a partial result.
``OwnedNetworkReader`` sends all listed network IDs to the batched network
inspect API in one read. A batched 3-ID container inspect returned all three
requested IDs.

Before each connected read, ``ConnectionService`` rechecks prerequisites and
the exact connected session, then runs ``wslc info`` and the requested read.
For the CLI route, ``RuntimePrerequisites`` checks the WSL version and never
activates the SDK.

A read (inventory, inspect, logs, volumes and networks) runs ``wsl --version`` only when
PodWin has no supported answer for the installed WSL program. PodWin remembers a
supported answer together with the path, file version, size, creation time and
change time of ``%ProgramFiles%\WSL\wsl.exe``, and asks again when one of them
differs. The WSL installer puts that file next to ``wslc.exe`` and always
overwrites it, also on a downgrade (``REINSTALLMODE=AMUS`` in WSL's
``package.wix.in``). ``System32\wsl.exe``, which PodWin starts, belongs to
Windows, and the WSL installer doesn't touch it. PodWin never remembers a failure, an
unknown or unsupported version, or a canceled check. Discovery and every change
still run ``wsl --version``, and so do the reads right before a run, a copy or
a shell.

The session check is never remembered: ``wslc info`` runs before each read and
costs about 50 ms at median.

On x64 Windows 11 25H2, build 26200, real WSLc 3.0.5 qualification measured:

* ``wsl --version``: 51 ms median, 357 ms p95.
* ``wslc info``: 49 ms median, 58 ms p95.
* Container list: 66 ms median, 67 ms p95.
* Image list: 69 ms median, 72 ms p95.
* 3-ID container inspect: 57 ms median, 58 ms p95.
* Network list: 52 ms median, 54 ms p95.
* All-network inspect: 56 ms median, 59 ms p95.

Volume usage safety foundation
------------------------------

The Core ``ReadVolumeInventoryAsync`` API provides a bounded volume inventory
foundation. It reuses the typed volume list and inspect contracts and requires reviewed
inventory/inspect capabilities for the selected channel. This low-level API
must only be invoked through an owner-held helper after exact-target consent.
An authoritatively stopped owner requires a separately consented Start; a
listed registration is not proof of Running. Capabilities alone prove neither
consent nor VM state: reads can activate the exact session's VM. It does not connect through
a default session or change SDK ownership.

Usage evidence reads all containers, including stopped containers, with
untruncated IDs and inspects every container's typed mounts. A volume counts
each referencing container once, even for read-only or repeated mounts.
Only the reviewed ``local`` driver/scope is assessed; other drivers/scopes,
unknown mount types, and unresolved volume names make usage unknown for the
whole result. Malformed, failed, canceled, duplicate-identity or mismatched
target reads return no inventory, never partial successful usage.

Zero means **no references observed**, not **unused** or **safe to delete**:
sequential CLI reads are not atomic, and another client can change references.
No count or timestamp authorizes deletion. The Volumes page now exposes the
typed list and exact-target inspect readers through the connected-session
boundary. Navigation performs no read; Refresh requires the reviewed inventory
capability, and inspect requires the reviewed inspect capability. Failures
remain failures, and stale snapshots cannot drive inspect. Arbitrary option,
label, and status values stay redacted until an explicit reveal in the current
dialog only. Guest/VHD creation and destructive volume management remain future
work. Core remove/prune planning and execution are described below.
These CLI operations remain available only when the reviewed runtime capability
gate allows them, in either Direct or Store.

Volume removal and prune execution (Core only)
----------------------------------------------

Core builds an exact-session preview from the complete volume inventory.
Removal blocks a selected volume when any container references it, when its
usage is unknown, or when the inventory reports incomplete usage. Prune blocks
entirely if any volume's usage is unknown and previews only zero-reference
volumes. The command builder produces exact-name ``volume remove`` argv with
``--session`` first and no force flag. A Core executor rechecks and re-plans
each exact volume immediately before dispatch, returns a sanitized result for
each volume, and stops after the first failed or unknown result. Consent names
the exact session and ordered volume names. The Volumes page routes deletion
through ``MainWindow``, which shows a caution dialog naming the volume, session,
and referencing containers before the executor dispatches ``volume remove``.
Cancellation during dispatch leaves the outcome unknown
and triggers a bounded inventory refresh; callers must refresh before
continuing. The WSLc inventory echoes the requested session name, so a
same-name session recreation cannot be distinguished. Because CLI observations
are sequential rather than atomic, a preview is never a deletion-safety proof.
WSLc must refuse deletion of an in-use volume, and the executor reports that
it did not confirm removal without retrying with force. Owner-approved native
qualification on disposable sessions showed
that WSLc 3.0.5 refuses removal of a volume referenced only by stopped
containers on x64 Windows builds 26100, 26200 and 26300. Volume removal is
available at CLI client 3.0.3 or later on qualified hosts; volume removal itself is not part of
the Arm64 device verification. Newer client versions widen availability; the host,
architecture and channel gates remain unchanged. The pinned
prune command does not provide an exact-name preview boundary, so execution
removes only the exact names in the confirmed preview and never invokes blanket
``volume prune``. Consent collection and UI are wired for volume removal.

If discovery reports **No existing sessions**, advanced connect has nothing to
select. Follow `official WSLc setup`_ for runtime prerequisites, then use
**Create session** to create the PodWin-owned session after explicit consent;
see Explicit launch and reconnect below. Do not
redirect PodWin to Docker Desktop's socket or silently use a default session.
The control names and confirmation above are grounded in `PodWin session UI`_
and `PodWin connection flow`_, not instructions to run a live runtime probe.

Discovery help and recovery
---------------------------

PodWin requires the separately installed Microsoft WSLc runtime. For
prerequisite failures, the shell shows the corresponding Microsoft Learn page
instead of linking to this guide. For notices without a failure-specific link,
it shows `official WSLc setup`_, including when discovery finds no sessions.
Missing executable, denied access, timeout, unreadable
response, and CLI failure have distinct messages and **Retry discovery**.
Other discovery failures report unknown readiness, not a successful empty result.
Failures before or after the discovery command also show a safe error notice,
never the initial, checking, or successful discovery message.
Retry repeats nonconnecting discovery; it does not install, update, elevate,
create a session, or connect to a default session.

Before discovery and connected CLI reads, PodWin checks the Windows build,
native architecture and distribution channel, the installed CLI file version,
and ``wsl.exe --version`` using UTF-16 decoding. The WSL package feature minimum
is 2.9.3; it is separate from the WSLc 3.0.3 or later floor.
The minimum client and runtime version is WSLc 3.0.3. Tested versions: 3.0.3,
3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions. After successful
discovery, it shows the informational "Newer than tested" notice when the WSLc
client is newer than 3.1.0, and the same notice with a Windows-build sentence when the
Windows build is 26100 or later and not a reviewed build (26100, 26200, 26300 or 28000). Missing,
malformed or older-than-3.0.3 versions fail closed with the reason shown.
The executable location remains the Microsoft WSL installation under Program
Files; PodWin does not search arbitrary PATH entries or other runtimes.

The SDK bridge reads ``GetMissingComponents()`` as a collection
of ``Component`` values, not newer documentation's flags API. Missing Virtual
Machine Platform, WSL package and SDK update requirements receive distinct
help. Unknown components and failed activation/component queries block SDK-owner operations;
numeric HResult values are retained without displaying runtime payloads.
An empty component collection alone is not proof of readiness: the installed
runtime version is also checked. Retry repeats these read-only checks.
CLI read operations (discovery, inventory, inspect, logs, JSON stats/events and
network reads) use a client floor of WSLc 3.0.3 or later on qualified hosts.
The host architecture, channel and Windows build gates remain unchanged. CLI reads
never activate the SDK. A missing runtime component surfaces through a typed CLI
error, never an empty successful inventory.

SDK-owner operations require the exact SDK 3.1.0 that PodWin is built with, Windows build 26100 or later and Direct/Store channel gates. On builds 26100/26200, installed
runtime 3.0.5 or later is required; on build 26300 and later, 3.0.3 or later is required.
Agent Sandbox streaming requires installed runtime 3.0.5 or later on every build.
With installed runtime 3.1.0 or later, ``SdkSandboxContainerSettings`` drops ``ALL`` Linux
capabilities of an agent or trial sandbox and adds none back. An older runtime can't, so the
sandbox keeps the default ones. ``SandboxPrivileges`` makes the review say which of the two
applies. If the review said that they are removed and the runtime that is read at creation
can't do it, creation is refused before storage is allocated.
Ordinary container actions use ``ContainerCreateStartStopDelete`` and keep every
SDK gate plus the WSLc client 3.0.3 or later floor. CLI-route reads, file copies and removals
require Windows 11 build 22621 or later and WSLc client 3.0.3 or later.
The GPU and VHD volume route-table entries have no product path: no UI or App caller
uses them, ``EnableGpu`` is false, and ``RuntimeOperation.VhdVolumes`` is only a
route-table entry. Consent and ownership gates remain unchanged.
The host architecture is the OS architecture, so an x64 process emulated on
ARM64 is reported as ARM64. Only an unrecognized architecture is refused.

Connection consent completes before prerequisite queries or inventory reads.
Refresh and log streams require that same successfully connected exact session,
recheck prerequisites and revalidate both its ID and name. Discovery or changing
the selection clears this consented connection. A failed check is an error,
not empty inventory; an earlier snapshot remains explicitly stale.

The container Details **Logs** tab streams raw stdout and stderr independently
from one ``wslc.exe --session <name> container logs`` process. Opening the tab
leaves the view Idle. **Follow** supplies ``--tail N --follow`` plus any
explicit UTC Since and timestamp options. Those options apply on the next
Follow. The stream is canceled when the Logs tab or dialog closes and when the
main window exits. The in-memory view keeps at most 2,000 lines of 4,096
characters each, reports evictions and truncation, strips ANSI control
sequences before display/export, and never reconnects after owner or process
failure. **Follow** after a failure is the person's own request for a new stream,
and the factory checks the prerequisites and the exact session again. Copy and
save require a visible secrets-warning acknowledgment;
acknowledgment is not required to start **Follow**. Fake-backed tests cover
stream framing, cancellation, bounds, and the connection gate. On November 23,
2026, a qualification run on x64 Windows build 26300 with real WSLc 3.0.5
streamed new lines from a running container with argv
``--tail 200 --follow --timestamps``. Owner-run qualification remains
outstanding.

The same dialog retains the Overview published-port controls and the Inspect
tab. Each opening receives a fresh published-port view model from the app's
dependency-injection factory; the dialog does not resolve global application
services. The scheme picker uses access key **P**, distinct from Logs Save's
**S**. Closing discards inspect data and port selections even if log-stream
disposal fails. Browser activation remains explicit and loopback-only.

The prerequisite service also exposes operation-specific SDK-owner qualification
for future Start/reconnect orchestration: call
``CheckAsync(RuntimeOperation.CreateStartEnvironment, token)`` and
``EnsureReady()`` on its result before ``OwnedSessionService.CreateAsync``,
storage allocation or any owner start/restart. This is a required future
caller contract, not an implemented Start workflow or a replacement for
specific creation/start consent. The existing ownership and channel-isolated
storage contracts remain unchanged. Minimum-OS, ARM64, packaged activation and native
accessibility qualification remain owner-gated evidence requirements. Passing
discovery does not establish those gates or complete onboarding.

WSLc remains a separately installed external dependency in both channels.
PodWin does not invoke SDK dependency installation or install, update, elevate,
create a session or start a VM during these checks. This disclosure supports
Microsoft Store policy 10.2.4; it does not establish Store certification or
packaged activation.

Log stream contract and adapter
-------------------------------

``ContainerLogArguments.Build`` is the container-log command path: exact
``--session`` precedes ``container logs``, with explicit nonnegative ``--tail``,
optional ``--follow``, UTC ``--since`` and ``--timestamps``. The UI exposes only
**Follow**, which requests ``--tail N --follow``. Core also contains a
``WslcClient.ReadLogsAsync`` snapshot adapter that is not used by the UI. The
UI never requests JSON or
substitutes SDK process output for historical container logs.
The reviewed grammar is ``ContainerLogsCommand.cpp`` at WSL source pin
``42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0``. Arguments alone do not prove
ownership, permission or CLI availability. ``ArgumentValidation.cpp``,
``SpecParsing.cpp`` and ``common/timestamp.cpp`` at that pin accept the emitted
RFC3339 timestamp; ``ViewContainerLogs`` forwards whole Unix seconds (fractional
precision is not retained, and epoch zero means no lower bound).

``ContainerLogSubscription`` consumes an injected ``IContainerLogSource`` using
pull-based backpressure and no producer queue. The production
``WslcContainerLogSource`` uses ``ProcessStartInfo.ArgumentList``, a dedicated
closed stdin pipe, and a bounded 16-chunk stdout/stderr channel. It kills the
process tree on cancellation or enumerator disposal, fails on nonzero exit,
and never reconnects. ``ConnectionService`` repeats prerequisite and exact
connected-session checks before the source factory can start the process.
The Logs tab disposes its subscription when leaving the tab or closing; the
main-window lifetime token also cancels it on app exit. Cancellation preserves
a partial final line in memory.

The buffer defaults to 2000 retained lines and 4096 UTF-16 code units per line.
Snapshots expose cumulative dropped/truncated line counts and per-line truncation;
IDs are monotonic within that buffer only. Partial stdout/stderr lines, UTF-8
decoders and ANSI/VT stripping states are independent. Invalid UTF-8 uses
replacement characters. Incomplete escape sequences are suppressed, not rendered;
this is not a terminal emulator. Retained order is local observation order, not
reconstructed cross-stream chronology or complete logs. Sources supply chunks
of at most 4096 bytes; oversized chunks fail explicitly. The viewer supports
in-memory search/highlight, line wrapping, paused auto-scroll, and copy/save
only after acknowledging the secrets warning. Logs are not persisted by PodWin.

Telemetry JSON-lines process stream (Core only)
------------------------------------------------

At WSL source pin
``42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0``, ``container stats --format
json`` fetches and prints a finite snapshot; its command has no follow option
or repeat loop. The rows are newline-delimited JSON, not evidence of a
continuous stats stream. In contrast, ``system events --format json`` reads
events until the event stream finishes or is canceled, flushing one JSON row
per line. These are source observations, not installed-runtime equivalence.

Core now binds ``WslcProcessStreamReader`` to ``OwnedRuntimeTelemetry`` for
``RuntimeOperation.JsonStats`` and ``RuntimeOperation.JsonEvents``. The App
binds the one-shot resource usage snapshot through its consent flow and binds
the user-started event watch dialog with consent per watch. Live usage repeats
the same one-shot read from ``LiveStatsSession`` in ``PodWin.Presentation``, the
only timer of the feature, after its own consent in the resource usage dialog.
The adapter itself adds no repeat loop. Live/stale inventory refresh driven by
events remains unshipped.
Logs remain on their unrelated text path. The separate ``WslcJsonLineStreamReader`` parses the
stdout rows using a parser supplied by the caller; choosing an operation does
not itself choose a typed parser. Its default bounds are 65,536 UTF-16
characters per line, 4 MiB total UTF-8 bytes and 32 malformed-record
diagnostics. It skips blank lines, returns malformed rows as content-free
diagnostics within that diagnostic limit, and fails on oversized lines or
output and excess malformed rows.
Nonzero or abnormal process exits and stdout read failures are typed failures.
Records yielded before an unsuccessful exit are provisional, not a successful
partial result. Clean EOF is successful only after a zero exit code. The
operation-specific prerequisite report, process-start errors and stderr-limit
overflow are also surfaced as failures rather than empty success; cancellation
propagates as cancellation.

The process adapter requires a requested session and checks that
``confirmedSession`` matches it before validating other
request values, checking prerequisites or starting a process. It then requires
a session value with a nonnegative ID, nonblank nondefault name that does not
begin with ``-``, and only the stats/events operations. The caller must supply
the exact existing session; the adapter does not query session existence or
ownership itself. Caller arguments contain the subcommand but not
``--session`` or ``--format``. After the operation-specific readiness gate
described above succeeds, the adapter starts the executable without a shell
through ``ProcessStartInfo.ArgumentList``. Optional executable-prefix
arguments come first, followed by ``--session <exact name>``, the subcommand
arguments, and ``--format json``. There is no default-session fallback.
Standard output and standard error are redirected; standard error is drained
concurrently without retaining its text. Its byte count must not exceed the
configurable limit (65,536 bytes by default); crossing that threshold fails
the enumeration after stdout reading completes. This is a failure threshold,
not a cap on how much standard error is drained. The working directory and
environment are inherited.

Cancellation and early enumerator disposal enter best-effort cleanup: the
adapter attempts to kill the process tree, wait for process exit and drain
standard error. Each cleanup wait has a one-second bound. Cleanup is not
guaranteed: timed-out kill, exit or stream-close tasks can outlive disposal of
the ``Process`` object. Cleanup failures can surface during disposal when no
reader exception is already in flight; a disposal failure can mask an
exception from consumer code, and later cleanup-stage failures can replace
earlier ones. Do not treat cancellation or disposal as proof that every
operation was terminated.

Both process adapters redirect standard input and close it immediately after
process start, so a prompting CLI cannot wait for input until timeout.

``CommandRunner`` follows the same cleanup rules for one-shot CLI commands.
On timeout, output-limit failure, cancellation or any other failure it makes
a bounded best-effort attempt to kill the process tree, wait for process exit
and observe its output readers, using the same one-second bound per step. A
kill or wait failure is swallowed, so the original timeout, output-limit,
cancellation or other failure is the one reported. Cleanup is not guaranteed:
a process tree that cannot be stopped can outlive the call. Arguments, output
and environment are never logged or persisted.

``OwnedRuntimeTelemetry.Target`` is nonconnecting metadata and is null unless
the retained owner is confirmed Running. After specific exact-target consent,
call ``ReadStatsSnapshotAsync(confirmedTarget, token)`` for a finite snapshot of
running containers, or bind ``CreateEventSource(confirmedTarget)`` to an
``IRuntimeEventSource`` consumer. Neither construction nor source binding starts
anything. Enumeration rechecks the exact owner ID/name and Running state,
acquires an ``OwnedSessionHelperLease``, and checks operation-specific
prerequisites. Supply the configured WSLc executable and the production
``IRuntimePrerequisites`` service; executable-prefix arguments exist for harmless
test children, not runtime shell invocation.

The fixed commands are ``--session <name> container stats --no-trunc --format
json`` and ``--session <name> system events --format json``. Stats never adds a
follow flag, repeat loop or chart-counter conversion; the complete bounded list
is returned only after a successful exit. A stats read stops after 30 seconds,
like every other one-shot WSLc read, and fails with a ``TimeoutException``, so a
hung process cannot freeze a live run. A stats read never waits for another
owner operation: while one holds the owner gate it refuses with
``SessionOperationBusyException``, which a live turn counts as skipped, not as
a failure. Because a failed or canceled admitted read drops the Running
evidence, a failed reading ends a live run instead of repeating a read that
cannot be admitted, and an ordinary stop never cancels a reading: the reading
ends by itself and its result is dropped. A reading is canceled only when nothing
is left to protect. That is at once once the person has confirmed closing PodWin
and when the session no longer runs, and two seconds after a close request that the
person has not answered yet, so that a reading stuck in the readiness check, which
holds the owner gate that a close waits for, does not hold up the close. A reading
that ends within those two seconds is left alone. A close that does not go on, because
the person declines it or it stops for another reason, takes those two seconds back, so a
slow but healthy reading is not canceled afterwards. A close that is asked again gives
the reading two new seconds. After a failed reading the
window looks at the session again. A
reading belongs to the run that began it: one that ends after its run stopped,
after a newer run began, or while its run is paused is dropped. Events remain provisional until
successful completion. The typed adapter turns even one malformed/truncated
record diagnostic into a content-free failure rather than skipping it.
A complete final JSON record without a trailing newline is still valid.
Failed or canceled admitted reads invalidate Running evidence. No payloads,
environment values or stderr text are logged or persisted.

The helper holds the owner operation gate through prerequisite checks and
process startup, then releases it before waiting for output, so another helper
can refresh inventory while events are idle. The retained helper still pins
owner lifetime. Losing Running evidence or receiving Terminated cancels the
owned process read and reports owner loss, without reconnecting. Owner shutdown
also invalidates Running evidence, cancels idle reads and awaits helper disposal
before releasing the owner. Callers should still cancel and await their
enumeration/subscription when the consuming view ends. Stream disposal attempts
to stop only the owned CLI child tree, not the VM. Existing process
cleanup bounds and limitations above still apply. The adapter adds no retries
and never establishes Running. The SDK has no nonconnecting Running probe. Core's
``SessionLaunchCoordinator`` provides a separate, explicitly consented read
for an already validated owner: it checks exact registration, reads the
session's container and image inventory, and checks registration again before
reporting Running. This read can start an idle VM. Start alone remains Unknown;
failed, canceled or inconclusive reads invalidate prior Running evidence while
holding the owner gate, before queued helper reads can proceed. A read rejected
before acquiring that gate does not invalidate evidence because no observation
was attempted. Only the owner's Terminated event establishes Stopped. This
coordinator is consumed by the DI-registered Core ``SessionObservationFlow``.
Its caller must pass both an explicit observe confirmation and the exact named
owner target after warning that this read may start the VM. Missing confirmation,
missing ownership, or a mismatched ID/name is refused without a read; there is
no default-session fallback. Construction and startup never invoke observation.
The flow exposes live lifecycle state rather than caching Running: positive reads
establish Running, admitted failure/cancellation or identity loss means Unknown,
and an authoritative Terminated/Stopped signal takes precedence. Pre-dispatch
cancellation preserves existing evidence and dispatches no read. Exceptions
propagate to the caller, not an empty successful inventory. AppServices registers
the flow in DI. NativeSmoke's in-memory adapters cannot create or reopen an SDK
owner.
Integrated native lifecycle acceptance remains future work;
runtime mutation and pull feature gates are unchanged.
The executable adapter's exact-session consent check alone does not prove
ownership or that a VM is already running. Logs are plain text, not
JSON-lines, and are not supported by this reader; their existing text-log
path is separate. The WSL source descriptions above and fake-child-process
tests establish source-backed and local contract evidence only, not
installed-output equivalence, live-runtime qualification or integrated
acceptance. Runtime events are read only through ``WslcJsonLineStreamReader``; the former unbounded ``WslcEventReader`` was removed.

Explicit launch and reconnect
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

The Core ``SessionLaunchCoordinator.CreateAsync`` and
``SessionLaunchCoordinator.ReconnectAsync`` methods accept a requested
``SessionCreationRequest`` and the request confirmed by the user. The
confirmation must match the exact settings by the same value equality used by
``OwnedSessionService``; a mismatch is refused before storage, discovery, or
owner work. Reconnect opens only validated retained ownership data and then
starts that owner. Both actions can start a VM, so callers must obtain specific
consent before invoking either method. Constructing the coordinator performs no
runtime work, and the coordinator does not call either method automatically.
App startup must not invoke them.

The typed launch outcome uses fixed failure kinds and sanitized messages; it
does not expose exception text or storage paths. An overlapping owner operation
returns Busy, and an SDK-owner failure or cancellation once SDK work may have
started returns OutcomeUnknown. Failures after Start returns are also reported
as OutcomeUnknown. Canceled is returned only when the cancellation token is
already canceled on entry. A successful create or reconnect returns the exact
owner target but leaves its lifecycle state Unknown. Neither a successful SDK
Start nor a successful reconnect proves that the VM is running. Only a separate,
explicitly consented observation that positively reads the exact session can
establish Running; until then the UI must present state as Unknown. Create and
reconnect do not implicitly invoke observation.

The shell surfaces these Core contracts through ``SessionLaunchFlowViewModel``.
**Create session**, **Reconnect**, **Check state** and **Terminate** each open a
default-Cancel dialog naming the exact request or target and its effects;
declining dispatches nothing. Both launch actions use one fixed request,
``PodWin`` with 2 CPUs and 2048 MB, so the confirmed and retained settings match
exactly; there are no editable fields yet. A launch result is shown as Unknown,
never Running, and an unconfirmed outcome keeps a recovery hint.
Termination reports Stopped only when the owner confirms termination. The
``AppServices.AddSessionServices`` registration seam builds this graph, and
construction performs no runtime work.

The storage interface currently supports creation and opening retained storage,
but has no non-mutating probe for absent, valid, or invalid records. Therefore
the launch contract does not claim that retained storage is present or absent
before reconnect validates it.

Live event subscription
-----------------------

``RuntimeEventSubscription`` can consume
``OwnedRuntimeTelemetry.CreateEventSource(confirmedTarget)`` after specific
event-read consent. The fixed command and JSON framing were also checked in
version-aligned 3.0.3 and 3.0.4 source; see the telemetry fixture provenance in
``tests/PodWin.Core.Tests/Fixtures/README.rst``. The App binds this path in the
session status flyout's **Watch session events** dialog, which consumes the event
source for the confirmed PodWin-owned target after the user chooses **Start
watching**. Real-WSLc native acceptance is not proven here. After owner evidence
is lost, the source rejects subsequent subscription attempts without starting a process.

An event marks Live and requests inventory refresh. Bursts coalesce within the
window; ``RefreshNowAsync`` is the manual fallback. Stream end/loss, parse or
refresh failure marks Stale without exception text. Backoff doubles to its cap
and resets on an event. Cancellation and ``StopAsync``/``DisposeAsync`` stop the
subscription/worker for updates. The open dialog keeps the 100 most recent events
in memory and discards older events; it persists nothing. There is no live/stale
inventory UI. The JSON-lines reader bounds output and emits content-free
diagnostics. The refresh delegate must be concurrency-safe; awaiting ``StopAsync`` from it or
a ``StateChanged`` handler deadlocks, and failed manual refreshes do not mark
Stale.

Manual native verification (not performed here)
~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~

On an authorized Windows test machine with a supported WSLc installation,
choose **Create session** and **Reconnect**, accepting each dialog only after
confirming it names ``PodWin``, 2 CPUs and 2048 MiB, and verify Start alone
remains Unknown. Decline each dialog and verify nothing runs. Consent to
the exact-session **Check state** read and verify Running only after it succeeds; test a failed
read, cancellation, and termination during a read and verify Unknown or
Stopped as appropriate. Cancel the **Terminate** dialog, then confirm it and verify
only the PodWin-owned session stops. Confirm no default or unrelated session is accessed,
and verify reconnect/restart reject a replaced registration. Record the
platform, versions, consent and observed results; do not run these steps in
automated tests or against a production environment. Automated coverage uses
fakes, so UI Automation, Narrator, ARM64 and live WSLc behavior remain unverified.

Why PodWin targets WSLc
-----------------------

PodWin provides a native WinUI 3 management surface for explicitly selected
WSLc sessions rather than Docker Desktop's engine. The useful distinction is
session-scoped control, storage and ownership, not "native processes versus
daemons": the reviewed WSLc implementation starts ``dockerd`` and
``containerd`` inside a session VM. See `PodWin adapter`_ and `WSLc engine`_.

Containers and images in another engine do not automatically appear in that
session. Shared OCI images and registry formats do not imply shared local
containers, volumes, networks or lifecycle. Internal use of Docker components
does not promise a supported Docker API, Kubernetes or full Compose interface.

Runtime paths and state
-----------------------

.. list-table::
   :header-rows: 1
   :widths: 18 42 40

   * - Runtime
     - Control and compute
     - State and limits
   * - WSLc, targeted by PodWin
     - CLI/API session control through Windows COM; a privileged service VM
       factory and per-user session server; a session VM with guest engines.
     - Session-scoped storage and on-demand VM lifetime. PodWin's SDK owner
       UI provides Create, Reconnect, Check state and Terminate separately
       from the connected CLI inspection path. Core ownership alone is not a
       general Start workflow. See `WSLc control`_ and `WSLc creation`_.
   * - Docker Desktop
     - Docker API and dockerd/containerd in the selected WSL 2 or Hyper-V
       Linux backend. Named pipes, TCP and Linux Unix sockets are distinct
       transports. See `Docker architecture`_ and `Docker Windows backend`_.
     - The selected engine has its own inventory and backend-managed disk.
       Disk layout varies; this is not one unrestricted global pool for
       every Windows user.
   * - Podman Machine
     - A named Linux machine with a daemonless engine, rootless or rootful.
       The illustrated Windows remote-client path uses an active API service.
       See `Podman machines`_ and `Podman remote`_.
     - Machine-specific storage and connection selection. Rootless engine
       operation and the privileges needed by the VM provider are different.
   * - Rancher Desktop
     - WSL 2 on Windows; select Docker CLI with Moby/dockerd, or nerdctl with
       containerd. See `Rancher Windows`_ and `Rancher engines`_.
     - One selected engine at a time. Switching does not expose the previous
       engine's images or workloads through the other engine.

WSLc is not socket-free: the session uses guest socket channels, including
Hyper-V sockets, and an internal engine client. PodWin does not connect to
Docker Desktop's engine endpoint. See `WSLc guest channels`_ and
`WSLc internal client`_.

Storage, lifetime and access
----------------------------

The documented default CLI disk is
``%LOCALAPPDATA%\wslc\sessions\<session>\storage.vhdx``. Its base path is
configurable; SDK-created sessions supply their own storage settings.
Retained data, session registration, VM lifetime and running-workload
continuity are separate contracts. See `WSLc settings`_.

Observed on wslc 3.0.3 (SessionManager 3.0.3), for an SDK-created session
with its own storage directory:

- ``Session.Start()`` registers the session but creates no disk and does not
  boot the VM. The storage directory stays empty until the first runtime
  command boots the VM.
- That first boot creates ``storage.vhdx`` and ``swap.vhdx``. The file ID of
  ``storage.vhdx`` is stable across boots; its size changes.
- ``swap.vhdx`` is transient. It exists only while the VM runs and is deleted
  at idle teardown.
- The runtime gives ``storage.vhdx`` a protected ACL: ``BUILTIN\Administrators``
  plus the user. While the VM runs it temporarily adds VM and capability ACEs,
  then restores the ACL at teardown.
- Releasing the owner disposes the WSLc owner and releases its session
  registration. The disk and PodWin ownership record are retained; Reconnect
  re-registers the retained disk.

PodWin's owned-session storage follows these facts. A ready ownership record
may have its disk identity pending until ``storage.vhdx`` exists; the identity
is bound on a later reconnect. ``storage.vhdx`` and ``swap.vhdx`` must be
ordinary files, and nothing in the storage folder may be a link. Anything else
there is WSLc's own and never a reason to refuse the session: since the first
VHD volume, WSLc 3.1.0 keeps a ``volumes`` folder there with one disk for each
such volume, and the folder stays when the last one is deleted
(``src/windows/wslcsession/WSLCVhdVolume.cpp``). ``swap.vhdx`` is not
ACL-checked. PodWin does not rewrite the runtime disk ACL, and accepts only
a protected ACL owned by the user with one user ``FullControl`` Allow rule,
optionally plus one ``BUILTIN\Administrators`` Allow rule, and no Deny rules.

The Direct storage root is
``%LOCALAPPDATA%\PodWin.Sessions.Direct``. The Store root is
``%USERPROFILE%\.podwin\PodWin.Sessions.Store``. The Store location is outside
AppData and package identity storage, so uninstall and Reset retain the
ownership record and VHDX while settings and diagnostics in LocalFolder are
removed. Both roots use the same private-directory and ownership-record ACL
validation. Agent sandbox roots are separate siblings:
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` and
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. The private Store
``.podwin`` ancestor is secured and validated before either Store root is used.
Session and sandbox storage therefore cannot populate or validate each other.

The reviewed WSLc source starts its VM lazily and supports idle teardown.
Closing a view does not prove that the VM has stopped, and a retained disk
does not prove processes survive owner exit. See `WSLc lifetime`_.
Docker Desktop also has Resource Saver behavior; the WSL backend pauses
the engine rather than shutting down the shared WSL VM. See `Docker idle`_.

Session-scoped state is not an absolute security-isolation guarantee.
Shared host mounts, credentials and ports still need appropriate controls.
Linux root, Windows Administrator and permission to use an engine endpoint
are different concepts. Docker Desktop supports non-elevated daily use;
native WinUI does not imply a Windows AppContainer sandbox.
See `WSL security`_ and `Docker permissions`_.

Networking and mounts
---------------------

Consomme networking and virtiofs are present in the reviewed WSLc source;
availability and behavior depend on version and configuration. User-mode
networking does not guarantee VPN compatibility or bypass corporate firewall
and endpoint policy. Docker also relays network traffic through a Windows
backend process, and Podman offers user-mode networking for VPN scenarios.
See `WSLc VM source`_, `Docker networking`_ and `Podman machines`_.

Mount technology varies by platform and backend. macOS gRPC FUSE/virtiofs
descriptions are not universal Windows configurations. Docker's WSL guidance
recommends Linux-resident bind-mount data for better performance than
Windows-host paths. See `Docker file performance`_.
The diagram supplies no comparative benchmark or zero-overhead claim.

Compose boundary for multi-container stacks
-------------------------------------------

This section is for a developer who plans multi-container stacks for 2.1 or
later. It records what exists, what is switched off and what has to be true
before anyone connects the two. It is a boundary and not a design, and it
promises no version.

**What exists, and what can be reused.** ``src\PodWin.Compose`` has a parser for
a subset of the Compose file format, a project parser that reads only the files
it is given, a planner that turns a parsed project into an in-memory preview,
and ``ComposeRunner``. The library depends on ``PodWin.Core`` and on the
YamlDotNet package, which reads the YAML. A plan
reuses Core's reviewed exact-session command builders, so it names the session
and never holds shell text. The runner takes its executor, inspector, gate and
delay as injected ports, so a later adapter changes neither the parser nor the
planner. The subset, the dispositions and the runner's rules are in
`compose-supported-subset.rst <compose-supported-subset.rst>`_,
`compose-compatibility-matrix.rst <compose-compatibility-matrix.rst>`_ and
`compose-runner.rst <compose-runner.rst>`_.

**What stays switched off.** The library is tested, and nothing in the app
reaches it:

.. list-table::
   :header-rows: 1
   :widths: 60 40

   * - Switch
     - Test that holds it
   * - The app, the presentation layer, Core and the MCP server do not
       reference ``PodWin.Compose``. Only the test project does.
     - ``ComposeBoundaryTests``
   * - The Compose page is hidden in every channel, and the page itself is an
       unavailable placeholder.
     - ``StoreReadinessTests.ComposeCapabilityHidesTheDestinationEverywhere``
   * - The runner's default gate denies before any port is called.
     - ``ComposeRunnerTests.DefaultGateDeniesBeforeAnyPortCall``
   * - A parsed document and a plan are never ready to run:
       ``IsExecutionReady`` is always false.
     - ``ComposeParserTests`` and ``ComposePlannerTests``

**What WSLc lacks.** WSLc 3.1.0, the version PodWin is built with, has no
``compose`` command. The command list in `WSLc commands`_ has container, image,
network, registry, settings, system and volume commands and a few shortcuts,
and nothing for Compose (checked on December 23, 2026). A stack would have to be
made of ordinary commands that PodWin sends itself, one container, network or
volume at a time. For PodWin to hand a stack to WSLc instead, a ``compose``
command or SDK type would have to:

- take the exact session name and never use a default session;
- print its plan without changing anything, so that PodWin can show every
  container before anyone confirms;
- report a result for each container in machine-readable form; and
- refuse because of policy as the other commands do, with ``0x8004060C`` and
  ``0x8004060D``.

**How consent would work.** A stack is one decision with many effects, so the
person confirms one plan that shows all of them:

1. One plan. The dialog names the exact session, then every container in start
   order with its image, ports, mounts and the names of its environment
   variables, and every network and volume that would be created. The values of
   variables stay hidden.
2. Every container named. The list never says "and 3 more": it scrolls, and each
   name is the exact name that WSLc would use.
3. One confirmation for that plan and that session. A changed plan, another
   session or a changed file voids it and asks again. The gate approves the plan
   and the session before the inspection and again just before the first
   container is started, as ``ComposeRunner`` already does.
4. A result for each container, not one for the stack: started, started from
   stopped, skipped because it was already running, failed, timed out, canceled
   or not attempted. The run stops at the first failure and has no rollback, so
   the result says which containers were left running. It then says whether the
   list was read again, as every result banner does.

WSLc's answer wins for a stack as it does for one container. A refusal because
of policy ends in the result of that container with the plain message, and the
rest are not attempted. If the organization turned off WSL containers, there is
nothing to confirm.

**What has to exist before code starts.**

- A decision between PodWin's own runner on ordinary commands and a WSLc
  ``compose`` command, if WSLc has one by then. Only the first exists today.
- A production executor and inspector for the runner's ports on the reviewed
  routes. The library has none, and neither may boot a VM or select a default
  session.
- An owner-held exact session that is confirmed Running, and the production
  consent and ownership qualification that ``compose-runner.rst`` names.
- The consent dialog above, with journeys at 200% text and in High Contrast, and
  its strings in all five languages.
- A decision on rollback. The runner has no cleanup port.
- Checks on real x64 and ARM64 PCs, kept apart from the fake journeys.
- In the same change that connects the app: an update of
  ``ComposeBoundaryTests`` and of every statement that says PodWin does not load or run
  Compose files. Those are the README, the *Limits* and the other statements of the user
  guide, and ``docs\distribution\store-listing.md``. The files in ``store-submission`` say
  nothing about Compose today, and they stay that way until a release connects the library.

**What PodWin must not claim.** That it is compatible with Docker Compose, in
full or in part; that it loads, runs or understands a ``compose.yaml`` today;
that it provides a Docker API, a Docker Engine or Kubernetes; that WSLc has a
``compose`` command; or that every Compose key works. The subset in the
compatibility matrix is all that the parser and planner handle. Until a release
connects the library, the README, the user guide and ``store-listing.md`` keep
saying that PodWin does not load or run Compose files.

Provenance and scope
--------------------

The `editable SVG source <images/architecture/linux-container-runtime-architectures-on-windows.svg>`_
is an original vector companion, not a recovered source for the owner's JPG.
Edit its real text, rectangles and paths in a text or SVG editor. Export the
complete 1680 by 1080 canvas to the same-name PNG with a white background;
do not crop lanes, rasterize the source, or add external fonts or images.
Keep the SVG and PNG synchronized. The figure above uses the PNG so GitHub's
reStructuredText renderer does not depend on Mermaid or an SVG editor.

The `owner-supplied conceptual JPG <images/architecture/linux-container-runtime-architectures-on-windows.jpg>`_
is preserved byte for byte at 2752 by 1536 pixels. SHA-256:
``8ae11be08d0dc529f2cd3fb3dca1ad3adff6200b017b6e439af820f8f34c0502``.
It is a documentation illustration, not evidence of third-party endorsement.

Reviewed November 3, 2026 against PodWin main
``cfbddcb84ac2550ec9fad650c2653c711873260d`` and pinned WSL source
``42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0``. Engine startup was also
checked in WSL 3.0.4 source
``ce886386d3093e339593e2729a0721972546fa69``. These are source/documentation
observations, not installed-binary equivalence or runtime qualification.

Diagram source keys resolve to the authoritative references below: W1 =
`WSLc engine`_; W2 = `WSLc control`_ and `WSLc creation`_; W3 =
`WSLc guest channels`_ and `WSLc internal client`_; D1 = `Docker architecture`_;
D2 = `Docker Windows backend`_; D3 = `Docker permissions`_ and
`Docker socket transports`_; P1 = `Podman machines`_; P2 = `Podman remote`_;
R1 = `Rancher Windows`_; R2 = `Rancher engines`_. Competitor references describe
their documented Windows/Linux-backend configurations as reviewed on the date
above, not an installed-version comparison; unspecified transports remain
configuration-dependent.

This standalone guide describes the runtime architecture and trade-offs.
The Direct build now implements SDK ownership of PodWin-owned sessions and
Agent Sandboxes, but native owner-run qualification remains outstanding;
discovery and read-only inventory stay on the CLI lane.
The app provides shared discovery and onboarding guidance. Page-specific
empty states show their own status text and, when applicable, a
**Connect WSLc session** action. They do not contain links to the guide or
troubleshooting pages.

For implemented app workflows and error recovery, see the
`User guide <user-guide.rst>`_ and `Troubleshooting <troubleshooting.rst>`_.

.. _official WSLc setup: https://learn.microsoft.com/windows/wsl/wsl-container
.. _PodWin session UI: https://github.com/swigerb/PodWin/blob/cfbddcb84ac2550ec9fad650c2653c711873260d/src/PodWin.App/MainWindow.xaml#L66-L74
.. _PodWin connection flow: https://github.com/swigerb/PodWin/blob/cfbddcb84ac2550ec9fad650c2653c711873260d/src/PodWin.App/MainWindow.xaml.cs#L65-L141
.. _PodWin adapter: https://github.com/swigerb/PodWin/blob/cfbddcb84ac2550ec9fad650c2653c711873260d/src/PodWin.Core/WslcClient.cs#L17-L27
.. _WSLc engine: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSession.cpp#L769-L797
.. _WSLc control: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/SessionService.cpp#L102-L133
.. _WSLc creation: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/service/exe/WSLCSessionManager.cpp#L340-L354
.. _WSLc guest channels: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCVirtualMachine.cpp#L730-L775
.. _WSLc internal client: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSessionRuntime.cpp#L433-L448
.. _WSLc settings: https://learn.microsoft.com/windows/wsl/wsl-container-settings
.. _WSLc commands: https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/commands/RootCommand.cpp
.. _WSLc lifetime: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSession.cpp#L361-L451
.. _WSLc VM source: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCVirtualMachine.cpp
.. _WSL security: https://wsl.dev/technical-documentation/security/
.. _Docker architecture: https://docs.docker.com/get-started/docker-overview/
.. _Docker Windows backend: https://docs.docker.com/desktop/features/wsl/
.. _Docker permissions: https://docs.docker.com/desktop/setup/install/windows-permission-requirements/
.. _Docker socket transports: https://docs.docker.com/reference/cli/dockerd/#daemon-socket-option
.. _Docker networking: https://docs.docker.com/desktop/features/networking/
.. _Docker idle: https://docs.docker.com/desktop/use-desktop/resource-saver/
.. _Docker file performance: https://docs.docker.com/desktop/features/wsl/best-practices/
.. _Podman machines: https://podman-desktop.io/docs/podman/creating-a-podman-machine
.. _Podman remote: https://docs.podman.io/en/latest/markdown/podman-remote.1.html
.. _Rancher Windows: https://docs.rancherdesktop.io/getting-started/installation/#windows
.. _Rancher engines: https://docs.rancherdesktop.io/ui/preferences/container-engine/general/
