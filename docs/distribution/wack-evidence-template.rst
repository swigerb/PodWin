WACK evidence template
======================

Status and rules
----------------

This is an empty template. No result is recorded in this file. Running the
Windows App Certification Kit (WACK) can be delegated to agents on disposable
test machines or VMs under the coordinator. Agents must not submit the package,
sign in to Partner Center, or handle Store credentials.

Passing WACK is not certification assurance. Store certification runs further
checks and can still fail. Copy the table into the release tracking issue and
fill it in there; for 1.5.0 use #309. Keep this file unchanged. Do not attach
raw reports that contain identifying paths or account names.

Results
-------

.. list-table::
   :header-rows: 1
   :widths: 40 20 25 15

   * - Check
     - Result (Pass/Fail/Not run)
     - Evidence
     - Date
   * - Commit and channel (Store)
     - Not run
     - <SHA>
     - <YYYY-MM-DD>
   * - Package tested (signed file name, SHA-256, and deployment occurred)
     - Not run
     - <name and hash>
     - <YYYY-MM-DD>
   * - WACK version and Windows build
     - Not run
     - <versions>
     - <YYYY-MM-DD>
   * - Overall WACK result
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Report kept privately by the owner
     - Not run
     - <where, not attached>
     - <YYYY-MM-DD>
   * - Each failed or warned test with its disposition
     - Not run
     - <test and disposition>
     - <YYYY-MM-DD>
   * - Manifest review: identity, ``runFullTrust``, startup task
     - Not run
     - <note>
     - <YYYY-MM-DD>
   * - Reviewer
     - Not run
     - <name>
     - <YYYY-MM-DD>

Related
-------

* `Store submission runbook <store-submission-runbook.rst>`_
* App certification process:
  https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/app-certification-process
