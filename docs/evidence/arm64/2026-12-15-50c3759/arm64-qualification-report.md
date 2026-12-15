# PodWin physical ARM64 qualification evidence for `50c3759`

> Executed autonomously on the owner's physical ARM64 device via GitHub Copilot Desktop under explicit owner authorization; CI/automated test suites remain mutation-free.

This folder contains evidence only. No product source, XAML, localization resource, test, CI workflow, or `.squad` file was changed. Nothing was merged, tagged, or closed, and no ARM64 runtime gate was lifted. An independent exact-head reviewer must review this evidence before anyone acts on it.

## Metadata

| Field | Value |
|---|---|
| HEAD (full) | `50c3759c70f131b6c26326cda97de497327cdffa` |
| HEAD (short) | `50c3759` (`chore(release): prepare PodWin 1.4.1 (Store version and release notes) (#290)`) |
| Source branch | `main` (equal to `origin/main` at run time) |
| Evidence branch | `evidence/arm64-qual-50c3759` |
| Date and time | 2026-12-15, 19:14Z to 20:09Z (14:14 to 15:09 Eastern Standard Time) |
| Device | Microsoft Surface Laptop for Business 15in 8th Ed Snapdragon, firmware 8.5140.155, 63.5 GB RAM |
| CPU | Qualcomm Snapdragon X2 Elite @ 4.03 GHz, 12 cores; `PROCESSOR_ARCHITECTURE=ARM64`; VirtualizationFirmwareEnabled, SLAT, and HypervisorPresent are all True |
| Windows | Windows 11 Enterprise 26H1, build **28000.3784** (`28000.1.arm64fre.br_release.251103-1709`) |
| WSL | `wsl --version`: WSL **3.1.0.0**, kernel 6.18.64.2-1, WSLg 1.0.79; WSL package `MicrosoftCorporationII.WindowsSubsystemForLinux` 3.1.0.0 Arm64 |
| WSLc | `wslc version`: **3.1.0.0**; `wslc info`: SessionManagerVersion 3.1.0 |
| .NET | SDK 11.0.100 (pinned by `global.json`), native `win-arm64` host |
| Channel | **Store** |
| Package | `PodWin.App_1.4.1.0_arm64.msix`: `MightyB.PodWin` 1.4.1.0, ProcessorArchitecture arm64, 106,674,320 bytes, unsigned (`AppxPackageSigningEnabled=false`, the CI command) |
| Package SHA-256 | `E90C64BA24807F3B1EAA374A22A97D424EDE55B26E688B1022B245F91C72152B` |
| Install method | Developer Mode registration (`Add-AppxPackage -Register`) of the unmodified package unpacked with `makeappx unpack`. Installed as `MightyB.PodWin_1.4.1.0_arm64__d0y5j9g26c5nc`, Architecture Arm64, SignatureKind None. This is **not** a Store install and **not** a signed sideload. |
| Display | 3270x2180 physical at 200% display scale (1635x1090 effective); text scale 100%; Windows Dark mode; High Contrast off |

Baseline before any WSLc action ([logs/00-baseline-sessions.txt](logs/00-baseline-sessions.txt)):
- No WSL distributions are installed.
- `wslc system session list` returned 0 sessions, and `wslc info` returned `"Sessions":[]`.
- PodWin was not installed, and no PodWin data roots existed.

No PodWin-managed session existed, so creating a disposable one would have been allowed. None was created, because PodWin gates every WSLc operation on Arm64 (see Phase B).

## Verdict summary

