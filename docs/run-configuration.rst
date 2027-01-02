Structured create/run previews
==============================

Scope and completion
--------------------

The Core model, validation, and exact-session command preview cover the live
(uncommented) allowlisted 3.0.3/3.0.4 create/run command tables. Every option
is represented directly or by an explicit structured equivalent (network
aliases on attachments, volume/tmpfs via mount records). Model fields the
allowlisted CLI cannot express (privileged, capability add/drop, and an exec-form
health command) fail closed. A restart policy is expressed as ``--restart``
and is refused unless the WSLc client and the installed runtime are 3.1.0 or
later. There is no Docker API, Kubernetes, or full Compose compatibility claim.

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
validated plan into an operation under the held SDK owner, through the SDK or, for a
restart policy, through the WSLc command line, only after specific consent and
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
its ID is shown. The form takes a container name, one argv element per line, and up to ten
TCP ports bound to ``127.0.0.1``. Groups that stay closed until they are opened add a
working directory, up to 50 environment values, up to ten Windows folders and named
volumes, and a restart policy, and a preset can fill them in. The adapter uses bridged
networking, discards command output, does not enable stdin or TTY, and supplies no GPU
access or privileges. Nothing is dropped silently: a combination that the chosen route
can't carry is refused beside its field. When the operation is lost, the outcome is
reported as unknown.

Filling in the form from a docker run command
---------------------------------------------

``DockerRunCommand.Parse`` turns a pasted command into ``RunFormValues`` and a list of notes.
It is pure: no shell, no variable, no file, no process and no log. ``DockerRunCommandText``
splits the text the way Bash, PowerShell or the command prompt would, and
``DockerRunCommandReader`` knows the options of ``docker run`` and which of them take a value.
An option that the form lacks becomes a note with its name, never with its value. An unknown
option without ``=`` refuses the whole command, because nothing says whether the next word is
its value or the image. When Docker adds an option, add it to the list in the reader.

How a Run reaches WSLc
----------------------

One function chooses the route from the whole request. The SDK route is the default. A
restart policy takes the WSLc command line route, because the SDK has no restart policy
setting, and that route needs WSLc 3.1.0 on the client and on the installed runtime.
Without them the restart policy is refused beside its field, and the SDK route never stands
in for it. The command line route creates the container with ``--pull never``, and the SDK
then opens the container by its ID to start and watch it, as on the SDK route.

.. list-table::
   :header-rows: 1
   :widths: 20 40 40

   * - Field
     - SDK route
     - Command line route
   * - Name, arguments
     - ``ContainerSettings`` name, and the first process command line, which is set only
       when there are arguments
     - ``--name`` and the arguments after the image
   * - Ports (up to 10)
     - ``PortMappings``: TCP, host address ``127.0.0.1``
     - One ``--publish`` for each port
   * - Working directory
     - First process working directory, set only when it is not empty
     - ``--workdir``
   * - Environment values (up to 50)
     - First process environment map
     - ``--env-file`` with a private file, so no value is on the command line
   * - Windows folders (up to 10 with volumes)
     - ``Volumes``
     - ``--mount`` for a bind mount, which needs the folder to exist
   * - Volumes
     - ``NamedVolumes``
     - ``--mount`` for a named volume
   * - Restart policy
     - Not carried, so this route is never chosen for one
     - ``--restart``

The first process's environment values and working directory leave the image's own entry
point and command alone. In WSLc 3.1.0, ``WSLCContainer.cpp`` copies the first process's
command line into the create request only when it has an element (lines 2825 to 2828), and
copies an entry point only when the options have one (lines 2830 to 2833), which the SDK
never sets. It sets the environment on its own (line 2835) and the working directory on its
own (lines 2850 to 2853). ``ProcessSettings.cpp`` passes a command line on only when it has an
element (lines 139 to 149), and a working directory only when it is not empty (lines 134 to
137). PodWin therefore sends a first process with no command line when it has only values or a
working directory, and the image keeps its entry point and command. Arguments replace the
image's command, as they always did.

A Run with no arguments, no values and no working directory sends no first process at all.
The SDK's ``Container.InitProcess`` throws for a container that was made without one
(``Container.cpp``), so PodWin never asks it for the exit code of such a container. When
that container exits within the observation window, which an image without a command does at
once, PodWin reads the code from the container's inspect after it has read the list. If that
read fails, the result says that it exited, without a code, and not that its state is unknown. A
container that the command line route created is opened with a first process, and its exit
code is read as before.

Environment values and secrets
------------------------------

