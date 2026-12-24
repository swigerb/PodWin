PodWin
======

.. image:: assets/branding/podwin-banner.png
   :alt: PodWin blue and teal capsule logo with four container units
   :width: 640

PodWin is a free, native Windows 11 app for running and managing Linux
containers with WSLc, the container feature in Windows Subsystem for Linux
(WSL). It can also give a local AI coding agent a Linux sandbox that you approve
and control.

.. image:: https://get.microsoft.com/images/en-us%20dark.svg
   :target: https://apps.microsoft.com/detail/9P48Q1CXZ8KH
   :alt: Get it from Microsoft

The current version is 1.6.0. See `what's new <release-notes/1.6.0.md>`_.

What you can do
---------------

* **Run containers.** Pull a public image, run it, and open its web page in your
  browser. Start, stop, restart, and delete containers.
* **Find problems.** Follow and search logs, inspect settings, watch session
  events, and check CPU and memory use.
* **Clean up.** Browse images, volumes, and networks, and remove the ones you no
  longer need.
* **Give an AI agent a sandbox.** Connect a local coding agent through MCP. You
  approve each sandbox and every command, networking is off, and one click stops
  it.

PodWin is not a Docker Engine client. It does not support the Docker API,
Kubernetes, or Compose files.

Requirements
------------

* Windows 11 24H2 (build 26100) or later, on x64 or Arm64
* WSL 3.0.5 or later (`setup guide
  <https://learn.microsoft.com/windows/wsl/wsl-container>`_). To get the latest
  version, run ``wsl --update``.

WSL 3.0.3 and 3.0.4 also work, with limits. The user guide lists the `tested
versions and feature requirements <docs/user-guide.rst#compatibility>`_.

Get started
-----------

1. Install PodWin from the `Microsoft Store
   <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_, or run
   ``winget install --id 9P48Q1CXZ8KH --source msstore``.
2. Open PodWin. On the setup card, select **Create session**, then **Continue**,
   then **Create & connect**. This sets up your private PodWin session. If the
   card shows **Reconnect** instead, select that, then **Reconnect & connect**.
   If a step fails, select **Check & connect** or **Connect**.
3. On **Images**, select **Pull image…**. Pick a **Safe starters** image, or
   choose **Type a reference** and enter a public image, such as
   ``docker.io/library/nginx:alpine``. Then select **Review pull…** (for a starter
   that keeps running, **Pull only…**) and **Pull image**. Afterward, select
   **Refresh inventory**.
4. Open the image's menu, select **Run…**, and enter a container name. To see
   this example in your browser, turn on **Publish one port to this PC only**
   and set host port 8080 and container port 80. Then select **Review**,
   **Run**, and **Open in browser**.

For a starter that keeps running, such as NGINX, steps 3 and 4 can be one flow: choose it
under **Safe starters** and select **Pull & run…**. Each of its two steps asks for its own
confirmation. See `Start an app from a starter
<docs/user-guide.rst#start-an-app-from-a-starter>`_.

Press **F1** in PodWin to open the built-in user guide.

Privacy and safety
------------------

* PodWin has no account and sends no telemetry. Its own logs stay on your PC and
  never contain container output.
* PodWin reads a session only when you ask, or while you keep live usage on.
  Live usage is off each time PodWin starts and asks before it begins. It
  stops when you close its dialog, minimize the window, or change session,
  when a reading fails, and after 10 minutes without input.
* PodWin looks up images at a public registry only when you ask it to, and only
  after you allow that registry. See `what PodWin sends
  <docs/user-guide.rst#what-podwin-sends>`_.
* PodWin asks before it downloads an image, or runs, changes, or deletes a
  container, image, volume, or network. The only exception is stopping a
  sandbox: **Kill Switch** and **Stop sandbox** act at once.
* Agent access is off by default. You turn it on for one launch at a time.
* Sandbox isolation has not been independently verified.
* Your session and sandbox disks stay on your PC if you uninstall or reset
  PodWin. See `how to remove them <docs/user-guide.rst#stored-data>`_.
* To report a vulnerability, follow the `security policy <SECURITY.md>`_.

Documentation
-------------

* `User guide <docs/user-guide.rst>`_
* `Keyboard shortcuts and display settings
  <docs/user-guide.rst#settings-navigation-and-keyboard>`_
* `Troubleshooting <docs/troubleshooting.rst>`_
* `Agent sandboxes and MCP <docs/mcp-integration.rst>`_
* `All documentation <docs/README.rst>`_

Roadmap
-------

Planned work for 2.0.0 is in its `milestone
<https://github.com/swigerb/PodWin/milestone/7>`_. Docker API compatibility,
Kubernetes, and pods are not planned.

Help and contributing
---------------------

* For questions and bugs, see `Support <SUPPORT.rst>`_.
* To contribute, see `Contributing <CONTRIBUTING.rst>`_ and the `development
  guide <docs/development.rst>`_.

License and credits
-------------------

PodWin is licensed under the `Apache License 2.0 <LICENSE>`_. See `NOTICE
<NOTICE>`_ and the `third-party notices
<src/PodWin.App/Assets/THIRD_PARTY_NOTICES.txt>`_.

PodWin is inspired by `Podman Desktop
<https://podman-desktop.io/docs/discover-podman-desktop>`_ and Zack Way's
`WSLc Desktop Manager <https://github.com/seiggy/wslc-desktop>`_ (MIT License).
It does not copy code or assets from either project.

MightyB is the Microsoft Store publisher handle for Brian Swiger (mightybs.com).
The official website is https://podwin.app.