| Issue | Result on this device at `50c3759` |
|---|---|
| **#236** | **PASS on physical ARM64.** The `-OwnedSession` lane exited 0 in 38.3 s. The fix (`Test-Startup.OwnedSession.ps1:751-781`, from `0683e6a`, #263) explicitly selected Dark after earlier Light consents measured 0.990/0.991, and the Terminate consent [Dark] luminance was **0.155** (threshold 0.30 unchanged). The hosted-run acceptance criterion is **not** met by this run. |
| **#223** (runnable non-WSLc lanes) | 35 lanes: **21 PASS, 6 FAIL, 8 SKIP**. 6 lanes are SKIP because the display preflight requires 1920x1080 effective and this host has 1635x1090. 2 locale lanes are SKIP because only `en-US` is approved at this SHA. All lanes ran at 100% text with High Contrast off, so the Text200, HC, and HCT200 rows of #223 are not re-proven. |
| **#20** (real WSLc 3.1.0) | **B1 PASS** (honest unavailable rendering, zero WSLc dispatch, baseline intact). **B2 to B7 GATED (disabled on this SHA)**: `UnsupportedArchitecture` is returned before any WSL probe. **B8 PASS** with observations. Real WSLc on ARM64 remains **unproven**. |
| #3 (CI parity) | Build, payload, PRI, and legal gates passed. **Core tests FAIL 2/7704**: #230 reproduced, plus one untracked failure. #270 contamination reproduced, which is expected because its fix is not in this SHA. |

## Phase A: ARM64 build, unit tests, and non-WSLc native smoke

All commands ran from fresh clones of `swigerb/PodWin` at the exact SHA, not from the Copilot worktree. Tests that look for `.git` as a directory fail in a worktree; that aborted first attempt is not counted. Restores used `--source https://www.nuget.org/api/v2/` as the repository instructions prescribe for this PC. Full output is in [logs/01-arm64-build-and-tests.txt](logs/01-arm64-build-and-tests.txt).

| Item | Command (abridged) | Result |
|---|---|---|
| Core and presentation tests | `dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release --no-restore --blame-hang --blame-hang-timeout 15m ... --logger trx` | **FAIL**: 7702 passed, 2 failed, 7704 total, 10 m 15 s; TRX SHA-256 `147F400E...5888` |
| Failure 1, #230 | `RetainedSandboxStoreTests.FailedAcquireReleasesAllHandles` (`RetainedSandboxStoreTests.cs:601`) | **#230 REPRODUCED**: `System.IO.IOException: Access to the path '...\PodWin.Sandboxes.Direct\a5b1...' is denied.` at `FileSystem.MoveDirectory`. OS handle ownership could not be observed: the temp root was already removed and no handle tool is installed. Defender real-time monitoring was on; Controlled Folder Access was off. Not retried. |
| Failure 2, untracked | `LocalDiagnosticsTests.RotationRetainsOnlyThreeCappedFilesAndStorageFailureReturnsFalse(operation: ProcessCrash)` (`LocalDiagnosticsTests.cs:111`) | **FAIL**: `Assert.True()` on `diagnostics.Record(operation, -2)`. The other 7 cases of the theory passed. No cause is asserted. |
| Test evidence check | `tools\Test-CoreTestResults.ps1 -Path ...\core-arm64.trx` | exit 1, as expected with failures |
| Store MSIX (arm64) | `dotnet build src\PodWin.App\PodWin.App.csproj -c Release -r win-arm64 -p:PodWinChannel=Store -p:AppxPackageSigningEnabled=false ...` (exact CI command) | **PASS**: 0 errors, 1 warning (documented `mspdbcmf.exe` symbols warning) |
| Store payload | `tools\Test-StorePayload.ps1 -Package <msix> -Architecture arm64` | **PASS** |
| Store PRI | `tools\Test-PriResources.ps1 -Package <msix>` | **PASS** (1997 en-US strings) |
| Store payload gate | `tools\Test-StorePayloadGate.ps1` | **N/A**: CI runs it on x64 only (`build-and-test.yml:307`). An accidental x64-argument run against the arm64 package reported an architecture mismatch and is not a product result. |
| Direct Release build | `dotnet build ... -c Release -r win-arm64 -warnaserror` | **PASS**: 0 warnings, 0 errors |
| NativeSmoke build | `dotnet build ... -c NativeSmoke -r win-arm64 -warnaserror` | **PASS**: 0 warnings, 0 errors |
| Publishes | `dotnet publish -c NativeSmoke` and `-c Release -r win-arm64 --no-build` | **PASS** |
| UI-smoke payload gate | `tools\Test-UiSmokePayloadGate.ps1 -SmokeAssembly artifacts\ci\arm64-native-smoke\PodWin.dll -ProductionAssembly artifacts\ci\arm64\PodWin.dll` | **PASS**: every case `DETECTED (killed)`, exit 0 |
| Payload boundaries | `tools\Test-UiSmokePayload.ps1 -Mode Production` and `-Mode NativeSmoke` | **PASS** |
| PRI gates | `tools\Test-PriResources.ps1`, `tools\Test-PriResourcesGate.ps1` | **PASS** (all mutations rejected) |
| Legal texts | Published LICENSE, NOTICE, and THIRD_PARTY_NOTICES compared with source | **PASS** (all match) |
| #270 caller `bin`/`obj` contamination | SHA-256 of caller `bin`/`obj` assemblies before and after the gate | **CONTAMINATION REPRODUCED (expected at this SHA)**: 10 hash lines differ. The caller `bin\NativeSmoke\...\PodWin.dll` changed from `AEDD8A...` to `6A7191...`, and that file now fails `Test-UiSmokePayload -Mode NativeSmoke` ("Production adapter found in native smoke: SdkOrdinaryRunNativeSession"). The published inputs under `artifacts\ci` were unchanged and `git status` stayed clean. The #270 fix `86a2dbc8` is on `dev` and **not** in `50c3759` (GitHub compare: 966 ahead, 0 behind). |

