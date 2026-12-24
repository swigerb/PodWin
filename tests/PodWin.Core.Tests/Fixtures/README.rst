Inspect fixture provenance
==========================

EscapedDescendantFixture.canonical.txt is the canonical whole setup region,
including both scripts and every launcher/identity Replace chain.

WSLc 3.1.0 tagged fixtures
---------------------------

The ``info-3.1.0.json``, ``container-inspect-3.1.0.json`` and
``events-3.1.0.json`` fixtures are original synthetic data, not captured output.
They are pinned to the microsoft/WSL tag 3.1.0, commit
``abb47e97b490c78ceefb931a824c52c3d0a47fb7``. They represent the additive
``RestartCount`` field described by microsoft/WSL PR 42071 and the image-event
``status`` and ``id`` fields described by PR 42116. A tag reference is not proof
of installed-binary equivalence.

The ``events-image-3.1.0.json`` fixture is original synthetic NDJSON with one line for
each image action that Docker documents (``pull``, ``tag``, ``push``, ``save``,
``load``, ``import``, ``untag``, ``delete``) and for ``prune``, which has an empty
actor ID and no ``id`` field. The shapes follow the same 3.1.0 tag. It was checked on
December 23, 2026 in the public source, without running WSLc:

* https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/DockerEventTracker.cpp#L183-L186
  routes every event of type ``image`` to ``OnImageEvent`` with the Docker action
  unchanged. There is no list of image actions. Lines 310-343 parse the actor; a
  missing ``Actor.ID`` is accepted only for ``prune`` (line 337).
* https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCSession.cpp#L2714-L2718
  records the event as ``("image", Action, ImageId, Attributes, TimeNano)``, and line 527
  registers the handler.
* https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/services/SessionService.cpp#L61-L89
  writes ``status`` for container and image events and ``id`` only when the actor ID is
  not empty. https://github.com/microsoft/WSL/blob/3.1.0/src/windows/inc/wslc_schema.h#L399-L414
  always writes ``Actor.ID`` and ``Attributes``, so ``prune`` arrives with ``"ID":""``.

PodWin's event reader has no list of known kinds: ``Type`` and ``Action`` are open
strings, so image events and kinds that do not exist yet are shown as they arrive.

WSLc 3.0.5 tagged fixtures
-------------------------

The ``*-3.0.5.json`` fixtures are original synthetic data, not captured WSLc
output. Identifiers, names, addresses, paths, timestamps, environment values,
and metrics are invented. The ``exec_create``, ``exec_start``, and ``exec_die``
events and each 64-bit ``timeNano`` value exercise open event actions and
numeric precision without representing a live container.

These fixtures are pinned to the microsoft/WSL 3.0.5 release tag, commit
``e7ef9a88db1e5e5745ed93bdce3eb9d8ee5f8aee``. The tag files cited here
establish the synthetic wire shapes; they are not proof of installed-binary
equivalence.

* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/SessionTasks.cpp#L128-L169
  supplies the discovery object and session identity rows.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/ContainerTasks.cpp#L378-L418
  and https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/ImageTasks.cpp#L199-L235
  supply container and image list rows.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/inc/wslc_schema.h#L23-L196
  supplies container inspect and the 3.0.5 host and endpoint additions.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/ImageTasks.cpp#L420-L442
  supplies image inspect framing.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/VolumeTasks.cpp#L171-L228
  supplies volume list and inspect framing.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/NetworkTasks.cpp#L183-L245
  supplies network list and inspect framing. The tag's
  https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/commands/NetworkInspectCommand.cpp#L29-L48
  accepts a full ID or a name, both represented by the tagged fixture tests.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/ContainerTasks.cpp#L771-L846
  supplies finite stats NDJSON.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/services/SessionService.cpp#L61-L76
  and https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslcsession/DockerEventTracker.cpp#L172-L219
  supply event fields and the additional exec actions.

image-inspect.json is original synthetic data, not captured runtime output.
Identifiers, metadata, and environment values are invented/redacted; no secrets
or real inspect payloads are present. Future* fields exercise extension retention.

Contract reference: microsoft/WSL commit
42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0, retrieved November 3, 2026:

* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/inc/wslc_schema.h#L198-L239
  defines InspectImage, ImageConfig, ImageRootFS and nullable optional members.
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/ImageTasks.cpp#L420-L443
  emits an array and a nonzero exit when any requested image is missing.

PodWin requests one image per call and requires exactly one result, all
nonoptional fields and correct wire types. Optional fields may be absent or null.
Unknown fields are retained at each modeled level, in memory only. This source
pin is a schema reference, not proof of equivalence to any installed binary.

