# PodWin ARM64 real-WSLc 3.1.0 qualification: Run 3b (post-reboot re-run of #20 B2-B7)

## Metadata

| Field | Value |
|---|---|
| Probe SHA | `7856028de916caa5058d34e280f0cf53ef0250a4` (`qual/arm64-wslc-probe`, non-mergeable; lifts only the ARM64 gate and adds build 28000 to the reviewed builds) |
| Probe base `dev` SHA | `7f62e6362dfcb808cf68feeff87a4cd308ab1c40` (`origin/dev` is now `3d405eafcc3636be4a4f9d31ff44725f741448b7`; not used) |
| Evidence branch | `evidence/arm64-qual-7856028` (this folder is added on top of Run 3's `evidence/arm64/2026-12-15-7856028/`) |
| Date | 2026-12-16, 12:02-12:25 UTC (07:02-07:25 local, UTC-5); last boot 2026-12-16 06:56:04 local |
| Device | Microsoft Surface Laptop for Business 15in 8th Ed, Snapdragon X2 Elite @ 4.03 GHz, `PROCESSOR_ARCHITECTURE=ARM64` |
| Windows | 26H1, build 28000.3784 (registry `ProductName` still reads "Windows 10 Enterprise", as on all Windows 11 builds) |
| WSL | `wsl --version`: WSL 3.1.0.0, kernel 6.18.64.2-1, WSLg 1.0.79; `wslc` 3.1.0.0 |
| Channel | Store (`MightyB.PodWin`, Store build configuration, `-p:PodWinChannel=Store`) |
| Package | `PodWin.App_1.4.1.0_arm64.msix`, 106,678,582 bytes, SHA-256 `96907F5B406DDA58708D0E09CC17F0A443087F55E62BA1D10DD3316101D02F2E`; unsigned; registered in Developer Mode as `MightyB.PodWin_1.4.1.0_arm64__d0y5j9g26c5nc`, Architecture `Arm64`, `PodWin.exe` PE machine `0xAA64` |
| Display | Window 1800x1280 px; theme Dark (`AppsUseLightTheme=0`), High Contrast off (flags 126), text scale 100% (no `TextScaleFactor`); none were changed in this run |

Executed autonomously on the owner's physical ARM64 device via GitHub Copilot Desktop under explicit owner
authorization; CI/automated test suites remain mutation-free. No product code, test code, XAML, workflow, or
`.squad/` file was changed. No unit tests or #223 native-smoke lanes were run (owner instruction for Run 3).

## Verdict

**#20 steps B2-B7 PASS on physical ARM64 after the reboot.** Run 3's blocker was the host, not PodWin: before
the reboot WSL2/HCS was unavailable (`HCS_E_SERVICE_NOT_AVAILABLE`); after the reboot the same PodWin package
created, connected, pulled, inspected, ran a deny-all agent sandbox, stopped and deleted a container, removed an
image, and terminated its session, all through PodWin's own consent dialogs.

| Step | Status | Evidence |
|---|---|---|
| Host virtualization (post-reboot) | PASS | `logs/00-host-telemetry.txt` |
| B1 Discovery | Not re-run (Run 3 PASS). Launch prerequisites read "WSL and WSLc are ready." | `B2-00-launch.png` |
| B2 Owned session create & connect | **PASS** | `B2-01`..`B2-05` |
| B3 ARM64 image pull | **PASS** | `B3-01`..`B3-05` |
| B4 Inspect, Logs, Stats, Events | **PASS** (container created by a CLI fixture; see below) | `B4-01`..`B4-11` |
| B5 Agent Sandbox (MCP temporarily on) | **PASS** | `B5-01`..`B5-11`, MCP transcript in `logs/02b-real-wslc-steps.txt` |
| B6 Consented ordinary container action | **PASS** (Stop, then Delete) | `B6-01`..`B6-06` |
| B7 Image removal | **PASS** | `B7-01`..`B7-03` |
| B8 Visual matrix | Not re-run (Run 3 PASS) | `../2026-12-15-7856028/` |
| Teardown and baseline integrity | **PASS** (13/13 baseline rows match) | `logs/03-teardown-verification.txt`, `TD-01`..`TD-03` |

Screenshots are under `screenshots/real-wslc/`. The full UIA step log, CLI fixture lines, and MCP transcript
are in `logs/02b-real-wslc-steps.txt`.

## Host virtualization after the reboot

| Read | Run 3 (2026-12-16 03:54Z, before reboot) | Run 3b (12:02Z, after reboot) |
|---|---|---|
| `wsl --status` | "WSL2 is unable to start since virtualization is not enabled on this machine." | Default Version 2; only the WSL1 notice (WSL1 optional component is not enabled, which is expected) |
| `vmcompute` service | not present | present, Running (Manual) |
| `hns` service | not present | Running (Manual) |
| `%windir%\System32\vmcompute.exe` | absent | present |
| CBS `RebootPending` | True | False |
| `PendingFileRenameOperations` | present | absent |
| VirtualMachinePlatform | Enabled (1) | Enabled (1) |
| HypervisorPresent | True | True |

`hcsdiag list` needs administrator or Hyper-V Administrators membership and was not elevated
("Insufficient privileges"). HCS was instead proven by B2: creating the session started a VM worker
(`vmwp.exe` pid 480) and WSLc listed session ID 1. The pending servicing reboot is the most likely cause of
Run 3's failure. That fits the before/after reads, but the run does not prove which pending operation
restored `vmcompute`.

## Step details

### B2: Owned session create & connect (PASS)
- First-run card, Create session. In the setup dialog the name was changed from `PodWin` to
  `podwin-arm64-qual` (2 CPUs, 2048 MiB).
- Consent (`B2-03-create-consent.png`): "Create & connect 'podwin-arm64-qual'?" with the ordered steps
  "1. create the private PodWin WSLc session with these settings and start its VM; 2. verify that the exact
  session is running; 3. read its container, image, and volume inventory." Approved at 12:09:58.870Z.
- +1 s "Checking…", **+4 s "WSLc session details: Connected · PodWin session"** (12:10:02.735Z). The flyout
  shows "Connected · PodWin session. PodWin-owned" and enables Disconnect, Terminate, Watch session events and
  Check state (`B2-05`). There was no "outcome unknown" state.
- Watcher (`logs/03-teardown-verification.txt`): `wslcsession.exe` (12:09:59.756Z), PodWin's verify read
  `wslc --session podwin-arm64-qual container list --all --no-trunc --format json`, `vmwp.exe` pid 480 and
  `wslrelay.exe` started. At 12:10:00.164Z WSLc listed `1  22616  podwin-arm64-qual`, where 22616 is PodWin's pid.
- Storage: `%USERPROFILE%\.podwin` did not exist at baseline. The only listing of it was taken at teardown, and
  it held exactly `PodWin.Sessions.Store\owner-v2.json` (411 bytes) and `storage\storage.vhdx` (77,594,624
  bytes), with no orphaned or extra files.

### B3: ARM64 image pull (PASS)
- Images, Pull image…, reference `alpine:latest`, then "Review pull…".
- Consent (`B3-03`): "Pull this image? Download alpine:latest into podwin-arm64-qual? … No environment will be
  created or started." Approved at 12:11:05.285Z.
- Progress "Pulling: latest layer 0 bytes; total unknown". At +5 s the outcome card appeared, reading
  "Pull completed. Image pull completed. Refresh inventory to see the current images." After
  "Refresh inventory from this pull result" the row reads **"alpine:latest, 8.3 MB, Not in use (0 containers)"**,
  ID `d465dffe275a` (`B3-05`).
- Read-only CLI check: `image inspect alpine:latest` gives `Architecture=arm64 Os=linux`, digest
  `alpine@sha256:deacde40308b959536d03736c06b3d40e090189155a25fe244ec5c606cf9dc2e`.

### B4: Inspect, Logs, Stats, Events (PASS)
- **Container fixture (disclosed):** this SHA has no PodWin UI that runs an ordinary container.
  `OwnedSessionService.RunContainerAsync` (`src/PodWin.Core/OwnedSession.cs:322`) has no production caller,
  only tests, and the Compose page shows only an empty state. The owner-authorized fixture ran in the
  disposable session only:
  `wslc --session podwin-arm64-qual container run --detach --name podwin-qual-c1 alpine:latest sh -c "i=0; while true; do echo podwin-qual-tick $i; i=$((i+1)); sleep 2; done"`.
  It returned `b221b23a5004…`, `Platform.architecture=arm64`, `State=running`. Every read and action below
  went through PodWin's UI.
- Containers: "Snapshot · 1 of 1 container"; row "podwin-qual-c1, Running, Up 24 seconds, image alpine:latest"
  (`B4-01`).
- Inspect (`B4-03`): the Environment variables card shows `PATH=<redacted>` and offers "Reveal environment
  values" (not used). The raw inspect JSON (UIA name "Container inspect JSON with environment values redacted by
  default") shows the real `Cmd`, `"Env": ["PATH=<redacted>"]`, and `"NetworkMode": "bridge"`.
- Logs (`B4-05`): Follow gives "Following logs" with live lines
  `[stdout] 2026-12-16T12:12:26.641548200Z podwin-qual-tick 25` … `tick 36`. Stop worked (`B4-06`).
- Stats: consent "Read resource usage for 'podwin-arm64-qual' (ID 1)? … one finite CPU and memory snapshot …
  It will not start monitoring or poll automatically." Then "Resource usage snapshot complete." with the row
  **podwin-qual-c1, b221b23a5004, CPU 0.00%, 608 KiB / 1.9 GiB** (`B4-08`).
- Events: dialog "Watch session events: podwin-arm64-qual", "Start consents to watch future events from this
  exact Running PodWin-owned session …". Start watching gives "Watching this exact session." While it watched,
  a second fixture `container run --rm --name podwin-qual-evt alpine:latest echo podwin-qual-event` produced
  six live rows: container create, network connect, container start, network disconnect, container die,
  container destroy (12:14:11.597Z-12:14:11.885Z) (`B4-11`). Stop watching gives "Watch stopped."

### B5: Agent Sandbox with MCP temporarily enabled (PASS)
- MCP enable consent (`B5-02`): "Enable agent MCP for this launch? Applies to: This PodWin launch only … Each
  create, execute, and destroy request still requires fresh, specific confirmation … Commands run in a private
  WSLc session container with networking disabled." Approved, giving "MCP on" (`B5-03`).
- Agent: the App-issued sidecar `podwin-mcp.exe` over stdio. `initialize` returned server PodWin 1.4.1,
  protocol 2025-11-25; tools are `create_sandbox, exec_command, list_sandboxes, destroy_sandbox`.
- `create_sandbox {image: alpine:latest, runtime_ttl_seconds: 900, command_timeout_seconds: 60}`.
  - Consent `B5-04`: "Create a sandbox for a local agent? … Allowed hosts: None (deny-all) … 2 CPUs · 2048 MiB".
  - Result: sandbox `78a6f337-b30f-44a5-9f02-4562dae7433e`, container `9141c5e0ad83…`, `state: running`.
  - PodWin created private session ID 2 (`78a6f337b30f44a59f024562dae7433e`) for it.
- `exec_command`.
  - Consent `B5-05` shows the "Command (exact argv, not a shell)".
  - Result `exit_code 0`. stdout and stderr:
    - `arch=aarch64`
    - links: only `1: lo: <LOOPBACK,UP,LOWER_UP>`; addrs: only `inet 127.0.0.1/8`; routes: (none)
    - `wget_ip_exit=1` with stderr `wget: can't connect to remote host (1.1.1.1): Network unreachable`
    - `nslookup: can't connect to remote host (192.168.0.1): Network unreachable`
  - **Deny-all egress held: no non-loopback interface, no route, and IP and DNS egress both unreachable.**
    (`nslookup_exit=0` is the exit status of `tail`, not of `nslookup`.)
- `destroy_sandbox` (consent `B5-06`) returned `destroyed: true`, and `list_sandboxes` returned `[]`.
  At 12:16:13Z session 2's `vmwp.exe` (pid 25700), `wslrelay.exe` (9776) and `wslcsession.exe` (4316) exited,
  along with the MCP sidecar (17916), which exited when the client closed. At 12:16:19Z WSLc listed only
  session 1.
- Destroy keeps the sandbox disk, as the consent says. The Agent Sandboxes page listed "Retained data status:
  Retained", 66.0 MB. It was removed through the page's consented "Permanently remove retained data for
  sandbox 78a6f337?" (`B5-08`), giving "No retained sandbox data" and the folder absent (diagnostics:
  `SandboxStorageRemoved`).