### Native smoke (`tools\Test-Startup.ps1`, fake-only NativeSmoke payload)

Each lane ran with `powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Test-Startup.ps1 -Executable .\artifacts\ci\arm64-native-smoke\PodWin.exe <args> -EvidenceDirectory <per-lane>`, once, with no retries and no changes to timeouts. Raw stdout and stderr for every lane are in [logs/02-arm64-native-smoke.txt](logs/02-arm64-native-smoke.txt), and screenshots are in [screenshots/native-smoke/](screenshots/native-smoke/). The owner was at the desktop during lanes 02 to 16, and several lanes logged "Windows declined PodWin's foreground request". The hosted-only tools `Stop-HostedForegroundIntruders.ps1` and `Set-HostedDisplay.ps1` were not used.

| Lane | Issue | Arguments | Exit | Classification | Key line |
|---|---|---|---|---|---|
| 01 | **#236** | `-OwnedSession` | 0 | **PASS** | `MEASURED: Terminate consent [Dark] dialog background mean luminance=0.155`; `SKIP: owned network read and Delete dialog are x64-only on this host.` (by design) |
| 02 | #226 | (default) | 1 | SKIP (host display) | `DisplayTooSmall; Scenario=Default; Required=1920x1080; Found=1635x1090` |
| 03 | #226 | `-MinimumSize` | 1 | **FAIL** | 73 PASS lines, then `Timed out waiting for Light container toolbar during control reachability for Settings (SettingsAboutDetails expanded)` |
| 04 | #223 | `-Maximize` | 1 | SKIP (host display) | `DisplayTooSmall` |
| 05 | #197 | `-PseudoLocale` | 0 | **PASS** | |
| 06 | #140 | `-Volumes` | 1 | **FAIL** | `Timed out waiting for fake volume inventory with realized rows during volume inventory refresh.` |
| 07 | #195 | `-Volumes -RightToLeft` | 1 | **FAIL** | same as lane 06 |
| 08 | #176 | `-PrerequisiteRetry` | 1 | **FAIL** | `Startup smoke failed during Light appearance`; `SmokeScriptLine=247; Type=CommandNotFoundException` |
| 09 | #223 | `-LargeInventory` | 1 | SKIP (host display) | `DisplayTooSmall` |
| 10 | #176 | `-LargeInventory -MinimumSize` | 1 | SKIP (host display) | `DisplayTooSmall` |
| 11 | #196 | `-DialogGeometry` | 1 | **FAIL** | `UserGuideKeyboardFailed; Theme=Light; Attempt=1; Step=Right; Expected=Getting started` |
| 12 | #169 | `-ContainerDetails` | 1 | SKIP (host display) | `DisplayTooSmall` |
| 13 | #205 | `-EmptyPicker` | 0 | **PASS** | |
| 14 | #205 | `-EmptyPicker -Language de-DE` | 1 | SKIP (not runnable at this SHA) | `-Language 'de-DE' is not approved by PodWinApprovedLocales.` |
| 14b | #205 | `-EmptyPicker -Language es-ES` | 1 | SKIP (not runnable at this SHA) | same, for es-ES |
| 15 | #191 | `-ContainerActions -PseudoLocale` | 1 | **FAIL** | `Timed out waiting for the PageTitle bounds, window bounds, and Frame status to remain stable after Root.Loaded during initial shell readiness.`; `State=<unavailable>`. The owner saw a PodWin crash dialog at this time ("PodWin ran into an unexpected error and must close. A diagnostic entry could not be saved..."); see [owner capture](screenshots/native-smoke/15-191-ContainerActions-Pseudo-crash-dialog-owner-capture.png). No Application event log entry was found. |
| 16 | #223 | `-ConsentPreview` | 0 | **PASS** | |
| 17 | #223 | `-LateTermination` | 0 | **PASS** | |
| 18 | #223 | `-Arm64` | 1 | SKIP (host display) | `DisplayTooSmall` |
| 19 | #223 | `-RetainedStorage` | 0 | **PASS** | |
| 20 | #223 | `-CrashPreview Saved` | 0 | **PASS** | The screenshot's local path is redacted. The dialog truncates the long path instead of wrapping it. |
| 21 | #223 | `-CrashPreview Unavailable` | 0 | **PASS** | |
| 22 | #223 | `-AgentOperationConsent` | 0 | **PASS** | |
| 23 | #223 | `-CommandPalette` | 0 | **PASS** | |
| 24 | #223 | `-SecondInstance` | 0 | **PASS** | |
| 25 | #223 | `-AccessKeyTips` | 0 | **PASS** | |
| 26 | #223 | `-UpdateRestart` | 0 | **PASS** | |
| 27 | #223 | `-UpdateRestartFailure` | 0 | **PASS** | |
| 28 | #3 (CI lane) | `-AltF4Close` | 0 | **PASS** | |
| 29 | #3 (CI lane) | `-RetainedReusableCancelRaceClose` | 0 | **PASS** | |
| 30 | #3 (CI lane) | `-RetainedReusableClose` | 0 | **PASS** | |
| 31 | #3 (CI lane) | `-AgentSandboxKill` | 0 | **PASS** | fake Kill Switch only |
| 32 | #3 (CI lane) | `-OwnedStartFailure` | 0 | **PASS** | |
| 33 | #3 (CI lane) | `-ImagePull` | 0 | **PASS** | fake pull only |
| 34 | #3 (CI lane) | `-CloseWithDialog` | 0 | **PASS** | |