container-inspect.json is original synthetic 3.0.5-shaped data, not captured
output.
Names, paths, documentation-range addresses, environment values and health
output are invented/redacted. Future* fields test retention at every modeled
object level; no real environment, secrets, or inspect data are included.

Container contract references at the original source pin
42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0, retrieved November 3, 2026:

* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/inc/wslc_schema.h#L23-L196
  defines InspectContainer and its nested objects. All top-level fields are
  required except SizeRw and SizeRootFs, which may be omitted or null.
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/ContainerTasks.cpp#L301-L329
  emits an array and a nonzero exit if any requested container is missing.

The release tag retains the 3.0.5-only host and endpoint fields represented by
this fixture:

* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/inc/wslc_schema.h#L82-L101
  adds RestartPolicy, CapAdd and CapDrop to InspectHostConfig.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/inc/wslc_schema.h#L130-L135
  adds IPv6Address to the endpoint IPAM configuration.
* https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/tasks/ContainerTasks.cpp#L301-L329
  emits the inspect array and preserves the failure behavior.

container-inspect-3.0.4.json is original synthetic data derived from the 3.0.4
source schema, not captured output. It omits RestartPolicy, CapAdd, CapDrop and
the endpoint IPAM IPv6Address because that release does not serialize them.
Identifiers, paths and addresses are invented.

container-inspect-3.0.5-26300.json is sanitized output captured from WSLc 3.0.5
on x64 Windows build 26300. It retains the reported loopback binding
``127.0.0.1:18123`` for ``80/tcp`` and only the default container ``PATH``.
Container identifiers and timestamps are retained; no secrets or other
environment values are included. This fixture verifies the installed 3.0.5
wire shape separately from the source-derived ``*-3.0.5.json`` fixtures.

These references are pinned to the microsoft/WSL 3.0.4 release tag, commit
``ce886386d3093e339593e2729a0721972546fa69``.

* https://github.com/microsoft/WSL/blob/3.0.4/src/windows/inc/wslc_schema.h#L82-L89
  defines the four-member InspectHostConfig shape in 3.0.4.
* https://github.com/microsoft/WSL/blob/3.0.4/src/windows/inc/wslc_schema.h#L23-L184
  defines the remaining container and endpoint inspect members, including the
  IPAM configuration without IPv6Address.
* https://github.com/microsoft/WSL/blob/3.0.4/src/windows/wslc/tasks/ContainerTasks.cpp#L289-L317
  emits the inspect array and a nonzero exit for a missing requested container.

PodWin requests one container by exact session, requires exactly one result,
and discards even valid partial stdout on nonzero exit. Sizes are optional:
the adapter does not request --size or invent a measurement when omitted.
Known nested members are typed and validated; unknown fields survive in memory
at every modeled object level. This CLI read contract does not add SDK support,
restart-policy mutation, network inventory, or Docker API compatibility.

