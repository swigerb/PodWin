Compose parser subset
=====================

``PodWin.Compose`` parses and resolves values; it does not execute Compose and
every document has ``IsExecutionReady == false``. Unsupported keys stay in YAML
nodes and produce ``UnsupportedKey`` diagnostics at 1-based locations; ``x-``
extensions are exempt. Diagnostics omit values/paths; nodes and resolved values
are sensitive and must not be logged or persisted.

See the test-verified `Compose compatibility matrix
<compose-compatibility-matrix.rst>`_ for the complete applied, warned, ignored,
and blocked setting and diagnostic-code inventory.

================= ==============================================================
Element           Behavior
================= ==============================================================
Root              Requires a ``services`` mapping; empty services are valid.
Typed fields      Service strings: ``image``, ``container_name``, ``working_dir``,
                  ``user``, ``hostname``, ``domainname`` and ``restart``;
                  ``command``/``entrypoint`` preserve string-or-list form.
Fragments         Anchors and aliases resolve before interpolation. ``<<`` merges
                  mappings/lists; earlier maps win, explicit keys override.
Environment       YAML is retained; project parsing resolves ``environment`` and
                  explicitly rooted ``env_file`` paths/lists (``required: false``).
Other keys        Top-level ``networks``/``volumes`` are retained for planner
                  validation; other keys are retained with diagnostics. ``x-``
                  extensions are exempt.
================= ==============================================================

Interpolation is opt-in for YAML values, never keys. Supported: ``$NAME``,
``${NAME}``, ``$$``, default (``-``/``:-``), required (``?``/``:?``), alternate
(``+``/``:+``), including nested default/alternate operands. Lookups are explicit
and case-sensitive; missing values without defaults fail closed. Required
messages are omitted; expanded values are not rescanned or reparsed as YAML.

Environment files support ``export``, bare unset entries, comments, unquoted,
quoted and multiline single-quoted values. Interpolation applies to unquoted and
double-quoted values. ``format: raw`` preserves text after assignment whitespace,
including quotes, ``#`` and ``$``. ``environment`` wins even when empty/unset;
files are never discovered implicitly and only optional missing files are skipped.

Limits: YAML 1,048,576 UTF-16 units/64 collection levels; interpolation aggregate
1,048,576 units/64 expression levels; project input 32 files/1,048,576 combined
file-value units. Errors return no partial document, with fixed codes/1-based
locations. Tags, alias cycles, unsupported operators/formats, multiline
double-quoted values and other double-quote escapes fail explicitly. Untyped
ports, service volumes/networks, build, deploy, profiles, secrets/configs and
health checks remain unsupported.

Planner preview subset
----------------------

``ComposePlanner.BuildPreview`` requires a successful ``ParseProjectAsync``
result and a qualified capability context. Service steps reuse Core's reviewed
exact-session CLI builder, not shell text. Resource argv is assembled inline;
there is no reviewed Core builder or resource-specific capability gate. Resource
steps are listed separately from detached ``container run`` argument vectors,
before service steps. Service steps are in dependency order; ties use ordinal
service-name order. Short ``depends_on`` lists support startup ordering only, not
readiness. Missing dependencies,
duplicates, malformed lists, self/multi-service cycles and all long-form dependency
conditions/options block the entire preview. No partial runnable steps are returned.

This bounded slice requires explicit unique ``container_name`` and
``network_mode: none`` on every service. Image, user, working directory, resolved
non-null environment values and nonempty command argv reuse Core validation.
Absent command inherits image CMD; empty/string commands and every entrypoint
override block rather than changing semantics. Hostname, domain name and restart
policies (even ``no``) are not mapped. ``x-`` extensions remain inert.

Top-level ``networks`` and ``volumes`` support named definitions with an empty
mapping, or a mapping with only an explicit ``driver`` equal to ``bridge`` or
``local``, respectively; an absent driver selects the same defaults. The planner emits
``network create --driver bridge`` and
``volume create --driver guest`` argv, each prefixed by ``--session`` and the
exact existing session name. The pinned CLI exposes a volume-create driver
option [WSLc volume create CLI]_; its service accepts only ``guest`` and ``vhd``
[WSLc volume creation]_. The ``guest`` driver backs Docker's built-in ``local``
driver [WSLc volume driver definitions]_. A generated resource name is
``podwin-compose-`` plus a lowercase SHA-256 digest scoped by the normalized
absolute project root and the resource key. This keeps names deterministic and
project-scoped without embedding source paths or keys. A null definition such
as ``front:`` is blocked here even though Compose treats it as defaults.
Declared resources are planned even when unused; services still require
``network_mode: none`` and cannot reference declared networks, and service
volume mounts remain unsupported.

These resource vectors are preview-only. Future execution must wait until
resource creation uses a reviewed Core CLI builder and has a resource-specific
capability gate.

External resources, ``driver_opts``, unsupported drivers, malformed resource
definitions, and all other service/root keys block the entire preview. This
includes deploy/replicas, profiles, secrets/configs, extends/include, platform,
ports, build, health checks, and service-level networks/volumes. Implicit/default
Compose networking remains a blocker, never replaced with the runtime default
network. ``ComposePlannerTests`` exercises resource creation vectors, naming,
the blocking matrix, and every ``ComposePlanCode`` diagnostic. Diagnostic codes
and ordinal service indices contain no YAML values, names or paths.

``CanPreview`` is not execution permission: ``IsExecutionReady`` is always false.
The vectors, generated resource names, and service names are sensitive in-memory
data and must not be logged or persisted. A CLI preview is not an SDK settings
mapping; future qualification must cover each mapping and enforce ownership,
consent and dependency startup checks. There is no executor or UI integration in
this preview.

Specification references
-------------------------

* `Compose Specification: services <https://compose-spec.github.io/compose-spec/05-services.html>`_
* `Interpolation <https://compose-spec.github.io/compose-spec/12-interpolation.html>`_,
  `fragments <https://compose-spec.github.io/compose-spec/10-fragments.html>`_ and
  `extensions <https://compose-spec.github.io/compose-spec/11-extension.html>`_
* `Services/env_file <https://docs.docker.com/reference/compose-file/services/>`_
  and `interpolation <https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/>`_

.. _WSLc volume creation: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCVolumes.cpp#L118-L142
.. _WSLc volume driver definitions: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCVolumeMetadata.h#L23-L29
.. _WSLc volume create CLI: https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/VolumeCreateCommand.cpp#L27-L35