A "SKIP (host display)" lane exits 1 from the harness's own display preflight, before any scenario step runs. Running those lanes needs at least 1920x1080 effective pixels; on this panel that means 150% display scale or lower. The display scale was not changed. #190 (Text200 Settings flake) has no lane at 100% text and was not exercised.

Mapping to #223 rows at 100% text, High Contrast off, Windows Dark mode:
- PASS: ConsentPreview, LateTermination, RetainedStorage, PseudoLocale, CrashPreview Saved and Unavailable, AgentOperationConsent, CommandPalette, SecondInstance, AccessKeyTips, UpdateRestart, UpdateRestartFailure.
- PASS for the OwnedSession scenario overall, but its row "Endpoint-free network delete confirmation" is x64-only and was not exercised.
- FAIL: PrerequisiteRetry and DialogGeometry (the User guide keyboard step).
- SKIP: Default, Maximize, LargeInventory, and Arm64.
- The audit rows recorded at Text200, HC, and HCT200 still need those modes.

## Phase B: owner-authorized real WSLc 3.1.0 qualification through the installed ARM64 Store build

- Install: [logs/03-arm64-install.txt](logs/03-arm64-install.txt).
- UI Automation run: [logs/03b-phase-b-ui-run.txt](logs/03b-phase-b-ui-run.txt).
- Screenshots: [screenshots/real-wslc/](screenshots/real-wslc/), PrintWindow captures of the PodWin window only.
- PodWin diagnostics: [logs/05-podwin-diagnostics/](logs/05-podwin-diagnostics/).