Volume contracts (issue #27, first slice)
----------------------------------------

volume-list.json and volume-inspect.json are original synthetic fixtures.
They contain no captured runtime data. At the same source pin, VolumeTasks.cpp
ToVolumeOutput/FormatVolumeOutput emits all-string NDJSON list rows, including
literal N/A usage fields; InspectVolumes emits an array and a nonzero exit if
any target is missing. wslc_schema.h InspectVolume defines nullable optional
Options/Labels and omitted driver Status. PodWin preserves unknown fields,
requires exactly one inspect result, and rejects nonzero partial output.

* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/VolumeTasks.cpp
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/inc/wslc_schema.h

November 3, 2026: installed C:\Program Files\WSL\wslc.exe --version reported
3.0.4.0; volume/network list/inspect --help all exited 0 and confirmed JSON
format options and global --session. Probes used ProcessStartInfo.ArgumentList,
concurrent output drains and a 10-second bound. No connecting list/inspect was
invoked. NDJSON/array framing and fields are source-confirmed, not live observed
or proven equivalent to that binary. Callers must obtain connection consent
before these reads; navigation/background refresh must not invoke them.
Network contracts (issue #27, second slice)
-----------------------------------------

network-list.json and network-inspect.json are original synthetic data. Addresses
use documentation ranges; no installed inventory/inspect payload was collected.
NetworkTasks.cpp ToNetworkOutput/FormatNetworkOutput emits all-string NDJSON
rows (including lowercase string booleans); --no-trunc retains the complete ID.
InspectNetworks emits an array and exits nonzero for missing targets.
wslc_schema.h Network/IPAM/IPAMConfig/NetworkContainer define the typed nested
contract; IPAM.Config may be absent/null, Gateway/IPRange may be omitted, and
Status is arbitrary JSON. Unknown fields survive at every modeled object level.

* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/NetworkTasks.cpp
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/NetworkModel.h
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/inc/wslc_schema.h

CLI list/inspect and these wire fields were also checked in version-aligned
3.0.3 source (15ea3b3846c5f18318722d1381186b2ff6ed72eb) and 3.0.4 source
(ce886386d3093e339593e2729a0721972546fa69), same paths, November 3, 2026.
Those versions select inspect targets by name; PodWin does not promise ID
selection. This is source-backed framing, not installed-output equivalence.
The installed-help observation above is retained provenance, not rerun here.
NetworkInventory/NetworkInspect are explicit CLI capabilities requiring reviewed
client/OS/architecture/channel gates before invocation. SDK package/runtime gates
are independent: SdkNetworkInventory stays unavailable because PodWin reads networks with the client.
No SDK APIs, dependency, live probe, ownership, or automatic connection is added.

Telemetry contracts (issue #28, contract-first slice)
---------------------------------------------------

stats-samples.json and events.json are original synthetic NDJSON, not runtime
captures. The same pin was retrieved November 3, 2026:

* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/ContainerStatsCommand.cpp#L27-L53
  performs one stats fetch/print, with no follow/no-stream option or repeat loop.
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/ContainerTasks.cpp#L80-L155
  defines formatted string metrics and numeric unsigned PIDs, not raw counters.
  Lines 771-854 collect samples once and emit compact JSON rows; CommonTasks.cpp
  lines 51-59 print each row with a newline. Stats are finite NDJSON snapshots.
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/SessionService.cpp#L61-L89
  defines event JSON including lowercase scope/time/timeNano and legacy aliases.
  Lines 258-296 read/flush one event per line and propagate abnormal termination.
* https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/inc/wslc_schema.h#L398-L414
  defines Actor.ID/Attributes. Type/Action remain open strings; synthetic network,
  volume and future-kind rows test openness, not an installed capability list.

Required fields/types and duplicates are checked; unknown root/actor fields
survive in memory only. Percentages/units stay strings, not invented chart
counters; nanoseconds retain signed 64-bit precision. Never persist live data.

The production Core adapter's argv/framing was rechecked November 8, 2026 in
version-aligned 3.0.3 (15ea3b3846c5f18318722d1381186b2ff6ed72eb) and 3.0.4
(ce886386d3093e339593e2729a0721972546fa69) source, at these same paths:

* ``commands/ContainerStatsCommand.cpp`` accepts ``--no-trunc`` and ``--format``;
  execution still performs one fetch/print, with no follow flag or loop.
* ``tasks/ContainerTasks.cpp`` ``FormatContainerStatsOutput`` selects running
  containers when neither targets nor ``--all`` are specified, collects once,
  and emits compact JSON rows. Concurrently vanished containers may be omitted
  by WSLc; this snapshot is not an atomic inventory or deletion-safety proof.
* ``commands/SystemEventsCommand.cpp`` resolves the session and streams events;
  ``services/SessionService.cpp`` ``FormatEventJson``/``StreamEvents`` preserve
  the modeled fields, emit/flush one row per line and propagate abnormal end.

No installed WSLc state was queried. This qualifies the reviewed source contract,
not equivalence to installed runtime output.

The pull-based event reader bounds each line (65,536 characters including CR),
retains no history, accepts LF/CRLF/final unterminated records and ignores blank
lines. Events are provisional until EOF AND successful process exit; nonzero
exit, malformed/oversized records and cancellation throw instead of completing.

``WslcProcessStreamReader`` now owns the CLI child, drains stderr without
retaining text, and bounds cleanup waits. ``OwnedRuntimeTelemetry`` binds the
typed parsers to reviewed exact-session commands, readiness and specific read
consent, and a retained Running owner's helper lease. Tests exercise that real
adapter with fake owners and harmless children, including cancellation,
early disposal, owner loss, malformed output and unsuccessful exit. A stats snapshot
that runs past its limit (30 seconds, on an injected clock in the tests) is stopped
and fails with a timeout.

Remaining: inventory refresh scheduling and owner-run native/real-runtime
acceptance. Live usage (#342) repeats the stats snapshot on a timer, but only in
the resource usage dialog after its own consent. No automatic navigation/background
read or SDK change is included. Source framing is not installed-runtime
equivalence; issue #28 remains open.
