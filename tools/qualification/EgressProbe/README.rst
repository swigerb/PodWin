EgressProbe Phase Q runbook
===========================

This console probe qualifies stream behavior in the
``Microsoft.WSL.Containers`` package version recorded in the probe's dependency
manifest, with the SDK assembly's informational version recorded separately.
It is not part of PodWin and must never run on a developer workstation,
workstation snapshot, or shared WSLc installation.

Preconditions
-------------

#. Use an owner-designated disposable Windows 11 VM. The guard requires x64
   build 26300; BIOS ``SystemManufacturer=Microsoft Corporation`` and
   ``SystemProductName=Virtual Machine``; WMI
   ``Win32_ComputerSystem.Manufacturer=Microsoft Corporation`` and
   ``Model=Virtual Machine``; and WMI
   ``Win32_SystemEnclosure.SMBIOSAssetTag=7783-7084-3265-9085-8269-3286-77``.
   Require Microsoft WSL 2.9.3 or later and WSLc client and runtime 3.0.5.
   The operator records the Azure VM size separately; the BIOS product name is
   not the VM size.
#. Take and verify a VM snapshot before every qualification run. Keep at
   least 100 GiB free: the probe creates a session per step and P0/P7 pull the
   full image set.
#. Build from the reviewed Phase Q rerun commit with .NET 11:

   .. code-block:: powershell

      $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
      $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
      dotnet restore tools\qualification\EgressProbe\EgressProbe.csproj -r win-x64 --source https://www.nuget.org/api/v2/
      dotnet build tools\qualification\EgressProbe\EgressProbe.csproj -r win-x64 --no-restore

   The executable is in
   ``tools\qualification\EgressProbe\bin\Debug\net11.0-windows10.0.26100.0\win-x64\EgressProbe.exe``.
#. The guard switch and environment marker are required on every invocation.
   Without both, and without the exact VM identity above, the guard exits 2 and
   creates no ``C:\podwin-q550`` directory:

   .. code-block:: powershell

      Set-Location tools\qualification\EgressProbe\bin\Debug\net11.0-windows10.0.26100.0\win-x64
      $env:PODWIN_Q550_DISPOSABLE_VM = "1"
      $probe = ".\EgressProbe.exe"
      $confirm = "--confirm-disposable-vm"

Order
-----

Run the bounded rerun in this order. P10 is optional and never affects the GO
decision:

#. P0.
#. P2, including its 64-frame adapter-C control.
#. P4.
#. ``crash-host``, then ``P5-recovery`` in a new process, then P5.
#. P7.
#. P9.
#. P10, optionally.

Do not rerun P1, P6, or P8 as part of the bounded rerun. P3 may be run once as
an optional confirmation that Q5 prints PASS; its earlier evidence remains
final. P7 pulls and tests ``ubuntu:24.04``, ``debian:bookworm-slim``,
``python:3.12-slim``, ``node:22-slim``, ``alpine:3.20``, and
``mcr.microsoft.com/devcontainers/base:ubuntu``.

Adapters and exact reads
------------------------

The stream steps retain the first two candidates and add adapter C:

* **A:** ``AsStreamForRead(0)`` and ``AsStreamForWrite(0)``.
* **B:** raw ``IInputStream.ReadAsync`` with
  ``InputStreamOptions.Partial`` plus raw ``WriteAsync`` and ``FlushAsync``.
* **C:** raw exact-count reads with ``InputStreamOptions.None`` plus raw
  ``WriteAsync`` and ``FlushAsync``.

On WSLc 3.0.5 / SDK 3.0.3, stdout and stderr reads work only with ``None``.
``Partial``, ``ReadAhead``, and the managed read adapter fail with
``0x80070032`` (only ``None`` is supported). A short ``None`` read is not
EOF: exact reads repeat until the requested count is complete. Only a
zero-byte read is EOF. PWRP/1 records the fixed label ``eof-in-header`` or
``eof-in-payload``, plus a numeric read count for each frame and the smallest
read chunk. The stderr drain uses the same zero-only EOF rule.

P2 retains A, B, and C for the original stream checks, then runs a C-only
framed control: 64 frames with 16 KiB payloads through ``echo.py`` with no
concurrent exec. The control records frame count, bytes, SHA-256 equality,
per-frame read counts, and the smallest read chunk. P5, P9, and optional P10
run adapter C only.

Stream failures record a fixed operation label, such as ``stdin.write``,
``stdin.flush``, ``stdout.read``, ``stderr.read``, or ``start``, and the
HResult without an exception message. Pending-read measurements are conclusive
only when the task remains pending 100 ms after the read in P4, or 250 ms after
the read in P5, and was still pending at the trigger. P4's pending-write case
separately requires a write that remained pending for at least one second
before disposal. A fault rooted at ``0x80070032`` is unsupported and is never
a settlement.