The UI was driven by a transient, in-memory Windows PowerShell 5.1 `System.Windows.Automation` harness, which was not committed. A Win32 process watcher (150 ms polls, [logs/04-teardown-verification.txt](logs/04-teardown-verification.txt)) recorded **zero** `wslc.exe`, `wsl.exe`, `wslhost.exe`, or `wslrelay.exe` processes from 20:01:40Z to 20:09:09Z.

Why B2 to B7 are gated on this SHA: at startup and on every Discover click, PodWin calls `prerequisites.CheckAsync(...).EnsureReady()` (`src/PodWin.Presentation/MainViewModel.cs:85`). `RuntimePrerequisites.CheckAsync` returns `UnsupportedArchitecture` for Arm64 before any WSL or SDK probe (`src/PodWin.Core/RuntimePrerequisites.cs:68-72`). `RuntimeCapabilities` also lists `UnsupportedArchitecture` for every non-x64 host (`src/PodWin.Core/RuntimeCapabilities.cs:189`). It additionally marks SDK routes as `UnreviewedSdkWindowsBuild` on builds outside 26100, 26200, and 26300 (`RuntimeCapabilities.cs:47`, `:187`), and this host runs build 28000. PodWin's `diagnostics.log` recorded `DiscoveryFailed HResult=-2146232800` (0x80131620, the default IOException HResult of `RuntimePrerequisiteException`) at each launch and at the Discover click.

| Step | Status | Evidence |
|---|---|---|
| **B1** Discovery and inventory | **PASS** for honest rendering and no mutation. The real session listing is **GATED**. | All six pages show "Container features aren't available on this PC" ("The prerequisite check reported 1 item that blocks discovery. PodWin has not changed Windows, WSL, or WSLc.") with Learn about Arm64 support, Settings, and User guide links ([B1-01](screenshots/real-wslc/B1-01-containers.png) to [B1-06](screenshots/real-wslc/B1-06-agent-sandboxes.png)). Environment shows `Unavailable (Arm64)` for the WSLc, session manager, and WSL versions and for inventory ([B1-05](screenshots/real-wslc/B1-05-environment.png)). The title bar reads "WSLc session details: WSLc unavailable". The session flyout's picker is disabled ("Couldn't discover sessions") and only Discover is enabled ([B1-07](screenshots/real-wslc/B1-07-session-flyout.png)). Clicking Discover at 20:02:33.61Z left the state unchanged ([B1-08](screenshots/real-wslc/B1-08-after-discover.png)), and no WSL-family process started. The baseline was unchanged, so the existing sessions (none) could not be listed through PodWin. |
| **B2** Owned or disposable session connect | **GATED (disabled on this SHA)** | No Connect, Create, or Observe control exists anywhere in the UI ([B1-07](screenshots/real-wslc/B1-07-session-flyout.png)). No consent prompt is reachable, so there is no real consent screenshot. `podwin-arm64-qual` was never created. |
| **B3** ARM64 image pull | **GATED (disabled on this SHA)** | The Images page has no Pull control ([B1-02](screenshots/real-wslc/B1-02-images.png)). Only fake pull coverage exists (lane 33). |
| **B4** Inspect, Logs, Stats, Events | **GATED (disabled on this SHA)** | Inventory is unavailable, so no container exists to open ([B1-01](screenshots/real-wslc/B1-01-containers.png)). |
| **B5** Agent Sandbox | **GATED (disabled on this SHA)** | Agent Sandboxes shows "MCP unavailable" with no Enable control, and only Refresh registry and Refresh retained data are present ([B1-06](screenshots/real-wslc/B1-06-agent-sandboxes.png)). PodWin's `settings.json` has `"AgentSandboxes":{"Enabled":false,...}`. |
| **B6** Consented ordinary container action | **GATED (disabled on this SHA)** | There are no container rows and no action controls. |
| **B7** Image or network removal | **GATED (disabled on this SHA)** | There are no image or network rows, and nothing disposable was created to remove. |
| **B8** Visual and accessibility spot matrix | **PASS** (screenshots captured; restore verified) | See the B8 table below. |
| Supplementary raw `wslc` CLI probe | **SKIPPED** | It would not be PodWin evidence. In addition, `wslc` 3.1.0 has no named-session create command, and container commands without `--session` target the default session, which this run must never touch. No mutating `wslc` or `wsl` command ran during this run. |