A name starts with a letter or an underscore and holds letters, digits and underscores. A
value has at most 32768 characters, no null character and no Ctrl+Z character (U+001A).
WSLc reads an environment file in text mode, where that character ends the file, so a value
with it would be cut and every value after it dropped without an error. Both routes refuse
such a value beside its field, so it stays valid when a restart policy is chosen later. A
name that contains PASSWORD,
SECRET, TOKEN, KEY or CREDENTIAL starts hidden until the person chooses, and a hidden value
is typed in a password box. ``RunSecretText`` carries every value: its ``ToString`` is
``(hidden)``, its hash code is its length, and a serializer finds no property with the text.
``Reveal`` is called only where the SDK map, the private file or the review of a visible
value is built, and a test lists the callers. The review shows ``NAME: hidden`` for a hidden
value and ``NAME=value`` for a visible one.

No value is put in a message, a log, an exception, a command line or a preset. Tests type a
marker value and search the review, every message, the preset file, every ``ToString``, the
exception and the result of each failure path, and the command line arguments. The native Run
journey also searches the UI Automation text of the window. The command line route writes
the values to a new file in a private folder that only the current user can read, with a
protected ACL, no link and no other identity. The file is made with ``CreateNew``, deleted
when the command returns in every outcome, and swept at the next start if PodWin was killed
in between. A value that has a line break can't be written to that file, so the restart
policy refuses it beside its field. A failure to read the file could echo a line of it, so
PodWin takes the values and the arguments out of WSLc's own text before it keeps any of it.

Windows folders and volumes
---------------------------

A Windows folder is shared only after these checks, which run when the folder is typed or
chosen, again when **Review** is chosen, and again by the Run right before the container is
created, because a folder can change after the review. A check that fails is shown beside
the field and refuses the Run.

* The path is a full path on a local drive, with no reserved name or character that a path
  can't hold.
* It is not a network or device path (``\\server``, ``\\.\``, ``\\?\``, also with forward
  slashes), and not on a mapped network drive. The drive type comes from the drive letter,
  so a lost share can't hang the check.
* It is not a whole drive.
* No part of the path is a symbolic link or a junction. Other reparse points, such as cloud
  placeholders, are not treated as links.
* It exists and can be listed.
* Windows says where it really is. Windows names one folder in more than one way: the long
  name, a short (8.3) name such as ``PODWIN~2``, another letter case, a drive from ``subst``.
  PodWin opens the folder, which reads nothing in it, and asks Windows for its real path
  (``GetFinalPathNameByHandle``, after the link checks). A folder that Windows can't place
  is refused with its own message, never shared as it was typed.
* It is not the Windows folder, PodWin's own storage, or a folder that holds one of them,
  such as the user's profile folder. This is decided on real paths, not on text: PodWin
  places each protected folder the same way and compares the two real paths. A protected
  folder that does not exist yet is placed through the nearest folder above it that exists. So
  a short name, a substituted drive, another letter case and a separator at the end all reach
  the same answer as the long name.

The check never creates or changes anything in the folder. It opens the folder only to ask
Windows for its real path. The real path is what the review shows and what WSLc gets. The Run
asks again right before it creates the container, and refuses to run when the folder is no
longer fine, or when Windows now gives another path than the review showed.

The container path is an absolute Linux path, not ``/``, and each path is used once.
One trailing slash is removed before validation and review; ``/data`` and ``/data/`` are the
same path, and repeated trailing slashes are refused. A folder
starts read-only, except the data folder of a starter that can't run without changing it
(``writable`` in ``safe-starters.json``). The review warns that the container can read the folders that are
read-only, and that it can read, change and delete files in a folder that is read-write. A
named volume is chosen from the Volumes list, which has to be current, so a name that is not
in it is refused. The length of the command line is not checked before WSLc is called.

Host ports
----------

PodWin reads which TCP ports are in use from Windows, with the listeners and the connections
that the system reports. For a port that this list doesn't show, it tries to bind the port
on ``127.0.0.1`` and closes the socket at once. It never listens, so no program can connect
to it. A port is tried once for each read of the list, and the answer is kept until the next
read, so typing in another field of the form never tries a port again. The list is read
again when a host port is edited, when **Review** is chosen and right before the container
is created. A port that the bind finds taken is in use. A port that Windows refuses the bind
for ("access denied") is one that Windows doesn't let PodWin use: it is in a range that
Windows reserves, as it does for Hyper-V and WSL, or another program or account holds it
exclusively. The bind can't tell the two apart, so the form says "reserved or held by
another program", with the number of the port, instead of calling it in use. A read that
fails is an unknown list, not an empty one, so the form says that it can't tell, and a port
that could not be tried is never called free. A host port that is in use, that Windows
doesn't let PodWin use, or that another row already uses, is refused. The Run stops with
nothing changed when a published port is no longer free. ``HostPortSnapshot.StateOf`` gives
the answer for one port, and ``HostPortSnapshot.Choose`` finds the next free port above a
preferred one with it, so a caller can suggest a port: a port that Windows doesn't let
PodWin use, or that could not be tried, is never free.

Run presets
-----------

