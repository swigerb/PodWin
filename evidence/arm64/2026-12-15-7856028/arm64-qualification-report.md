# PodWin ARM64 qualification — Run 3 (#20 real WSLc 3.1.0 only)

Executed autonomously on the owner's physical ARM64 device via GitHub Copilot Desktop under explicit owner
authorization; CI/automated test suites remain mutation-free. This is evidence only: no product code, test code,
XAML, workflow, `.squad/`, or `docs/` file was changed, and #223 native-smoke lanes and the unit-test suite were
intentionally not run (per the Run 3 scope).

## Metadata

| Field | Value |
|---|---|
| Probe SHA (built and installed) | `7856028de916caa5058d34e280f0cf53ef0250a4` (`origin/qual/arm64-wslc-probe`, DO NOT MERGE) |
| Probe commit | "DO NOT MERGE: qual(arm64): allow OS build 28000 on the #20 qualification probe" (parent `7bc37db2cfe5f38c4c23c67ffc933d357422aede`, the Run 2 probe) |
| Base `dev` SHA (merge-base) | `7f62e6362dfcb808cf68feeff87a4cd308ab1c40` (current `origin/dev` `3f68f572` was not used) |
| Evidence branch | `evidence/arm64-qual-7856028` |
| Date (UTC) | 2026-12-16 03:33Z–03:58Z (local 2026-12-15 22:33–22:58 EST) |
| Device | Microsoft Surface Laptop for Business 15in 8th Ed, Snapdragon X2 Elite (12 cores), 63.5 GB RAM, firmware 8.5140.155 |
| OS | Windows 11 Enterprise 26H1, build **28000.3784** (`28000.1.arm64fre.br_release.251103-1709`), ARM64 |
| WSL / WSLc | `wsl --version`: WSL 3.1.0.0, kernel 6.18.64.2-1; `wslc version`: 3.1.0.0; `wslc info`: SessionManagerVersion 3.1.0 |
| Display | 3270x2180 at 150% (effective 2180x1453); Dark theme; text scale 100%; High Contrast off |
| Channel | Store (`PodWinChannel=Store`, identity `MightyB.PodWin`) |
| Package | `PodWin.App_1.4.1.0_arm64.msix`, 106,678,482 bytes, SHA-256 `DC55FDF92B50187FEA391EDE5C97C0CE64C95D7259EC24CCD2CA08A1340BDCCF` |
| Installed as | `MightyB.PodWin_1.4.1.0_arm64__d0y5j9g26c5nc`, Architecture Arm64, IsDevelopmentMode True, unsigned (register mode); uninstalled at teardown |

Logs: [00-host-telemetry](logs/00-host-telemetry.txt) · [00-baseline-sessions](logs/00-baseline-sessions.txt) ·
[01-arm64-build](logs/01-arm64-build.txt) · [02-arm64-install](logs/02-arm64-install.txt) ·
[02b-real-wslc-steps](logs/02b-real-wslc-steps.txt) · [03-teardown-verification](logs/03-teardown-verification.txt) ·
[04-podwin-diagnostics](logs/04-podwin-diagnostics/)

## Precondition check

PASS. `origin/qual/arm64-wslc-probe` = `7856028`, not `7bc37db`. The ARM64 lifts from `7bc37db` remain
(`RuntimeCapabilities.cs:189-191`, `RuntimePrerequisites.cs:65-71`, `ContainersViewModel.Mutations.cs:87`,
`NetworksViewModel.cs:729`). The new commit adds build 28000 to the reviewed SDK Windows builds
(`RuntimeCapabilities.cs:46-48`), which lifts `UnreviewedSdkWindowsBuild`. The run confirms that no gate fired:
`SdkSessionOwnerFactory.Create` (which runs `RequireCapability`) completed and WSLc registered the session, so
session creation went past the point where Run 2 failed.

## Verdict

**#20 is NOT qualified by this run.** Neither PodWin gate blocked anything. The blocker is the **host**: WSL2
virtualization does not work on this device right now, so no WSLc VM can start. The disposable session read
returned `HCS_E_SERVICE_NOT_AVAILABLE`. `wsl --status` says "WSL2 is unable to start since virtualization is not
enabled on this machine". `vmcompute.exe` is absent even though `VirtualMachinePlatform` reports Enabled, and
Component Based Servicing has a pending reboot (`RebootPending=True`). PodWin's UI behaved honestly (it never
claimed success), but the steps that need a running VM could not pass.