### B8 matrix (installed ARM64 app; Containers, Environment, Settings > About)

| State | How it was set | Screenshots |
|---|---|---|
| 1. Light, 100% text | PodWin Settings > Appearance = Light (in-app) | [containers](screenshots/real-wslc/B8-light-text100-1-containers.png), [environment](screenshots/real-wslc/B8-light-text100-2-environment.png), [settings-about](screenshots/real-wslc/B8-light-text100-3-settings-about.png) |
| 2. Dark, 100% text | PodWin Settings > Appearance = Dark (in-app) | [containers](screenshots/real-wslc/B8-dark-text100-1-containers.png), [environment](screenshots/real-wslc/B8-dark-text100-2-environment.png), [settings-about](screenshots/real-wslc/B8-dark-text100-3-settings-about.png) |
| 3. Windows High Contrast | `SystemParametersInfo(SPI_SETHIGHCONTRAST)` Flags 126 to 127; Windows applied `hcblack.theme` | [containers](screenshots/real-wslc/B8-highcontrast-text100-1-containers.png), [environment](screenshots/real-wslc/B8-highcontrast-text100-2-environment.png), [settings-about](screenshots/real-wslc/B8-highcontrast-text100-3-settings-about.png) |
| 4. 200% text | `HKCU\Software\Microsoft\Accessibility TextScaleFactor=200` plus a `WM_SETTINGCHANGE` broadcast. A fresh process read `UISettings.TextScaleFactor = 2`. PodWin was relaunched, because the running instance did not re-layout for a registry-only change; that is a limitation of the method, and those captures were discarded. | [containers](screenshots/real-wslc/B8-dark-text200-1-containers.png), [environment](screenshots/real-wslc/B8-dark-text200-2-environment.png), [settings-about](screenshots/real-wslc/B8-dark-text200-3-settings-about.png) |

Restore (before and after values in [logs/04-teardown-verification.txt](logs/04-teardown-verification.txt)):
- High Contrast Flags is back to 126. The "High Contrast Scheme" value was reset to its baseline empty string.
- `CurrentTheme` is back to `Custom.theme`, whose content hash is unchanged.
- AppsUseLightTheme and SystemUsesLightTheme are 0 and 0, matching the baseline. The accent color and wallpaper are unchanged.
- `TextScaleFactor` is unset again, matching the baseline, and a fresh process reads `UISettings.TextScaleFactor = 1`.

B8 observations, which are not classified as defects without review:
- In High Contrast, the "Container features aren't available" InfoBar's severity icon renders as a small "i" glyph with no visible circular background ([HC containers](screenshots/real-wslc/B8-highcontrast-text100-1-containers.png)).
- Settings > About shows "Version 1.4.1.0 · Microsoft Store" and no architecture. Arm64 appears only on the Environment page and in the notice's "Learn about Arm64 support" link.
- At 200% text, the title bar search collapses to an icon button and the navigation pane widens. No clipping was visible on the three captured pages.
- The UIA `SelectionItemPattern.Select` call on Appearance items raised `ElementNotEnabledException`, yet Light and Dark applied. The final reset to "Use Windows setting" read back as selected through UIA, but `settings.json` still said `"Appearance":"Dark"` at exit. This is moot, because the package and its data were uninstalled.

### Teardown and baseline integrity

