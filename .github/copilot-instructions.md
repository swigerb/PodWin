# PodWin Architecture & Token-Discipline Rules

## Project Scope
PodWin is a native WinUI 3 (.NET 11, C#) Windows 11 desktop application and local MCP (Model Context Protocol) server that manages ephemeral, isolated Linux sandboxes via `Microsoft.WSL.Containers` for local AI coding agents.

## Strict Engineering Guardrails
1. **No Scope Creep:** Focus strictly on Sandbox Lifecycle, MCP Tool Exposure (`create_sandbox`, `exec_command`, `destroy_sandbox`), Network Allowlisting, and VHDX Disk Reclamation. Do NOT build generic Docker Compose UIs or image builders.
2. **Contract-First:** Never modify public interfaces in `PodWin.Core/Contracts/` unless explicitly instructed by the Architect agent.
3. **Minimal Diffs:** Output only changed files or targeted edits. Do not regenerate entire unchanged files.
4. **Build Verification:** Every implementation task MUST end by running `dotnet build` and `dotnet test` via terminal and fixing compiler errors before completing.

## Integration with the existing foundation

- The scope above is the new product direction, not a claim that an MCP server,
  network enforcement, a kill-switch, or VHDX reclamation already ships.
- The contract directory in this repository is `src\PodWin.Core\Contracts`.
  A sprint specification from the Architect explicitly authorizes only its
  listed contract additions or changes.
- Retain the engineering, consent, privacy, ownership, and distribution rules
  below. An agent's MCP request is not user consent. Do not wire mutations or
  destructive disk operations until their specific UI consent is implemented.
- Model routing is persisted in `.squad/config.json`: the Lead/orchestrator
  (Ripley) and architectural review use Claude Opus 5.6 (`claude-opus-5.6`);
  developer and engineering agents (Dallas, Lambert, Parker, Brett, Ash) use
  MAI Code 2.1 (`mai-code-2.1`) for production code and tests; the default is
  also `mai-code-2.1`. Scribe records and documentation-only, release-note, and
  changelog assignments that change no code or tests use MAI Code 2 Flash
  (`mai-code-2-flash`), whoever owns them; assignments that change code or tests
  use the developer model even if they also edit documentation. Other roles use
  the configured `defaultModel` unless separately pinned. These are Copilot Squad
  settings: Claude Code is unchanged, and the standalone cloud PodWin Architect
  and Builder profiles keep their own `model` settings.
  The owner re-enabled a local Qwen developer (Foundry Local `qwen3.8-27b`)
  for small, well-specified fixes to reduce token spend; it works only in a
  scratch clone, commits locally, never pushes, and its work gets the same
  independent Opus review before integration. Keep one dev writer at a time.
- The agent profiles preserve the supplied IDE handoff syntax; `runCommands`
  and `problems` are not portable Copilot CLI tool aliases.
- Keep `.github/plans/current-sprint.md` local and uncommitted, consistent with
  the existing rule against committing planning/tracking Markdown.

# PodWin engineering instructions

PodWin is an original, free-to-use, native Windows 11 desktop app for managing
WSLc containers. It is inspired by Docker Desktop, Podman Desktop, and Zack Way's
WSLc Desktop Manager, but it is not a Docker Engine client and must never claim
Docker API, Kubernetes, or full Docker Compose compatibility.

Use American English in code, UI text, documentation, commits, and PRs.

## Technology baseline

- .NET 11 (SDK pinned by `global.json`), default C# 14 language features,
  nullable reference types enabled, warnings treated seriously.
- Windows App SDK 2.6.5 with WinUI 3; target `net11.0-windows10.0.26100.0`.
  The supported Store package requires Windows 11 24H2, build 26100
  (`MinVersion` `10.0.26100.0` in `Package.appxmanifest`). `PodWin.App.csproj`
  still sets `TargetPlatformMinVersion` and `SupportedOSPlatformVersion` to
  `10.0.22621.0`, the floor of the undistributed `Direct` development
  configuration. x64 first; ARM64 is a release gate.
- Velopack 1.2.161 is used only by the undistributed `Direct` development
  configuration, and the `vpk` local tool version must match it
  (`tools\Package-Direct.ps1` runs `vpk`).
- Use only stable packages from nuget.org. Do not add previews, internal feeds,
  or packages without a clear need.

## Architecture rules

- `src/PodWin.Core`: UI-independent models, runtime adapters, parsing, and
  orchestration. It must stay unit-testable without WinUI or a real WSLc session.
- `src/PodWin.App`: WinUI presentation, consent, navigation, and Windows
  integration only. Keep runtime logic out of code-behind; use view models.
- Prefer MVVM with source-generated observable properties and commands,
  dependency injection, and `Microsoft.Extensions.Logging` once those land.
- Use async APIs end-to-end with `CancellationToken`. Never block with
  `.Result`, `.Wait()`, or `Thread.Sleep` on the UI thread.
- Treat runtime output as an untrusted, versioned contract. A failure must
  never be presented as an empty successful inventory.

## WSLc integration safety

- Invoke the CLI with `ProcessStartInfo.ArgumentList`; never build shell
  command strings or run through `cmd`/PowerShell.
- Pass `--session <exact existing name>` before the subcommand. Never fall back
  to the default session implicitly.
- Machine output is `--format json`: lists are NDJSON, inspect returns a JSON
  array, and `info` returns one JSON document. Logs are text.
- Inventory reads can start an idle session VM. Session creation, termination,
  container/image/volume/network mutation, registry login, and installation
  require explicit, specific user consent in the UI.
- Automated tests must use fakes or harmless child processes. Never create,
  terminate, or mutate real WSL/WSLc state, run `wsl --shutdown`, change WSL
  configuration, or touch Docker Desktop.
- Do not log or persist registry secrets, environment values, inspect payloads,
  or container logs. One exception: a Run preset (#337) keeps the environment
  values that the person saves with it, and a secret one only when they choose so.

## Native Windows and Fluent 2 UI

- Use WinUI controls, theme resources, and Segoe Fluent Icons. Do not hard-code
  colors; verify light, dark, and high-contrast themes.
- Prefer `x:Bind`. Give interactive controls meaningful `AutomationProperties`
  names, keyboard access, and visible focus. Respect text scaling and minimum
  window sizes.
- Follow Windows app design guidance and Fluent 2 principles: Mica, clear
  hierarchy, progressive disclosure, honest status, and confirmation before
  destructive actions.
- Before changing XAML, ViewModel, or Window code, read and follow
  `.github/instructions/winui-fluent-ux.instructions.md` and
  `.claude/skills/winui-fluent-ux/SKILL.md`.

## Distribution contracts

- The Microsoft Store (`MightyB.PodWin`, Store ID 9P48Q1CXZ8KH) is the only
  distribution channel. PodWin publishes no Direct, Velopack or community WinGet
  packages. A GitHub release contains only the Store files.
- `Direct` is the default build configuration for development and tests:
  unpackaged, unsigned, self-contained .NET and Windows App SDK, folder publish.
  It is never distributed. While its code remains, `Program.Main` must run
  Velopack before any UI in that configuration. `EnableMsixTooling` must remain
  enabled so `PodWin.pri` is published.
- Store build: separate MSIX configuration from the same source. It must exclude
  Velopack and use Store-managed updates only.
- WACK is mandatory for every Microsoft Store distribution. The Windows App
  Certification Kit must pass on the exact final x64 and ARM64 packages inside
  the release `PodWin.msixupload`, and `release.yml` cannot create the draft
  release unless its same-run `wack` job passes. The release asset
  `PodWin.msixupload` is the only file uploaded to Partner Center; the
  `store-msixbundle` artifact of `build-and-test.yml` is a different build.
  After each Store release the owner runs the physical x64 and ARM64 validation
  in `docs/distribution/physical-release-validation.rst`.
- Never commit certificates, signing keys, tokens, Partner Center identities, or
  generated packages. Signing and publishing use protected CI configuration.

## Build and validation

```powershell
dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj
dotnet build src\PodWin.App\PodWin.App.csproj
dotnet publish src\PodWin.App\PodWin.App.csproj -c Release -o artifacts\verify
```

If the local machine cannot reach `api.nuget.org` (this development PC currently
fails the TLS handshake for that host only), restore explicitly from nuget.org's
v2 endpoint, then build without implicit restore:

```powershell
dotnet restore src\PodWin.App\PodWin.App.csproj --source https://www.nuget.org/api/v2/
dotnet restore tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj --source https://www.nuget.org/api/v2/
dotnet build src\PodWin.App\PodWin.App.csproj --no-restore
```

Never disable TLS validation, commit an alternate feed, or use internal feeds.
CI restores from `api.nuget.org` as configured in `NuGet.Config`.

Run targeted tests for changed behavior. CI is the full proof.

## Work and review flow

- Keep only `dev` and `main`. All development commits and pushes go to `dev`;
  promotion to `main` requires a reviewed pull request from `dev`. Never push
  implementation changes directly to `main`.
- Work sequentially on the existing `dev` checkout. Do not create per-issue,
  per-agent, or recovery branches or branch-backed worktrees. In the Copilot
  desktop app, use an existing-branch session on `dev`, not a new worktree session.
- Keep issues and commits focused. Publish completed work to `origin/dev` so
  local commits do not remain invisible on GitHub. Never force-push shared history.
- Keep each PR to a single concern, ideally under about 300 changed lines;
  split larger work into follow-up issues.
- Use conventional commits and include
  `Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>`.
- PR bodies contain Summary, Changes, Tests, and Screenshots for UI changes;
  use `Closes #N` only when the linked issue's acceptance criteria are fully
  met and proven, and `Refs #N` for partial work.
- An agent may merge only when all these requirements hold: (1) the PR has an
  independent review of its exact head with no outstanding requested changes;
  the reviewer is not the author, and an author locked out after rejection
  never revises, advises on, or merges that artifact; (2) merge is pinned to
  the reviewed head SHA (for example, `gh pr merge --squash
  --match-head-commit <sha>`); (3) the PR is open, not a draft, mergeable, and based
  on `main`, with `dev` as its head branch; (4) the merging agent is not the
  change's author; (5) neither the
  PR body nor merge commit body uses a closing keyword unless the linked issue's
  acceptance criteria are fully met and proven; partial work uses `Refs #N`;
  (6) use squash only, with no `--admin`, `--auto`, or branch deletion; (7)
  the merge message honestly states what validation ran and did not run
  (including CI, native, ARM64, and real WSLc validation) and what remains
  open; (8) a failing check blocks merge until fixed or explained in writing
  by an independent reviewer; and (9) agents and the coordinator leave these
  actions to the owner: creating tags, publishing releases, changing
  repository visibility, Microsoft Store submission, signing or publishing
  outside protected CI configuration, and changing the self-hosted runner or
  its repository variable.
- This is the single source of truth for agent and coordinator merge authority;
  other repository guidance must refer to this rule.
- Do not commit build outputs, generated installers, or planning/tracking
  Markdown files. `README.rst` is the project overview.
- PodWin uses Apache License 2.0 (owner decision in #83). Preserve LICENSE,
  NOTICE, and generated third-party notices. Do not copy application code or
  assets from other projects; write original implementations and cite references
  in issues or PRs. Required third-party legal texts retain their own terms.
