Contributing to PodWin
======================

PodWin is an original Windows 11 WSLc app.
It is not a Docker Engine client and does not promise Docker API, Kubernetes,
or full Docker Compose compatibility. Read the `overview <README.rst>`_ and
`user guide <docs/user-guide.rst>`_ before proposing a change.

Before starting
---------------

Search existing issues and use the bug, feature, or support form for non-sensitive
reports. Discuss substantial changes in an issue before implementing them.
See `Support <SUPPORT.rst>`_ for report boundaries and `Security policy
<SECURITY.md>`_ for suspected vulnerabilities. Report suspected vulnerabilities
through the GitHub private advisory route in the security policy, never in an
ordinary issue or PR.

Build and validate
------------------

Use Windows 11 22H2 or later, Git, and the .NET 11 SDK selected by
``global.json``. The app uses C# 14 and WinUI 3, targets
``net11.0-windows10.0.26100.0``, and starts with x64. Package versions are
centralized in ``Directory.Packages.props``; use stable nuget.org packages only.
WSLc is not required for the fake-based automated tests.

From a PowerShell terminal at the repository root::

    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj
    dotnet build src\PodWin.App\PodWin.App.csproj
    dotnet publish src\PodWin.App\PodWin.App.csproj -c Release -o artifacts\verify

The test project covers Core, Compose, and production Presentation without
loading WinUI. Run targeted tests for changed behavior; Release/CI builds treat
warnings as errors. For Release coverage, add ``-c Release`` to the test command.
Keep published folders intact; generated outputs do not belong in commits.

If the v3 NuGet host is unreachable, use the approved local fallback::

    dotnet restore src\PodWin.App\PodWin.App.csproj --source https://www.nuget.org/api/v2/
    dotnet restore tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj --source https://www.nuget.org/api/v2/
    dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj --no-restore
    dotnet build src\PodWin.App\PodWin.App.csproj --no-restore
    dotnet publish src\PodWin.App\PodWin.App.csproj -c Release --no-restore -o artifacts\verify

Never disable TLS verification, commit an alternate feed, or use internal feeds.
The v2 fallback does not provide vulnerability metadata; it is not audit proof.
CI uses the v3 source in ``NuGet.Config``.

Architecture and safe testing
-----------------------------

* ``src\PodWin.Core`` owns UI-independent models, runtime contracts and orchestration.
* ``src\PodWin.Compose`` owns UI-independent parsing, planning and runner contracts.
* ``src\PodWin.Presentation`` owns fake-testable view models and presentation services.
* ``src\PodWin.App`` owns WinUI presentation, consent and Windows integration.
  Keep new runtime logic out of code-behind; use MVVM and dependency injection.

Follow `.github/copilot-instructions.md <.github/copilot-instructions.md>`_ and
``.editorconfig``. Use American English, nullable-safe C#, async APIs and
``CancellationToken``. Runtime failures must never look like empty success.
CLI calls use ``ProcessStartInfo.ArgumentList`` and an exact existing session,
not shell interpolation or an implicit default. See `runtime architecture
<docs/runtime-architecture.rst>`_ for CLI/SDK boundaries.

Automated tests must use fakes or harmless child processes. Never create,
terminate or mutate real WSL/WSLc state, run ``wsl --shutdown``, change WSL
configuration, or touch Docker Desktop. Reads can activate a session VM;
runtime operations need the appropriate explicit consent. Never log or persist
secrets, environment values, inspect payloads or container logs.

Fake/source-contract tests and ARM64 cross-builds are not native acceptance.
See `Build and run <docs/development.rst#build-and-run>`_ for existing validation tools.
Native functional, keyboard/Narrator, light/dark/high-contrast, text-scaling,
ARM64 and clean-machine checks remain separate owner-authorized gates.
Record unrun checks honestly; do not bypass a native validation hold.
Direct builds use self-contained folder publishing and Velopack startup hooks.
Store MSIX is a separate configuration that excludes Velopack; unsigned package
validation is not installation, signing, Store approval, or release readiness.

Development branches
--------------------

Keep only ``dev`` and ``main``. Develop and push completed work on ``dev``;
promote it to ``main`` only through a reviewed ``dev``-to-``main`` pull
request. Work sequentially on the existing ``dev`` checkout; do not create
feature branches, per-agent branches, recovery branches, or branch-backed
worktree sessions. Never force-push a shared branch.

``main`` remains the default stable branch on GitHub. Select
`dev <https://github.com/swigerb/PodWin/tree/dev>`_ to see current development.
Before using an ``-s ours`` sync merge after a squash promotion, verify
``git diff <merged dev head> origin/main`` is empty. This precondition confirms
that merging main into dev has preserved every main-only change. If the diff
is not empty, use a normal merge instead. Only the empty-diff sync keeps later
pull request diffs small; never reset shared history or delete ``dev``.

GitHub-enforced protection is separate from this workflow rule. The current
private-repository plan does not support branch protection or rulesets, so this
rule is not enforced server-side. Do not change repository visibility to bypass
that limitation.

The `.github/copilot-instructions.md <.github/copilot-instructions.md>`_ file
is the canonical source for branch and merge rules.

Commit identity and public contact
----------------------------------

Outside contributors must use a GitHub noreply email. Maintainer commits must use
the project's approved GitHub noreply identity. Verify the effective identity
with ``git var GIT_AUTHOR_IDENT`` and ``git var GIT_COMMITTER_IDENT`` using
repository- or command-scoped configuration before committing. Personal and
work email addresses must never enter the repository.

Public first-party contact information uses the official ``podwin.app`` website
and existing verified project addresses. Security reports use the GitHub private
advisory route in `Security policy <SECURITY.md>`_.

Pull requests and licensing
---------------------------

Keep commits tied to an issue and keep each promotion focused, ideally under
about 300 changed lines. Use conventional commits and the
required Copilot co-author trailer for AI-assisted commits. Preserve the
`PR template <.github/PULL_REQUEST_TEMPLATE.md>`_: describe changes, exact
commands/results and omissions; include screenshots for UI changes.
Leave native checkboxes unchecked without evidence. Use ``Closes #N`` only
when all acceptance criteria are met; otherwise use ``Refs #N``.
Update related documentation and add tests that exercise the changed contract.

Contributions must be original or properly licensed under the applicable terms.
PodWin uses `Apache License 2.0 <LICENSE>`_; preserve `NOTICE <NOTICE>`_ and
third-party legal texts. Do not copy other applications' code, branding or assets.
Dependency changes require the `notice generation/check procedure
<docs/development.rst#third-party-notices-and-legal-files>`_. Never commit credentials, signing material, Partner
Center identities, generated installers, or planning/tracking files. Agent merges
must satisfy the complete `canonical work and review requirements
<https://github.com/swigerb/PodWin/blob/main/.github/copilot-instructions.md>`_,
including all owner-only action boundaries.