Full detail is in [logs/04-teardown-verification.txt](logs/04-teardown-verification.txt).
- PodWin closed cleanly both times. `diagnostics.log` shows the complete `ShutdownRequested` to `ShutdownExitCompleted` sequence.
- `Remove-AppxPackage MightyB.PodWin_1.4.1.0_arm64__d0y5j9g26c5nc` succeeded. No PodWin package data, `%USERPROFILE%\.podwin`, `%LOCALAPPDATA%\wslc`, or startup registration remains.
- `wsl --list --verbose`, `wslc system session list --verbose`, and `wslc info --format json` are **identical** to the baseline: 0 differing lines each, no distros, and `Sessions: []`.
- No disposable WSLc artifact ever existed. `wslservice.exe` (pid 21376) was started at 19:14:40Z by the read-only Phase 0 baseline commands themselves and is still running; it is a service host, not a session.

## Reviewer note: this folder trips one docs contract test

`DocsContractTests.StoreVersionPinListIsComplete` scans every file under `tools`, `tests`, `src`, and `docs` for the literal Store version `1.4.1.0`. It requires the set of matching files to equal the runbook's pin list exactly. These logs quote `1.4.1.0` verbatim (package name, `Get-AppxPackage`, About text) and were not altered.

I checked this by copying this folder into a clean clone at `50c3759` and running:

`dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~DocsContractTests|FullyQualifiedName~ReleaseStringGuardTests"`

Result: **1 failed, 78 passed, 79 total**. The failure is `StoreVersionPinListIsComplete` (`DocsContractTests.cs:2173`). Without this folder, the same test passed in the Phase A full run. `PublicDocumentationHasNoDecisionHistoryDirectory` passed with this folder present.

CI (`build-and-test.yml`) runs on pushes to `dev`/`main` and on pull requests, so pushing this branch does not trigger it. A pull request opened from this branch would fail that test because of where the evidence lives, not because of product code. Review this evidence in the branch view, or move the folder outside `docs/` before opening any pull request. This branch is not meant to merge.

## Explicit remaining gaps (NOT proven by this run)

1. **Real WSLc 3.1.0 on ARM64 through PodWin is entirely unproven.** Every runtime row of #20 is gated at this SHA: consented inventory read, owned-session create, check state, and terminate, image pull and networks, Inspect, Logs, Stats, and Events, ordinary container actions, removal, and Agent Sandbox create, exec, and destroy through MCP with Kill Switch. Lifting the gate needs a separate Architect decision and a build that allows these operations on this host, including build 28000, which is not among the reviewed SDK builds.
2. **No real consent dialog** for a WSLc mutation was exercised. Consent UI is covered only by fake NativeSmoke lanes (01, 16, 22, 33).
3. **#236:** the hosted ARM64 and x64 Native UI run at the fixed head (its last acceptance criterion) is not provided by this physical run.
4. **#223:** not proven here:
   - the Text200, HC, and HCT200 modes;
   - the 6 display-preflight lanes;
   - the de-DE and es-ES runs, which this SHA cannot run;
   - triage of the 6 failing lanes (03, 06, 07, 08, 11, 15);
   - the lane 15 crash dialog root cause;
   - #190.
   Some failures happened while the owner was using the desktop; none were retried.
