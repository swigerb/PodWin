# PodWin ARM64 qualification — run 2 (Build 28000, real WSLc 3.1.0, lane 15 forensics)

Raw qualification evidence for an independent exact-head reviewer. This branch is
evidence-only: no product, test, XAML, workflow, `.squad/`, or `docs/` file changed.
It must not be merged.

## Metadata

| Field | Value |
|---|---|
| Probe SHA (HEAD of `origin/qual/arm64-wslc-probe`) | `7bc37db2cfe5f38c4c23c67ffc933d357422aede` |
| Probe parent (base `dev`) | `7f62e6362dfcb808cf68feeff87a4cd308ab1c40` (current `origin/dev` 27aa168e was not used) |
| Evidence branch | `evidence/arm64-qual-7bc37db` |
| Run window | 2026-12-16 02:03Z–02:51Z (2026-12-15 21:03–21:51 EST) |
| Device / CPU | Microsoft Surface Laptop for Business 15in 8th Ed, Snapdragon X2 Elite (12 cores), 63.5 GB RAM, `PROCESSOR_ARCHITECTURE=ARM64` |
| Windows | Windows 11 Enterprise 26H1, build **28000.3784** (`28000.1.arm64fre.br_release.251103-1709`) |
| WSL / WSLc | `wsl --version` 3.1.0.0 (kernel 6.18.64.2-1); `wslc` 3.1.0.0; package `MicrosoftCorporationII.WindowsSubsystemForLinux` 3.1.0.0 Arm64 |
| .NET SDK | 11.0.100 (`global.json` pin), RID win-arm64 |
| Display | 3270x2180 at 150% = **2180x1453 effective** (≥ 1920x1080; run 1 was 200% / 1635x1090), Dark, High Contrast off, text scale 100% |
| Channel | **Store** (`MightyB.PodWin`) |
| Package | `PodWin.App_1.4.1.0_arm64.msix`, 106,678,479 bytes, SHA-256 `61E95FC3865660D3FFC5E68E8D85D17BAABF28E0F6B0620FAC5B9F1E40BD9466`; identity MightyB.PodWin 1.4.1.0 arm64, unsigned (CI-equivalent `-p:AppxPackageSigningEnabled=false`) |
| Installed as | `MightyB.PodWin_1.4.1.0_arm64__d0y5j9g26c5nc`, Architecture Arm64, IsDevelopmentMode True, SignatureKind None (Developer Mode registration of the unpacked MSIX; uninstalled at teardown) |

Executed autonomously on the owner's physical ARM64 device via GitHub Copilot Desktop
under explicit owner authorization; CI/automated test suites remain mutation-free.

Logs: [`logs/`](logs/). Screenshots: [`screenshots/`](screenshots/). User name, host
name, SID, and per-launch MCP pipe names are redacted in text logs. Three MCP
screenshots have their client-configuration preview blacked out because it showed the
Windows user name. An OCR pass over all 109 PNGs found no user name or `C:\Users\`
path text. Its only hit was the public About credit "Brian Swiger (mightybs.com)".

## Summary

| Scope | Result |
|---|---|
| Lane 15 crash (Phase 1) | **Real, deterministic crash; not desktop interference.** Root cause is a test-only harness/payload argument contract mismatch (architecture-independent, absent from Store builds). |
| `#223` hands-off rerun (Phase 2) | 12 lanes: 4 PASS / 8 FAIL. HC/200% rows: 1 PASS / 3 FAIL. Lane 08 recovered; lanes 06/07 now fail at a later phase; lanes 03, 11, 15 still fail. |
| `#20` real WSLc 3.1.0 (Phase 3) | B1 PASS · B2 **GATED + defect** · B3 GATED · B4 SKIP · B5 GATED (MCP enable/disable PASS) · B6 GATED · B7 SKIP · B8 PASS · teardown PASS. **The probe's ARM64 lift exposes a second gate:** SDK-owner routes are blocked on unreviewed Windows build 28000. |

## Phase 1 — Lane 15 crash forensics (decision #4)