A preset is the content of the form under a name. ``run-presets.json`` is one file beside
``settings.json`` with its own schema version. It holds up to 50 presets with unique names of
1 to 64 characters, and is limited in size. A save writes a staging file and replaces the
file atomically. A damaged or newer file is kept as it is and reported, never replaced, and
only **Start a new list** moves it aside. A hidden value is left out unless **Also save
hidden values** is chosen. Then ``EncryptedValue`` holds it, encrypted with Windows data
protection (DPAPI) for the current user, which doesn't protect it from programs that run as
that user. Schema version 1, before PodWin 2.1.0, held it as plain text in ``Value``. Version 2
reads such a file and encrypts it on the next save, and an older PodWin reports a version 2
file as newer and leaves it alone. A value that can't be decrypted is named and asked for
again, and its encrypted text stays in the file until the preset is replaced. The list in
memory holds exactly what the file holds, so a preset that is applied in the form where it was
saved gives the same result as after a restart: the hidden value is not handed to the store
and does not come back. A preset that leaves a hidden value out is applied with that value
required, so **Review** stays off until it is entered. Applying a preset fills in the form and
runs nothing. A preset with a line break in an argument, or with more ports, values or folders
than the form holds, is refused as a whole.

Filling in the form from code
-----------------------------

``ContainerRunViewModel.Apply`` takes ``RunFormValues`` and fills in the form without
validating or running anything, and ``GetValues`` returns what the form holds. A value can be
required, so that **Review** stays off and the problem names it, and it can carry a license
that must be accepted before the Run. A caller that suggests ports uses
``HostPortSnapshot.Choose`` with the ports that the form already holds.

Mounts
------

``ContainerMountKind`` distinguishes bind, named volume, anonymous volume, and
tmpfs. Named volumes use at least two ASCII letters, digits, underscores, periods,
or hyphens, starting with a letter or digit. Anonymous volumes and tmpfs require
an empty ``Source``; all mounts require a unique absolute canonical Linux target other than
``/``. One trailing slash is removed before validation and argument construction; repeated
trailing slashes are refused.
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
unique. The preview refuses ``/``, as does the
reference engine for a mount destination and a tmpfs destination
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
Privileged and capability add/drop requests fail explicitly, because PodWin does not map
them. A restart policy is mapped to ``--restart``, and it is refused unless the WSLc client
and the installed runtime are both 3.1.0 or later, the version that PodWin was reviewed
against for it (``OrdinaryRunRouter.CliRouteMinimumVersion``). The WSLc client has
``--restart``, ``--cap-add`` and ``--cap-drop`` on ``run`` and ``create`` from 3.0.5 on.
3.0.3 and 3.0.4 do not have them, and none of 3.0.3 to 3.1.0 has ``--privileged``.

SDK mapping is not CLI mapping
------------------------------

SDK 3.1.0 ContainerSettings has image/name, auto-remove/GPU, a privileged flag,
hostname/domainname, bridged or no networking, named networks with aliases,
capability additions and drops, port mappings and bind/named volumes. It has no
restart policy, health check, entrypoint, user, label or CPU/memory setting. The
privileged flag is not reachable through the allowlisted CLI, so Core still
rejects it. ProcessSettings has command argv, working directory, environment map,
stdin and output mode. The ordinary Run translates the fields of its form as
`How a Run reaches WSLc`_ shows. Any other executor must reject or explicitly translate
every other field through reviewed exact-session CLI support under a held owner.
In particular, never silently drop entrypoint, user, labels, CPU/memory, DNS,
named networks/aliases/static IP, anonymous/tmpfs, health, TTY, pull/CID-file,
shared memory, stop settings or ulimits. Environment files require explicit
resolution; duplicate environment entries must not disappear into an SDK map.
WSLc reads environment files before explicit entries, irrespective of flag order;
bare keys in a file can import host values. Preview never opens files. Execution
must enforce file-content policy, explicit resolution/precedence, and exposure
consent before passing environment files to the CLI. The ordinary Run never passes a file
that a person names. It writes its own private file, which `Environment values and
secrets`_ describes.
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
3.0.3 or 3.0.4, and no tag from 3.0.3 to 3.1.0 defines ``--privileged``. What the first
process's command line, environment and working directory do comes from the 3.1.0 tag only:
``src/windows/wslcsession/WSLCContainer.cpp`` (the create request),
``src/windows/WslcSDK/winrt/ProcessSettings.cpp`` (``ToStructPointer``) and
``src/windows/WslcSDK/wslcsdk.cpp`` (lines 326 to 330).
Port range/IPv6 syntax comes from
``src/windows/common/wslc/models/ContainerModel.{h,cpp}``; ``--mount`` field
quoting comes from ``SplitCsvFields`` in ``src/shared/inc/stringshared.h``; and the
``container:<id>`` network mode comes from
``src/windows/wslcsession/WSLCContainer.cpp``. Each is present at both 3.0.x pins.
These are source contracts, not
live-runtime or native ARM64 verification. No real WSL/WSLc operation is tested.
