Structured create/run previews
==============================

Scope and completion
--------------------

The Core model, validation, and exact-session command preview cover the live
(uncommented) allowlisted 3.0.3/3.0.4 create/run command tables. Every option
is represented directly or by an explicit structured equivalent (network
aliases on attachments, volume/tmpfs via mount records). Model fields the
allowlisted CLI cannot express (restart policy, privileged, capability add/drop,
and an exec-form health command) fail closed. There is no Docker API,
Kubernetes, or full Compose compatibility claim.

``ContainerRunConfiguration`` is the Core input contract for the Create/Run UI
and Compose planner. Construct it with object initializers and
structured option lists, never CLI fragments. Call
``ContainerRunCommandBuilder.BuildPreview(configuration, session, capabilities,
mode)``. ``Errors`` contains stable CLR property paths, including zero-based
indices (for example ``Mounts[0].TmpfsSizeBytes``), suitable for field bindings.
Errors never echo supplied values. Any error makes ``CliArguments`` null.
An empty error list yields a read-only argv snapshot, not an execution permit: it
does not prove session existence, ownership, image availability, or permission.
``Image`` accepts a conservative reference subset: lowercase paths, an optional
registry with an optional port, a tag, and a ``sha256`` digest. IPv6 registries and
other digest algorithms are not supported. Environment entries need a portable
name and an explicit value (empty is allowed); host-variable inheritance is
rejected, and repeated entries keep their order, including duplicates.

Previews and configurations can contain secrets. Keep them in memory only:
do not log, persist, export, or put serialized configurations in diagnostics.
Tests serialize synthetic data only to prove the structured contract round-trips.
Execution requires specific consent and a held, validated SDK owner, with exact
session selection before the subcommand. Never join argv into shell text.
The reviewed client, installed runtime, SDK, OS, architecture, and channel gates
are independent. A successful preview does not qualify SDK field parity.

Ordinary Run admission composes ``BuildPreview``, preserves all of its errors, and
requires an observed WSLc client 3.0.3 or later. The production flow turns that
validated plan into an SDK-owned operation only after specific consent and
exact-session revalidation. The runtime capability gate requires a recognized x64 or
Arm64 architecture, a Direct or Store channel, Windows 11 build 26100 or later, exact
SDK 3.1.0, and an installed WSLc runtime at version 3.0.3 or later. On Windows builds
26100 and 26200, that gate requires installed runtime 3.0.5 or later. Newer client and
Windows versions do not block this policy check. A capability refusal produces
``CapabilityUnavailable`` before any native create call.

Ordinary Run review
-------------------

The Run review creates and starts one container from an image that is already in the
selected session. PodWin never downloads images for Run, and never deletes or retries
after a failure; a container that was created but could not start is left in place and
its ID is shown. V1 accepts a container name, one argv element per line, and at most one
TCP port bound to ``127.0.0.1``. The adapter uses bridged networking, discards command
output, does not enable stdin or TTY, and supplies no volumes, mounts, named volumes,
GPU access, privileges, or environment variables. When the operation is lost, the
outcome is reported as unknown.

Mounts
------

``ContainerMountKind`` distinguishes bind, named volume, anonymous volume, and
tmpfs. Named volumes use at least two ASCII letters, digits, underscores, periods,
or hyphens, starting with a letter or digit. Anonymous volumes and tmpfs require
an empty ``Source``; all mounts require a unique absolute canonical Linux target.
Tmpfs accepts nonnegative
``TmpfsSizeBytes`` and unsigned numeric ``TmpfsMode`` (formatted as octal).
Zero requests runtime defaults, not a literal zero-sized filesystem or mode 000.
``ReadOnly`` is a request, not proof of isolation. Bind ``BindRecursive="enabled"``
expresses the only supported recursive behavior.

Explicit propagation, nonrecursive behavior, copy suppression (even false),
volume driver/labels/options, and consistency produce field errors, never silent
drops. Those options are parsed but rejected by WSLc's mount transport.
Inline named-volume creation options are not the separate volume-create API.
Preview does not probe paths, create sources, or create volumes.