| Step | Result | Evidence |
|---|---|---|
| B1 Discovery | **PASS** | [B1-01](screenshots/real-wslc/B1-01-launch.png), [B1-02](screenshots/real-wslc/B1-02-session-flyout.png), [B1-03](screenshots/real-wslc/B1-03-after-discover.png), [B1-04](screenshots/real-wslc/B1-04-environment.png) |
| B2 Owned session create & connect | **FAIL** (host virtualization unavailable; never reached Connected) | [B2-01](screenshots/real-wslc/B2-01-create-session-dialog.png)…[B2-09](screenshots/real-wslc/B2-09-flyout-after-session-ended.png), [B2R-01](screenshots/real-wslc/B2R-01-relaunch-retained.png)…[B2R-04](screenshots/real-wslc/B2R-04-flyout-after-reconnect.png) |
| B3 ARM64 image pull | **SKIP** (blocked by B2: no connected session, so the Images page offers no pull) | [B3-01](screenshots/real-wslc/B3-01-images-page.png), [B3-02](screenshots/real-wslc/B3-02-connect-flyout-no-target.png), [B3-03](screenshots/real-wslc/B3-03-environment-after-create.png) |
| B4 Inspect / Logs / Stats / Events | **SKIP** (blocked by B2/B3: no image, no container) | — |
| B5 Agent Sandbox (MCP temporarily on) | **FAIL**: `create_sandbox` → `SandboxOperationFailed` (2 attempts). MCP enable, handshake, `tools/list`, `list_sandboxes`, and disable all PASS. The deny-all exec test was NOT RUN because no sandbox existed | [B5-01](screenshots/real-wslc/B5-01-agent-sandboxes-mcp-off.png)…[B5-17](screenshots/real-wslc/B5-17-mcp-disabled.png) |
| B6 Consented ordinary container action | **SKIP** (blocked: no container exists) | — |
| B7 Image / network removal | **SKIP** (blocked: no disposable image or network was created) | — |
| B8 Visual spot check (Light, Dark, HC, 200%) | **PASS** (settings restored and verified) | [B8-01](screenshots/real-wslc/B8-01-light-100-containers.png), [B8-02](screenshots/real-wslc/B8-02-dark-100-containers.png), [B8-03](screenshots/real-wslc/B8-03-high-contrast-containers.png), [B8-04](screenshots/real-wslc/B8-04-text-200-containers.png) |
| Teardown & baseline integrity | **PASS** (13/13 rows match) | [03-teardown-verification](logs/03-teardown-verification.txt), [TD-close](screenshots/real-wslc/TD-close-exit-dialog.png) |

## Step details

### B1 — Discovery: PASS

- Launch (03:37:49Z) ran only `wsl --version` and `wslc info --format json` (watcher). The prerequisites row read
  "WSL and WSLc are ready." and the storage row "Private session storage is ready." The "WSLc is newer than
  tested" notice is shown and does not block.
- The flyout showed "Disconnected" and the picker "No external WSLc sessions discovered" (honest empty state).
  "Retry discovery" ran one `wslc info` and nothing else.
- Environment: Discovery and inventory, and Container logs, read "Supported on this PC". Owned-session image pull,
  Ordinary container actions, and Agent sandbox creation read "Not checked. The required WSLc version observation
  is not available yet." They stayed that way after the create.
- `wslc system session list` showed the header only until the consented create at 03:38:40Z. There were no
  unintended mutations.

### B2 — Owned session create & connect: FAIL

1. "Create session" opened the setup dialog (default name `PodWin`). The name was set to `podwin-arm64-qual` with
   2 CPUs and 2048 MiB. After Continue, the consent "Create & connect 'podwin-arm64-qual'?" listed the three steps,
   the retained VHDX location `%USERPROFILE%\.podwin\PodWin.Sessions.Store`, and "The default and external sessions
   are not used" ([B2-03](screenshots/real-wslc/B2-03-create-consent.png)). Approved at 03:38:39.9Z.