| Check | Result | Evidence |
|---|---|---|
| Prior screenshot `Screenshot 2026-12-15 145034.png` | Shows PodWin's CrashReporter dialog ("PodWin ran into an unexpected error and must close." / "A diagnostic entry could not be saved…"). Created 19:50:34.56Z, inside run 1 lane 15's window (PID 23500, 19:50:04–19:50:37Z). Crash-preview lanes 20/21 ran at 19:53Z, so this is not a preview. | [`screenshots/lane15-prior-crash-2026-12-15.png`](screenshots/lane15-prior-crash-2026-12-15.png) (top 72 px blacked out) |
| Event Viewer, 2026-12-15 19:40–20:05Z | 0 `.NET Runtime` / `Application Error` / WER / `Application Hang` events; 0 PodWin events all day; 0 WER/CrashDumps entries. The log reaches back to 2026-07-29, so this is not a retention gap. Expected: `CrashReporter` exits via `Environment.Exit(1)` and the harness stops the process, so Windows records no fault. | [`logs/01-lane15-eventlog-prior.txt`](logs/01-lane15-eventlog-prior.txt) |
| Hands-off isolated rerun (no input of any kind) | **FAIL, reproduced.** PID 15284 showed the same CrashReporter dialog 6 s after start; the harness then timed out at "initial shell readiness" with `SmokeScriptLine=461`, the same result as run 1. 0 events. | [`logs/01-lane15-rerun.txt`](logs/01-lane15-rerun.txt), [`logs/01-lane15-rerun-eventlog.txt`](logs/01-lane15-rerun-eventlog.txt), [`screenshots/lane15-rerun.png`](screenshots/lane15-rerun.png) |
| One labeled diagnostic launch (CLR EventPipe via env vars only) | Recovered `System.ArgumentException: "The container-actions native smoke scenario runs alone."` inside `TypeInitializationException` for `PodWin.App.NativeSmokeRuntime`. | [`logs/01-lane15-rerun.txt`](logs/01-lane15-rerun.txt) §1.3b |

**Verdict.** Run 1's crash was not caused by desktop interference. `tools/Test-Startup.ps1`
maps `-ContainerActions -PseudoLocale` to the ContainerActions scenario (`:391`) and
passes both `--native-smoke-container-actions` and `--native-smoke-pseudo-locale`
(`:1073`, `:1080-1081`). `src/PodWin.App/NativeSmokeRuntime.cs:394-396` rejects any
other `--native-smoke-` argument combined with container-actions. The throw happens in
the static initializer (`:258`) during startup, before any window, and the crash reports
cannot be saved because NativeSmoke has no diagnostics storage. The code is test-only
(`PodWin.App.csproj:56-57` excludes it outside NativeSmoke), so x64 fails identically.
It is also present at main 50c3759 and dev 27aa168e, and no CI workflow runs
`-ContainerActions`. It is tracked by #191 gap 1, which predicted a later
text-comparison failure; the lane never gets that far.

## Phase 2 — ARM64 build and hands-off native-smoke rerun (`#223`)

Builds come from two fresh clones of the probe SHA, so no `bin`/`obj` is shared. The
commands are CI's (`.github/workflows/build-and-test.yml:65,95,98,290,298`), with
restore pinned to nuget.org v2. Details are in [`logs/02-arm64-build.txt`](logs/02-arm64-build.txt).

| Build | Result |
|---|---|
| NativeSmoke `-c NativeSmoke -r win-arm64 -warnaserror` | 0 warnings, 0 errors; payload `PodWin.exe` SHA-256 `42D84909…5FDF80` |
| Store `-c Release -r win-arm64 -p:PodWinChannel=Store` | MSIX above; 1 warning (`mspdbcmf.exe` not found → no symbols package), 0 errors |
| Unit tests | **Not run in this run** (not requested for Phase 2) |

Each lane ran once with the harness default `-TimeoutSeconds 30`; there were no
retries and no input. Full output, first-failure lines, and the settings log are in
[`logs/02-arm64-native-smoke-rerun.txt`](logs/02-arm64-native-smoke-rerun.txt).
Screenshots are in [`screenshots/native-smoke/<lane>/`](screenshots/native-smoke/).