Absolute Windows bind/file paths support drive roots (mounts only), forward
slashes (also between UNC server, share, and file), and UNC shares. Relative,
device/extended namespace (``\\.\`` and ``\\?\``), alternate-stream, wildcard,
reserved DOS device names (with or without an extension, such as ``NUL.cid``),
empty/dot/parent segments and trailing dot/space forms fail closed rather than
being resolved against an implicit host working directory. Controls and unpaired
surrogates are rejected; spaces inside segments and Unicode paths stay literal
and are never normalized.
File paths require a file component. The same rules apply to environment files
and the CID-file. A UNC path can reach a remote host when the CLI opens or creates
it, so execution consent must show the exact path. Linux targets may contain
literal quotes, commas, equals signs, colons, or backslashes; CSV encoding
preserves complete key/value fields for ``--mount``. Targets remain canonical and
unique, including root. The preview accepts ``/`` syntactically, but the
reference engine rejects it as a mount destination and as a tmpfs destination
(``linuxValidateNotRoot`` and its mount call in `Moby v28.0.0, commit af898abe
<https://github.com/moby/moby/blob/af898abe44662d9554fb15ee4d4a7307f1b8e315/volume/mounts/linux_parser.go#L25-L53>`_,
and the tmpfs call at `line 491
<https://github.com/moby/moby/blob/af898abe44662d9554fb15ee4d4a7307f1b8e315/volume/mounts/linux_parser.go#L491>`_).
Neither syntax acceptance nor read-only verifies host path access/isolation.

Bind ``CreateSourceIfMissing`` explicitly selects ``--volume`` semantics instead
of ``--mount`` (which requires an existing source). That grammar carries only the
source, target, and a read-only/read-write mode, so combining it with
``BindRecursive`` is a field error, not a silent drop. Execution must obtain consent
for possible host directory creation. ``TmpfsOptions`` carries explicit option
tokens for the ``--tmpfs`` form (for example ro, noexec, uid=1000); token order is
preserved and the runtime validates Linux option availability. Do not combine
tokens with structured size/mode/ReadOnly. The colon-delimited volume/tmpfs forms
reject colons in targets; use structured mounts for such targets instead.

Additional run options
----------------------

The model also carries hostname/domainname, repeated DNS addresses, DNS search
domains/options, a primary static IPv4 address (exactly one user-defined network),
interactive stdin, TTY, publish-all, pull policy, a Windows container-ID output
file, shared-memory bytes, stop signal (1-31), stop timeout (-1 or nonnegative
seconds), and structured resource limits (-1 means unlimited). Null overrides
inherit runtime defaults. Lists retain order; duplicate ulimit names are rejected.
Ulimit names are limited to a reviewed Linux allowlist; that is a Core-side
restriction, stricter than the CLI. DNS addresses are canonical IPv4/IPv6
literals without scope IDs.
Port mappings need an explicit canonical host address (no address is inferred from
host settings), IPv4 or IPv6 (bracketed only in argv), and may use ascending
inclusive ranges with matching host/container counts; a null host port requests
ephemeral ports for the entire container range.
``NetworkContainerId`` explicitly selects an existing container's network
namespace instead of ``Networks``. Core rejects it with networks, hostname, DNS
servers, a static IP, explicit ports, or publish-all. The reference engine rejects
hostname and DNS-server overrides in container network mode and refuses published
ports (``validateNetContainerMode`` in `Moby v28.0.0, commit af898abe
<https://github.com/moby/moby/blob/af898abe44662d9554fb15ee4d4a7307f1b8e315/runconfig/hostconfig.go#L9-L38>`_).
Publish-all can add the image's exposed ports, which Core cannot see. A target
named ``host`` remains a container name (``container:host``), not host networking;
the reference parser recognizes container targets by the ``container:`` prefix
(``containerID`` in `Moby v28.0.0, commit af898abe
<https://github.com/moby/moby/blob/af898abe44662d9554fb15ee4d4a7307f1b8e315/api/types/container/hostconfig.go#L488-L493>`_).
Preview does not resolve or verify that target.
Publish-all uses runtime binding defaults and requires explicit exposure consent
before execution. Pull can download images; CID-file can write a host file, and the
CLI fails the run if that file already exists. TTY preview does not qualify an SDK
terminal or a production console broker.