2. WSLc registered the session: `wslc system session list` showed `3  8996  podwin-arm64-qual`, and `wslc info`
   showed `{"CreatorPid":8996,"ID":3,"Name":"podwin-arm64-qual"}`. `owner-v2.json` was written (411 bytes). No
   VM process (vmmem/vmwp) appeared, and the storage folder stayed empty (no `storage.vhdx`).
3. Within about 1 s the UI reported **"PodWin could not confirm the outcome. The session state is unknown."**, the
   badge read "Detached · State unknown", and first-run read "Your PodWin session started. Check its state to
   continue." ([B2-05](screenshots/real-wslc/B2-05-after-create.png), [B2-06](screenshots/real-wslc/B2-06-flyout-outcome-unknown.png)).
4. Choosing "Check state" showed the consent "Check state of podwin-arm64-qual (ID 3)?"
   ([B2-07](screenshots/real-wslc/B2-07-check-state-consent.png)). Approved; the state was still unknown
   ([B2-08](screenshots/real-wslc/B2-08-after-check-state.png)).
5. **External interference (not PodWin):** Windows Update installed "Microsoft Defender for Endpoint plug-in for WSL"
   2.26.1102.1 (`MDE.WSL_arm64`, 03:42:34–03:43:51Z). Restart Manager shut down "WSL Service" at 03:43:35Z and
   restarted it at 03:43:51Z. Session ID 3 (`wslcsession.exe` 26980) and the baseline `wslservice.exe` 19776 exited
   at 03:43:34.95Z. PodWin then correctly showed "Detached · Stopped"
   ([B2-09](screenshots/real-wslc/B2-09-flyout-after-session-ended.png)).
6. Following the UI's recovery text, PodWin was closed ("Close PodWin and release its session?" → "Release and
   close", [B8-close1](screenshots/real-wslc/B8-close1-exit-dialog.png)) and relaunched. "Reconnect" showed the
   consent "Reconnect & connect to 'podwin-arm64-qual'?" ([B2R-02](screenshots/real-wslc/B2R-02-reconnect-consent.png)).
   After approval the result was the same "outcome unknown" ([B2R-03](screenshots/real-wslc/B2R-03-after-reconnect.png),
   [B2R-04](screenshots/real-wslc/B2R-04-flyout-after-reconnect.png)).
7. **Root cause (host).** A single read-only inventory read against the same disposable session,
   `wslc --session podwin-arm64-qual image list --format json`, returned exit 1:
   `The operation could not be started because a required feature is not installed.` / `Error code:
   HCS_E_SERVICE_NOT_AVAILABLE`. Read-only host checks:
   - `HypervisorPresent=True`
   - `VirtualMachinePlatform` InstallState=1 (Enabled)
   - `vmcompute`/`hns`/`vmms` services not present; `vmcompute.exe` absent
   - CBS `RebootPending=True`, `PendingFileRenameOperations` present; last boot 2026-12-15T17:27:47Z
   - `wsl --status`: "WSL2 is unable to start since virtualization is not enabled on this machine. … Enable 'Virtual
     Machine Platform' by running: wsl.exe --install --no-distribution"

   A pending servicing reboot fits these facts, but this run did not prove it.
8. **How PodWin reached "outcome unknown" (code trace on the probe SHA):** the verify step calls
   `OwnedSessionService.ObserveWithReadCoreAsync` (`src/PodWin.Core/OwnedSession.cs:452-485`). It runs discovery, then
   `wslc --session <name> container list …` and `image list …` (`WslcClient.cs:35-54`), and returns Running only if
   those reads succeed. A non-zero `wslc` exit raises `WslcCommandException` (an `IOException`), which
   `SessionLaunchFlowViewModel.LaunchAsync` maps to `OutcomeUnknown` (`SessionLaunchFlowViewModel.cs:385-394`). The
   watcher saw two short-lived `wslc.exe` processes during create whose command lines exited before capture, so
   their exact arguments are not proven.
9. Not met: "no 'outcome unknown'". On orphaned files: the retained `owner-v2.json` and empty `storage` folder are
   the documented retained-storage behavior ("PodWin never deletes the retained disk or ownership record"); they
   were removed manually at teardown. The Run 2 B2 defect (record written before the build gate threw) did not
   recur; with the gate lifted, the record is ordinary retained storage.

