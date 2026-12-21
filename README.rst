PodWin
======

.. image:: assets/branding/podwin-banner.png
   :alt: PodWin blue and teal capsule logo with four container units
   :width: 640

.. image:: https://get.microsoft.com/images/en-us%20dark.svg
   :target: https://apps.microsoft.com/detail/9P48Q1CXZ8KH
   :alt: Get it from Microsoft

`Open PodWin directly in the Microsoft Store
<ms-windows-store://pdp/?productid=9P48Q1CXZ8KH>`_.

What is PodWin
--------------

PodWin is an original, free-to-use, native Windows 11 desktop app (WinUI 3) for
managing WSLc containers. It also offers opt-in, consent-gated sandboxes for
local AI coding agents through a local MCP server.

MightyB is the Microsoft Store publisher handle for Brian Swiger (mightybs.com).

The official website is https://podwin.app.

PodWin is not a Docker Engine client and does not provide Docker API, Kubernetes, or full Docker Compose compatibility. PodWin does not load or run Compose files.

PodWin 1.6.0 focuses on the capabilities described below. Unsupported workflows
are identified explicitly.

Features
--------

* Check prerequisites and discover WSLc sessions, with setup guidance.
* Connect to an existing session after you confirm.
* Containers: filter, sort, select, view details, follow bounded container logs,
  and open published loopback ports.
* Images: browse the inventory, view details, and pull images into the
  PodWin-owned session.
* Volumes: filter, sort, inspect, and delete unused volumes in the connected
  session. Delete requires consent and WSLc client 3.0.3 or later
  with Windows 11 build 22621 or later. Values stay redacted by default.
* Create, reconnect to, check, and terminate the PodWin-owned session.
* Read networks and delete unused networks for the PodWin-owned session with consent.
* View an environment overview.
* Agent Sandboxes: an opt-in local MCP server with four tools. Direct and Store
  builds expose the same sandbox and MCP features; the Store package launches
  the packaged sidecar through ``podwin-mcp.exe``.
  Each sandbox has a cumulative output budget counted in bytes of returned
  output (not tokens); see `Agent sandboxes and MCP integration
  <docs/mcp-integration.rst>`_.
* Command palette (Ctrl+K) and keyboard navigation (Ctrl+1 through Ctrl+6 and
  Ctrl+, for Settings). Ctrl+7 and Ctrl+8 are unassigned.
* Settings for appearance, start at sign-in, Direct updates, and privacy and
  local logs.
* An in-app user guide, opened from Settings > About PodWin.

Get started
-----------

1. Check the requirements:

   * **Direct:** optional unsigned Velopack Setup and Portable assets are
     published for x64 and Arm64. They require Windows 11 22H2 (build 22621) or
     later. No hands-on verification of the Arm64 Direct package is recorded.
     See the `installer lifecycle <docs/distribution/installer-lifecycle.rst>`_
     for what the repository has and has not verified for Direct. The Microsoft
     Store bundle contains native x64 and Arm64 packages and requires Windows 11
     24H2 (build 26100) or later on both architectures.
   * The Microsoft WSLc runtime, installed separately
     (`setup guidance <https://learn.microsoft.com/windows/wsl/wsl-container>`_).
     PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions.
     After successful discovery, PodWin shows the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0 or the Windows build is 26100 or later and not one of the reviewed builds (26100, 26200, 26300 and 28000); it never blocks.
     PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown.
     Host and Direct/Store channel gates apply. PodWin runs on x64 and Arm64. Hands-on verification covers x64 on Windows 11 builds 26100, 26200 and 26300 and one Arm64 device (a Snapdragon X2 Elite PC on build 28000 with WSLc 3.1.0, container create, pull, inspect, logs, stats, events, Stop, Delete, image removal and Agent Sandbox). Newer Windows builds run with an informational notice. The human sandbox trial stays x64-only.
     PodWin can read one on-demand, session-wide resource usage snapshot of the running containers in the exact PodWin-owned session after consent. This is a single snapshot with no live, auto-refreshing, or streaming stats; runtime metrics that are not reported are shown as "Not reported". Open Watch session events from the session status flyout in the title bar. Choose Start watching in the dialog to start the stream; events from before Start are not available. If the stream ends or fails, or the PodWin-owned session or owner changes, the dialog marks the watch disconnected and the timeline incomplete.
     PodWin-owned sessions, image pull and Agent Sandboxes need Windows 11 build 26100 or later.
     On builds 26100 and 26200, owned-session, image-pull and agent-sandbox SDK routes require installed WSLc runtime 3.0.5 or later. On build 26300 and later, installed runtimes 3.0.3 or later work for those routes.
     The exact SDK package remains pinned to 3.0.3. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming requires runtime 3.0.5 or later on every build.
     CLI-route reads and removals require Windows 11 build 22621 or later and WSLc client 3.0.3 or later.