Helpers write their own PID to a unique ``/tmp/podwin-q550-<guid>.pid`` file
before other helper I/O. A separate resolver exec reads that file, retries for
about two seconds, and verifies the PID is still present in ``/proc``. The
resolver's command line does not contain the helper marker. P4, P5, P7, and
P10 first run a positive control and record ``pid-positive-control.result`` as
``found``. A control failure stops that step as ``INCONCLUSIVE``. A failed
resolution uses exactly ``pidfile-missing``, ``ambiguous``, or ``exec-failed``.
Embedded scripts are normalized to LF before dispatch, and files under the
probe's ``scripts`` directory are checked out LF-only.

P4 calls ``Process.Signal`` only for the guarded ``signal-support`` record.
Its pending-read kill is a fresh in-container ``kill -9`` exec. P7 classifies
exit 126 or 127 as ``no-interpreter``. P5 records setup operation labels
``session.create``, ``session.start``, ``image.pull``, ``container.create``,
and ``container.start``; session creation and image pull each retry at most
three times, 10 seconds apart, with every HResult recorded.

The owner can restrict a step to an image with ``--image <reference>``. An
image-restricted P7 still returns ``FAIL`` if relay (c) was attempted and no
attempted image passed, but a single passing image cannot satisfy the
three-image matrix and therefore returns ``INCONCLUSIVE``.

.. code-block:: powershell

   & $probe P0 $confirm
   & $probe P2 $confirm
   & $probe P4 $confirm

P5 has an intentional host-process crash arm. Run ``crash-host`` once and
expect the host process to terminate without a JSON result. Open a **new
PowerShell process in the same VM; do not reboot**. A reboot erases the session
and helper survival that P5(d) is measuring. Restore the environment marker.
Run the separate ``P5-recovery`` invocation first; it uses read-only session
inventory, the recorded container ID, and the PID file to measure survival and
terminates only the recorded session. Then run P5 for the adapter-C stop,
delete, abort, and terminate cases.

.. code-block:: powershell

   & $probe crash-host $confirm
   # In a new PowerShell process on the same VM:
   $env:PODWIN_Q550_DISPOSABLE_VM = "1"
   & $probe P5-recovery $confirm
   & $probe P5 $confirm

Continue:

.. code-block:: powershell

   & $probe P7 $confirm
   & $probe P9 $confirm
   & $probe P10 $confirm  # optional; informational only

P9 records all 20 exec exit codes, the 1 MiB exec byte count and hash equality,
the relay byte count and hash equality, ``relay-in-flight-at-first-exec``, and
``relay-in-flight-at-last-exec``. Relay traffic that fails after the first
exec starts is ``FAIL``. A relay that succeeds but is no longer in flight when
the last exec ends is ``INCONCLUSIVE``.

If a process is interrupted, ``--cleanup`` terminates only the existing
session named in ``C:\podwin-q550\active-run.json``. If inventory shows that the
recorded session is gone, cleanup does not create a replacement session.
Cleanup never scans by prefix, deletes a folder, calls ``wsl --shutdown``, or
changes WSL configuration.

.. code-block:: powershell

   & $probe --cleanup $confirm

Results and the GO gate
-----------------------

Each P0-P10 invocation writes one sanitized JSON line to the console and
appends the same line to ``C:\podwin-q550\evidence.jsonl``. Evidence uses role
labels for probe targets. It contains listener counts and newly observed ports,
not listener addresses or process identifiers. ``PASS`` exits 0;
``FAIL`` and ``INCONCLUSIVE`` exit 1. A guard refusal exits 2.

Interpret the steps against A-550-1 section 17.5:

* **NO-GO:** ``FAIL`` on P1, P2, P3, P7, or P9, or a new host listener in P5.
  Stop all later work and preserve the evidence. Only a P1 failure caused by
  observed egress, a non-loopback UP link, or a non-loopback route triggers the
  separate owner-visible deny-all security report; a loopback failure does not.
  For a P5 listener failure, the operator attributes the new port's owning
  process manually before Ripley decides.
* **GO with amendments:** ``FAIL`` on P4, on P5 without a listener finding, on
  P6, or on P8. A P7 argv measurement below 16 KiB also requires the section
  17.5 relay-delivery amendment even though the P7 step remains
  ``INCONCLUSIVE`` unless (c) proves every relay unusable.
* **GO:** every required P0-P9 test passes. Every required stream-disposal,
  lifetime, isolation, relay, and coexistence question must have a measurement.
* **INCONCLUSIVE:** repair the VM or test setup and rerun the affected step.
  Missing identity, image, interpreter, PID-file, listener-snapshot, or
  overlap evidence is never a PASS.
* **P10:** recorded only and cannot change a GO, amendment, or NO-GO decision.

The mini-broker communicates only over the relay process's stdin and stdout.
It never opens a host listener. The Python and Perl relays are throwaway
PWRP/1 prototypes, not product relay scripts.

Recovery
--------

The root and run directories under ``C:\podwin-q550`` use protected ACLs for the
current owner, SYSTEM, and Administrators with inheritance disabled. Stop
after a NO-GO result and do not run PodWin. Preserve the evidence file if the
owner requests a report, then restore the VM snapshot. Snapshot restoration is
the only cleanup for session storage and leaves the developer machine untouched.