### B3 — ARM64 image pull: SKIP (blocked by B2)

The Images page showed only "Connect a WSLc session / Images appear here after you connect." and no pull button
(`ImagesPullOpenButton` is absent). "Connect WSLc session" opened the flyout, which had no connectable target: the
picker was disabled with "No external WSLc sessions discovered", and the owned target can be connected only after a
Running observation ([B3-02](screenshots/real-wslc/B3-02-connect-flyout-no-target.png)). Any pull would also need
the VM that HCS cannot start.

### B4 — Inspect, Logs, Stats, Events: SKIP (blocked by B2/B3)

There is no connected session, no image, and no container.

### B5 — Agent Sandbox with MCP temporarily on: FAIL (MCP enable and disable PASS)

1. "Enable MCP" showed the consent "Enable agent MCP for this launch?" ("This PodWin launch only … Commands run in a
   private WSLc session container with networking disabled …") ([B5-02](screenshots/real-wslc/B5-02-mcp-enable-consent.png)).
   After "Enable for this launch" the badge read "MCP on" ([B5-03](screenshots/real-wslc/B5-03-mcp-enabled.png)).
   The client config was copied through "Copy client config" and the clipboard was restored. The config preview is
   blacked out in the screenshots because it contains the local user path and the per-launch pipe name.
2. The agent client (stdio JSON-RPC to `podwin-mcp.exe`) succeeded on `initialize` (server `PodWin` 1.4.1, protocol
   `2025-11-25`), `tools/list` (`create_sandbox, exec_command, list_sandboxes, destroy_sandbox`), and
   `list_sandboxes` (`{"sandboxes":[]}`).
3. `create_sandbox {"image":"alpine:latest","runtime_ttl_seconds":900,"command_timeout_seconds":60}` showed the
   consent "Create a sandbox for a local agent?": Requested by "A local agent over MCP", Sandbox ID
   `8de90b46-78ba-422a-a7cb-f161e8930ff8`, Image `alpine:latest`, 2 CPUs · 2048 MiB, **Allowed hosts "None
   (deny-all)"**, and "starts one container with networking disabled"
   ([B5-04](screenshots/real-wslc/B5-04-create-consent.png)). Approved at 03:45:13.24Z. A sandbox WSLc session
   started (`wslcsession.exe` 03:45:13.64Z), and the response came at 03:45:13.72Z:
   `{"content":[{"type":"text","text":"SandboxOperationFailed"}],"isError":true}`. The session exited at
   03:45:13.88Z.
4. Because the first attempt followed the external WSL Service restart, it was re-attempted **exactly once**
   (03:48:17Z, Sandbox ID `603c97b1-99c9-4b6b-8b55-5db1e7f689c8`,
   [B5-10](screenshots/real-wslc/B5-10-attempt2-create-consent.png)). It returned the same `SandboxOperationFailed`
   about 55 ms after the sandbox session started.
5. Both sandbox owner records read `"Ready":true,"SessionId":1,"DiskName":null`. Session create, start, and
   discovery therefore succeeded, and the failure came at the step that needs the VM (image pull/container start).
   That matches `HCS_E_SERVICE_NOT_AVAILABLE`. The MCP boundary intentionally returns fixed codes without details
   (`SandboxMcpTools.cs:101-114`), and PodWin's diagnostics log recorded **no event** for either failure.
6. No sandbox existed, so the deny-all egress `exec_command` test (`wget` to `example.com` and `1.1.1.1`) and
   `destroy_sandbox` were **not run**. Deny-all is evidenced only by the consent ("Allowed hosts None (deny-all)")
   and by settings.
7. "Disable MCP" needed no prompt, and the badge returned to "MCP off" ([B5-17](screenshots/real-wslc/B5-17-mcp-disabled.png)).
   `settings.json` read `AgentSandboxes.Enabled=false` and `NetworkPolicy.AllowedHosts=[]`, and no `AgentMcp` named
   pipe remained.

### B6 / B7: SKIP

No container, image, or test network was created in the disposable session, so no consented container action or
removal could be exercised. No removal was faked through the CLI.

### B8 — Visual spot check: PASS

| Mode | Containers | Settings / About |
|---|---|---|
| Light 100% (in-app Appearance) | [B8-01-light-100-containers](screenshots/real-wslc/B8-01-light-100-containers.png) | [B8-01-light-100-settings-about](screenshots/real-wslc/B8-01-light-100-settings-about.png) |
| Dark 100% (in-app Appearance) | [B8-02-dark-100-containers](screenshots/real-wslc/B8-02-dark-100-containers.png) | [B8-02-dark-100-settings-about](screenshots/real-wslc/B8-02-dark-100-settings-about.png) |
| High Contrast (SPI flags 126→127→126) | [B8-03-high-contrast-containers](screenshots/real-wslc/B8-03-high-contrast-containers.png) | [B8-03-high-contrast-settings-about](screenshots/real-wslc/B8-03-high-contrast-settings-about.png) |
| 200% text (`TextScaleFactor=200`, relaunch) | [B8-04-text-200-containers](screenshots/real-wslc/B8-04-text-200-containers.png), [scrolled](screenshots/real-wslc/B8-04-text-200-containers-scrolled.png) | [B8-04-text-200-settings-about](screenshots/real-wslc/B8-04-text-200-settings-about.png) |

- Each Settings shot shows the About card ("Version 1.4.1.0 · Microsoft Store", Apache License 2.0, the publisher
  credit, and the "Microsoft WSLc setup" link) and the WSLc notice.
- The first Light attempt did not apply: the UIA selection targeted the wrong element. Those images were deleted,
  and the shots were retaken after verifying that the picker selection read `Light` and `settings.json` read
  `Appearance=Light`. Afterward Appearance was reset to "Use Windows setting" (`System`).
- At 200% the setup card is not clipped. `FirstRunSetupScrollViewer` is vertically scrollable (view 54.9%) and the
  rest is reachable by scrolling.
- Observation, not judged a defect: in High Contrast, the InfoBar informational icon renders as a bare "i" without
  its circular fill.
- Restoration was verified: High Contrast flags 126 with scheme `''`, `TextScaleFactor` unset,
  `AppsUseLightTheme`/`SystemUsesLightTheme` 0/0, and `Custom.theme` SHA-256 unchanged
  (`61E8DA55…8D891916`).

## Teardown and baseline integrity: PASS

- PodWin was closed through the UI with "Release and close" ([TD-close](screenshots/real-wslc/TD-close-exit-dialog.png)).
  The diagnostics log shows `ShutdownRequested` through `ShutdownExitCompleted`. The session ended together with
  PodWin, and the session list was header-only afterward, so no CLI terminate was needed.
- `%USERPROFILE%\.podwin` was removed after its contents were listed: the owned-session record, the empty storage
  folder, and two sandbox roots, each with an empty storage folder. The package was uninstalled (LocalState gone),
  the registered layout was deleted, and the watcher was stopped.
- Every row matches the baseline: no distros, no WSLc sessions, PodWin not installed, `.podwin`/LocalState/
  `%LOCALAPPDATA%\wslc` absent, no AgentMcp pipe, and theme/High Contrast/text scale identical. The only difference
  is the `wslservice.exe` PID, which changed because of the Windows Update restart described above.
- No pre-existing session was touched; the baseline had none.

## Remaining gaps / not proven

- #20 B2–B7 on a host where WSL2 can start a VM. The image pull, container, Inspect/Logs/Stats/Events, consented
  container action, image/network removal, and sandbox exec/egress/destroy paths are all unproven on ARM64.
- That a reboot (or `wsl.exe --install --no-distribution`) fixes `HCS_E_SERVICE_NOT_AVAILABLE` on this device. This
  is an owner action and outside this run's authorization.
- Deny-all egress at runtime; only the consent text and settings are evidenced.
- x64 parity, Store-installed lifecycle/updates (#17), audible Narrator / Accessibility Insights FastPass (#2), and
  #223 lanes (out of Run 3 scope).
- The arguments of the two short-lived `wslc.exe` processes during create (they exited before the 150 ms watcher
  captured them).

## Owner next steps (not performed)

1. Make WSL2 virtualization work on this Surface. Read-only facts: CBS `RebootPending=True`, `vmcompute.exe` absent,
   `VirtualMachinePlatform` Enabled. A reboot is the first thing to try, then confirm `wsl --status` no longer says
   "WSL2 is unable to start". Its own guidance is `wsl.exe --install --no-distribution` (elevated).
2. Re-run Run 3 B2–B7 on the same probe SHA.
3. Decide whether to file the candidate issue below.

## Draft comment for #20

```markdown
Refs #20 — Run 3 physical ARM64 real-WSLc 3.1.0 qualification on probe `7856028de916caa5058d34e280f0cf53ef0250a4`
(evidence: `evidence/arm64-qual-7856028`, `evidence/arm64/2026-12-15-7856028/`).

Host: Surface Laptop 15" (Snapdragon X2 Elite), Windows 11 26H1 build 28000.3784 ARM64, WSL/WSLc 3.1.0.0,
Store channel, MSIX SHA-256 DC55FDF92B50187FEA391EDE5C97C0CE64C95D7259EC24CCD2CA08A1340BDCCF.

- B1 discovery: PASS (read-only; honest empty inventory; no gate fired, so the ARM64 and build-28000 lifts are effective).
- B2 owned session: FAIL. The consented create registered `podwin-arm64-qual` (ID 3), but PodWin ended in
  "could not confirm the outcome" on create, on Check state, and on Reconnect. Root cause is the host: the same
  session's `wslc --session podwin-arm64-qual image list` returned `HCS_E_SERVICE_NOT_AVAILABLE`; `wsl --status`
  says WSL2 cannot start; `vmcompute.exe` is absent with CBS RebootPending=True.
- B3/B4/B6/B7: SKIP (blocked by B2; no VM).
- B5: FAIL. MCP enable/handshake/disable PASS; the `create_sandbox` consent showed "Allowed hosts None (deny-all)";
  the result was `SandboxOperationFailed` twice (sandbox owner record Ready, no disk). The exec/egress/destroy tests did not run.
- B8: PASS (Light, Dark, HC, 200% text; settings restored).
- Teardown: PASS (baseline intact; package uninstalled; MCP off).
- Interference: Windows Update's "Microsoft Defender for Endpoint plug-in for WSL" install restarted WSL Service at
  03:43:35Z, ending the first session (not PodWin).

#20 remains open. Next: fix host virtualization (reboot / `wsl.exe --install --no-distribution`), then re-run B2–B7.
dev and main stay ARM64-gated.
```

## Candidate issue draft (owner decision; not filed)

```markdown
Title: Owned-session create/reconnect hides the actionable WSLc error behind "outcome unknown"

Observed (ARM64 probe 7856028, WSLc 3.1.0, build 28000.3784): WSL2 could not start a VM
(`wslc --session <name> image list` → `HCS_E_SERVICE_NOT_AVAILABLE`; `wsl --status` → "WSL2 is unable to start
since virtualization is not enabled"). PodWin's first run still said "WSL and WSLc are ready." Create, Check state,
and Reconnect each ended in "PodWin could not confirm the outcome. The session state is unknown." with no HResult in
diagnostics.log, and agent `create_sandbox` returned `SandboxOperationFailed`, also with no diagnostics event.

Code: the verify read's `WslcCommandException` is mapped to OutcomeUnknown (SessionLaunchFlowViewModel.cs:385-394);
the prerequisite check relies on the SDK MissingComponents report (RuntimePrerequisites.cs:96-109), which did not
flag the platform while Windows reports VirtualMachinePlatform Enabled with a pending servicing reboot.

Ask: surface a specific, actionable host-virtualization message (and record the HResult in diagnostics) instead of
"outcome unknown"; consider whether first-run should detect "WSL2 cannot start". No fix is proposed here.
Evidence: evidence/arm64-qual-7856028 (evidence/arm64/2026-12-15-7856028/).
```

## Hygiene

- All files live under `evidence/arm64/2026-12-15-7856028/`, with nothing under `docs/` and no code edits.
- Logs are redacted: `<user>`, `<host>`, `<user-sid>`, and the MCP pipe names. An OCR scan of the screenshots found
  no username or host text, and the MCP config preview regions are blacked out. The publisher credit "Brian Swiger
  (mightybs.com)" in About is public product text.
- The transient UIA/MCP scripts, the build clone, and the registered layout lived under `%TEMP%` and were deleted
  after the push.