Health ``Command`` remains an explicitly unsupported exec-form vector.
``ShellCommand`` deliberately requests WSLc's shell health-check semantics;
it is one literal ``--health-cmd`` argument, never inferred by joining argv.
Neither it nor timing overrides can be combined with ``Disable``.
Restart policies, privileged, and capability add/drop requests fail explicitly,
because PodWin does not map them. The WSLc client has ``--restart``,
``--cap-add`` and ``--cap-drop`` on ``run`` and ``create`` from 3.0.5 on. 3.0.3
and 3.0.4 do not have them, and none of 3.0.3 to 3.1.0 has ``--privileged``.

SDK mapping is not CLI mapping
------------------------------

SDK 3.1.0 ContainerSettings has image/name, auto-remove/GPU, a privileged flag,
hostname/domainname, bridged or no networking, named networks with aliases,
capability additions and drops, port mappings and bind/named volumes. It has no
restart policy, health check, entrypoint, user, label or CPU/memory setting. The
privileged flag is not reachable through the allowlisted CLI, so Core still
rejects it. ProcessSettings has command argv, working directory, environment map,
stdin and output mode. A future executor must reject or explicitly translate
every other field through reviewed exact-session CLI support under a held owner.
In particular, never silently drop entrypoint, user, labels, CPU/memory, DNS,
named networks/aliases/static IP, anonymous/tmpfs, health, TTY, pull/CID-file,
shared memory, stop settings or ulimits. Environment files require explicit
resolution; duplicate environment entries must not disappear into an SDK map.
WSLc reads environment files before explicit entries, irrespective of flag order;
bare keys in a file can import host values. Preview never opens files. Execution
must enforce file-content policy, explicit resolution/precedence, and exposure
consent before passing environment files to the CLI.
This Core preview does not add an execution adapter.

Construction example (synthetic values only)::

    var configuration = new ContainerRunConfiguration
    {
        Image = "alpine",
        Command = ["/bin/echo", "literal argument"],
        Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }],
        Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsSizeBytes = 1048576 }]
    };

Bind errors using ``error.Field``, not localized message matching. Multiple
errors may refer to a field; top-level list paths indicate missing lists or
capability failures. Invalid data never produces partially executable argv.
Default empty lists mean no override, not null; optional nullable scalars omit
their flag. Entrypoint null inherits, an empty vector explicitly clears, and a
single element overrides; multiple elements fail because CLI accepts only one
executable. No implicit host environment import or shell tokenization occurs.

Evidence
--------

Source reviewed at Microsoft WSL commits
``42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0``,
``15ea3b3846c5f18318722d1381186b2ff6ed72eb`` (3.0.3), and
``ce886386d3093e339593e2729a0721972546fa69`` (3.0.4):
``src/windows/common/MountSpecParsing.cpp`` (field support table,
``ParseDockerMountString``, ``ValidateMountSpec``, ``FormatTmpfsOptions``);
``src/windows/wslc/commands/Container{Create,Run}Command.cpp``;
``src/windows/wslc/tasks/ContainerTasks.cpp``; ``arguments/SpecParsing.cpp``
(signal, pull, ulimit conversions), ``arguments/ArgumentDefinitions.h``, and
``src/windows/wslc/services/ContainerService.cpp`` (option translation);
``src/windows/WslcSDK/winrt/wslcsdk.idl`` at the 3.0.3 tag. The SDK 3.1.0 settings
come from the ``Microsoft.WSL.Containers`` 3.1.0 package. The ``--restart``,
``--cap-add`` and ``--cap-drop`` options come from ``Container{Create,Run}Command.cpp``,
``ContainerTasks.cpp`` and ``arguments/ArgumentDefinitions.h`` at the WSL 3.0.5 tag
(``e7ef9a88db1e5e5745ed93bdce3eb9d8ee5f8aee``) and the 3.1.0 tag
(``abb47e97b490c78ceefb931a824c52c3d0a47fb7``). Those files have none of the three at
3.0.3 or 3.0.4, and no tag from 3.0.3 to 3.1.0 defines ``--privileged``.
Port range/IPv6 syntax comes from
``src/windows/common/wslc/models/ContainerModel.{h,cpp}``; ``--mount`` field
quoting comes from ``SplitCsvFields`` in ``src/shared/inc/stringshared.h``; and the
``container:<id>`` network mode comes from
``src/windows/wslcsession/WSLCContainer.cpp``. Each is present at both 3.0.x pins.
These are source contracts, not
live-runtime or native ARM64 verification. No real WSL/WSLc operation is tested.