| Lane | Run 1 (50c3759, 200%) | Run 2 (7bc37db, 150%) | First failure (run 2, verbatim) |
|---|---|---|---|
| 02 Default | SKIP (DisplayTooSmall) | FAIL | "Startup smoke failed during navigation to Environment" |
| 03 MinimumSize | FAIL | FAIL | "Startup smoke failed during Light appearance" (`SmokeScriptLine=38`) |
| 04 Maximize | SKIP (DisplayTooSmall) | FAIL | "Startup smoke failed during navigation to Environment" |
| 06 Volumes | FAIL (inventory refresh) | FAIL, later phase | "Timed out waiting for Dark Volumes row list item containing 'smoke-volume'" |
| 07 Volumes -RightToLeft | FAIL (inventory refresh) | FAIL, later phase | same as 06 |
| 08 PrerequisiteRetry | FAIL | **PASS** | — |
| 09 LargeInventory | SKIP (DisplayTooSmall) | PASS | — |
| 10 LargeInventory -MinimumSize | SKIP (DisplayTooSmall) | FAIL | "Timed out waiting for Light container toolbar" |
| 11 DialogGeometry | FAIL | FAIL | "UserGuideKeyboardFailed; Theme=Light; Attempt=1; Step=Right; Expected=Getting started" (identical to run 1) |
| 12 ContainerDetails | SKIP (DisplayTooSmall) | PASS | — |
| 15 ContainerActions -PseudoLocale | FAIL | FAIL | crash dialog (Phase 1 root cause) |
| 18 Arm64 | SKIP (DisplayTooSmall) | PASS | — |
| A `-MinimumSize -ExpectHighContrast` | not run | FAIL | "Startup smoke failed during Light appearance" |
| B `-ContainerDetails -ExpectHighContrast` | not run | PASS | — |
| C `-MinimumSize -ExpectTextScale 2` | not run | FAIL | "Startup smoke failed during navigation to Images" |
| D `-DialogGeometry -ExpectTextScale 2` | not run | FAIL | "Startup smoke failed during Light view logs" |

The HC/200% rows A–D follow the `docs/accessibility.rst` run book. One deviation: the
run book stops after the first throw, but this run executed all four rows once so each
was recorded. HC and text scale were restored in `finally` blocks and read back
(dwFlags 126, scheme '', TextScaleFactor unset). On this host the NativeSmoke
Environment page reports owned image pull, ordinary container actions, and agent
sandbox creation as "Not qualified". Whether that causes the 02/04 "navigation to
Environment" failures is **not established**, because the harness withholds exception
details.

## Phase 3 — Real WSLc 3.1.0 on the installed ARM64 Store build (`#20`)

The UI was driven by a transient PowerShell 5.1 UI Automation harness under `%TEMP%`
(deleted, never committed). PodWin's real consent dialogs were clicked and
screenshotted. The full step log, residual state, agent transcript, and settings diffs
are in [`logs/03b-real-wslc-steps.txt`](logs/03b-real-wslc-steps.txt). Install details
are in [`logs/03-arm64-install.txt`](logs/03-arm64-install.txt).

