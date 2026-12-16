ARM64 results template
======================

Status and rules
----------------

This is an empty template. No result is recorded in this file. The Store bundle
ships the native ARM64 package; WSLc runtime operations run on ARM64 and one
device has been verified by hand (build 28000, WSLc 3.1.0).
Every row is an **Owner action** on real ARM64 hardware; agents must not run any
of it.

Copy the table into the release issue or #75 and fill it in there; keep this
file unchanged. A row counts only when it has a result, evidence, and a date.
ARM64 claims stay limited to the rows that pass on
ARM64 hardware with virtualization (#75).

* Use a disposable environment and synthetic names.
* No ``wsl --shutdown`` and no default-session mutation.
* Do not paste secrets, environment values, inspect payloads, or container
  logs.

Results
-------

.. list-table::
   :header-rows: 1
   :widths: 40 20 25 15

   * - Check
     - Result (Pass/Fail/Not run)
     - Evidence
     - Date
   * - Device and CPU
     - Not run
     - <device model and CPU>
     - <YYYY-MM-DD>
   * - Windows edition and build
     - Not run
     - <edition and build>
     - <YYYY-MM-DD>
   * - PodWin version or commit
     - Not run
     - <About version or SHA>
     - <YYYY-MM-DD>
   * - Direct ``win-arm64`` package installs per user
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - App launches and About reports ARM64
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - WSL and WSLc versions
     - Not run
     - <versions>
     - <YYYY-MM-DD>
   * - Consented inventory read
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Agent Sandbox create, exec, and destroy through MCP with confirmation
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Kill Switch stops a running sandbox
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Direct update check
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Uninstall removes the app and the owned startup value
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Store ARM64 package installs and launches
     - Not run
     - <note>
     - <YYYY-MM-DD>

Related
-------

* `RC qualification checklist <rc-qualification.rst>`_ (#70)
* `Release runbook <release-runbook.rst>`_ (#72)