2. Choose an install channel:

   * **Direct:** download optional unsigned Velopack Setup or Portable assets
     from `GitHub Releases
     <https://github.com/swigerb/PodWin/releases>`_. Setup and Portable assets
     are published for x64 and Arm64. They are not Authenticode-signed, so
     Windows SmartScreen may warn. Direct updates occur only after you choose
     **Check for updates** in Settings and consent. The Store build is the
     supported channel.
   * **Store:** install PodWin from `Microsoft Store
     <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_. It requires Windows 11
     24H2 (build 26100) or later. The Store bundle contains native x64 and Arm64
     packages. PodWin runs natively on both.
     The Store command that works today is
     ``winget install --id 9P48Q1CXZ8KH --source msstore``.

3. Open PodWin. It checks prerequisites and discovers sessions.
4. Choose a session and select **Connect**. PodWin asks first, because reading
   session state can start the session VM.
5. Read the `user guide <docs/user-guide.rst>`_ for each page. If something
   fails, see `troubleshooting <docs/troubleshooting.rst>`_.

Safety and privacy
------------------

* Any action that can start a VM, change state, or use the network asks you
  first. Cancel changes nothing.
* PodWin does no background polling and sends no telemetry.
* Application diagnostic logs stay on your machine. They are redacted and
  bounded. Container log output stays in memory unless you explicitly export it.
  To find application diagnostics, use ``Settings > Privacy and diagnostics >
  Open logs folder``.
* The MCP listener is off by default. State-changing agent requests (create,
  exec, and destroy) need confirmation. The read-only list_sandboxes request
  does not need confirmation.
* Store sandbox ownership records and disks are retained under
  ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. They survive application
  exit, package uninstall, and Reset. Destroy removes the container but does
  not delete that retained storage or reclaim its disk.
* Start at sign-in is optional. Change it in
  ``Settings > Updates and startup > Start at sign-in``.
* To report a vulnerability, see `SECURITY.md <SECURITY.md>`_.

Documentation
-------------

* `Documentation index <docs/README.rst>`_: every guide and reference page.
* `User guide <docs/user-guide.rst>`_: how to use each page of PodWin.
* `Troubleshooting <docs/troubleshooting.rst>`_: common problems and fixes.
* `Agent sandboxes and MCP integration <docs/mcp-integration.rst>`_: the local
  MCP server for users and integrators.
* `Accessibility <docs/user-guide.rst#settings-navigation-and-keyboard>`_:
  keyboard shortcuts, navigation, and display settings.
* `Developing PodWin <docs/development.rst>`_: build, test, and release
  guide for contributors.

Roadmap
-------

Planned features, not yet available:

* Network allowlisting beyond deny-all, token metering, and owned VHDX disk
  reclamation for agent sandboxes.
* Completed accessibility qualification.

Docker API compatibility, Kubernetes, pods, extensions, and cloud services are
not planned.

Contributing
------------

See `CONTRIBUTING.rst <CONTRIBUTING.rst>`_ and the
`development guide <docs/development.rst>`_. Development happens on the ``dev``
branch. Changes reach ``main`` through a reviewed pull request from ``dev``.

Acknowledgments
---------------

PodWin is inspired by `Podman Desktop
<https://podman-desktop.io/docs/discover-podman-desktop>`_ and Zack Way's
`WSLc Desktop Manager <https://github.com/seiggy/wslc-desktop>`_ (MIT License).
PodWin does not copy code or assets from these projects.

License
-------

PodWin is licensed under the `Apache License 2.0 <LICENSE>`_. See
`NOTICE <NOTICE>`_ for attribution. Third-party components keep their own
licenses. See the bundled `third-party notices
<src/PodWin.App/Assets/THIRD_PARTY_NOTICES.txt>`_.