| Step | Result | What happened | Screenshots |
|---|---|---|---|
| B1 Discovery | **PASS** | Launch via AUMID. Prerequisites "WSL and WSLc are ready"; "Private session storage is ready"; informational "WSLc is newer than tested" banner (3.1.0.0 vs 3.0.3–3.0.5, non-blocking). Discover is read-only: "No external WSLc sessions discovered"; diagnostics `DiscoveryCompleted HResult=none`. No mutation (watcher and baseline diff). | `B1-01`…`B1-04` |
| B2 Session create & connect | **GATED + defect** | The setup dialog named `podwin-arm64-qual` (2 CPU / 2048 MiB). The consent "Create & connect 'podwin-arm64-qual'?" was shown and accepted. Result: "PodWin could not confirm the outcome. The session state is unknown." No VM, no WSLc session, **no diagnostics entry**. After consent PodWin wrote `%USERPROFILE%\.podwin\PodWin.Sessions.Store\owner-v2.json` (`Ready:false`, no disk) plus an empty `storage\`. Cause (from code, not logged): `OwnedSession.CreateAsync` calls `storage.CreateNew` (`OwnedSession.cs:158`), then `factory.Create` (`:165`), which throws in `RequireCapability(CreateStartEnvironment)` (`SdkSessionOwnerFactory.cs:11,64`) because build 28000 is not a reviewed SDK build (`RuntimeCapabilities.cs:47,187,200-201`). That exception is wrapped as `SessionOwnerException` and shown as OutcomeUnknown. Residue removed (created by this run). | `B2-01`…`B2-05` |
| B2 Connect to a disposable external session | **SKIP** (cannot provision within the rules) | `wslc system session enter --name podwin-arm64-qual <empty dir>` → "No WSLC session found in '<path>'" `ERROR_PATH_NOT_FOUND`. Upstream source shows `enter` only re-enters existing storage, and `--session <name>` only opens existing sessions; only the per-user default CLI session can be created. Creating the default session, or an SDK-harness session that bypasses PodWin's gate, is outside this run's blast-radius rule. Attempt 1 was lost to a harness bug (PowerShell async handler, no runspace); no session was created. | — |
| B3 ARM64 image pull | **GATED** | Environment: "Owned-session image pull. Not qualified. This Windows, architecture, or distribution combination is not qualified." With no session, Images shows "Connect a WSLc session". | `B3-01`, `B3-02`, `B6-01` |
| B4 Inspect, Logs, Stats, Events | **SKIP** (no connected session) | These are CLI routes (Environment shows "Discovery and inventory" and "Container logs" "Supported on this PC"), but they need a session and container that could not exist. **Not proven.** | `B4-01` |
| B5 Agent Sandbox (MCP temporarily on) | **GATED** after consent; MCP enable/disable **PASS** | Enable showed the consent "Enable agent MCP for this launch?" → "Enable for this launch" → badge "MCP on". An agent client (stdio JSON-RPC through the `podwin-mcp.exe` execution alias) got `initialize` and `tools/list` (4 tools) and `list_sandboxes` → `[]`. `create_sandbox {image: alpine:latest}` raised PodWin's consent "Create a sandbox for a local agent?" (**Allowed hosts: None (deny-all)**, networking disabled, 2 CPUs · 2048 MiB, 1800 s TTL); approved → `{"content":[{"type":"text","text":"CapabilityUnavailable"}],"isError":true}` in about 220 ms; `list_sandboxes` → `[]`. This is a pre-storage refusal: no `.podwin`, no VM. Disable needed no prompt and restored "MCP off"; `settings.json` `AgentSandboxes.Enabled=false`, `AllowedHosts=[]`; pipe gone. | `B5-01`…`B5-08` |
| B6 Consented ordinary container action | **GATED** | "Ordinary container actions. Not qualified. This Windows, architecture, or distribution combination is not qualified." There was no container to target, so the exact-target consent dialog could not be reached. | `B6-01`, `B4-01` |
| B7 Image or network removal | **SKIP** (nothing to remove) | No disposable image or network could exist without a session. Networks: "An owned, running session is required to read networks." **Not proven.** | `B7-01` |
| B8 Visual matrix | **PASS** (spot check) | Settings/About and Containers captured in Light and Dark (in-app Appearance), High Contrast Black (SPI_SETHIGHCONTRAST), and 200% text (TextScaleFactor=200, app relaunched). Rendering was clean; at 200% the nav pane widens, search collapses to an icon, and text wraps without visible clipping. About shows "Version 1.4.1.0 · Microsoft Store", Apache License 2.0. Restored: in-app Appearance System; dwFlags 126; scheme ''; TextScaleFactor unset; `Custom.theme` hash unchanged (`61E8DA55…`). | `B8-1-*`…`B8-4-*` |
| Teardown & integrity | **PASS** | PodWin closed cleanly (shutdown diagnostics `ShutdownExitCompleted`). `Remove-AppxPackage` → 0 packages; LocalState and the execution alias are gone; layout removed. `.podwin` absent. **baseline_sessions intact:** no WSL distros, WSLc session list header only, 0 VM processes, no default CLI session storage. | [`logs/04-teardown-verification.txt`](logs/04-teardown-verification.txt), [`logs/05-podwin-diagnostics/`](logs/05-podwin-diagnostics/) |

### Blocker analysis for `#20`

The probe lifts only the ARM64 prerequisite block, and on this device a second,
independent gate blocks every SDK-owner route:

- The gate: `UnreviewedSdkWindowsBuild` — "SDK execution is unverified on this OS
  build; only builds 26100, 26200 and 26300 have reviewed probe evidence"
  (`RuntimeCapabilities.cs:47,187,200-201`).
- Blocked routes: create/start environment, pull, container create/start/stop/delete,
  and sandbox processes.
- What it leaves: on 28000, PodWin can create no session at all, so even the CLI routes
  (B4, B7) have nothing to read.

Owner decision needed; nothing here was changed:

1. Extend the non-mergeable probe to also lift the build-28000 SDK gate for
   qualification.
2. Qualify on an ARM64 device running a reviewed build (26100/26200/26300).
3. Authorize the per-user default `wslc-cli` session as a labeled fixture. This covers
   only the CLI routes (B4/B7), not PodWin's owned lifecycle.

## Remaining gaps / not proven

- No real WSLc session, container, image, network, or agent sandbox was created by
  PodWin on ARM64. B2–B7 product behavior on ARM64 against real WSLc is **unproven**.
- The B2 failing exception type is inferred from code plus the absence of any VM start;
  it was not logged.
- The B5 refusal reason beyond `CapabilityUnavailable` (Preflight vs. reviewed-client
  check) was not instrumented.
- `#223`: lanes 02, 03, 04, 06, 07, 10, 11, 15 and rows A, C, D still fail. Exception
  details are withheld by the harness, and no root cause is established except for
  lane 15.
- Unit tests were not run at the probe SHA in this run; there was no hosted ARM64 or
  x64 CI on this branch.
- No audible Narrator or Accessibility Insights FastPass (#2). B8 is a screenshot spot
  check, not an accessibility audit.
- No x64 parity run. No Store-installed (signed, Store-delivered) package, no
  Reset/update lifecycle (#17). Installed via Developer Mode registration of an
  unsigned MSIX.
- Display was 150%; 200% display scale was not exercised in this run (run 1 covered
  200% display for the lanes that ran).

## Issue comment drafts (not posted)

### `#20`

```markdown
ARM64 real-WSLc 3.1.0 run 2 on `qual/arm64-wslc-probe` @ 7bc37db (evidence: branch `evidence/arm64-qual-7bc37db`, `evidence/arm64/2026-12-15-7bc37db/`). Surface Laptop 15 (Snapdragon X2 Elite), Windows 11 26H1 build 28000.3784, WSL/wslc 3.1.0.0, Store channel, exact-SHA ARM64 MSIX `61E95FC3…9466`.

The ARM64 prerequisite lift works: B1 discovery PASS, read-only, baseline intact. But every SDK-owner route is still blocked on this device by `UnreviewedSdkWindowsBuild` (build 28000 is not in the reviewed 26100/26200/26300 set):
- B2 create & connect: consent shown and accepted → "PodWin could not confirm the outcome. The session state is unknown." No VM, no session, retained `owner-v2.json` (`Ready:false`). GATED + presentation/residue defect (new issue draft in the report).
- B3 pull, B6 container actions: GATED ("Not qualified").
- B5 agent sandbox: MCP enable/disable PASS with consent; agent `create_sandbox` consent (deny-all) → `CapabilityUnavailable`, no residue.
- B4 inspect/logs/stats/events and B7 removal: SKIP. No session can exist (WSLc CLI cannot create a named session without the default session).
- B8 Light/Dark/HC/200% text: PASS (spot check). Teardown: baseline intact.

#20 remains open. Owner decision needed: lift the build-28000 SDK gate on the probe too, qualify on a reviewed-build ARM64 device, or authorize the default `wslc-cli` session as a CLI-route fixture.
```

### `#223`

```markdown
Hands-off ARM64 native-smoke rerun at probe 7bc37db (no input, one run per lane, default 30 s timeouts), 2180x1453 effective (150%), so the 1920x1080 lanes ran this time. Evidence: `evidence/arm64-qual-7bc37db`, `evidence/arm64/2026-12-15-7bc37db/logs/02-arm64-native-smoke-rerun.txt`.

- PASS: 08 PrerequisiteRetry (was FAIL), 09 LargeInventory, 12 ContainerDetails, 18 Arm64, HC row B.
- FAIL: 02 and 04 ("navigation to Environment"), 03 ("Light appearance"), 06/07 (now past inventory refresh; "Dark Volumes row 'smoke-volume'" timeout), 10 ("Light container toolbar"), 11 (identical UserGuideKeyboardFailed), 15 (deterministic crash, see #191), HC row A, 200% rows C ("navigation to Images") and D ("Light view logs").
- Desktop interference is ruled out for these failures. Exception details are withheld by the harness; root causes other than lane 15 are not established. This host reports owned pull, container actions, and sandbox creation as "Not qualified" (build 28000), which may relate to the Environment-navigation failures; that is unverified.
```

### `#191` (lane 15 root cause; recommended instead of a duplicate)

```markdown
Lane `-ContainerActions -PseudoLocale` (#191 gap 1) crashes before the window on ARM64, deterministically: once in run 1 (2026-12-15) and twice hands-off in run 2 (2026-12-16, isolated rerun and the Phase 2 lane). It never reaches the English-text comparison this issue predicts.

Recovered via CLR EventPipe: `System.ArgumentException: "The container-actions native smoke scenario runs alone."` inside `TypeInitializationException` for `PodWin.App.NativeSmokeRuntime`.
- `tools/Test-Startup.ps1:391` maps `ContainerActions+PseudoLocale` to ContainerActions; `:1073` and `:1080-1081` pass both `--native-smoke-container-actions` and `--native-smoke-pseudo-locale`.
- `src/PodWin.App/NativeSmokeRuntime.cs:394-396` rejects any other `--native-smoke-` argument with container-actions; the static initializer (`:258`) throws during startup, and CrashReporter shows "A diagnostic entry could not be saved."
- Test-only (NativeSmoke config only), architecture-independent, absent from Store builds; also present at main 50c3759 and dev 27aa168e; no CI lane runs it. Windows records no fault event (CrashReporter → `Environment.Exit(1)`).
Evidence: `evidence/arm64-qual-7bc37db`, `evidence/arm64/2026-12-15-7bc37db/logs/01-lane15-*.txt`, `screenshots/lane15-*.png`.
```

### New issue draft — lane 15 (only if the owner prefers a separate issue over the `#191` comment)

```markdown
Title: Native smoke: -ContainerActions -PseudoLocale crashes at startup (payload rejects the harness argument pair)

The harness maps `-ContainerActions -PseudoLocale` to the ContainerActions scenario and passes `--native-smoke-container-actions --native-smoke-pseudo-locale` (tools/Test-Startup.ps1:391, :1073, :1080-1081). NativeSmokeRuntime rejects that combination (src/PodWin.App/NativeSmokeRuntime.cs:394-396) in its static initializer (:258), so PodWin shows the CrashReporter dialog before any window and the lane times out at initial shell readiness.

Reproduced on ARM64 (build 28000) in run 1 and twice hands-off in run 2; architecture-independent; test-only code. Acceptance: the pseudo-locale ContainerActions lane either runs with a supported argument contract or is explicitly unsupported in the harness, and a crash in a native-smoke lane fails with the exception type instead of a readiness timeout.
Refs #191, #223.
```

### New issue draft — B2 OutcomeUnknown and retained record when the SDK build gate refuses creation

```markdown
Title: Owned session create on an unreviewed Windows build reports "outcome unknown" and leaves an ownership record

On Windows 11 build 28000 (ARM64, WSLc 3.1.0, probe 7bc37db), Setup → "Create & connect" is offered and its consent is accepted, but creation is refused by the build gate (`UnreviewedSdkWindowsBuild`). PodWin then:
1. shows "PodWin could not confirm the outcome. The session state is unknown." and "Session state unknown", although nothing was started (no VM, no WSLc session);
2. leaves `%USERPROFILE%\.podwin\PodWin.Sessions.Store\owner-v2.json` (`Ready:false`, no disk) and an empty `storage\` directory, which the consent says PodWin never deletes, and offers "Reconnect to the retained PodWin-owned session";
3. records no diagnostics entry for the failure.

Cause (code): `OwnedSession.CreateAsync` calls `storage.CreateNew` (src/PodWin.Core/OwnedSession.cs:158) before `factory.Create` (:165), whose `RequireCapability(CreateStartEnvironment)` throws (src/PodWin.App/SdkSessionOwnerFactory.cs:11,64); the wrapper `SessionOwnerException` is mapped to OutcomeUnknown. The agent-sandbox scope already refuses before storage (OwnedSession.cs:140-149, SdkSandboxOwner.cs:118-120).

Expected: an unqualified create route is refused before consent and before storage, presented as "Not qualified on this PC" (as the Environment page already reports), with no retained record.
Evidence: `evidence/arm64-qual-7bc37db`, `evidence/arm64/2026-12-15-7bc37db/logs/03b-real-wslc-steps.txt`, `screenshots/real-wslc/B2-0*.png`.
Refs #20.
```