- MCP disable (no prompt) gives "MCP off". `settings.json` has `AgentSandboxes.Enabled=false` and
  `NetworkPolicy.AllowedHosts=[]`, and 0 `AgentMcp` named pipes remained. The `B5-11` screenshot is scrolled to
  the retained-data section, so the "MCP off" badge is evidenced by UIA (`AgentMcpBadge='MCP off'`) rather
  than that image.

### B6: Consented ordinary container action (PASS)
- Details, Container lifecycle actions. The menu offered Start (disabled: "The container is not positively
  stopped and cannot be started."), Stop, Restart and Delete.
- **Stop** consent (`B6-02`): "Stop container podwin-qual-c1? … Short ID b221b23a5004 … Session
  podwin-arm64-qual … Stop podwin-qual-c1 (b221b23a5004) in this exact session." Approved at 12:17:58.669Z.
  PodWin ran `wslc --session podwin-arm64-qual container stop b221b23a5004…`, then reported "The container was
  stopped and inventory was refreshed." (+12 s). Details then show "Exited (137) Less than a second ago"
  (`B6-03`), and the CLI read-back shows `State=exited Status=Exited (137)`.
  Exit 137 (SIGKILL) is expected: `sh` as PID 1 ignores SIGTERM, so WSLc killed it when its stop timeout ran out.
- **Delete** (cleanup, also consented, `B6-05`): "Delete container podwin-qual-c1? … This cannot be undone."
  Result: "The container was deleted and inventory was refreshed.", "0 of 0 containers"; the CLI
  `container list --all` is empty.

### B7: Image removal (PASS)
- Images row "alpine:latest, 8.3 MB, Not in use (0 containers)", then More actions, Remove image.
- Consent (`B7-02`): "Remove alpine:latest (d465dffe275a)? … Session podwin-arm64-qual … In use by
  d465dffe275a: 0 … Force removal No".
- Result: "d465dffe275a alpine:latest: removed." After refresh the page shows "No images", "0 containers ·
  0 images" (`B7-03`), and the CLI `image list` is empty.

## Teardown and baseline integrity (PASS)
- Session terminated through the consented "Terminate podwin-arm64-qual (ID 1)? … No other session is
  affected" (`TD-01`). WSLc then listed zero sessions.
- PodWin closed through "Close PodWin and release its session?", then "Release and close" (`TD-03`). The
  process exited in 1 s, and the diagnostics show `ShutdownExitCompleted`.
- PodWin keeps the session disk by design: `storage.vhdx` (77,594,624 bytes) and `owner-v2.json` remained.
  Because `%USERPROFILE%\.podwin` did not exist at baseline, it was removed manually after PodWin exited.
- Then `Remove-AppxPackage`, which also removed LocalState, and deletion of the unpacked package folder and
  the temporary harness.
- Diff against `logs/00-baseline-sessions.txt`: **13/13 rows match**. Those rows are:
  - the same `wslservice` pid 6604, and no other WSL/VM processes
  - no distros
  - zero WSLc sessions
  - package not installed
  - `.podwin`, LocalState and `%LOCALAPPDATA%\wslc` absent
  - theme, High Contrast and text scale unchanged
- Redacted PodWin diagnostics: `logs/04-podwin-diagnostics/diagnostics.log` (no failure events; every
  `HResult=none`) and `settings.json`.

## Observations (not failures; candidates for triage)
1. **Session events list accessibility name.** Each event row's UIA name is the raw record text, for example
   `SessionEventRow { LocalTime = 07:14:11.597, UtcTimestamp = 2026-12-16T12:14:11.597Z, ResourceType = container, Action = create, Identifier = eaecbdf5… }`.
   Narrator would read that aloud. The visual rendering is clean (`B4-11`). This was observed through UIA only;
   no audible Narrator check was run.
2. **Stale pull outcome.** After B7 removed the image, the Images page still showed B3's "Pull completed. Image
   pull completed. Refresh inventory to see the current images." card above "No images".
3. **Disabled menu item.** The container lifecycle menu exposes a disabled UIA MenuItem "Container action
   unavailable" even when Stop, Restart and Delete are available. PrintWindow does not capture menu popups, so
   whether it is visible was not confirmed.
4. **Session VM idle stop.** The owned session's `vmwp.exe` exited while idle and a new one started on the next
   command: pid 480 exited at 12:10:57Z and pid 21648 started at 12:11:05Z (pull); pid 21648 exited at 12:18:45Z
   (about 45 s after the stop command) and pid 8448 started at 12:19:01Z. The session itself stayed listed, and
   PodWin stayed "Connected". This matches PodWin's statement that reads can start an idle session VM.
5. **Build reproducibility.** Rebuilding the same SHA from a clean clone produced different MSIX and DLL hashes
   than Run 3's build. This was not investigated.

## Remaining gaps / not proven
- **Not product-mergeable evidence.** The probe lifts the ARM64 gate and adds build 28000 only on
  `qual/arm64-wslc-probe`; `dev` and `main` remain gated until an independent exact-head review decides.
- Containers were created by a CLI fixture because this SHA has no PodWin "run container" UI. Running a
  container through PodWin is not proven.
- Start and Restart, network create/remove, volumes and registry login were not exercised. Image pull was from
  the default registry only.
- Isolation is not independently qualified, and allowlisting beyond deny-all, token metering and disk
  reclamation are unavailable in the pinned SDK, as PodWin's consent states.
- Registration was an unsigned Developer Mode registration of the Store MSIX, not a Store install. The
  Store-installed Reset and update lifecycle (#17) is not covered.
- x64 parity, hosted ARM64/x64 CI, audible Narrator and Accessibility Insights FastPass (#2), and #223 native
  smoke are out of scope for this run.
- B1 and B8 were not re-run (Run 3 PASS on the same SHA and package configuration).
- `hcsdiag` was not run elevated, and the exact pending servicing operation that restored HCS was not
  identified.

## Draft comment for #20 (not posted)

```markdown
Refs #20

Physical ARM64 real-WSLc 3.1.0 re-run (Run 3b) after a reboot, on the non-mergeable probe
`qual/arm64-wslc-probe` @ `7856028de916caa5058d34e280f0cf53ef0250a4` (Surface Laptop 15" Snapdragon X2 Elite,
Windows 11 26H1 build 28000.3784, WSL/wslc 3.1.0.0, Store MSIX
`96907F5B406DDA58708D0E09CC17F0A443087F55E62BA1D10DD3316101D02F2E`, Developer Mode registration).

Evidence: `evidence/arm64/2026-12-16-7856028/` on `evidence/arm64-qual-7856028`.

- Run 3's B2 failure was the host: before the reboot HCS was unavailable (`HCS_E_SERVICE_NOT_AVAILABLE`,
  vmcompute absent, servicing reboot pending). After the reboot vmcompute is present and the reboot flags are clear.
- B2 create & connect: PASS. Consent, then "Connected · PodWin session" in 4 s; private storage created.
- B3 pull `alpine:latest`: PASS (arm64, 8.3 MB, listed in Images).
- B4 Inspect, Logs (live follow), Stats (consented snapshot), Events (6 live rows): PASS. The container was
  created by an owner-authorized CLI fixture in the disposable session because this SHA has no PodWin
  run-container UI.
- B5 Agent Sandbox: PASS. MCP enabled for this launch with consent; create, exec and destroy were each
  consented. Exec showed `aarch64`, only loopback, no routes, IP and DNS egress "Network unreachable"
  (deny-all held). Retained data was removed with consent, and MCP was turned off again
  (`Enabled=false`, `AllowedHosts=[]`).
- B6 consented Stop, then Delete: PASS. B7 consented image removal: PASS (UI and CLI read-backs empty).
- Teardown: the session was terminated and released through the UI, the package uninstalled, and the run's
  `.podwin` data removed. All 13 baseline rows match.

Not proven: PodWin-driven container run (no UI on this SHA), Start/Restart, networks and volumes, Store
install lifecycle (#17), x64 parity, hosted CI, and Narrator/FastPass (#2). B1/B8 were not re-run (Run 3
PASS). `dev`/`main` stay ARM64-gated pending independent exact-head review.
```

## Hygiene
- All artifacts are under `evidence/arm64/2026-12-16-7856028/`. Nothing is under `docs/`, and there are no
  code edits.
- Text logs are redacted (`<user>`, `<host>`, `PodWin.AgentMcp.Store.<redacted>`). Screenshots that showed the
  MCP client-config preview (user path and pipe name) have black rectangles recorded in
  `logs/02b-real-wslc-steps.txt`.
- Temporary UIA, MCP-client and watcher scripts under `%TEMP%\pwr-tmp` and the build clone `%TEMP%\pwrb` are
  deleted after the commit.