5. **Unit tests:** #230 reproduced without an observable handle owner. One untracked failure (`LocalDiagnosticsTests` ProcessCrash case) needs triage.
6. **#270:** reproduced on this SHA. The fix on `dev` (`86a2dbc8`) has not been verified on physical ARM64.
7. **Accessibility (#2):** no audible Narrator pass and no Accessibility Insights FastPass. B8 covers 3 pages at one window size, so it is a spot check, not an audit.
8. **x64 parity:** not run on this device.
9. **Store lifecycle (#17, #7):** not proven:
   - Store-delivered install, update, and Reset;
   - a signed sideload (the documented owner sideload needs an elevated Trusted People import, which this run avoided);
   - WACK;
   - running from the packaged install location instead of a loose layout.
   The Direct, Velopack, and community WinGet channels are out of scope (Store-only).
10. **ARM64 Store listing text, docs, and tests** are unchanged. The ARM64 gate stays in place.

## Draft comment for #20 (copy and paste; for review only)

```markdown
Physical ARM64 evidence for `50c3759c70f131b6c26326cda97de497327cdffa` (main, PodWin 1.4.1, Store channel) is on branch `evidence/arm64-qual-50c3759`:
`docs/evidence/arm64/2026-12-15-50c3759/arm64-qualification-report.md`. It needs an independent exact-head review.

Host: Surface Laptop for Business 15in 8th Ed (Snapdragon X2 Elite, firmware virtualization, SLAT and hypervisor on), Windows 11 Enterprise 26H1 build 28000.3784, WSL 3.1.0.0, wslc 3.1.0.0 (SessionManager 3.1.0). Package: `MightyB.PodWin` 1.4.1.0 arm64, SHA-256 `E90C64BA24807F3B1EAA374A22A97D424EDE55B26E688B1022B245F91C72152B`, registered in Developer Mode from the unmodified unsigned MSIX. This is not a Store install or a signed sideload.

Rows:
- Device, CPU, firmware virtualization, Windows edition and build, WSL and WSLc versions: recorded.
- Consented inventory read and the owned-session lifecycle: GATED (disabled on this SHA). `RuntimePrerequisites.CheckAsync` returns `UnsupportedArchitecture` before any probe (RuntimePrerequisites.cs:68-72). The UI shows "Container features aren't available on this PC", with no Connect, Create, or Pull controls. A process watch saw zero wslc or wsl processes, and the baseline (no distros, `Sessions: []`) was identical before and after.
- Agent Sandbox through MCP and Kill Switch: GATED ("MCP unavailable"). Fake-only coverage: native smoke `-AgentSandboxKill` and `-AgentOperationConsent` passed on ARM64.
- Image pull and networks on an owned session: GATED. Fake `-ImagePull` passed.
- Direct `win-arm64` install and update: not applicable (Store-only).
- Visual spot matrix on the installed ARM64 app (Light, Dark, High Contrast, 200% text): captured; Windows settings were restored and verified.

Conclusion: real WSLc 3.1.0 on physical ARM64 is still unproven, because PodWin gates it at this SHA. This evidence doesn't support lifting the gate on its own. A build that allows runtime operations on Arm64 and on build 28000, which isn't among the reviewed SDK builds (26100, 26200, 26300), would have to be qualified first. Refs #20.
```

## Draft comment for #236 (copy and paste; for review only)

```markdown
Physical ARM64 result for `50c3759c70f131b6c26326cda97de497327cdffa`, evidence branch `evidence/arm64-qual-50c3759`, file `docs/evidence/arm64/2026-12-15-50c3759/logs/02-arm64-native-smoke.txt`, lane `01-236-OwnedSession`.

- Command: `powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Test-Startup.ps1 -Executable .\artifacts\ci\arm64-native-smoke\PodWin.exe -OwnedSession -EvidenceDirectory <dir>`. Exit 0, 38.3 s, run once with no retry.
- The fix at this SHA (`tools\Test-Startup.OwnedSession.ps1:751-781`, from 0683e6a, #263) selects Dark with `Set-DialogAppearance 'Dark'` outside the x64-only block. It checks `PageTitle` `ItemStatus` for `;Theme=Dark;` before measuring, and restores the prior appearance in `finally`.
- Log: `SKIP: owned network read and Delete dialog are x64-only on this host.`, then `PASS: Terminate consent uses the caution title treatment.` and `MEASURED: Terminate consent [Dark] dialog background mean luminance=0.155`. The `-le 0.30` threshold and `-CheckTheme` are unchanged.
- The switch is meaningful on this host: the earlier Reconnect and Create consents in the same lane measured Light (0.990, 0.991) before the explicit Dark selection. The Windows app mode was Dark.
- Screenshot: `screenshots/native-smoke/01-236-OwnedSession/dialog-Terminate-consent-Dark.png`.

Not covered: the last acceptance criterion, which requires the ARM64 and x64 Native UI OwnedSession scenarios to pass on a hosted run at the fixed head. This is a physical-device run only. Refs #236.
```
