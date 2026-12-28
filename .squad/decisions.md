# Squad Decisions

## Active Decisions

### 2026-11-03: Conditional SDK ownership and durable WSLc storage

**Date supplied:** 2026-11-03T11:21:32.911-05:00.
**Author:** Parker, WSL and containers engineer. **Reviewer:** Ripley, Lead and .NET architect.
**Verdict:** APPROVED — source-backed research decision only, not implementation authorization
or successful empirical persistence verification.
**Refs:** [#24](https://github.com/swigerb/PodWin/issues/24);
parent [#5](https://github.com/swigerb/PodWin/issues/5). Neither issue's lifecycle criterion is complete.

#### Question and accepted direction

How can PodWin own a named environment, preserve data across app exits, and reconnect safely
without using the default session or adopting unrelated user state?

Prefer, conditionally, a supported SDK-held owner with explicit PodWin-owned durable storage
and application-scoped registration; use exact existing-name CLI helpers only while ownership
is established. Reject CLI named-selection/default-session/private-COM substitutes for a
persistent custom creator. Treat storage durability, registration lifetime, and workload
continuity as separate contracts. Source supports VHD reuse and last-reference cleanup, but
the only reported local creation attempt failed; successful SDK create/recreate and recovery
remain gated by #32 and separately authorized manual verification. Do not promise workloads
survive owner exit, silently replace missing storage, adopt same-name sessions, or delete
unrelated data.

#### Evidence and its limits

- **Author-reported local observation:** Installed `wslc` 3.0.4.0; Ripley did not rerun it.
  CLI help exposed enter/list/run/shell/terminate, not a persistent named creator.
- Exactly one fresh-storage `enter` attempt was reported, using direct
  `ProcessStartInfo.ArgumentList` invocation (the following is a transcript, not a shell recipe):

```text
wslc system session enter --name podwin-spike-session <repo-root>\issue-24-spike-storage
```

- The executable was `C:\Program Files\WSL\wslc.exe`; exit code 1 reported
  `No WSLC session found` at that path and `ERROR_PATH_NOT_FOUND`.
  The path was absent before and after; subsequent enumerations showed zero sessions.
  No session was successfully created, no resources remain, and no deletion was needed.
  The guarded termination branch was not executed: name-based terminate was not used.
- **Independently reviewed source:** Pinned Microsoft WSL commit
  `42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0`, not proof of installed-binary equivalence.
  Named CLI selection opens an existing registration; `enter` uses `StorageFlagsNoCreate`.
  SDK creation uses `SessionFlagsNone`; last-client-reference release cleans up registration.
  The examined public SDK has no named session-open or persistence/open-existing API.
  Source supports attaching retained VHD storage; initialization is lazy, so successful
  registration alone would not prove durable storage was materialized.
- No local SDK creation, same-path recreation, retained-data recovery, crash consistency,
  or workload continuity was established. Internal persistence is a service-held reference,
  not a durable registration/reboot guarantee. Listed registration is not VM-running state.

#### Source and documentation anchors

All source links are pinned; documentation was retrieved November 3, 2026.

- [CLI named selection](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/SessionService.cpp#L102-L133);
  [existing-storage enter](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/service/exe/WSLCSessionManager.cpp#L520-L528).
- [SDK creation flags](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/wslcsdk.cpp#L665-L706);
  [last-reference cleanup](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/service/exe/WSLCSessionManager.cpp#L13-L26);
  [VHD initialization/reuse](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSession.cpp#L614-L712).
- [Public SDK declarations](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/wslcsdk.h#L145-L161);
  [Session API](https://wsl.dev/api-reference/csharp/core-classes/session/);
  [SessionSettings](https://wsl.dev/api-reference/csharp/settings-classes/sessionsettings/);
  [Microsoft Learn settings](https://learn.microsoft.com/en-us/windows/wsl/wsl-container-settings).

#### Options, ownership, and consent constraints

- Prefer the supported SDK foundation conditionally; reject named-selection-only creation,
  implicit default ownership, and private COM. `enter` is an existing-storage diagnostic,
  not first-run creation or a UI lifetime keeper.
- Owner-exit interruption still requires explicit product acceptance. Window close is not
  owner exit; other references can extend lifetime. Background continuation requires a
  separately approved owner/broker or upstream supported API, not an implied guarantee.
- Require a versioned per-installation/per-user ownership record, private canonical storage,
  exclusive operation lock, channel isolation, and authoritative collision rejection.
  Names, prefixes, PIDs, or list rows alone do not prove ownership; do not adopt crash remnants.
- Validate the expected VHD before same-path new registration; missing storage must fail
  closed, never become an empty replacement. Preserve disks on errors; unknown is not empty success.
- Hold the SDK owner throughout connection; helpers use `--session <exact existing name>`
  before the subcommand. Prefer held-handle termination, not racy list-then-terminate by name.
- Separate specific consent for creation, connection/inventory that may start a VM,
  termination/exit interruption, deletion, GPU, and host-loopback exposure.
  No automatic elevation, default fallback, shared CLI YAML edits, or `wsl --shutdown`.
  Deletion requires proven ownership and a stopped/unlocked disk; never delete host mounts.
- Keep runtime output untrusted; do not persist secrets, environment values, inspect payloads,
  or logs. Path/ACL/reparse-point checks, locking, cancellation races, and safe deletion need tests.

#### Remaining gates and dependent-issue proposals (not applied)

- **#32:** Establish stable SDK package/version, supported API, license, x64/ARM64 and
  direct/Store viability. Separately authorized manual disposable-host verification must prove
  first storage-using operation, release/exit, same-path retained data, outstanding references,
  and recovery. No further installation or runtime probe is authorized by this decision.
- **#29/#5:** Consume #32's outcome or implementation follow-up; obtain app-scoped lifetime
  acceptance. Keep successful lifecycle proof open; separately gate background-owner scope.
- **#37/#25/#31/#59:** Propose exact-owner exec/reference tests, granular capability gates,
  nonconnecting discovery/onboarding, and isolated next-session settings. HostLoopback remains
  disabled on 3.0.4; relocation is migration, not a preference-only change.
- **#70:** Keep automated tests fake-only. Opt-in environment variables do not authorize
  real WSLc mutation; use separately authorized manual verification unless policy changes.
- Observed graph: #24 blocks #29/#32/#37; #25/#31 are relevant consumers, not direct dependents.
  #59/#70 are transitively gated through #29. Proposed #29 blocked-by #32 is not an applied edit;
  do not reverse it. This record neither closes #24/epic #5 nor authorizes implementation.

### 2026-11-03: Conditional exact-owner exec and separately gated terminals

**Author:** Ripley, Lead and .NET architect. **Reviewer:** Parker, WSL and containers engineer.
**Requested by:** Brian Swiger. **Evidence/review date:** November 3, 2026.
**Verdict:** APPROVED — conditional research recommendation only; not implementation authorization,
working WSLc exec, #38 functional acceptance, workload-operation permission, or closure of #37.
**Review:** Squad review: Parker approved
**Refs:** [#37](https://github.com/swigerb/PodWin/issues/37);
parent [#6](https://github.com/swigerb/PodWin/issues/6);
dependent [#38](https://github.com/swigerb/PodWin/issues/38).

#### Question, four options, and accepted recommendation

How should WinUI execute code in the exact PodWin-owned environment with truthful I/O,
terminal capabilities, ownership, cancellation, and close behavior?

1. **Owner-bound SDK non-TTY:** Preferred conditionally after #32 qualifies the package/API
   and #24's owner/storage gates. Expose **Run command (no terminal)**: argv, optional stdin,
   separate stdout/stderr, state/exit, and signals. CLI pipes are an alternative only after
   remote EOF/close/cancellation proof; killing the local CLI is insufficient.
2. **SDK TTY:** Rejected on the examined API: TTY is intentionally excluded, unknown flag bits
   are rejected, and public C/WinRT surfaces lack TTY/resize. SDK streams are not a terminal;
   wrapping the SDK caller in ConPTY does not create a Linux PTY. Revisit supported API changes.
3. **CLI/ConPTY in-app terminal:** Candidate only, using a fixed trusted console broker that
   invokes WSLc through `ProcessStartInfo.ArgumentList`, not a shell command string.
   Proposed argv, **not executed**:
   `["--session", exactExistingName, "container", "exec", "-i", "-t", fullContainerId, executable, ...args]`.
   ConPTY needs native startup attributes and a real renderer; remote TTY/lifetime remain gated.
   Pipes plus `-t` may request a remote PTY but do not supply terminal emulation/normal resize.
4. **External Windows Terminal:** Optional later, never default or automatic fallback.
   Its semicolon parser, command reconstruction, and existing-instance handoff add boundaries.
   Pass only a fixed trusted broker and opaque operation token; transfer workload argv through
   authenticated local IPC, never raw workload argv through `wt`, `cmd`, or PowerShell.
   Broker discovery/package policy, token binding, IPC, argument integrity, and lifetime are unproved.

#### Exact observed evidence and limits

- Installed `C:\Program Files\WSL\wslc.exe` file/product and reported version: **3.0.4.0**.
  Only nonconnecting ArgumentLists `["--version"]`, `["--help"]`,
  `["container","exec","--help"]` were started directly with `ProcessStartInfo.ArgumentList`,
  `UseShellExecute=false`, redirected output/error, and a ten-second watchdog; all exited 0.
  Help exposes `-i/--interactive`, `-t/--tty`, user/workdir, and global `--session`.
- Host: Windows 11 Pro x64 **10.0.26300**, .NET SDK **10.0.403**, .NET host **10.0.14**;
  Terminal package **1.25.2733.0** inspected as metadata only, never launched.
  `wslcsession.exe` 3.0.4.0 was metadata-only, never executed.
- WSL source pin `42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0` is not proof of installed-binary
  or published-package equivalence. Terminal tag v1.25.2733.0 resolved to
  `dc8ae365847d41f62d1ebca93815bb00959bc12f`; matching tag/version is not binary verification.
- **No WSLc workload or inventory operation occurred:** no session create/start/stop/remove,
  container exec, WSL configuration change, or Docker Desktop access. No SDK package was
  added/restored/loaded/invoked. No actual Linux behavior or Terminal handoff was tested.
- Ripley's original framework-only `net10.0` harness used a no-console **WinExe Host** and
  harmless **console Child/broker**, with no PackageReferences. Native `CreateProcessW` attached
  only the fixed Windows broker to ConPTY; broker launched the worker through ArgumentList.
  Final builds: zero warnings/errors. Existing session-artifact build/run commands:

```powershell
$root = '<session-files>\exec37'
$root = '<session-artifact-root>\exec37'
dotnet build "$root\Child\Child.csproj" -c Release --nologo -v minimal
dotnet build "$root\Host\Host.csproj" -c Release --nologo -v minimal
# Final broker builds used the same commands with --no-restore.
$psi = [Diagnostics.ProcessStartInfo]::new("$root\Host\bin\Release\net10.0\Host.exe")
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.ArgumentList.Add("$root\Child\bin\Release\net10.0\Child.exe")
$psi.ArgumentList.Add("$root\results.txt")
$p = [Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(60000)) { $p.Kill($true); throw 'Harness exceeded 60 seconds' }
$p.ExitCode
$p.Dispose()
```

- **Passed:** Host exit 0/no console; exact space/quote/trailing-backslash/semicolon/empty/
  `$(not-executed)`/`héllo世界` argv; UTF-8 input/output; separate pipe stderr; normal exit 7.
  ConPTY: console handles, broker argv integrity, 80x24→100x30 resize, UTF-8 round trip,
  VT/OSC output, merged terminal stderr, exit 7, and bounded owned Windows broker/worker close.
  Close exit **3221225786 / 0xC000013A** is Windows interruption, not normal or Linux completion.
  Parker independently reran the inspected existing executables with a 60-second watchdog:
  all assertions passed, no owned harness processes remained; no independent rebuild.
- Host-only evidence proves neither actual WSLc exec/remote cleanup nor a production broker,
  renderer, minimum Windows build 22621, ARM64, SDK package, or direct/Store viability.

#### Pinned source and documentation anchors

Sources retrieved November 3, 2026; source facts are not installed-runtime acceptance.

- [CLI exec mapping/initial size](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/ContainerService.cpp#L782-L811);
  [TTY/non-TTY relay, resize, detach, remote wait](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/ConsoleService.cpp#L74-L206);
  [nonconsole 80x24 fallback](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/common/ConsoleState.cpp#L186-L199).
- [Explicit session versus default](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/SessionTasks.cpp#L63-L92);
  [SDK intentionally excludes TTY](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/wslcsdk.cpp#L77-L83);
  [public process/settings API](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/winrt/wslcsdk.idl#L199-L275);
  [Dispose releases waiter/handle, not explicit kill](https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/winrt/Process.cpp#L277-L292).
- [Terminal semicolon parser](https://github.com/microsoft/terminal/blob/dc8ae365847d41f62d1ebca93815bb00959bc12f/src/cascadia/TerminalApp/AppCommandlineArgs.cpp#L836-L959);
  [command reconstruction](https://github.com/microsoft/terminal/blob/dc8ae365847d41f62d1ebca93815bb00959bc12f/src/cascadia/TerminalApp/AppCommandlineArgs.cpp#L665-L692);
  [existing-instance handoff](https://github.com/microsoft/terminal/blob/dc8ae365847d41f62d1ebca93815bb00959bc12f/src/cascadia/WindowsTerminal/WindowEmperor.cpp#L147-L188).
- [ConPTY creation/UTF-8/channel servicing](https://learn.microsoft.com/en-us/windows/console/creating-a-pseudoconsole-session);
  [ClosePseudoConsole](https://learn.microsoft.com/en-us/windows/console/closepseudoconsole):
  Windows CTRL_CLOSE_EVENT, not Linux death proof; before build 26100 closure can wait indefinitely.

#### Ownership, safety, and proposed consent

- Preserve #24 unchanged: hold the authoritative SDK owner lease throughout exec and teardown;
  exact current registration/full container ID, not names/prefixes/list rows alone.
  Reject collisions/replacements/missing/stopped targets; no default fallback, silent adoption,
  recreation/start, automatic elevation, TTY downgrade, shell wrapping, or ambiguous execution retry.
  Helpers can extend lifetime; closing an exec surface must not release the global owner.
- Distinguish normal exit, signal, stop request, timeout/disconnection, and unknown remote state.
  CLI kill, SDK Dispose, Ctrl-C, EOF, and Windows ConPTY close do not prove Linux descendants died.
  Never terminate the container/environment to clean up exec or kill a shared Terminal tree.
  App/owner exit with active exec/external tabs requires explicit interruption consent;
  no detached-workload continuity guarantee. Disconnect-only needs an explicit #38 scope decision.
- Exec is mutation even without TTY. Require specific target/mode/executable/each-argument consent;
  no implicit stdin, privilege/environment changes, or assumed image shell.
  Proposed launch copy: **Run code in session {exact name}, container {full ID}? Mode: {mode}.
  Executable: {executable}. Arguments: {individually reviewable argv}. This can change container
  data or mounted host files and access available credentials. No host shell is used.**
  Buttons: **Run command/Open terminal** and **Cancel**; terminal consent only after TTY gates.
- Proposed close copy: **Request this command to stop? Programs may ignore the request and
  background processes may continue. PodWin will not stop the container or environment.**
  Separately consented disconnect warns the command may continue; report
  **Connection closed; command exit could not be verified.** Never label unknown as completed.
- Treat terminal output as untrusted protocol: bounded queues/scrollback, incremental UTF-8,
  safe VT/OSC/DCS handling, no automatic clipboard writes/URL launches/shell integrations.
  Plain mode must not interpret escapes. Do not log/persist secret-bearing commands, environment,
  terminal input/output, logs, or inspect payloads; clear bounded ephemeral data on close.
  Copy/export needs explicit action; external Terminal may retain text outside PodWin control.

#### Proposed issue updates (not applied) and remaining gates

- **#38:** Keep #35/#37 blockers; propose #32 qualified adapter dependency. Split non-TTY,
  in-app TTY, and optional external Terminal capabilities. Replace “end cleanly” ambiguity with
  released owned host resources, preserved global owner, and confirmed remote exit or explicit
  unknown/consented disconnect; remote termination guarantees require independent verification.
- **#6:** Require consented exact-owner non-TTY exec; terminal capabilities each have separate
  gates, unavailable reasons, and no silent substitution. Host harness is not working container exec.
- **#24:** Cross-reference exec/helper references and owner lease/app-exit consent without
  reopening/overwriting the research decision. Closed research is not completed lifecycle proof.
- **#32:** Qualify stable package/version/license/public API, x64/ARM64, direct/Store and
  #24 storage/recovery. Add non-TTY process qualification; no SDK TTY/resize or invented user override.
- **Manual runtime gate:** Separately authorized disposable-host plan only: actual no-TTY/-i/-t,
  isatty, dimensions/resize, Unicode/EOF/control keys/full-screen apps, identity/workdir,
  simultaneous drain, exit ordering, missing/stopped target, owner loss, signals, stop timeout,
  close/Dispose versus remote liveness/descendants. Nothing here authorizes those operations.
- **Host/product gates:** Trusted broker discovery and authenticated, per-user, replay-resistant
  operation-bound IPC; bounded streaming/cancellation; accessible WinUI renderer, IME/focus,
  hostile escapes, themes/high contrast/text scaling; 22H2 teardown, ARM64 and channel packaging.
  External Terminal needs separately authorized harmless parser/argv and lifetime verification.
  Automated tests remain fakes/harmless children. Issue edits and #37 disposition remain separate.
### 2026-11-03: Conditional hybrid SDK adoption after retained-marker proof

**Author:** Parker, WSL and containers engineer. **Reviewer:** Ripley, Lead and .NET architect.
**Verdict:** **Squad review: Ripley approved** — accepted bounded research direction only;
not implementation authorization, release readiness, issue closure, or further live-test consent.
**Refs:** [#32](https://github.com/swigerb/PodWin/issues/32), parent
[#5](https://github.com/swigerb/PodWin/issues/5); advances the conditional
[#24](https://github.com/swigerb/PodWin/issues/24) direction without replacing its historical record.

#### Question, options, and accepted direction

Where should a supported typed SDK replace or complement CLI adapters while preserving explicit
ownership, durable storage, consent, testability, and versioned capability boundaries?
Conditionally prefer an SDK-held owner, private retained storage, selective typed calls, and
exact-existing-session CLI coverage. Reject CLI named-selection as initial custom creation,
SDK-only feature parity, default-session fallback, and private COM/undocumented persistence.
An always-running owner/broker requires a separate product decision. Keep runtime orchestration
UI-independent in Core; App owns consent/presentation. No Docker API, Kubernetes, or full Compose claim.

#### Package and evidence provenance

- Evaluated stable [Microsoft.WSL.Containers 3.0.3](https://www.nuget.org/packages/Microsoft.WSL.Containers/3.0.3):
  nuspec declares MIT, an empty dependency group, and no source commit; x64/ARM64 payloads exist.
  Preserve license/third-party notices; this neither licenses PodWin nor authorizes bundling WSL.
- Installed WSLc **3.0.4.0**, .NET SDK **10.0.403**, host kernel **10.0.26300.0**, x64 are
  **author-reported** observations, not independently remeasured by Ripley.
- Ripley reviewed source, captured outputs, reflected APIs, package metadata, publish manifests,
  and evidence hashes; independently checked pinned upstream source, without rerunning the probe.
  Package-aligned WSL 3.0.3 and runtime-aligned 3.0.4 source are references, not binary attestation.
- A successful initial build did not establish loadability: Parker reports a request for
  `Microsoft.Windows.SDK.NET` assembly **10.0.26100.79** against default projection **10.0.26100.38**.
  The original load-failure transcript is not separately retained; that diagnosis stays author-reported.
  Preserved NU1102 rejects targeting package `.79`; official v2 restore with
  `WindowsSdkPackageVersion=10.0.26100.80`, build, and subsequent execution succeeded.
  Resolve through product dependency conventions later, not manual DLL copying or probe reuse.
- **Procedural deviation:** the user required the disposable probe under `%TEMP%`; Parker placed it
  outside the repository in session `files\sdk-probe`, **not `%TEMP%`**. The location requirement
  was not followed. This does not change the observed runtime result, but is not full compliance;
  Ripley's research approval must not be interpreted as specific approval of this deviation.
  Generated `bin`, `obj`, and publish outputs were removed; sources/evidence remain session artifacts.
  Do not move historical evidence or rerun live operations to repair this provenance.

#### Observed single-cycle proof and cleanup

Historical commands below identify the evidence, not permission to execute them:
`dotnet run --project SdkProbe.csproj --no-build --no-restore -- --live` ran exactly once.
Nonconnecting discovery used `C:\Program Files\WSL\wslc.exe system session list --verbose`,
directly through `ProcessStartInfo.ArgumentList`, `UseShellExecute=false`, without a host shell.
Pinned list code calls `ListSessions`, not default-session resolution. This is a deliberate
discovery-only exception: connected helpers require `--session <exact existing name>` before
the subcommand while validated ownership is held.

- Initial discovery: zero sessions; exact name absent. Exclusive `CreateDirectoryW` established
  a newly owned root after absent-root/reparse-ancestry checks. Private spike storage:
  `%LOCALAPPDATA%\PodWin-spike\storage`; not a product path prescription.
- `new SessionSettings("podwin-spike-sdk", Storage)` set `CpuCount=1`, `MemorySizeInMB=1024`,
  `Timeout=TimeSpan.FromSeconds(90)`, `EnableGpu=false`; `new Session(settings); owner.Start()`
  succeeded. Registration alone was explicitly **not** counted as lazy-storage proof.
- `owner.PullImageAsync(new PullImageOptions("docker.io/library/alpine:latest"))` succeeded
  with 12 `Progress` callbacks; the completed operation was closed. The mutable image's resolved
  digest was not captured: no immutable-image provenance claim.
- `owner.CreateContainer(new ContainerSettings(Image) { Name="podwin-spike-marker",
  EnableAutoRemove=false, NetworkingMode=None, InitProcess=... })` created the sole container,
  with no host mounts and `ProcessOutputMode.Discard`. `container.InitProcess`, `Process.Exited`,
  and `container.Start()` verified exit **41**: a fresh random marker was written inside its
  writable layer. No marker contents or container output were retained.
- Process/container references and event subscriptions were released before `owner.Dispose()`.
  Discovery then showed zero registrations; retained `.vhdx` storage was required before the
  only same-name/same-path new `Session` registration. `owner.OpenContainer("podwin-spike-marker",
  ProcessOutputMode.Discard)` reopened the existing container, with no second pull/create.
  `container.Start()` / `Process.Exited` verified exit **42**, possible only if the stored
  marker matched the original nonce. A lost marker would exit 41 and fail; file existence alone
  was not the assertion. Initial execution/recovery occurred at approximately 11:49:00/11:49:02.
- Cleanup successfully used `container.Delete(DeleteContainerOption.Force)`, disposed references,
  `owner.DeleteImage("docker.io/library/alpine:latest")`, then held-owner `Session.Terminate()`
  and `Dispose()`. Reparse-checked deletion removed only the newly owned root. Probe exit **0**;
  final captured check: zero sessions, `SpikeRootExists=False`; no remaining spike resource observed.
- This establishes retained stopped-container data after **clean owner disposal**, not persistent
  registration, app-process-exit/crash/reboot consistency, or running-workload continuity.
  Window close is not owner exit; other references can extend lifetime.

#### Operation recommendations and unverified boundaries

| Area | Accepted bounded recommendation |
|---|---|
| Ownership/discovery | Conditional SDK owner; no public named-open/enumeration equivalent established. New construction is not session-open. Keep nonconnecting CLI discovery separate. |
| Pull | Prefer typed `PullImageAsync` / `ImageProgress` after gates; only success/callback count tested, not cancellation, ordering, backpressure, partial state, or registry failures. |
| Create/control | Use actual `ContainerSettings` / `ProcessSettings` subset; basic no-network create/open/start/delete observed. Reject missing fields or explicitly translate via reviewed CLI support; no silent drops. Stop/restart/signal races untested. |
| Non-TTY process | `CreateProcess`, streams/output callbacks, stdin, `Exited`, disposal exist; only init-process exit exercised. Secondary exec, decoding, chunking, stdin/backpressure/reference shutdown need tests. |
| TTY | No allocation/resize API in inspected stable surface; stream I/O is not TTY. Preserve separate ConPTY/Terminal investigation. |
| Events | Narrow session termination/crash and process callbacks are not a global event bus; keep exact-session CLI event streaming and reconciliation. |
| Inventory/logs/stats | `GetImages` is a limited unexecuted subset; inspect is raw JSON. Keep strict CLI NDJSON lists/array inspect/document info and text-log contracts for missing/richer coverage; failures never become empty success. |
| Networks/volumes | No complete stable network/volume inventory/lifecycle coverage. Do not copy latest-doc network methods into 3.0.3; VHD create/delete is not parity. |
| Auth/prerequisites/Compose | Auth material is not credential-store/logout proof. Prerequisite reads need verification; no automatic install/elevate. No SDK Compose layer or compatibility guarantee. |

#### Implementation, distribution, and consent gates

- Preserve numeric exception `HResult` (including unknown values) and operation context, not
  localized prose as the primary contract; reflected constants are not live failure injection.
  CLI errors need separate mapping. Use async/cancellation-aware adapters; synchronous SDK calls
  lack `CancellationToken`, and worker-thread dispatch does not cancel mutation. Reconcile unknown
  outcomes and partial state before retrying; retain disks on failure.
- Require versioned per-user/channel ownership, canonical private paths/ACLs, exclusive locking,
  atomic collision rejection, exact expected-disk validation, and replacement/reparse-race defenses.
  Names/PIDs/list rows do not prove ownership; do not adopt crash remnants. Missing storage fails
  closed, never silently initializes an empty replacement. Ordinary exit never deletes retained data.
  Deterministically detach callbacks/release process, stream, container, async, and owner references.
- Successful disposable cleanup is not a production template: some cleanup exceptions did not
  directly change the result, discovery lacked an overall timeout, and check-then-delete is not
  race-proof. Implementation must aggregate cleanup failures and prove stopped/unlocked safe deletion.
- Gate package/runtime/OS/architecture/channel capabilities separately; unknown versions fail
  conservatively. Latest docs exceed shipped APIs (including networks/HostLoopback); no HostLoopback
  in 3.0.3, and none enabled here. Minimum supported Windows versions remain unverified.
- x64 unpackaged execution and self-contained folder publish/API-only execution passed on this
  host, not complete WinUI/Windows App SDK/Velopack integration. Preserve early Velopack/PRI contracts.
  ARM64 cross-publish and native PE `0xAA64` establish packaging feasibility, **not native execution**.
  Actual full-trust MSIX activation/native loading, storage, upgrade/uninstall, ARM64 and certification
  remain gates; do not assume AppContainer support. Store policy permits disclosed external
  dependencies, not guaranteed acceptance; Store excludes Velopack and uses Store-managed updates.
- Specific consent remains required for creation, connecting/inventory that can start a VM,
  mutation/download, termination/workload interruption, deletion, and optional exposure. No default
  fallback, automatic installation/elevation, shared configuration changes, or ongoing live authorization.
  Automated tests remain fake-only; opt-in environment variables are not permission for real mutation.

#### Public anchors and dependent work

Version-pinned references (retrieved November 3, 2026; package/reflection outrank current examples):

- WSL 3.0.3 [stable settings/session APIs](https://github.com/microsoft/WSL/blob/15ea3b3846c5f18318722d1381186b2ff6ed72eb/src/windows/WslcSDK/winrt/wslcsdk.idl#L50-L100),
  [container/process subset](https://github.com/microsoft/WSL/blob/15ea3b3846c5f18318722d1381186b2ff6ed72eb/src/windows/WslcSDK/winrt/wslcsdk.idl#L156-L252),
  [owner close/final release](https://github.com/microsoft/WSL/blob/15ea3b3846c5f18318722d1381186b2ff6ed72eb/src/windows/WslcSDK/winrt/Session.cpp#L413-L428).
- WSL 3.0.4 [nonconnecting list](https://github.com/microsoft/WSL/blob/ce886386d3093e339593e2729a0721972546fa69/src/windows/wslc/services/SessionService.cpp#L215-L234),
  [retained VHD attachment](https://github.com/microsoft/WSL/blob/ce886386d3093e339593e2729a0721972546fa69/src/windows/wslcsession/WSLCSession.cpp#L593-L666);
  [Store policy source 10.2.4](https://github.com/MicrosoftDocs/windows-dev-docs-pr/blob/848d355c05335366ccff982c60cce2cd29ab9e98/hub/apps/publish/store-policies.md).

Proposed issue updates are **not applied**: #29 ownership/recovery; #25/#31 capability/activation;
#37/#38 non-TTY versus TTY; #44 progress/cancellation; #40/#34 field-level create/control;
#26/#27/#28/#30 strict CLI coverage; #47 credentials; #54/#55 supported translation;
#59 settings/storage migration; #70 fake-only policy; #77/distribution native ARM64 and MSIX.
Preserve captured **#24 → #32 → #29** direction (#29 also depends on #18/#19); no direct
#32 → #37 edge was captured. This record neither changes that graph nor completes #24/#5 lifecycle
criteria, closes #32, or authorizes implementation/release or another live probe.

### 2026-11-21: Squad 2.0.0 upgrade preserves PodWin customizations

**By:** Squad coordinator (owner-requested upgrade)
**Status:** Accepted

- The global CLI is `@bradygaster/squad-cli` 2.0.0. `squad upgrade` (without `--client`) moved the Squad-owned files from 1.1.0 to 2.0.0, and `squad doctor` reports 14 passed, 0 failed, and 0 warnings.
- `squad upgrade` overwrites customized Squad-owned files. PodWin's versions were reconciled by a three-way merge against stock 1.1.0: the `git-workflow` skill (`dev`/`main` only); the `squad-heartbeat`, `squad-issue-assign`, `squad-triage`, and `sync-squad-labels` workflows (configured-runner routing, job-local Node, no persisted checkout credentials); the dev-only rules in `squad.agent.md`; and the #203 merge-policy template edits.
- Squad's optional workflows (`squad-ci`, `squad-docs`, `squad-insider-release`, `squad-label-enforce`, `squad-preview`, `squad-promote`, and `squad-release`) are not adopted. They run on `ubuntu-latest` outside the configured runner, target branches PodWin does not use, or push to `main` and create releases, which remain owner-only. `build.yml` and `release.yml` stay authoritative.
- Future `squad upgrade` runs recreate those workflows and overwrite the customized files again. Repeat this reconciliation, and delete every `*.local-backup` copy before committing.
- `.mcp.json` starts `squad_state` through the repository launcher `.squad/squad.mjs`, which uses an installed Squad CLI 2.0.0 or later. Its `npx` fallback runs only with `SQUAD_ALLOW_NPX=1`. Machines without the 2.0.0 CLI must install it through their approved package feed.
- The Rai agent directory is now lowercase (`.squad/agents/rai/`).

### 2026-11-21: Persistent per-agent model routing

**By:** Brian Swiger (owner directive)
**Status:** Accepted

| Role | Agents | Model | Source |
|------|--------|-------|--------|
| Lead/orchestrator and architectural review | Ripley | `claude-opus-5.5` | `agentModelOverrides.ripley` and Ripley's charter `## Model` |
| Developer and engineering | Dallas, Parker, Brett, Ash | `mai-code-2` | `agentModelOverrides` |
| Durable records | Scribe | `mai-code-2-flash` | `agentModelOverrides.scribe` |
| Other roles (unchanged) | Lambert, Ralph, Rai, Fact Checker | `claude-sonnet-5.5` | `defaultModel` |

- Documentation, release-note, and changelog spawns use `mai-code-2-flash` as a per-spawn override, whoever owns them.
- Scribe also appends verified outcomes to existing agent histories and drafts release-note and changelog entries. Publishing releases stays owner-only.
- Lambert defines design and accessibility acceptance rather than implementing it (routing rule 4), so Lambert stays on the default model.
- Every spawn acknowledgment shows the resolved model and its source, for example `🔧 Dallas (mai-code-2 · config)`.
- The cloud PodWin Architect and Builder profiles keep their own `model` settings until the owner changes them.

### 2026-11-22: Promotion workflow and #489–#495 merge cycle

**By:** Squad coordinator under the owner’s 2026-11-22 approval
**Status:** Accepted

- One `dev` → `main` pull request is used per concern. Reviewed work enters `dev` either as a merge that preserves reviewed commit SHAs or as a patch applied to the synced `dev` head. The coordinator proves a byte-identical diff or identical per-file changed lines and exact-head tree equality before promotion.
- Exact-head promotion gates are Release `-warnaserror` App and Core test builds, Core tests, NativeSmoke publish, startup diagnostics, and the fake-only native scenarios. Interactive desktop use can take foreground from PodWin; `ForegroundDeclined` and app foreground-decline logs are environmental failures that are rerun and reported separately, never tolerated by weakening assertions.
- A fresh independent Ripley agent that authored nothing in the pull request reviews the exact head, posts the review as a PR comment, and merges only under the canonical review and merge rule. Rejection locks out the author; a different agent revises, and the new head receives a fresh review.
- Implementation runs in isolated scratch repositories exported from exact trees, so concurrent agents never write the shared checkout.
- Promoted this cycle:
  - #489 → `7c710c9`: Squad 2.0.0 upgrade and persistent model routing, carrying Store identity commit `3a1aa22`.
  - #491 → `1029724`: UX upgrade 2 (P1–P7), integrated as merge `2d7ac0d`; its diff equals `3a1aa22..e1214f7` byte-for-byte. Ripley findings F1 (details only in tooltips), F2 (stale docs), F3 (screenshots not regenerated), and F4 (detail-dialog header could scroll) became follow-ups.
  - #492 → `997d88f`: hover-reset pointer kept on the visible desktop; closed #479.
  - #493 → `3ea6002`: published-port and user-guide rows named by visible text; closed #480.
  - #494 → `a1f7048`: Store publishing hardening for one `PodWin.msixupload` artifact, pinned msstore CLI v0.4.4, and the `confirm_no_staged_draft_edits` guard; closed #490. Ripley initially rejected Brett's wrong artifact-retention model, Brett was locked out, Ash produced the revision, and Ripley approved.
  - #495 → `8bf730d`: Ash repaired four fake-only native scenarios for the UX redesign. At main tree `7def0a7`, all 20 fake-only native scenarios passed; Ripley's Low findings became Ash follow-up work.

### 2026-11-22: #491 UX upgrade 2 follow-up acceptance

**By:** Squad coordinator (delegated owner decisions)
**Status:** Accepted

- Lambert wrote the #491 follow-up acceptance specification. Under the owner’s 2026-11-22 instruction to approve current updates and finish PodWin, the coordinator decided OD1–OD3 as the current implementation direction. These decisions are not a separate owner sign-off, and the owner may revisit them.
- OD1: IPv6 hosts use bracketed published-port row text and accessible names, for example `[::1]:8080`, matching URL form. This changed from the specification default of no after two reviewers flagged ambiguity.
- OD2: 200% text scaling is owner-run evidence for pinned-header work. 225% text scaling at the 900x640 minimum does not gate.
- OD3: add a native `-AgentSandboxes` scenario with a fake populated fixture in the follow-up harness work.

### 2026-11-22: #496–#499 follow-up promotions

**By:** Squad coordinator under the owner’s 2026-11-22 approval
**Status:** Accepted

- #496 → `0cbe242`: keyboard-reachable Networks endpoints, Images usage notes, and Agent Sandboxes deadlines and container-ID copy (F1). Ripley’s review of `eb01cae` requested changes because info flyouts inherited horizontal scrolling from `DefaultFlyoutPresenterStyle` and did not wrap text (blocking B1). Dallas was locked out, Lambert revised (`1e928be`, applied as `4ac7254`), and the re-review approved.
- #497 → `05da937`: published-port rows without a bare colon, with visible text equal to the accessible name; pinned detail-dialog headers; first-item focus in the user guide; and the Pull-unavailable title (F2, F4, OD1). Ripley’s review of `123f9cc` requested changes because raw `x:Bind` Text bindings overwrote code-behind text (blocking B1). Dallas was locked out, Parker revised (`c1e17b4`, applied as `e52f10e`), and the re-review approved.
- #498 → `e637e69`: Ash’s native assertions for follow-up items 1–7 and the new `-AgentSandboxes` scenario. Ripley’s review of `df2ac91` requested changes because focus-failure lines could log another app’s UI, the resize cycle used physical pixels, and evidence claims were overstated. Ash was locked out, Parker revised (`3d55808`, applied as `6565485`), and the re-review approved.
- #499 → `da2d7cb` (F3): regenerated the 18 synthetic screenshots and rewrote their alt text; `docs/development.rst` now describes the effective-pixel resize cycle.
- Native gate process:
  - Gates must include looking at evidence screenshots, not only exit codes (#497).
  - Each new assertion must have a red check that fails on a buggy build. #498 items 5 and 6 remain regression guards with no red run, and the PR says so.
  - Native keyboard runs require PodWin to be in the foreground. Interactive desktop use can cause `ForegroundDeclined` failures, which are rerun and reported separately.

### 2026-11-22: Local CI runner and Actions billing

**By:** Squad coordinator, at the owner’s 2026-11-22 request
**Status:** Accepted

- Runner: `bobafett-swige-podwin-01`, actions/runner v2.338.2, SHA-256 verified.
  - It lives in `~\actions-runner\podwin`. The labels `self-hosted, Windows, X64, podwin-ci` match the existing `PODWIN_CI_RUNNER`, which is unchanged.
  - It lives under the owner's home directory at `~/actions-runner/podwin`. The labels `self-hosted, Windows, X64, podwin-ci` match the existing `PODWIN_CI_RUNNER`, which is unchanged.
  - It is started at sign-in by the scheduled task `GitHubActionsRunner-PodWin`, interactive and non-elevated, because UI smoke needs a desktop.
  - The job PATH excludes Docker, the WSLc client directory, Python and Node; `wsl.exe` in System32 remains reachable, and CI never runs WSL commands.
  - `.env` sets `DOTNET_INSTALL_DIR` (so no administrator rights are needed) and `MsPdbCmfExeFullpath`. The latter points to Visual Studio 2026's MSVC 14.52 Hostx64/x64 `mspdbcmf.exe`; update it after VS updates. With it, Store builds produce `.appxsym` symbol packages.
- `build.yml` was re-enabled. The other manually disabled workflows stay disabled. The stale offline runner `podwin-ci-01` stays registered pending the owner.
- Self-hosted jobs run despite the Actions billing block. Every `upload-artifact` step fails with "Artifact storage quota has been hit". No run can be green, and the Store bundle job is skipped, until the owner fixes billing.
- Saving the NuGet cache fails on this runner because Git's `tar` exits 2; the cache-save step warns and passes, so no remote cache is stored. It's harmless: the runner reuses `%USERPROFILE%\.nuget\packages`, shared with the owner's builds. That is the persistent-runner trade-off tracked in #257.

### 2026-11-22: GitHub environment approval is not a gate for this repository

**By:** Squad coordinator (a correction of earlier advice)
**Status:** Accepted

- The repository is private and on GitHub Free.
- Environments, environment secrets and deployment branch rules need GitHub Pro or higher. Required reviewers, wait timers and prevent-self-review need GitHub Enterprise Cloud.
- Agents act with the owner's GitHub credentials, so a GitHub approval rule can't tell the owner apart from an agent.
- The publishing gate is the owner's Partner Center sign-in. Store credentials stay out of GitHub, and updates are uploaded manually until a real gate exists.
- The Store runbook and signing design were corrected in #512.

### 2026-11-22: #503–#508 and distribution-docs promotions

**By:** Squad coordinator under the owner's 2026-11-22 approval
**Status:** Accepted

- #503 → `0059709`: the user guide and troubleshooting were re-verified against the current UI, and both source pins moved to `c389efb` (Refs #81).
- #504 → `64105fb`: `build.yml` restores the Core tests before the RID-specific native app restore.
  - Since #303, the RID-less test restore rewrote the `PodWin.McpServer` executable reference's `win-x64` assets, so every x64 native job failed with NETSDK1047. It went unnoticed because billing had stopped CI after Nov 9.
  - The contract `NativeAppRidRestoreIsLastProjectRestore` guards it. Found by the first run on the new runner.
- #506 → `9258464`: native smoke focus diagnostics go through `Format-FocusedElementFailureDetails`, and an AST taint contract catches the known direct output patterns. It misses file and script-scope output, member and loop-variable flows, helper parameters and top-level code, tracked in #517. Closes #502.
- #507 → `08e0fba`: container inspect accepts the WSLc 3.0.4 shape. `HostConfig.RestartPolicy`, `CapAdd`, `CapDrop` and the endpoint IPAM `IPv6Address` are typed-optional. Before this, Details failed closed on every admitted version. Closes #505, which a read-only 3.0.4/3.0.5 source review found.
- #508 → `a5d5112`: the lifecycle run book covers WSLc 3.0.5 and the #476 terminate wait.
  - Ripley issued REQUEST CHANGES on the documentation writer's draft: B1 quoted an unbound status string; B2 used a Check-state fallback that can't show Stopped after Terminate; M1 used retained-session scope that conflicted with the limits.
  - The documentation writer was locked out. Dallas revised it (`c5bebfc`, applied as `1b3140c`), and the re-review approved and merged it as `a5d5112`.
  - The re-review noted that the push run's native smoke failed once on the known foreground flake on the shared runner desktop, while the PR run on the same tree passed.
- #512 → `539db33`: the distribution docs drop the unavailable environment-reviewer gate (Refs #80 and #73).
- Follow-ups:
  - #509: admit WSLc 3.0.5 CLI reads on the qualified host, after owner native evidence;
  - #510: fixture provenance tidy-up;
  - #511: after a late termination report, the UI can never show Stopped;
  - #513: holds the run-book follow-ups from the #508 re-review: step 1's transient status and step 8's close-dialog quote;
  - #514: `store-publish.yml` should always create a draft (`--noCommit`), so certification needs the owner's Partner Center sign-in. #512's review found that `commit_submission` would bypass that gate once Store secrets exist;
  - #516: the `build.yml` restore-order contract should include multi-line `run:` blocks (#504 review);
  - #517: the #506 AST contract should cover file and script-scope output, member and loop-variable flows, helper parameters and top-level code (#506 review).

### 2026-11-22: Process learnings

**By:** Squad coordinator
**Status:** Accepted

- Quote UI text only after verifying the shipped binding (XAML or code-behind), not just the resource key or a view model (#508 B1).
- Local gates should include CI's exact command shapes, for example `-r win-x64 --no-restore`. A global RID changes project-reference restores (#504).
- Read repository facts from exact-tree exports or `git show origin/main:<path>`, not from an older local checkout.
- The self-hosted runner shares the owner's interactive desktop, so native smoke can fail with a foreground refusal. A rerun or the PR run on the same tree settles it; record it as environmental, as earlier native-keyboard guidance says.

### 2026-12-15: 1.4.1 hotfix and 1.5.0 completion drive

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

Owner authorizations, in order. Each is direction, not evidence: none closes an issue, waives a gate or enables a feature.

1. **#284 localization repair: authorized.** The held 1.4.1 documentation candidate (`a74747df`, base `b09de283`) regressed the About "Qualified SDK routes" instructions in de-DE, es-ES, fr-FR and ja-JP, which no longer name their own locale's session-events and running-state controls. Assign an eligible **new** writer and enforce every prior lockout: Brett, Lambert, both Ash instances, Dallas (retired from #284) and Parker (ineligible) may not edit or advise. Restore the exact control names from each locale's existing resources and add a table-driven parity test shown RED on the rejected tree and GREEN after. Only en-US is packaged; the defect is in maintained resources.
2. **#262 / #150 private archive staging: adjudicated.** Replace the blocked parent-swap procedure with handle-pinned Win32 staging.
   - Stage into a unique per-operation folder under a PodWin-owned private directory with a restricted DACL (current user and SYSTEM, inheritance disabled).
   - Open the source with `CreateFileW` and `FILE_FLAG_OPEN_REPARSE_POINT`, read-only with a deny-write share. Reject any reparse point or non-disk object from the opened handle (`GetFileInformationByHandleEx` with `FileAttributeTagInfo`, and `GetFileType`), then stream-copy from that handle into a `CREATE_NEW` staged file.
   - Replace the blocked parent-swap test with an unprivileged NTFS junction test plus handle-rejection tests. Do not widen access or weaken the gate. Resolve the Slice-B contract blocker. The #150 production route stays disabled until owner x64 proof.
3. **#228 200% text-scale harness: authorized for Wave 3 only.** Not touched during Wave 1. Assign an eligible new writer; Dallas and Brett stay locked out. Prove scale-aware behavior and focus-visual mutation (red before green) before rerunning affected lanes.
4. **#19 / #258 / #260 dark allowlisting: authorized to continue.** Deny-all stays the default and `SandboxEgressFeature.IsEnabled` stays `false`; there is no enablement flip. Dark validation destinations: `github.com`, `api.github.com`, `objects.githubusercontent.com`, `mcr.microsoft.com`, `ghcr.io`, `registry-1.docker.io`, `registry.npmjs.org`, `api.nuget.org`, `pypi.org`. Private RFC 1918, loopback, link-local and metadata (`169.254.169.254`) targets are blocked by default; private and enterprise allowlisting is deferred.
5. **Release boundaries.**
   - **1.4.1 (hotfix):** the #284 repair plus the 1.4.1 version and release-notes bump only. No 1.5.0 feature code.
   - **1.5.0:** #270, #153, #148/#265, #19/#258/#260 (dark), #262/#150 (gated until owner proof), #282, owner qualification of #91/#92/#151, and Wave 3 native-smoke stabilization (#228, #223 and children). The UI stays en-US only (#57 deferred pending native-speaker review), ARM64 runtime stays gated (#20), and #152 waits for #153, #150, #148 and #19.
   - **Post-1.5.0:** #9, #15, #12, #10/#17 (Start at sign-in stays opt-in and off by default; WSLc sessions are never removed silently), #14, #18, #20, #57, #152 and epics #1-#5.

Standing invariants for the drive:

- One development writer at a time. Read-only audits, test-plan preparation and Scribe documentation may run in parallel.
- Every change gets an independent review of its exact head from someone who did not write or advise on it. A rejected tree or an earlier CI run is never evidence for a new tree.
- Automation never mutates real WSL/WSLc state. Hosted CI, unit tests and fake journeys are not evidence of real WSLc 3.1.0 behavior, physical ARM64, native accessibility or production enablement.
- No speculative fix or stress loop for #230.
- Owner-only: tags, GitHub releases, Store and Partner Center submission, signing outside protected CI, real-host WSLc mutation, and closing any issue whose owner qualification is unmet.

Casting record: `.squad/orchestration-log/` does not exist in this repository, so the lockout roster comes from the #284 and #228 issue histories and the coordinator's evidence ledger. For #284 the eligible new writer is the `PodWin Builder` profile (`.github/agents/podwin-builder.agent.md`), which has no #284 history; every earlier #284 author and reviewer instance is excluded from writing, advising and reviewing the repair. For #228, Dallas and Brett remain locked out (rejected candidate `49d47819`).

### 2026-12-15: Lock PodWin to Microsoft Store-only distribution

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted. Supersedes the Direct, signing and WinGet items in the earlier 2026-12-15 post-1.5.0 list. It restates the 1.4.1 boundary as the #284 repair plus 1.4.1 Microsoft Store release prep (the earlier entry said repair plus version and notes bump only) and refines #265 and #10.

1. **Channel lock.** The Microsoft Store (`MightyB.PodWin`, Store ID `9P48Q1CXZ8KH`) is the sole supported public distribution channel. CLI installation is served only through the Store source: `winget install --id 9P48Q1CXZ8KH --source msstore`. Direct or standalone installers, Authenticode and Azure Artifact Signing, and community `winget-pkgs` distribution are permanently out of scope.
2. **Closures (not completions).** #9 (Direct code signing), #15 (WinGet community distribution) and the Direct distribution epic #4 are closed as not planned: zero third-party signing overhead, the Store signs the package, and `winget --source msstore` covers CLI installs. They were not completed. #10 moves from #4 to the Store epic #5.
3. **Scope narrowing.**
   - **#284 / 1.4.1 (Wave 1):** only the #284 repair plus 1.4.1 Microsoft Store release prep. No Direct-channel cleanup in Wave 1. The local unsigned x64 MSIX build is for owner pre-submission qualification in the Hyper-V VM `PodWin-WSLc-310`, not a public artifact.
   - **#265:** the channel matrix is Microsoft Store only; the Direct fake-journey requirement is dropped.
   - **#10:** Microsoft Store clean-machine and profile lifecycle (install, update, Reset, uninstall). Start at sign-in stays opt-in and off by default, Store `LocalFolder` holds app state and settings only, and WSLc sessions are never deleted silently.
   - **#7 and #1:** Direct cells and requirements are removed; the Store x64 and Store ARM64 qualification matrices stay.
   - **#12, #17, #18 and #5** remain active Store distribution gates.
4. **Wave 2 cleanup slice (after 1.4.1 ships), tracked in #288.** One cleanly scoped change retires or archives the Direct-installer, Velopack and community-WinGet build workflows, manifest templates, and docs and README references, so the repository and the `podwin.app` copy checklist make no untruthful Direct-channel claim. Independent exact-head review and the single-writer rule apply. Removing Velopack, `DirectUpdates` or `DirectStartup` application code is not named by the decision and needs an explicit scope call first.

### 2026-12-15: Pin the .NET SDK exactly (no roll-forward)

**By:** Squad coordinator (CI blocker on PR #286; independent review required)
**Status:** Accepted (the independent delta review approved `c7d07859` and the pin merged to `main` in `ce085a55`). The owner is asked to acknowledge the exact-SDK pin and the 11.0.0 runtime it keeps.

The hosted `windows-2025-vs2026` image `20261213.340.1` preinstalled SDK 11.0.101 and dropped 11.0.100. `global.json` used `rollForward: latestPatch`, so CI resolved 11.0.101, whose bundled runtime pack is 11.0.1. `tools\Generate-ThirdPartyNotices.ps1 -Check` then reported `THIRD_PARTY_NOTICES.txt` stale (it records the 11.0.0 self-contained runtime) and the Native validation job stopped before any test ran.

Reproduced locally: SDK 11.0.100 passes the check; a portable SDK 11.0.101 restores `Microsoft.NETCore.App.Runtime.win-x64 [11.0.1, 11.0.1]` and fails it. `global.json` now uses `rollForward: disable`, so builds use exactly 11.0.100 and keep the self-contained runtime that 1.4.0 shipped (11.0.0). Moving to a newer runtime is a deliberate, separately reviewed change: update `global.json`, regenerate the notices and qualify the new runtime. It is not a side effect of a runner image update.

### 2026-12-15: Raw qualification evidence goes under a root-level evidence/ folder

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

- Raw qualification evidence branches write verbatim reports, logs and screenshots to `evidence/arm64/<date>-<sha>/` at the repository root (for example `evidence/arm64/2026-12-15-50c3759/`), never under `docs/`.
- Reason: `DocsContractTests.StoreVersionPinListIsComplete` (`tests/PodWin.Core.Tests/DocsContractTests.cs:2142-2174`) scans `tools/`, `tests/`, `src/` and `docs/` for the current Store version literal (`1.4.1.0` today). It requires the set of files that contain it (minus three named exclusions, plus the always-included `Directory.Build.props`) to equal the runbook pin list exactly, so verbatim logs under `docs/` fail it. Five of the 122 files in the 2026-12-15 ARM64 evidence set contain the literal. Reproduced at `50c3759` (a targeted docs-contract run reported 1 failed, 78 passed with the evidence folder copied into a clean clone) and at dev `7f62e636`, where the same folder under `docs/evidence/` failed only that test.
- Verified at dev `7f62e636`: no current test, CI script, build or packaging input enumerates a root-level `evidence/` folder. Repository-scanning tests are scoped to `src/`, `tests/`, `tools/`, `docs/`, workflows or named files, and none uses `git ls-files` or a root-wide glob. With the same 122 evidence files placed at `evidence/arm64/2026-12-15-50c3759/`, the full Core suite (7,762 tests) produced no scanner or Store-pin failure. A new root-wide scanner, tracked-file inventory or file-type check must account for `evidence/`, and evidence folders must not contain project files, because CI cache keys hash `**/*.csproj`.
- The branch `evidence/arm64-qual-50c3759` (`d0d90140`) predates this convention and keeps its `docs/evidence/arm64/2026-12-15-50c3759/` layout unless the owner asks otherwise. Do not open a pull request from it.

### 2026-12-15: ARM64 stays gated on dev and main during #20 qualification

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

- `qual/arm64-wslc-probe` (`7bc37db2`, based on dev `7f62e636`) lifts only the ARM64 architecture gate so the owner's physical ARM64 device can run the real WSLc 3.1.0 qualification for #20. It is qualification-only: it is never merged or cherry-picked, and no pull request is opened from it. The Windows-build and SDK-review gates (`UnreviewedSdkWindowsBuild`) are unchanged there.
- `dev` and `main` stay ARM64-gated until #20 evidence from that branch passes independent review. Any later ARM64 enablement is a separate, reviewed change.

### 2026-12-15: Store listing text names only the Microsoft Store; the Velopack build stays in the open-source repo

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

- Owner direction: "Fix the text as we only distribute through the Windows Store yet we do offer the Velopack version in the open source GitHub repo."
- The 1.4.1 What's new paragraph no longer says "the Direct or Store channel" (en-US and the four draft locales; `cc3c73d1`, independent exact-head APPROVE). The Store listing does not advertise the Direct/Velopack build; the repository keeps it until #288 retires or archives it.
- The Description and Requirements text that still mentions the Direct channel is already in the live listing and stays with #288. Follow-up test gaps: nothing pins the `**Character count:**` line under "### What's new" in `store-listing.md`, and nothing keeps "Direct" out of that paragraph.
- Store-listing text is not in the MSIX, so the frozen 1.4.1 package (`main` `50c3759c`) is unaffected; the owner pastes the corrected en-US text in Partner Center.

### 2026-12-15: #153 Run wizard slices S5a, S5r, S5b and S5c landed on dev (smoke-only, production gated)

**By:** Squad coordinator
**Status:** Accepted

- Landed on `dev` through independent exact-head review: S5a carry (`1150fed8`), S5r honest refusal texts (`931455ce` plus delta `7f62e636`), and the S5b Run form dialog with its S5c smoke-only wiring into Images (rebased head `bf52538b`; reviewed content `7d0cec51`). Production stays closed: L1 (`AppServices.SupportsContainerRun` true only under `PODWIN_UI_SMOKE`) and L2 (`OrdinaryRunRelease.Production => NotQualified`). #153 stays open until the S6 slices and the owner's real x64 WSLc qualification.
- OD1: the en-US refusal texts are per failure (OwnerBusy, StalePlan, SessionUnavailable, CapabilityUnavailable, Unclassified) plus a separate "The Containers list could not be refreshed." line.
- OD2: a ListImages failure becomes `Refused/Unclassified` with the HResult preserved; it is never presented as a successful empty result.
- OD3 and OD4: S6a owns the scenario capability context, and S5c ships before S6 with an inert smoke Run (`Refused/CapabilityUnavailable`). OD6: the outcome is a result dialog, not an InfoBar. OD7: the S5a carry landed as a single net commit.
- OD5: slice budgets count production lines only; tests are reported separately.
- Lockouts: the S5r author is locked out of S5r (the coordinator applied the one-line delta, then a delta review approved it); the S5b author is locked out of S5b (the S5c writer owned the revision); the S5c author is locked out of S5c (the coordinator applied the test-only B-1 fix `7d0cec51`; the reviewer confirmed red on mutant R7 and approved). A new writer owns S6a.
- The 11 non-blocking S5c review notes were deferred to S6a as a carry-in (test pins for the dispatcher thread check, the in-flight release and the refresh-failed line; a comment correction; cancellation handling and a live-region announcement in the result dialog; one indentation nit).
- N-10 (S5b delta review): the Run form's errors live region announces on every keystroke and Narrator likely reads the static region name. It needs a native Narrator check (#223) before production opens; no behavior change now.
- Evidence boundary: fakes and source-text pins only. Native UI, keyboard, Narrator, 200% text, contrast themes, real WSLc 3.1.0 Run behavior, physical ARM64 and Store MSIX install are not proven.

### 2026-12-15: ARM64 qualification decisions: build 28000 on the probe, MCP toggle for B5, lane 15 and test flakiness

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

1. Build 28000 on `qual/arm64-wslc-probe`: approved. Windows 11 build 28000 is retail Windows 11 26H1 for Snapdragon X2 ARM64 hardware. The probe branch now also allows OS build 28000 (`7856028d`, one commit on top of `7bc37db2`; `RuntimeCapabilities.reviewedWslc305WindowsBuilds`), so B2 create, B3 pull, B4 stats and events, B5 Agent Sandbox and B6 container actions can run end to end on the owner's ARM64 device. Build 28000 is not in the 3.0.5-only SDK build set, so it behaves like build 26300 for the installed-runtime floor; the gate message is unchanged. The branch stays `DO NOT MERGE` with no pull request ever. `dev` and `main` stay ARM64-gated and do not recognize build 28000 until the #20 evidence passes independent review. Adding build 28000 to the supported build matrix on `dev` is bundled into the #20 enablement pull request once proven. This amends the build-gate sentence of the entry "ARM64 stays gated on dev and main during #20 qualification" for the probe only.
   - Verified on `7856028d`: ARM64 Release and NativeSmoke App builds with `-warnaserror` give 0 warnings and 0 errors. The focused `RuntimeCapabilit|RuntimePrerequisites` tests fail the same nine tests at `7bc37db2` and at `7856028d`; none of them involves build 28000, so this commit adds no failure. Not run: the full suite, any native UI, any real WSLc.
2. External `wslc` CLI session fallback: declined. PodWin must exercise its own session creation path on the probe.
3. In-app MCP toggle for B5: approved for qualification only. MCP may be enabled in PodWin strictly during Phase B (B5 Agent Sandbox) against the disposable `podwin-arm64-qual` session, with deny-all egress and every other security gate intact, and reverted during teardown. No product code or default changes.
4. Lane 15 crash investigation: delegated to the ARM64 agent (screenshot `Pictures\Screenshots\Screenshot 2026-12-15 145034.png`, Event Viewer records near `19:50:34Z`, a hands-off rerun for a stack trace). No issue is filed until that evidence branch lands.
5. `LocalDiagnosticsTests` flakiness: filed as #291 (modeled on #230; passed 70 of 70 in isolation but failed 3 of 4 full-suite runs on different cases; root cause not established; no speculative fix). Not on the 1.4.1 critical path.
6. `evidence/arm64-qual-50c3759` is left as is. It is not moved or rewritten. All new evidence runs go to root-level `evidence/arm64/<YYYY-MM-DD>-<short-sha>/`.

### 2026-12-15: #153 S6a landed on dev; S6b first head rejected and revised by a new writer

**By:** Squad coordinator
**Status:** Accepted

- S6a (`27aa168e`, five commits, independent exact-head APPROVE with 0 blockers) is on `dev`: the synthetic container-run owner and scenario capability context, smoke-only. Push CI was green on Native validation x64 and ARM64, both Store payload jobs and the Store unsigned bundle. L1 and L2 stay closed. The reviewer's non-blocking notes NB-1 to NB-8 (flag-enables-run-mode pin, vacuous existing-rows pin, dropped `IContainerRunOwner` pin, formatting-dependent hand-built-result pin, exact `Confirm:` statement pin, live-region raise on the launch-failure message, a host-equivalent build constant) are scheduled as S6c.
- S6b (`dd1b8e52`, the Run smoke journey script, contract tests and Run docs) got REQUEST CHANGES: the journey would fail on first execution (strict-mode property access on an optional key, container name set only on the first form open, review text always expecting "No published ports", session-lost expecting no container ID), Esc and Cancel were not proven to have zero effect, both docs lost the next section heading to a missing blank line, and 15 of 34 mutants survived the full suite. The S6b author (session `0dacb58c`) is locked out of S6b. A new writer (session `8378f23f`) owned the revision (`00db51f2`); an independent delta review APPROVED it and it is on `dev` as `4964c75d` (push CI green). The script stays unreachable (no scenario switch) until S6c, whose writer is the same session.
- Evidence boundary: the script has been parse-checked, string-contract-tested and replayed only against the reviewer's in-memory model of the app; it has never run against real UI Automation (#223). Real x64 WSLc Run qualification is owner-only and unchanged.

### 2026-12-15: ARM64 run 2 triage: Option 1 chosen (build 28000 lifted on the probe), B2 defect filed, lane 15 folded into #191

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted

- Evidence reviewed: `evidence/arm64-qual-7bc37db` (`9423c698`, folder `evidence/arm64/2026-12-15-7bc37db/`), run on probe `7bc37db2` (before the build 28000 commit). The ARM64 prerequisite lift worked (B1 PASS), but build 28000 hit `UnreviewedSdkWindowsBuild`, so B2, B3, B5 and B6 were gated and B4 and B7 skipped.
- #20 decision: Option 1. `qual/arm64-wslc-probe` also allows Windows build 28000, for physical ARM64 qualification only. Options 2 (a reviewed-build ARM64 device) and 3 (the default `wslc-cli` session as a CLI fixture) are declined. This was already pushed as `7856028d` (see the entry above: one commit on `7bc37db2`, still `DO NOT MERGE`, no pull request); run 3 pulls `7856028d`. A read-only evaluator check with the real `RuntimeCapabilities` confirmed that build 28000 on Arm64, Store, WSLc 3.1.0 is unavailable for create, pull, container actions and sandbox streams at `7bc37db2` (exact run 2 text), and available at `7856028d` exactly like reviewed build 26300, with build 26400 still blocked. That proves only the PodWin gate, not the WSLc SDK on build 28000.
- `dev` and `main` stay ARM64-gated and do not recognize build 28000 until run 3 evidence passes independent exact-head review. Wave 1 (1.4.1) and Wave 2 are unaffected. Adding build 28000 to the supported matrix belongs in the #20 enablement pull request.
- B2 defect filed as #292 (1.5.0): an unqualified owned-session create must refuse before consent and before `storage.CreateNew`, never report "outcome unknown" and never leave `owner-v2.json`. Reachable on x64 on any unreviewed Windows build, not only ARM64.
- Lane 15 (`-ContainerActions -PseudoLocale`) is not a separate crash issue. The root cause (the harness passes `--native-smoke-container-actions` with `--native-smoke-pseudo-locale`; `NativeSmokeRuntime` rejects it in its static initializer; test-only, impossible in Store builds) is recorded on #191 gap 1.
- Run 2 evidence is posted on #20 and #223 (`Refs` only, nothing closed). Wave 3 queue: #293 makes failing native-smoke lanes write the exception type, message and stack trace to a local log (lanes 02, 03, 04, 06, 07, 10, 11 and the high-contrast and 200% rows A, C, D are opaque today), before the #223 reproof. No assertion or timeout is loosened.
- Evidence boundary: no PodWin-owned session, container, image, network or sandbox exists on ARM64 against real WSLc yet; B2 to B7 stay unproven until run 3. Run 2 ran no unit tests at the probe SHA and no hosted ARM64 or x64 CI.

### 2026-12-16: Overnight 1.5.0 drive: 1.4.1 release state, landed slices and process rules

**By:** Owner direction ("Store submission complete for 1.4.1. Let's work overnight to 1.5.0"), recorded by the Squad coordinator
**Status:** Accepted

- **1.4.1 release state.** The owner submitted 1.4.1 to the Microsoft Store. `main` is `50c3759c` (PR #290). The annotated tag `v1.4.1` points at `50c3759c`; an agent created it at the owner's explicit direction, a one-time exception to the owner-only tag rule. Release run 49712825956 is waiting on the owner's approval of the `direct-release` environment (signing of the Direct update manifests); every other job is done, including the Store upload and attestation. No GitHub release is published. After the owner approves, the draft notes are edited truthfully (Store availability follows certification) and the release is published as latest. Retiring that environment and the Direct jobs is #288.
- **Landed on `dev` since the ARM64 run 2 entry.** All with independent exact-head review and push CI where noted:
  - #153 S6c (the smoke-only container Run journey wiring), after a first REQUEST CHANGES. The first S6c authors are locked out of that artifact. The weak pins and disclosures the revision reviewer found are tracked in #294.
  - #265 S1: the Images trial shows the carried evaluator refusal reasons. #265 S2: a structural, source-only pin of the post-storage refusal arm mapping (the dispatch gap X2 and a tighter token-bounded pin are follow-ups, not done).
  - #287 S1: the docs, the packaged user guide and the four localized Store drafts say newer WSLc versions are not blocked and that the notice appears only for a newer client; the owner-pasted en-US Description is unchanged. The localized sentences are minimal edits without native-speaker review (#57).
  - #288-L1: the repository copy of the Store listing text matches the Store-only text the owner pasted into Partner Center, and tests pin the What's new count and the absence of retired channel names. The certification-notes text is not yet re-pasted into Partner Center.
  - #289-S1: a stale-previous-version scan with a small explicit allowlist, and per-locale What's new SHA-256 pins. At the next bump the previous-version constant, the allowlist and the hash table change together (runbook bullet).
  - #292: an unqualified owned-session create is refused before the setup dialog and before consent (the first head was rejected because consent was still shown), with the storage-level refusal kept as defense in depth. Fakes only: the real check is the owner's ARM64 run 3 on an unreviewed Windows build.
- **Process rules confirmed.**
  - One development writer at a time, in a private scratch clone with push disabled and the noreply identity. Every slice gets an independent exact-head review. A rejected artifact goes to a new writer and the original author is locked out of it.
  - Writer sessions created with `create_session` must pass `workspace_type: "branch"`. The default creates a worktree and a branch, which this repository forbids (one such branch was created, deleted and the mistake recorded).
  - A push to `dev` cancels the in-progress CI run, so approved slices are batched and a push waits for the previous run to finish.
- **Evidence boundary.** Nothing above was run against real WSLc, a native UI Automation lane, ARM64 hardware or the Store. The Store, Partner Center, accessibility sign-off and real x64 and ARM64 proof remain owner-only gates.

### 2026-12-16: #293 S1 landed: failing native-smoke lanes write a local redacted failure record

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes, 0 blockers)
**Status:** Accepted

- `tools\Test-Startup.ps1` now writes a local JSON failure record (exception chain with types, messages and stack traces, scenario, phase and exit codes) when a native-smoke lane fails, under `%LOCALAPPDATA%` or at `-FailureRecordPath`. The console output of the catch is unchanged apart from one `FailureRecord=<name>; Sha256=<hash>` line, and the existing pins that withhold exception messages from the console and CI logs stay green. A passing lane writes nothing. The record is never uploaded and never printed.
- The record redacts the current user, computer and domain values and collapses `Users\<name>` paths. The reviewer proved it on a real failing child harness in Windows PowerShell 5.1 and with 24 mutants (20 killed). It was not run on a real native lane, a CI runner, ARM64 or a lane that fails inside UI Automation.
- **Known gaps, to fix before any record is committed under `evidence/`** (the reviewer's notes 1 to 3, tracked on #293): the `Users` collapse is case-sensitive, so other users' names in lower or upper case paths leak; JSON-escaped (`\\`) paths are not redacted; profile values match as raw substrings with no path boundary (a short USERPROFILE can mangle a path, a whitespace-only value replaces spaces). Also open: USERDNSDOMAIN and LOGONSERVER are not redacted, message size is unbounded, `-FailureRecordPath` is not validated, and four test gaps (empty value, placeholder step, forward-slash path, exit code) have surviving mutants. A secret placed in an exception message is recorded verbatim (intended boundary, to be documented). Until the gaps are fixed, treat a record as local-only and review it before sharing.
- The diff was about 420 lines (tests about 340), above the roughly 300 line stop; it was disclosed and accepted as one concern.

### 2026-12-16: #265 S3 landed: the human "Try in sandbox" guide, after one rejection

**By:** Squad coordinator (independent exact-head reviews: first head REQUEST CHANGES, revision approve with non-blocking notes)
**Status:** Accepted

- `docs\user-guide.rst` has a "Try an image in a sandbox" subsection under Images and `docs\mcp-integration.rst` has one sentence separating the human trial from MCP. A docs-contract test pins the subsection (`HumanSandboxTrialDocsTests`). The text says the action is in an image row's menu, needs a pullable tag or digest, works with the MCP listener off, lists the consent fields (network pull into a separate session, fixed `cat /etc/os-release`, deny-all networking, 600 s lifetime, 60 s timeout, 16,384 UTF-8 bytes per output limit), what Cancel and Stop do, and that Stop does not delete retained storage.
- **Rejection and revision.** The first head said the action "is unavailable on real hosts" and "cannot run today". The reviewer proved from source that this is false on a qualified Store x64 host, where the action is enabled and the flow runs. The first author (`7eb0870b`) is locked out of that artifact. A new writer (`1cea92bf`) replaced the sentences with conditional wording ("stays unavailable, with its reason shown, until PodWin observes a qualified native runtime on this PC"), pointed the MCP cross-reference at the shipped "Agent Sandboxes and opt-in MCP" section, made the row-menu wording precise and hardened the test (17 banned phrases, heading count and order). The same reviewer approved the revision; no support, channel or build claim was added.
- **Open (non-blocking, a later polish slice):** "On other PCs it stays disabled" is true but redundant and loosely worded; the preferred text is "If it never observes one, the action stays disabled." The denylist cannot stop every positive phrase ("You can use it now", "It runs on x64 PCs"); the MCP fact is not hardened; the test finds the repository root by a `.git` directory, so it fails in a git worktree where `.git` is a file (CI and ordinary clones are unaffected; `SourceTree` is the robust helper).
- Nothing proves the flow on a real host; native Narrator, keyboard and visual checks are owner-gated. The feature stays gated until owner x64 qualification.

### 2026-12-16: #293 S1b and #282 S1 landed

**By:** Squad coordinator (independent exact-head reviews: #293 S1b approve with non-blocking notes; #282 S1 first head REQUEST CHANGES, revision approve with non-blocking notes)
**Status:** Accepted

- **#293 S1b (redaction hardening of the local failure record).** Fixes the S1 review's notes 1 to 4, 6, 7 and the four test gaps: the `Users` collapse is case-insensitive and handles forward, doubled and end-of-text forms; profile values are skipped when blank or shorter than 3 characters and are anchored at word boundaries; `USERDNSDOMAIN` and `LOGONSERVER` are redacted; each message and stack is cut to 8,192 characters after redaction with a `Truncated` flag; `-FailureRecordPath` must be a new FileSystem file path or the writer throws to the guard before any directory is created. The console output is identical to S1. 28 author mutants and 32 reviewer mutants (7 survivors judged untested properties or immaterial). Proven on this x64 machine with a fake environment only.
  - **Open (follow-up 293 S1c):** with profile `C:\Users\alice`, `C:\Users\alice.CORP\x` becomes `<USERPROFILE>.CORP\x` (a suffix after the profile value is not redacted; the name itself is). Also: the new word-boundary anchor means the existing S1 assertion that the record does not contain the raw user name as a substring fails when the repository path contains a longer word that starts with the user name (for example a worktree folder `swigerb-laughing-potato` for user `swige`): a test-environment fragility, not a leak (the word is a different word); the assertion should be word-bounded. CI paths are unaffected. Until S1c, treat a record as local-only and review it before sharing.
- **#282 S1 (Core validation codes).** Each Run form error the ordinary dialog can reach now carries a stable `RunConfigurationErrorCode` (outside `Contracts`; every `Message` string byte-identical), so a later slice can map codes to localized resource keys. The first head was rejected: the canonical port-mapping message carried `PortMappingRequired`, which the planned text ("Enter both a host port and a container port") would misdescribe for an out-of-range port. The first author (`da78c6ab`) is locked out; a new writer (`507b6d91`) added `PortMappingInvalid`, closed the three test gaps and strengthened the per-row assertions. Production adds exactly 70 lines; full Core suite 7984/7984 at the revision head.
  - **For S2 (not done here):** no localization, UI or resource change exists yet, `#57` stays gated. S2 must add a plan row for `PortMappingInvalid` and de-duplicate it against `PortHostPortOutOfRange` and `PortContainerPortOutOfRange` (a bad port otherwise shows two lines), use neutral wording for `CapabilityUnavailable` (its reasons include build, SDK package, runtime, architecture and channel), cover "invalid characters" for `CommandArgumentInvalid`, and show one message for an empty Name (`NameRequired` plus `NameInvalid`).
- Evidence boundary: Core-only and harness-only evidence on x64; nothing ran against real WSLc, a native lane, ARM64 hardware or the Store.

### 2026-12-16: #287 S2a landed: About-notes label parity and docs polish

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes)
**Status:** Accepted

- **What changed.** The fr-FR About note now quotes the exact resource label (« Non signalé »), the ja-JP note quotes the exact notice title ("WSLc" followed by a space), and the About-notes test anchors each label to its clause so the three S1 survivors are killed. The user guide's duplicated "PodWin-owned sessions and SDK routes:" bullet label became "SDK route requirements:", a new test keeps bullet labels distinct, and one doubled space in troubleshooting and one table row in the Store listing draft were corrected. No en-US resource, no `PodWinApprovedLocales`, no packaging and no Store-submission file changed. The new author (`6e0e58bf`) was not on the #284 roster; the S1 reviewer reviewed it. Full Core suite 7938/7938 at the reviewed head; both App builds clean.
- **Open (non-blocking, planned 287-S2b):** a wrong second use of a label inside one clause still passes (only the first use is checked), and the distinct-label test misses a duplicate that differs only by capitalization or by a dash bullet.
- The localized texts are not native-speaker reviewed and non-English packaging stays OFF (#57); nothing here proves a localized UI.

### 2026-12-16: Owner decisions D1 to D6, release v1.4.1 published, x64 and ARM64 probes

**By:** Squad coordinator, recording owner decisions given on 2026-12-16
**Status:** Accepted

- **v1.4.1 GitHub release published as latest** after the owner approved the `direct-release` environment (run 49712825956). The notes say the Microsoft Store is the supported channel, the Setup, Portable and Velopack files are unsigned open-source builds, and the Store build's hands-on WSLc 3.1.0 smoke was pending certification. The owner's Store-installed 1.4.0 still shows the 1.4.0 "unreviewed WSLc client" block; that is the #284 bug, fixed in 1.4.1 and not yet delivered by the Store.
- **D1 (#57): ENABLE de-DE, es-ES, fr-FR and ja-JP in 1.5.0.** This reverses "English-only until native-speaker review". The owner directs verification with Google Translate, Bing and any other free resource. Plan: a read-only machine-translation verification pass, corrections reviewed independently, the new #282 S2 keys included, Arm64 and Direct claims updated in all five locales with #20 and #288, then the `PodWinApprovedLocales` flip with tests, manifest qualifiers and docs. The release notes and Store text must say the translations are machine-verified and agent-reviewed, not native-speaker reviewed. Layout at 200% text, high contrast and long German and French strings is an owner check on the release candidate.
- **D2 (#152), D5 (#151), D6 (#150): moved to the new 1.6.0 milestone.** No code or gate changes.
- **D3 (#19):** deny-all by default with per-destination user approval; starter list GitHub, PyPI, NuGet and npm hosts; no private or enterprise destinations in the first release. `SandboxEgressFeature.IsEnabled` stays false until Phase R and the owner's explicit flip.
- **D4: x64 qualification probe approved**, run on the owner's own PC (no VM). Branch `qual/x64-wslc-probe` at `36833b73e2f9366a2b47da782ed4a895aa11b523` (DO NOT MERGE, no PR): current dev plus `SupportsContainerRun` and `OrdinaryRunRelease.Production` switched on, so the Run wizard (#153) can be qualified; #91 and #92 need no probe change. The unsigned x64 Store MSIX was built from it (SHA-256 `8034E7442B52415D1AD3BACE7F2E6206614C32CB303A707633B976F8A97C174F`). The owner runbook is `C:\PodWinQual\PodWin-Owner-Runbook-1.5.0.md`.
- **ARM64 Run 3 and Run 3b evidence** (`evidence/arm64-qual-7856028`): Run 3 failed because of the host (pending reboot, `HCS_E_SERVICE_NOT_AVAILABLE`); after a reboot Run 3b reports B2 to B7 PASS on build 28000 with WSLc 3.1.0. An independent review of that evidence (approve with notes, 0 blockers; seven low or informational privacy findings, no secret) precedes any enablement. The narrow enablement is ARM64 together with build 28000 only (#20). A further probe `qual/arm64-wslc-probe-run4` at `932c30bfe85286b3325d3f4abeb5e47940edf976` (DO NOT MERGE) adds the Run wizard so Run 4 can close Run 3b's CLI-fixture caveat; the prompt for the ARM64 agent is `C:\PodWinQual\PodWin-ARM64-Run4-agent-prompt.md`. New issues from the review: #299, #300, #301.
- **#14 approved and closed** by the owner.
- Evidence boundary: nothing here proves a localized UI, a real x64 run of the Run wizard, #91, #92 or #148, or a Store-signed ARM64 package.

### 2026-12-16: #282 S2 landed: localized Run field validation text

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** The Run dialog now shows localized validation text for each `RunConfigurationErrorCode` instead of the English Core `Message`: a presentation mapper (`RunFieldErrorText`) maps codes to `ContainerRunError<Code>` resource keys (unknown or `Unspecified` codes fall back to a generic key and never throw), drops the redundant `NameInvalid` after `NameRequired` and `PortMappingInvalid` beside a specific port error, and de-duplicates by localized text. The view model exposes `ErrorMessages`, the dialog binds it, and the live region follows it. 21 new keys in all five locale files (2,051 keys each). Production is about 67 lines; the full Core suite passed 8060/8060 for the author and the reviewer; both App builds are clean; the PRI and payload gates pass. `PodWinApprovedLocales` is unchanged (en-US only) and no locale is enabled by this slice. Author: new PodWin Builder session `45c80236`.
- **Translations.** The reviewer back-translated all 84 non-English strings and cross-checked them with the free MyMemory engine: none wrong or inverted; five terminology or style notes. They are machine-verified and agent-reviewed, not native-speaker reviewed.
- **Open (non-blocking, goes into the #57 localization slice):** (1) the English `PortMappingRequired` text ("Enter both a host port and a container port.") does not describe either Core site that emits it (neither is reachable from the form); suggested "Add a port mapping." in all five locales; (2) five survivors change a string's meaning without failing a test (the tests pin keys, tokens and negations, not en-US content, quantifiers or the lower bound 1): add exact-text pins; (3) the raise order of `Errors` and `ErrorMessages` is unpinned; (4) fr, es and ja terminology notes (for example fr "port hôte" versus the field label "Port de l’hôte").
- Evidence boundary: source, resource and build level on x64 only. No running dialog, Narrator, 200% text, high contrast, wrapping of the longer German and French text, native-speaker review, ARM64 or real WSLc was exercised (#57, #223).

### 2026-12-16: #293 S1c landed: failure-record redaction and path guard hardening

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** The local native-smoke failure record (`tools\Test-Startup.UiPrimitives.ps1`) now collapses a profile-name suffix (`C:\Users\alice.CORP\x`, `alice-admin`, `alice smith`), other users' folders under `\\host\c$\Users`, a USERNAME equal to `Users`, and rejects an alternate data stream or a 248-character-or-longer record path before `CreateDirectory`, with the existing constant message. The word-bounded user-name assertion no longer false-fails on a worktree folder that merely starts with the user name. Console output and exit codes are unchanged. Author: new PodWin Builder session `c76677a5`. The full Core suite passed 8046/8046 for author and reviewer, and 559/559 NativeSmokeRuntimeTests-family tests passed on the integrated tree; both App builds are clean.
- **Open (non-blocking, harness backlog under #293):** a folder name of three or more words still prints its trailing words; `\\host\Users\bob` and `\\?\UNC\host\c$\Users\bob` are not collapsed; a profile outside `C:\Users` shows its root folder; an other-user path before a CRLF in mid-message needs a pin; the 248 comment is misleading.
- The record is local-only evidence for a human to review before sharing; nothing here claims complete anonymization. No native lane or real WSLc ran.

### 2026-12-16: #57 L1 landed: consent, allowlist and trial strings translated in de-DE, es-ES, fr-FR and ja-JP

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** The 412 values that still shipped in English in the four non-English locales (de-DE 104, es-ES 103, fr-FR 102, ja-JP 103) are translated: the Human sandbox trial consent dialog and its controls, the sandbox destination allowlist including the wildcard trust warning and Deny all, the Images trial and image-try text, `SessionLaunchNotQualified`, and the German `SensitiveValueRedacted` marker. Values only: en-US, key names, XAML, code, Contracts and `PodWinApprovedLocales` (still en-US only) are unchanged; all five files keep 2,051 identical keys, BOM and CRLF. A new test file pins that each in-scope value is translated, tokens and placeholders survive, counted negations are exact, and five consent controls per locale match reviewed text. Author: PodWin Builder session `d9075c4c`; 68 of 68 author mutants killed; the full Core suite passed 8126/8126 for author and reviewer; both App builds are clean.
- **Translation check (owner D1: free engines).** The reviewer read every safety, consent, negation and quantifier sentence word by word in all four locales and back-translated all 412 values with Bing Translator web (412/412) and offline Argos (412/412), plus MyMemory for 32 safety strings. Google Translate was CAPTCHA-blocked and returned nothing; DeepL and LibreTranslate were not tried. No inversion, dropped negation, softened warning or wrong button verb. The claim is machine-verified and agent-reviewed, not native-speaker reviewed.
- **Open (non-blocking, goes into #57 L2 to L4):** German `HumanSandboxTrialCanceledBeforeExecute` subject and `HumanSandboxTrialValueDenyAll` wording; es and fr "aplicación/application de red" can read as "network application"; fr gendered "vous seul"; long es, fr and de labels need a 200% text check; the reviewer's 10 surviving mutants (verb polarity, moved negation, actor swap, quantifier, fr ne…que, substring token matches) call for full safety-sentence pins and word-bounded token checks.
- Evidence boundary: resource, test and build level on x64 only. No running UI, Narrator, 200% text, high contrast, wrapping, ARM64 or real WSLc was exercised; no locale is enabled yet (#57 L5).

### 2026-12-16: #302 landed: ARM64 allowed and newer Windows builds run with a notice

**By:** Squad coordinator (independent exact-head review: first head 1980d153 rejected with 3 blockers; revision by a different writer approved with notes, 0 blockers)
**Status:** Accepted

- **Owner decision (#302):** "I do not want any ARM64 blockers." X64 and Arm64 pass the architecture check; only `Unknown` is still refused. Windows build 28000 joins the reviewed set {26100, 26200, 26300, 28000}; SDK-owner builds at or above 26100 outside that set run with a localized informational notice (`RuntimeWindowsBuildNewerThanTestedMessage`), shown together with the newer-WSLc notice when both apply. Missing or below-22621 builds keep `UnsupportedWindowsBuild`; SDK-owner 22621 to 26099 keep `UnreviewedSdkWindowsBuild`.
- **Unchanged:** the 3.0.5 runtime floor stays exactly on 26100 and 26200 (no new floor, correcting an earlier coordinator assumption, #302 comment 7773584904); the stream-mode rule; no upper WSLc bound; `MaxVersionTested`; operation consent; MCP and egress gating; both ordinary Run production locks. The human sandbox trial keeps x64 on {26100, 26200, 26300} through a named `RuntimeCapabilities` set, with the base channel-first reason order pinned. A source-scan contract test keeps these build literals in `RuntimeCapabilities.cs` only.
- **Removed:** the ARM64-only container and network-delete refusals and their strings; the native-smoke ARM64 refusal fixture became `--native-smoke-unknown-architecture` (`-UnknownArchitecture`), still asserting `UnsupportedArchitecture`. Docs, README and the Store drafts say ARM64 is allowed, not verified.
- **Review trail:** writer `9e8ed664` (head 1980d153) rejected for stale x64-only doc text, duplicated trial build literals and a missing source-scan test; locked out. Revision writer `2b8a80b4` added two commits (head 88cf6ccd). Reviewer `fe70e04c`: full Core 8200/8200, App Release and NativeSmoke clean with `-warnaserror`, win-arm64 App compile clean (writer), payload gates pass, 16 of 16 valid first-round mutants and both revision mutants killed. During RED setup the reviewer briefly appended to the shared checkout's `RuntimeCapabilities.cs` through a relative path and restored it byte-exact (blob 107748d9); later prompts require absolute paths.
- **Open (non-blocking):** no test pins the removed x64 doc wording; README and user guide still say Direct installs are "on x64" (#288 owns Direct retirement); the ja-JP notice join uses an ASCII space; the owned network-read native smoke stays x64-only (#236); `MaxVersionTested` is 10.0.26300.0 (owner follow-up).
- Evidence boundary: physical ARM64 evidence is one Snapdragon X2 device on build 28000 with WSLc 3.1.0 for create, pull, inspect, logs, stats, events, Agent Sandbox, stop, delete and image remove (#20 Run 3/3b, unsigned probe). Not verified on ARM64: Start, Restart, ordinary Run, network mutation, a Store-signed package. No real WSLc ran for this slice.

### 2026-12-16: U1 landed: session event row names (#297) and the stale pull card (#298)

**By:** Squad coordinator (independent exact-head review: first head 94edcae8 rejected with 1 blocker; revision by a different writer approved with notes, 0 blockers)
**Status:** Accepted

- **#297.** Session event rows now carry a short localized accessible name ("07:14:11, container create, d465dffe275a"; ja-JP uses 、) instead of the record's `ToString()`, set in `ContainerContentChanging` and cleared for recycled containers. Only full 64-hex runtime IDs and `sha256:` digests are shortened; volume names and registry references are read exactly as displayed. The first head truncated every identifier to 12 characters, so `project-data-a` and `project-data-b` sounded the same (rejected; author locked out; revision writer `a66ea1bd`).
- **#298.** A Succeeded pull card closes when an inventory snapshot captured after the pull settled is applied (equal timestamps keep it); Failed and Canceled cards stay; the InfoBar is closable and dismissing it is a no-op while a pull runs. The race where an earlier refresh finishes later is unreachable while `MainWindow.RunOperationAsync` serializes pull and refresh.
- Integrated onto `c8d7dd6a` (#302) by cherry-pick with matching patch IDs; the combined tree passed the full Core suite 8221/8221 and both App builds with `-warnaserror`. Reviewer `07777fcf`: full Core 8143/8143 and 8147/8147 at the two U1 heads, behavioral RED at base, mutants killed except documented equivalents.
- **Open (non-blocking):** a hex ID of another length is not pinned; focus may fall to the page root when the pull panel collapses (verify natively); no Narrator or running-UI check.

### 2026-12-16: #295 landed: pins for the pre-consent refusal guards

**By:** Squad coordinator (independent exact-head review: approve with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** Commit `5c1291c8` (`test(session): pin pre-consent refusal guards`, Refs #295) adds 123 lines across two test files and makes no production change. It pins the surviving mutants R1, R3, R5, R7, R8, R11 and R12 in `SessionFlyoutPresenter` and `SessionLaunchFlowViewModel`; each red-pin test fails against the real source on the relevant mutant and was restored byte for byte. The catalog IDs remain visible in the test names, and R3 is a direct source-text pin.
- **Review trail.** Author Ash in session `d857e1bb`; independent reviewer Ripley in session `1f35f62d`. The author and reviewer both passed the full Core suite 8227/8227 (baseline 8221/8221); the reviewer also tested six extra mutants, killing five and finding one equivalent. CI run `49886896763` on `5c1291c8` passed.
- **Open (non-blocking).** Item 5 of #295 proposed moving `WslcService.GetVersion` off the UI continuation, but source review disproved the premise: the pre-consent host check never calls `GetVersion`; it runs after consent in `SdkSessionOwnerFactory.EnsureCreateCapability` after `ConfigureAwait(false)` and fails closed before storage. No production change was made, and optional hardening is recommended for 1.6.0. #295 remains open as Refs only for the owner.
- **Evidence boundary.** Evidence is limited to fakes and source scans; no real WSLc session, native UI, ARM64 hardware, Narrator, or Store package was exercised.

### 2026-12-16: #300 landed: unavailable session VM failures read as fixed text

**By:** Squad coordinator (independent exact-head reviews: 300-A approve with non-blocking notes; 300-B approve with non-blocking notes from Ripley and Lambert, 0 blockers)
**Status:** Accepted

- **What changed.** Slice 300-A at commit `9f6bba06` (Parker patch `7bfcdc51`, patch-id `82fff5fa`) adds `WslcCommandFailureKind` and `WslcCommandException.FailureKind`, plus ordinal case-sensitive whole-token classification of `HCS_E_SERVICE_NOT_AVAILABLE` from the stderr details argument only. Its synthetic PodWin-path fixture passes through the real `WslcClient` and adds 212 lines across Core and tests.
- **Review trail.** Slice 300-B comprises `bc29d57c` and `62b3ae1d`: `SessionLaunchFlowViewModel` now classifies create, reconnect and Check failures, keeps `OutcomeUnknown` with `State Unknown`, and preserves ownership persistence through `OwnedSessionCreateCompletionPolicy` (reviewer Ripley R1). It shows fixed localized `SessionLaunchVmUnavailable` copy in all five locales (2052 keys each), with a non-causal pre-retry hint to check that Virtual Machine Platform is enabled and that Windows has no pending update or restart, and no recovery text.
- **Review trail.** The second commit folds three classifier test gaps found in 300-A. `DiagnosticEvent.SessionVmUnavailable` is appended as ordinal 29 and records HResult `none`, once per classified outcome, with no stderr, token or session data. 300-A passed Core 8233/8233 and the combined tree with #295 passed 8239/8239. 300-B passed Core 8247/8247, App Release and NativeSmoke builds with `-warnaserror` at 0 warnings and 0 errors; Parker's ten mutants were all killed and restored, while two of the reviewer's six mutants survived.
- **Open (non-blocking).** A near-equivalent message-text mutant needs a flow-level look-alike case; the latent stale-flag race has the Run-confirmed Target-changed early return before the session-VM-unavailable reset, and the launch-start reset is unpinned. The coordinator queued both follow-ups, and the three-info call pin remains tied to the current probe count.
- **Coordinator decisions (autopilot; the owner may overrule).** The synthetic `HCS_E_SERVICE_NOT_AVAILABLE` failure through PodWin's own path is the gate, diagnostics record HResult `none`, and no dismiss action is offered. #300 remains open as Refs only.
- **Evidence boundary.** Synthetic command failures only prove this path; real WSLc emission of the token is unproven. No cause or reboot claim is made. Real x64 and ARM64 capture, Narrator announce-once, keyboard, 200% German and French wrapping, high contrast, and light and dark themes remain owner checks. Non-English strings are machine-verified by offline back-translation and agent-reviewed, not native-speaker reviewed.

### 2026-12-16: 1.5.0 same-day drive: owner directive, parallel writers and lockouts

**By:** Owner direction, recorded by the Squad coordinator: "I only see Parker and our main session running. Why do we not have others working the backlog of issues? We need to release 1.5.0 today."
**Status:** Accepted

- **Owner directive.** The owner's earlier request was to archive old sessions associated with PodWin, work the backlog with multiple Squad agents visible in the GitHub Copilot app, merge PRs as needed and work toward a new release version.
- **Archive and coordination.** The 25 old PodWin sessions show `archived: true`; the app or owner set that state because the coordinator archive tool refuses sessions it did not create. This drive relaxes the one-development-writer rule for file-disjoint slices in private clones with push disabled and the noreply identity. Independent exact-head review remains required for every slice; a rejected author is locked out of that artifact.
- **Integration.** The coordinator integrated sequentially by cherry-pick, compared `git patch-id --stable` with the reviewed value and ran the full Core suite plus Release and NativeSmoke App builds with `-warnaserror` on the integrated tree before pushing. Pushes to `dev` are batched because a push cancels the in-progress CI run on that ref.
- **Lockouts.** Parker was locked out of 299-A and 299-B: Ripley rejected his 299-A inventory-read blocker and later rejected 299-B for missing test pins, with Ash revising 299-A and Dallas adding the 299-B tests. Dallas was locked out of S2: both reviewers rejected the original. Ash was locked out of the S2 revision: Lambert rejected it. The S2 outcome is recorded in its own entry.
- **Deferred.** 1.6.0 holds #301 S4 (logs Stop drain), #289 S2, #265 pins, #287 S2b, #57 L2 to L5, #288 (retire Direct and winget), #258, #260, #262, #295 item 5, and the recorded non-blocking test follow-ups.
- **Owner-only.** The owner alone tags `v1.5.0` on reviewed `main`, approves the `direct-release` environment, publishes the GitHub release, dispatches `store-publish.yml` from `main`, handles Partner Center submission and milestone moves, decides #288, closes owner-gated issues and runs the real-host/native checks for #148, #91, #92, #20 and #153 plus Narrator, 200% text and high contrast for #299, #300 and #301.
- **Open (non-blocking).** `.github/copilot-instructions.md` still says `Program.Main` must run Velopack first, which contradicts the Store-only decision of 2026-12-15; the owner decides whether to correct it.
- **Evidence boundary.** This record contains coordinator decisions and reviewed source/test/build evidence only; no release, tag, publication or certification is claimed.

### 2026-12-16: #300 follow-up N2 landed

**By:** Squad coordinator (independent exact-head review: Ripley approved with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** Author Ash revised the stale VM-unavailable flag v2. Review head `99ffaf3e2fdb104f2bf78e081c768f47cb25389a` moved `sessionVmUnavailable = false;` ahead of the Run-confirmed target check in `SessionLaunchFlowViewModel`; it is cleared after consent and before changed-target handling, while the launch reset and `NotifyState` positions remain unchanged. Integrated into dev as `77ee5fd6`; patch-id `4ae1d1c7a85bc71b36e555083a0bab0ad7e673cd`.
- **Review trail.** Reviewer Ripley approved head `99ffaf3e`; Ripley's five-class focused run passed 324/324. Five of his six mutants went RED (M1 to M4 and M6); M5, which lets a declined consent clear the VM-unavailable text, survived. The 106 test count is the size of the mutant filter, not an author run. The reviewer did not run the full Core suite; the author ran 8,251/8,251 on the first revision, which the reviewer did not reproduce.
- **Open (non-blocking).** N1: replace or supplement the whitespace-stripped source pin with the behavioral retry sequence and rename or split the test. N2: pin that ConsentDeclined and a cancel before the action keep the VM-unavailable status text; M5 survives. N3: optional hardening for the residual stale path through Failed plus a throwing consent callback; low priority and not a release regression.
- **Evidence boundary.** No real WSLc, VM, ARM64, native UI, Narrator or Store validation ran; no GitHub action or push was performed by the review.

### 2026-12-16: #301 S3 landed: image consent usage wording

**By:** Squad coordinator (independent exact-head reviews: Lambert approve; Ripley approve with notes, 0 blockers)
**Status:** Accepted

- **What changed.** Author Dallas added `ImageUsageText.Format` and made remove, force, multi-image and prune consent use the shared usage formatting. The resource diff is eight value edits: the five `ImagesMutationFieldContainers` field labels, including en-US `Container usage`, plus three de-DE usage sentences. The other 17 of the 25 key and locale values were already exact. All five locale files retain 2,052 keys. Review head `c58c1f2881b789133e94d271ec1383bdf6207da7` is integrated into dev as `c58c1f28`.
- **Review trail.** Lambert matched all 25 key/locale values 25/25 and approved the source accessibility and wrapping path; Dallas's final full Core run passed 8,258/8,258 and 15 tests failed on BASE with the intended RED assertions. Ripley approved the 594-test focused lane and both App builds, and all six of six listed mutants went RED on the revised source.
- **Open (non-blocking).** Add a de-DE consent culture case for 1,234 grouping; volume consent still prints a raw count and remains outside S3.
- **Evidence boundary.** No real WSLc, Docker Desktop, ARM64, app launch, native UI, Narrator, keyboard-only dialog traversal, high-contrast or 200% German/French wrapping check ran; source wrapping is not native layout proof.

### 2026-12-16: #301 S1 landed: owned-session flyout actions gated by retained state

**By:** Squad coordinator (independent exact-head reviews: Lambert and Ripley approve with notes, 0 blockers)
**Status:** Accepted

- **What changed.** Author Dallas narrowed v1 after the coordinator found its over-broad `None && resolvedRequest != legacyRequest` normalization could hide Create for first-run customized settings. V2 head `d23893b3c69806b608b65afe1a8f383829e1751f`, tree `c910edb8777465e76666ef7aa08f4cf46f1f5ae4`, uses `RetainedSessionRequestResolution.StorageReadFailed`: successful null reads remain `None`, while a thrown read normalizes probe `None` to `Unknown`. Integrated into dev as `a52a7b5b`; patch-id `0ef82ca27f98e6e1095714cefd3dfefb10a83c95`.
- **Review trail.** Lambert approved the retained-state UX matrix and focus order with notes. Ripley's focused run passed 311/311; ten of his eleven mutants R1 to R11 went RED, while R3 survived because the presenter passing `false` instead of `StorageReadFailed` was not pinned.
- **Open (non-blocking).** Pin the presenter `StorageReadFailed` branch or failed-read probe Unknown behavior; use direct calls instead of reflection for `ResolveWithStatus`; recheck the cancellation lambda's close/disposed guard; and consider terminal retry status for a caller cancellation that leaves an initial Unknown state showing as Checking.
- **Evidence boundary.** The reviewers ran focused lanes; no native WinUI focus/UIA, Narrator, keyboard-only navigation, light/dark/high-contrast visual check, real WSLc, ARM64 or Store behavior was exercised. The integrated-tree full Core suite is the coordinator's gate and is recorded in the promotion PR.

### 2026-12-16: #301 S2 landed: container mutation refresh, lifecycle summary and Delete focus handoff

**By:** Squad coordinator (independent exact-head reviews: Ripley approved with non-blocking notes; Lambert approved after downgrading one finding to a non-blocking note, 0 blockers)
**Status:** Accepted

- **What changed.** Dallas's two commits `a39d2492` (patch-id `60806a21793290809eb22e0393e898e1a2ece720`) and `1906ab0e` (patch-id `f3c46bf7697a94a65316aa495f0e5f6b616fd37e`) were rejected by Lambert and Ripley. Lambert found Delete focus was not gated by the mutation outcome and Details could restore the stale opener; Ripley found the Details opener block could run after the new page-level fallback and pull focus back onto a removed or recycled row. Dallas is locked out.
- **Revision trail.** Ash's revision `5fc5e6c7` (patch-id `f96bb1aacb40728fa7ca81d1532b8e60b88f9ae4`, tree `f0a53d31`) passed the mutation-result boolean through the wrapper and gated row/Details handoffs on success. Ripley approved it with notes; Lambert rejected it because a failed or unknown Details Delete whose refreshed inventory omitted the row could still attempt stale-opener restoration and had no explicit live destination. Ash is locked out.
- **Final revision.** Parker, who had no earlier S2 commit, wrote `b6579327` (patch-id `55cf5c2cc9bed9d5813a3c9066274bae51fecebc`, tree `b6ef4ada97ebd5705863213c7e2c760e0a7839a7`). Opener restoration now requires the row to remain in the current snapshot and the opener to be loaded, enabled, visible and current; `!removed &&` suppresses stale restoration, the redundant fallback `if` is collapsed, and an exact-count pin rejects a forced-success shape. Ripley's rev3 review found 12 of his 13 mutants RED (the one GREEN, R5, is an equivalent mutant), the 94/94 focused lane passed, and both App builds were clean on the combined tree.
- **Lambert addendum.** Lambert first requested a page-level fallback for failed or unknown row absence; after Ripley's N1 and comparison with baseline `7ed92192`, he downgraded the finding to non-blocking. The baseline already lacked a live destination for that state: it could focus a detached/recycled Details opener and had no row-menu restore. The result is an incomplete improvement of a pre-existing gap, not an S2 regression. The two reviewers rated the path differently before the downgrade, and Brett's hedge revision was started and then cancelled unused.
- **Integration.** Integrated into dev as `cc6e62b9` for `a39d2492`, `1491b414` for `1906ab0e`, `e3dd6bdf` for `5fc5e6c7`, and `1eb86500` for `b6579327`; every integrated patch-id equals its source.
- **Open (non-blocking).** When the refreshed row is absent, prefer a verified page-level fallback (Refresh, filter, list) regardless of the unconfirmed mutation result, without changing the reported outcome. The source pins are structural because the WinUI page cannot be built in the Core test assembly.
- **Evidence boundary.** Synthetic and source-contract evidence covers mutation refresh and focus wiring, not native control behavior. Native focus and Narrator checks for success, failure, unknown, declined, canceled and unavailable-refresh outcomes remain owner checks; no real WSLc, native UI, 200% text, high contrast, ARM64, WACK or Store certification was exercised.

### 2026-12-16: #299 landed: failed Agent Sandbox create is reported once and shown as fixed text

**By:** Squad coordinator (independent exact-head reviews: Parker original rejected; Ash revision approved with notes; Lambert 299-B approve with notes; Ripley 299-B stack approve with notes, 0 blockers)
**Status:** Accepted

- **What changed.** Parker's first 299-A head `3cf00640b603abf5e9fc276c936dae9589c76237` was rejected by Ripley because it added an unauthorized inventory read that changed the human create path and could fail successful creates. Parker was locked out. Ash's revision head `d9e4f915f14395f9de19c7c9244070c5b6258278`, tree `d29e91ca7530ffe18211c5a51a1a6ea4f7e74a29`, patch-id `1ef72e0a61c3de51d5faa29474ee5d22461802d2`, removed that read and retained report-once semantics. It is integrated into dev as `2e8ed858`.
- **What changed.** Parker's 299-B head `7a3f8147757c20464fcb733c3c1ed67c7608c947`, patch-id `4d3bb9834bab7ed02c345145e8193dd6c90a3994`, integrated as `0c6ac02d`, was rejected by Ripley for missing test pins only: the supersede contract and one more pin. Dallas added head `36598119ab6dd1af97493e899e77c5a0ec02e386`, patch-id `144fbed868753171333b7ac44773c07309d62feb`, integrated as `5365df0f`.
- **Binding contract.** `SandboxFailureOperation.AgentCreate` is appended, and the failure is reported once after cleanup and before the rethrow only for failures MCP maps to `SandboxOperationFailed`. Consent, capability, busy, not-found, TTL, token and output-budget refusals, timeout, caller cancellation and `ObjectDisposedException` are excluded. No inventory read is added and the human create path is unchanged. `DiagnosticEvent.AgentSandboxCreateFailed` is appended as 30. The App has a separate create-failure counter that never increments consent `Revision`; the fixed signal is non-blocking under `globalGate`, announces once with catch-up, and is superseded by newer success. The two fixed keys, `AgentSandboxesCreateFailed` and `AgentSandboxesCreateFailedDetail`, exist in all five locales with 2,054 keys each, BOM and CRLF preserved.
- **Review trail.** Ripley approved the revised 299-A exact head with notes; the 299-B production head was production-approved and its test delta was re-reviewed as approved with notes. The final six-class focused gate passed 147/147, and the 299-A filter passed 203/203. Mutant R11, dropping the mark-seen `Math.Max`, survived and remains a cheap follow-up test.
- **English copy.** `AgentSandboxesCreateFailed`: "PodWin could not finish creating the sandbox." `AgentSandboxesCreateFailedDetail`: "PodWin did not add an active sandbox to the Agent Sandboxes list."
- **Open (non-blocking).** Add the R11 mark-seen follow-up test and the throwing-subscriber test from the design/reviews; owner native checks remain required for real WSLc emission and cleanup, Narrator announce-once, keyboard, 200% German and French wrapping, high contrast and light/dark themes.
- **Evidence boundary.** Synthetic/fake source and test evidence only; no real WSLc, native UI, Narrator, keyboard, 200% text, high contrast, ARM64 or Store validation ran.

### 2026-12-16: 1.5.0 release preparation: version, Store notes and pins

**By:** Squad coordinator (independent exact-head reviews: Ripley approved with non-blocking notes, twice, 0 blockers)
**Status:** Accepted

- **What changed.** Author Brett, with Store-copy author Lambert, updated the 1.5.0 Store package set atomically across 23 files. Directory.Build.props writes product version `1.5.0` and `Package.appxmanifest` writes Store package version `1.5.0.0`. What's new is one paragraph per locale, at most 1,500 characters: final lengths are de-DE 1361, en-US and `store-listing.md` 1209, es-ES 1475, fr-FR 1326 and ja-JP 652. The listing matches en-US; previous 1.4.1 text is retained under "Previous release notes (1.4.1)", and locale hashes are pinned in `VersionPinContractTests`.
- **Review trail.** Ripley's first exact-head review of `568ef266153a5644e1f3551a53fff5b3e530cfb3`, patch-id `7329c18cc77d7de46b92a062434ec7cf8b43d4d5`, integrated as `455af1fa`, found N1 (development.rst BOM), N2 (the fr-FR "(0 conteneurs)" example) and N3 (jargon). The polish commit `2fc2afde50abf18f7d674ff0ab7025263fe5e396`, patch-id `6571f987584f5e3ff35a3abf50814ea5ef03950b`, integrated as `c2b04e8b`, fixed the BOM and copy, and the optional 299 commit `83737ebb4530d9a745d97af88ef9cbb21ffe85fe`, patch-id `1b5928d25e4fee98236a2872eefe5d65066a512e`, integrated as `e577f11a`, added the final note.
- **Delta review.** Ripley's two-commit delta review approved both exact heads with notes. Its focused recipe passed 108/108 at each head, and the StoreStartup lane passed 19/19; five of six mutants went RED, while the BOM-stripped development.rst mutant survived because no test pins the BOM.
- **Open (non-blocking).** No test pins the development.rst BOM. The [299] Store sentence does not say the failure status appears only while no sandbox is listed. The S1 flyout sentence and the S2 footer and lifecycle summary depend on those slices landing, so strip those sentences and refresh all hashes and counts if either slice is cut.
- **Release-note honesty.** The Store listing keeps ordinary container Run locked, sandbox egress off, and Arm64 evidence to the checked qualification text; it makes no ordinary-x64 Run, 200% text, high-contrast, Narrator, WACK or Store-certification claim. The 1.5.0 isolation text says isolation is not independently qualified and no secure-isolation or reclaimed-byte claim is made. Non-English locales are machine-verified and agent-reviewed, not native-speaker reviewed.
- **Evidence boundary.** Text and pin changes only; the coordinator's integrated-tree full Core suite and both App builds are recorded in the promotion PR. Release, tag, publication, Store submission and Partner Center steps remain owner-only.

### 2026-12-16: Keep unsigned Velopack GitHub releases beside the Store-only support lock (re-scopes #288)

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted. Amends items 1 and 4 of "2026-12-15: Lock PodWin to Microsoft Store-only distribution". It does not reopen #4, #9 or #15.

- **Owner direction.** "Lastly, I would like a Velopack release to appear on GitHub which is fine unsigned as a "release" on GitHub along with the source zip." (2026-12-16, after the 1.5.0 draft release was verified.)
- **Effect.** The Microsoft Store remains the sole supported public channel, and the Store listing and What's new text stay free of Direct, Velopack and WinGet wording. Each `v*.*.*` tag still produces a guarded draft GitHub release (`release.yml`) with the unsigned Velopack Setup and Portable assets for x64 and ARM64, the update packages, the signed update manifests, SHA-256 lists, the Store `.msixupload` and provenance. GitHub adds the source archives when the owner publishes it. Keep the Velopack startup in `Program.Main`, `DirectUpdates`, `DirectStartup`, `tools\Package-Direct.ps1`, `tools\Sign-UpdateManifest.ps1` and the pinned `vpk` tool. Authenticode and Azure Artifact Signing stay out of scope, so executables stay unsigned and Windows SmartScreen may warn.
- **#288 re-scope.** The Wave 2 cleanup keeps its community WinGet retirement (`publish-winget.yml`, checked-in community manifests, and README and docs claims) and its correction of untruthful Direct claims, for example the README saying Direct is x64-only and promising `winget install MightyB.PodWin`. It no longer retires the Direct installer, Velopack, or the Direct workflow and tooling. Suggested title: "Keep Store-only support; publish optional unsigned Velopack releases on GitHub; retire community WinGet assets".
- **Release state.** `v1.5.0` (`8cdeb94d`) has a verified draft release (id 485736772, 18 assets). Publishing it, and marking it latest (which makes it the Direct update target), is owner-only.
- **Tag identity.** Release tags use `Brian Swiger <support@podwin.app>` (or another `@podwin.app` address) as the tagger, never a personal address.

### 2026-12-16: #288 slice A landed: Direct docs state only what the repository has verified

**By:** Squad coordinator (independent exact-head review: Ripley approved with non-blocking notes, 0 blockers)
**Status:** Accepted. Slice A of the #288 re-scope; slice B is open.

- **What changed.** Author Brett, one docs commit integrated into dev as `6aadec87` (patch-id `8cd88c0512f447e93c912a26ba8554226eba36b8`, equal to the reviewed head). `README.rst`, `docs/user-guide.rst` and `docs/distribution/direct-release-runbook.rst` now describe the optional unsigned Velopack Setup and Portable assets for x64 and Arm64 on GitHub Releases, say that Windows SmartScreen may warn and that the Store is the supported channel, and no longer promise `winget install MightyB.PodWin` or tell maintainers to run `tools\New-WingetManifest.ps1`. `WingetManifestContractTests` pins the new wording and the retirement of the community WinGet path.
- **Coordinator finding.** The first draft (`ad90a4fe`) claimed hands-on Direct x64 verification that the repository does not record and used internal "Slice B" wording in the runbook; Brett amended both before review.
- **Review trail.** Ripley reviewed the exact head and approved with non-blocking notes: identity, trailer and patch-id correct, no email address in the diff, repository evidence for every new statement, full Core 8,303/8,303, three prose mutations each made the new assertions fail, and docutils reported no new RST warnings.
- **Open (non-blocking).** Restore the dropped msstore-error assertions in the pins, consider an optional Portable sentence, and fix the stale "WinGet submission action" line at the top of the runbook. Slice B (retire `publish-winget.yml` and its nine-workflow link pin, `winget/manifests/**`, `tools/New-WingetManifest.ps1` and `WingetManifestContractTests`) waits for the owner's confirmation on #288.
- **Evidence boundary.** Prose and source-contract tests only. No Direct installer was run, and no Direct Arm64 hands-on verification is recorded.

### 2026-12-16: #223 first fixes landed: owned-session harness and consent Close focus

**By:** Squad coordinator (independent exact-head reviews: Ripley and Lambert approved with non-blocking notes, 0 blockers; the first full dispatch then showed one fix incomplete)
**Status:** Accepted with a known gap

- **What changed.** Author Ash, three commits integrated into dev as `a8bf30e4` (harness: `-OwnedSession` no longer expects the Reconnect consent on a fresh fixture; patch-id `e65a256ce7ebba7ca8250f4576d5d0f520bc18be`), `6661f973` (product: `ContentDialogPresenter` retries the initial Close focus after layout; patch-id `858aeadd7ac384fba336eff318cba2536f279247`) and `94e52fe5` (source pin for the create-consent focus; patch-id `2177ac270ab99de7d2949334eb35a17b27f52eca`).
- **Review trail.** Ripley: full Core 8,305/8,305, Debug and NativeSmoke `-warnaserror` builds clean, six pin mutations caught. Lambert: 59 focused tests, the Close default and user-input detachment intact. Both said the ARM64 root cause is unproven (foreground contention fits equally) and that the removed Reconnect native assertions are acceptable only if tracked. #304 re-asserts that consent natively in a retained-reusable scenario; #305 bounds the retry, adds behavioral pins and discriminating ARM64 diagnostics.
- **Dispatch result.** Run 49972327975 on dev `533975e2`: `-AgentOperationConsent` passed on x64 and ARM64, which neither proves nor needs the presenter change. `-OwnedSession` still failed on both: the journey kept an earlier wait for `OwnedSessionStatusText`, an element the presenter collapses while the session is idle. Ripley's review assumed that wait was resolved; it was not.
- **Open.** Finish `-OwnedSession`; #304; #305. ARM64 `-Maximize` and the earlier ARM64 consent and inventory timeouts remain unexplained.
- **Evidence boundary.** Hosted native smoke uses the fake runtime only; no real WSLc, Narrator or physical ARM64 evidence.

### 2026-12-16: #293 S2 landed: native smoke runs every scenario and keeps diagnostics

**By:** Squad coordinator (independent exact-head review: Ripley approved all seven commits with non-blocking notes, 0 blockers)
**Status:** Accepted

- **What changed.** Author Dallas, seven commits integrated into dev as `6b81497d` (retain diagnostics), `c3cec6dc` (complete all scenarios), `e1e6f609` (pin the workflow), `94de29d2` (complete failure records), `7c0d33bf` (constrain timeout diagnostics), `f49aaec4` (label the wait-timeout details as the most recent timeout; patch-id `15df3b901d307f348064becdff3c20bd13919b8e`) and `533975e2` (do not fail the job when the upload is impossible on a private repository, consistent with the other uploads; patch-id `51e3f41d82c611d6bf3c682ee7adb8883f87af76`). Each native-smoke architecture now runs every scenario even after a failure, prints one `NativeSmokeSummary; Scenario=...; Result=...` line per scenario, fails once at the end, and uploads `native-smoke-diagnostics-<arch>` (redacted failure records and evidence PNGs, 14 days).
- **Coordinator finding.** A handled `Wait-ForUi` timeout (for example in `tools\Test-Startup.SessionFlyoutFit.ps1`) could be reported as the cause of a later failure; `f49aaec4` stamps the details with the time of the most recent timeout.
- **Review trail.** Ripley: nine mutations caught, full Core 8,317/8,317 at the fifth commit, focused 111/111 at the head. Non-blocking notes: the UI Automation walk is unbounded, `Condition` duplicates `Description`, the 18-minute step budget is at risk only if nearly all scenarios fail, and the evidence PNGs need a privacy recheck if the job ever moves to a self-hosted runner.
- **Dispatch result.** Run 49972327975 proved the change: 19 scenarios and 19 summary lines per architecture, with both artifacts uploaded. It exposed four deterministic failures on both architectures (`-OwnedSession`, `-Volumes`, `-UnknownArchitecture`, `-LargeInventory -MinimumSize`) plus an ARM64-only `-Maximize` failure, and showed `-AgentOperationConsent` and `-ContainerRun` passing on both. The observed-element list is the first 32 elements in document order, mostly shell chrome, so a follow-up makes it page-aware and bounded.
- **Evidence boundary.** Hosted fake-runtime smoke only; no real WSLc, Narrator or physical ARM64 run.

### 2026-12-17: #223 and #293 round 2 landed: four native-smoke harness fixes and diagnostics v2

**By:** Squad coordinator (independent exact-head reviews by Ripley; the minimum-size slice needed three authors under the reviewer lockout rule)
**Status:** Accepted. Hosted proof (run 49985618284 on `93f1bc46`): 16 of 19 scenarios pass on x64 and on ARM64; three failures remain, listed under "Dispatch result".

- **Trigger.** The first complete hosted dispatch (run 49972327975 on dev `533975e2`) ran all 19 scenarios on both architectures and failed `-OwnedSession`, `-Volumes`, `-UnknownArchitecture` and `-LargeInventory -MinimumSize` on both, plus an ARM64-only `-Maximize` flake. A failing journey stops at its first failure, so the steps after each fix have never run in CI and may still fail.
- **What changed.** Harness, test and docs changes only: no product code and no `Contracts` change. Five writers worked in private clones from `533975e2`; every slice was reviewed at its exact head and integrated by cherry-pick with a patch-id equal to the reviewed one.
  - `-OwnedSession` (Ash, `e3d00263`): removes the wait for `OwnedSessionStatusText` before the Create consent. The presenter keeps that element collapsed while the session is idle, and the modal hides it.
  - `-Volumes` (Parker, `eb53315d`): the Dark block asserts the row name before the pinned-inventory check, and the Delete step scrolls to the top and waits for a realized `smoke-volume` row instead of reading a virtualized list once.
  - `-UnknownArchitecture` (Lambert, `96f41123` and `3e21214e`): since #302 an unrecognized architecture is an informational shell notice, not a blocking checklist, so the journey asserts the visible shell title and summary through the localized resources and expects the checklist hidden. `docs/troubleshooting.rst` and `docs/user-guide.rst` say the same.
  - `-LargeInventory -MinimumSize` (Brett `54cca446` and `265d0da3`, Parker `854c31a9`, Lambert `255bfe18`): `ContainerToolbar` never had an automation id, so the five controls are measured inside `ContainersPageViewport` with the rounding tolerance and strict window containment, the list is re-acquired after the Settings round trips, and a page-ready wait (`Select-Navigation`, title `Containers`, `;Theme=Light;`) precedes the viewport assertion.
  - Diagnostics v2 (Dallas, `2530d2d0`, `a3da5280`, `d4929ddf` and `a738c3ba`): the timeout observation becomes a bounded, page-aware walk (at most 96 nodes, 5 seconds and 64 roots; popups, then the page, then chrome; no `Condition` duplicate), the failure record gains a `Foreground` block (window class and process name, never a window title) as the triage aid for the ARM64 `-Maximize` flake, and a stale or throwing UI Automation read can no longer mask the real timeout. The last commit answers the review notes: children of additional owned top-level roots are enumerated once, a failing presence walk keeps the already computed window class and process name, and four tests pin those behaviors.
- **Review trail.** Ash's and Lambert's slices were approved with non-blocking notes and Parker's Volumes slice was approved. The minimum-size slice was rejected twice: Brett's `1e268dba` measured an automation-id-only `Border` that UI Automation may not expose, and Parker's revision `42f0ca45` re-acquired the list right after a raw `Select()` with no page wait. Brett, then Parker, were locked out of that artifact, and Lambert's `8363446c` was approved with notes. Dallas's first head `9a4fc522` called the new walker unguarded inside `Wait-ForUi`; `d4929ddf` fixes that, and Ripley approved that head with notes (children of additional owned top-level roots were enumerated twice, a throwing presence walk dropped the whole `Foreground` block, and some behaviors were unpinned). `a738c3ba` answers those notes, and Ripley's delta review approved it with all five requested mutants killed.
- **Dispatch result.** Run 49985618284 on `93f1bc46`: 16 of 19 scenarios pass on x64 (was 15) and on ARM64 (was 14). `-UnknownArchitecture` now passes on both, `-OwnedSession` passes on ARM64, and the ARM64 `-Maximize` flake did not recur. Three failures remain, each in a journey tail that had never run: `-Volumes` on both (after Disconnect the picker selection is cleared, so the reconnect step finds no `ConnectButton`; the harness has to select the fake session first), `-OwnedSession` on x64 only (the Networks endpoints label reports a UI Automation width of 120 DIP against a rendered width of 73.302 DIP), and `-LargeInventory -MinimumSize` on both (the narrow Containers toolbar's Sort combo box ends 4 DIP past the Refresh button; #307 asks for a layout or tolerance decision). ARM64 also failed `-ContainerRun`, which had passed: the row's More menu never opened and the foreground window at record time was Windows Terminal (#305). A third round is not started; each cycle takes about two hours and more tail failures are likely. The run's Native validation (arm64) job was also cancelled at its 50 minute limit during the Core test step (usually 26 to 29 minutes; x64 took 13), so that job has no result; the cause is unknown and is tracked in #308.
- **Open (non-blocking).** #304 (re-assert the Create awaiting-consent status natively; the flyout status is hidden by the modal), #305 (ARM64 foreground contention), #306 (reword "1 item that blocks discovery" in the informational notice), #307 (toolbar alignment decision) and #308 (ARM64 Core test step over the 50 minute job limit). Unpinned details: the `docs/troubleshooting.rst` bullet, the `Name -eq 'Containers'` wait condition, a Title wait that could match a page empty state, and the `PipelineStoppedException` rethrow in the foreground presence walk. The failure-record schema label stays `/1` and the foreground snapshot is taken when the record is written. If the 900x640 page scrolls, the third toolbar row would fail the page containment honestly.
- **Evidence boundary.** The full Core suite and the Release and NativeSmoke `-warnaserror` builds passed on the integrated tree, and hosted smoke ran the PowerShell journeys once (see "Dispatch result"). Hosted smoke uses the fake runtime: there is no real WSLc, Narrator, 200% text or physical ARM64 evidence.

### 2026-12-17: WACK gates every Store release, Run is enabled, community WinGet is retired, and Scout validates the physical release

**By:** Owner (Brian Swiger), recorded by the Squad coordinator (independent exact-head reviews by Ripley; see "Process")
**Status:** Accepted. Replaces the 1.5.0 handoff position that WACK was "your call", confirms the community WinGet retirement of #288 that "2026-12-16: Keep unsigned Velopack GitHub releases beside the Store-only support lock" left open, supersedes the "Owner-only" bullet of "2026-12-16: 1.5.0 same-day drive" for tagging `v1.5.0`, dispatching `store-publish.yml` and deciding #288 (see "`store-publish.yml`" and "Re-publication" below), and amends that entry's "Release state" bullet: the `v1.5.0` release was published and is re-created from the promoted `main`.

- **Owner directives (verbatim, 2026-12-17).** "WACK must always be run for store distributions." "I have verified #153 physically and want to enable the feature." "We can then re-publish 1.5.0 as is (no one has downloaded it) and then do the complete store release." "#288 I confirm." "We need rid of the old and the WinGet stuff." "I expect PodWin.msixupload to be correct and accurate." The owner also asked for manual validation steps to hand to Microsoft Scout, separately for a physical x64 PC and a physical ARM64 PC, as part of the release process.
- **Why WACK was not run on the first 1.5.0 packages.** The coordinator never made it a gate. The only route written down was manual (a disposable Developer Mode VM, elevation, a locally signed copy and owner approval), none of that was arranged, and the 1.5.0 handoff called WACK "your call" instead of raising it as a blocker or proposing a hosted-runner route. That was the coordinator's miss; the owner had not waived it.
- **WACK gate (#309).** `.github/workflows/wack.yml` runs the Windows App Certification Kit (`appcert test`) on both Store packages (x64 and ARM64) taken from `PodWin.msixupload` on the `windows-2025` hosted runner, after `tools\Test-StoreUpload.ps1` verifies the upload, against a short-lived locally signed copy that is never published. `tools\Invoke-WackValidation.ps1` accepts a package only when appcert exits 0 and writes the report, the report says `OVERALL_RESULT` PASS, `PARTIAL_RUN` is FALSE, `APP_NAME` and `APP_VERSION` match the expected package, and every result other than PASS is one of two optional tests waived by exact name ("General metadata correctness" and "Blocked executables"); the 24 tests then read 22 PASS and 2 waived. `appcert /?` exits non-zero and is never a gate. `release.yml` calls it as the `wack` job, and the guarded `draft` job requires it: `tools\Test-WackEvidence.ps1` checks the summary (per-package `overallResult`, `failedTestNames`, `cleanupErrors`, both XML reports), the package hashes and the upload SHA-256 against the release assets and writes a "Store package validation" block into the draft notes. The `wack-evidence` artifact (reports, logs, summary) is kept 14 days.
- **WACK review trail and evidence.** The first review rejected the gate over two defects that both failed closed: the run-ID route the runbook described for `store-publish.yml` could never work because run-ID mode expects the `release-store-*` artifacts that only `release.yml` produces, and the runbook promised a draft-release-tag route that a read-only token cannot use. The follow-up fixed both, validated the supplied tag and source ref, and made the parser and the evidence gate stricter. Hosted run 50116252234 (push mode, the published v1.5.0 packages) and run 50119817505 (called mode, same-run artifacts) passed on both packages with the first version of the gate; the push-mode run on the promoted head covers the final version. The kit cannot run natively on ARM64, so the ARM64 package's static tests run on the x64 host and the evidence claims no native ARM64 installation or launch. When this was recorded, the `draft` job and the empty `source_ref` path had not run against a real tag build. WACK does not replace Store certification, the physical qualification or the Narrator checks.
- **`store-publish.yml` is not part of the release process.** It publishes the `store-msixbundle` artifact of "Build and test", which is a different build from the release asset and has no WACK gate (#296). Until #296 aligns it, nobody dispatches it for a release: the owner uploads the `PodWin.msixupload` release asset manually in Partner Center, and WACK run-ID mode accepts only the `release-store-upload` artifact of a `release.yml` run.
- **Run enabled (#153).** The owner verified Run physically. Two production switches changed: `AppServices.SupportsContainerRun` is true in every build and `OrdinaryRunRelease.Production` is `Qualified`; the `PodWinChannelCapabilities` test preset was aligned with the production value (named in the review as a test-proxy alignment), and the capability tests, `docs\run-configuration.rst`, `docs\user-guide.rst`, the Store listing and the What's new text now describe Run. The Run form still requires a review and specific consent before a container is created and started. Run remains Narrator-unverified (owner-only N-10) and the physical Scout runs cover x64 and ARM64 separately.
- **Community WinGet retired (#288).** The owner confirmed. `publish-winget.yml`, `winget\manifests\**` and `tools\New-WingetManifest.ps1` are removed and the README's x64-only and `winget install MightyB.PodWin` claims are corrected, with contract tests pinning the retirement; remaining stale wording is tracked in a follow-up issue. The Direct Velopack release on GitHub stays unsigned and optional, and the Store remains the only supported public channel. The Direct update manifests are signed with the pinned ECDSA P-256 key in the protected `direct-release` environment.
- **`PodWin.msixupload` (#296).** Builds are not bit-identical. The `PodWin.msixupload` asset of the GitHub release is the one Store upload; its SHA-256 is in `SHA256SUMS-store.txt` and in the draft notes beside the WACK result. The `store-msixbundle` artifact of "Build and test" is validation only and is never uploaded.
- **Scout validation.** `docs\distribution\physical-release-validation.rst` is the manual procedure for Microsoft Scout with a human watcher: one physical x64 PC and one physical ARM64 PC, separate reports, once for the unsigned Store-build package (installed with MakeAppx unpack and `Add-AppxPackage -Register` under Developer Mode) and once for the Microsoft-certified Store package, with a real WSLc session limited to `podwin-qual-*` fixtures. It is part of the release process and does not replace WACK or Store certification. Known limits: `wslc system session list` and the `wslc --session ... network create` fixture command are owner-provided and not documented by Microsoft Learn (a failure is recorded, never improvised around); the Run port clamp is decided on the real PC; Narrator, mixed-DPI, multi-monitor and Partner Center checks stay owner-only.
- **Re-publication.** The owner said "We can then re-publish 1.5.0 as is (no one has downloaded it)" and, earlier, "You did this previously. Do so preferably" about tagging. The coordinator therefore deletes the published `v1.5.0` release and tag (assets backed up first) and re-tags the promoted `main`, once, for `v1.5.0` only; this is not a general delegation of tags or publication. The tagger is `Brian Swiger <support@podwin.app>`. The owner still approves the `direct-release` environment, publishes the GitHub release and submits the Store upload.
- **Process.** Writers worked in private clones with file-disjoint slices (a deviation from the one-writer rule that the owner's request for parallel agents directed); every slice was reviewed at its exact head and integrated with a patch-id equal to the reviewed one. The conflict resolutions made while cherry-picking and the temporary hosted-proof harness for the called WACK path (added to `dev` for run 50119817505 and removed again) are disclosed in the promotion PR. Lockouts after a rejection: Parker, then Brett, on the WinGet retirement (Lambert finished it); Brett on the Store text (Dallas revised it); Lambert, Parker and Dallas on the Scout document (Ash revised it); Ash on the WACK gate (Dallas followed up). The coordinator wrote no product code. Heavy build and test runs were capped at two concurrent processes on the shared development machine.
- **Evidence boundary.** CI and hosted WACK runs, source-contract tests and reviews only. No agent installed or launched a package, used real WSLc or Narrator, or ran anything on physical ARM64 or x64 hardware for this change; those checks are the owner's and Scout's.

### 2026-12-17: PodWin 1.5.0 submitted to the Microsoft Store; every Store submission records its listing import CSV

**By:** Owner (Brian Swiger), recorded by the Squad coordinator
**Status:** Accepted. Certification is pending; the owner reports the outcome.

- **Submission.** The owner submitted PodWin 1.5.0 for certification in Partner Center on 2026-12-17 (about 21:24 Eastern, 2026-12-18 02:24 UTC), as the owner reported. The upload is the `PodWin.msixupload` asset of the `v1.5.0` GitHub release (release run 50154543278, tag `v1.5.0`, commit `7f1af91d`), SHA-256 `998B7277215DCA14BA7433B31713AFC08959385097C5F21EBE0F858B66937273`, the file the owner's submission steps named; the owner did not restate the hash. WACK passed on both of its packages in that run (#309).
- **Listing.** English (United States) only, imported with Partner Center's listing CSV import. The 1.5.0 package declares only `en-us` and its app text is English only (`PodWinApprovedLocales` is `en-US`), so Partner Center lists no other language and German, Spanish, French and Japanese listings were not added. The import CSV (SHA-256 `60E9A7AD1CCEBA05DA506FBD60E9A1DA92DC4EFD861AAE0029A3F1ADD2290D0C`, 33,054 bytes) was built from the owner's Partner Center export of the draft submission (SHA-256 `D4E0A830BF163B6B0600577CBB06112F9CDF41AA8B3269B913D67F89F0BA3E72`) by changing six `en-us` cells to the `store-submission\en-US.md` text: Description, ReleaseNotes (What's new, without the translation sentences of #313), Feature7, Feature9, Feature10 and Feature14. Every other cell was left as exported.
- **Owner directives (verbatim, 2026-12-17).** "I would like to build for all five languages if they are available in the MSIX I uploaded, or just do English only if not. I want multi-language in the next version for sure, if not supported in 1.5.0." "In the future, record the CSV we used for import and I want to do so again in the future for store submissions."
- **Decisions.** Multi-language (de-DE, es-ES, fr-FR, ja-JP) ships in 1.6.0 (#57 and #313 moved to the 1.6.0 milestone). Every Store submission from now on uses a listing import CSV generated from a fresh Partner Center export, and the exact CSV that was imported is committed to the repository with its SHA-256; the 1.5.0 CSV and the documented, repeatable procedure land in a 1.6.0 slice.
- **Correction.** The owner steps said the submission would be recorded in #80; #80 is an unrelated closed issue. The record is on #309.
- **Evidence boundary.** The submission time and action are as the owner reported; no agent used Partner Center. Physical x64 and ARM64 validation by Scout (`docs\distribution\physical-release-validation.rst`) and the certification result are still open.

### 2026-12-18: Developer agents move to Claude Sonnet 5.5

**By:** Brian Swiger (owner directive)
**Status:** Accepted. Supersedes the developer row of the 2026-11-21 routing table.

- **Owner directive (verbatim).** "If we have coding agents failing and re-work, we should change model and move to the latest Sonnet model from Anthropic or have the Opus 5.5 lead re-check their work. We need to be closing issues and not causing re-work efforts."
- **Routing.** Dallas, Lambert, Parker, Brett and Ash use `claude-sonnet-5.5` (`agentModelOverrides`) for production code and tests. Ripley stays on `claude-opus-5.5` and still reviews every slice's exact head before integration. Scribe records and documentation-only, release-note and changelog spawns that change no code or tests stay on `mai-code-2-flash`.
- **Why.** During 1.6.0, several MAI Code 2 slices needed two to five revisions after independent Opus review, mostly for test pins that let mutants survive (for example S-260-c, S-293-c and S-305-b).
- **Opus re-check before review.** Before handing off, each writer has an Opus 5.5 sub-agent review the diff adversarially against the slice spec and every earlier review, and fixes what it finds. Each mutant runs at least three times, and a mutant killed only by a race counts as surviving. The independent Ripley review of the exact head stays the formal gate.
- **Effect.** New and restarted writer sessions run on Sonnet 5.5 from 2026-12-18. Slices already under review keep their existing author and lockout rules.

### 2026-12-19: PodWin 1.6.0 promoted to main

**By:** Squad coordinator; merged by the independent exact-head reviewer (Ripley, Claude Opus 5.5)
**Status:** Accepted. Tagging, the release run with WACK, the five-language Store submission and the physical validation are the owner's.

- **Promotion.** PR #321 was squash-merged as `cc67fcd4`, pinned to the reviewed `dev` head `36cad12e`; the trees are identical (`383f8e01`). The coordinator authored three commits in the range (`18816c2`, `bc4b437`, and `3f2c56d`, the revert of the reverted S-258-c `1bcce38`). For that reason the independent reviewer executed the merge. `dev` records the promotion with the tree-identical sync commit `81eb61d`.
- **Evidence.**
  - The reviewer's local run at the head: NativeSmoke `-warnaserror` and Release builds with 0 warnings and 0 errors; Core 8,898/8,898.
  - Hosted dispatch 50461605997: every job green, with native UI smoke 35/35 on x64 and 35/35 on ARM64.
  - Pull request run 50464822739 and push run 50461594654 (attempt 2): green.
- **Issues.**
  - The merge closed 16 issues: #176, #191, #195, #226, #236, #260, #265, #287, #293, #294, #304, #305, #306, #314, #318, #319. 45 remain open.
  - #258 stays open: the card is dark and AC4 needs VM visual evidence.
  - #320 stays open: the hosted ARM64 foreground intruder.
  - Three closures rest on hosted runs instead of the lanes their issues name. #191 used the hosted pseudo-locale run instead of the VM lane. #226 used hosted 26100 and 26200 builds instead of the Windows Sandbox lane and a 26300 host. For #176, ConsentPreview at Text200 and HCT200 was not re-run. Reopen any of them if those lanes are still required.
- **Rule (8).** The ARM64 native-smoke failures of the previous dispatch, 50458796421, were explained in writing by an independent reviewer: three external foreground steals and one harness probe race, none in `src`. The next dispatch passed.
- **Release order for five languages.** Tag and run `release.yml`, which includes WACK, then publish. In Partner Center, upload `PodWin.msixupload` first so that the package languages appear, and add German, Spanish, French and Japanese listings. Then export the listings, generate the import CSV with `tools\New-StoreListingImport.ps1`, import it, and commit the imported CSV under `store-submission\listing-imports\1.6.0\` with its SHA-256.
- **Evidence boundary.** No agent used real WSLc, installed or launched a package, or ran Narrator, high contrast, 200% text, VM lanes, physical x64 or ARM64, WACK, Partner Center or Store certification. The German, Spanish, French and Japanese text is agent-reviewed, not native-speaker reviewed (#57).

### 2026-12-22: PodWin 2.0.0 vision, backlog and architecture decisions

**By:** Owner (Brian Swiger), recorded by the Copilot session that created the backlog
**Status:** Direction accepted. Planning only: no implementation starts before the owner's "Go". Items under "Owner decisions still open" are not decided.

- **Vision.** 2.0.0 makes running containers simple on Windows for people who don't know image references or the CLI, and keeps PodWin native, private and explicit about every change. Order: accessibility and foundation first, then discovery and launch, then WSLc 3.1.0 operations, then agent sandboxes and enterprise readiness.
- **Backlog.** Milestone `2.0.0` holds four epics and 19 issues. Each issue separates unit and fake-journey criteria from real-host x64 and ARM64 criteria.

  | Wave | Epic | Issues | Suggested order |
  |---|---|---|---|
  | 1 | #325 | #329 to #333 | #333 (`YamlDotNet` fix first), the harness slice of #330, #329, the rest of #330, #331, #332 |
  | 2 | #328 | #334 to #338 | #336, #334, #337, #335, #338 |
  | 3 | #327 | #339 to #343 | #340, #339, #341, #342, #343 |
  | 4 | #326 | #344 to #347 | #346, #344, #345, #347 |
  | 5 | No issue yet | Release candidate | WACK, physical x64 and ARM64 validation, Narrator, Accessibility Insights FastPass and the `podwin.app` update |

- **Registry discovery (#334): no SQLite mirror.** Three tiers. A vetted JSON catalog ships inside the signed Store package, and opening the dialog makes no network request. Live lookups run only on an explicit action and are cached in memory for a short time. Recent pulls (20 at most) and pinned images are a JSON file in the Store `LocalFolder`, removed by Reset. The exact-reference review stays in front of every pull. The catalog contract requires full registry names, honest architectures, no default value for a secret, host ports on `127.0.0.1` only, and arguments as a list, never as shell text. A mirror was rejected because it would go stale, grow and need background network traffic.
- **Store only.** 2.0.0 has no Direct, Velopack or community WinGet scope. For 2.0.0 this replaces "2026-12-16: Keep unsigned Velopack GitHub releases beside the Store-only support lock". `release.yml` stopped building Direct packages in `15dd52c4`, and `v1.6.0` contains only Store files. Removing the Direct application code is not decided.
- **Terminal (#338).** Windows Terminal becomes the first interactive route. This changes only the priority ("optional later") in "2026-11-03: Conditional exact-owner exec and separately gated terminals". Its safety rules stay: a fixed trusted broker, a one-time token, exact session and container, no workload arguments through `wt`, `cmd` or PowerShell, and no automatic fallback.
- **Sandbox destinations (#344).** Continues #19. Deny-all stays the default. Presets are visible lists of exact hosts. Private, loopback, link-local and metadata addresses stay blocked. `SandboxEgressFeature.IsEnabled` stays `false` until Phase R passes, a security review approves the exact head and the owner turns it on.
- **SDK and CLI routes.** `Microsoft.WSL.Containers` 3.1.0 adds network management but still has no restart policy, health check, file copy, usage, events or TTY call. Its network creation is bridge-only and its volume creation is VHD-only. #337 and #340 must each record a route before code, and no field is ever dropped silently.
- **Compose.** WSLc 3.1.0 has no `compose` command. #347 documents the boundary for 2.1 or later and changes no code.
- **Evidence.** Raw audit and qualification logs go under root `evidence/`, redacted, never under `docs/`. `Text200` and `HighContrastText200` run in the QA VM. Hosted native smoke runs at 100% text and doesn't meet that gate.
- **Corrections to the brief** are explained in the issues. The maximized title gap (P0346) is a harness fault, not an app regression (#330). `dev` CI has been red since 2026-12-22 because of a `YamlDotNet` advisory, and **Load archive** would turn itself off on the next WSLc update (#333). Nine points in the supplied catalog need correction before it ships (#334). One-consent setup already ships, so #336 finishes it instead of starting it.
- **Owner decisions still open.**
  1. Does WSL 3.1.0 count as stable? NuGet lists 3.1.0 as a stable version, but GitHub marked the WSL release as a pre-release on 2026-12-22 (#333).
  2. What is the minimum installed WSLc runtime with SDK 3.1.0 (#333)?
  3. Keep or remove the Direct application code (#332)?
  4. Which documentation hosts belong in the **GitHub + Docs** preset, and does 2.0.0 include a `request_destination` MCP tool (#344)?
  5. Is a temporary sandbox shell acceptable when PodWin can't enforce an output limit on it (#345)?
- **Evidence boundary.** Based on repository source at `dev` `593fd59b`, the 1.6.0 audit set, `wslc` 3.1.0.0 help text on one x64 PC, SDK package metadata, and public registry metadata and documentation. No WSLc session, container, image or network was read or changed. No product code, XAML or test changed.

### 2026-12-22: README and Store description lead with what PodWin does

**By:** Owner (Brian Swiger), recorded by the Copilot session that made the change
**Status:** Accepted

- **Owner direction.** "This is a mess and the README should be clear, concise, and straightforward. The store package description was also poorly written with requirements being the first item which is poor."
- **Rule.** Both open with what PodWin does for people. Requirements are a few lines: near the top of the README, at the end of the Store description. Version rules, internal names, unavailable operations and test evidence stay in the user guide and the certification notes. `docs/distribution/store-listing.md` has the writing rules.
- **Store policy 10.2.4** requires the WSL dependency to be disclosed at the beginning of the description. One sentence in the opening paragraph does that. The policy asks for no version details there.
- **One version.** Both texts say "WSL 3.0.5 or later". WSL and WSLc share one version number, and 3.0.5 is the first version that enables every general feature on every reviewed Windows build. A test ties the number to `RuntimeCapabilities`.
- **Tests.** Sentence-by-sentence pins became checks on structure, length and safety facts in all five languages. They fail on the old text.
- **Evidence boundary.** Core 9,125/9,125 locally. The German, Spanish, French and Japanese text has no native-speaker review. The live Store listing changes only when the owner submits it.

### 2026-12-22: WSLc SDK 3.1.0 is bundled and its version lives in one place

**By:** Copilot session working #333, corrected in the revision after review
**Status:** Provisional. These are defaults that let the work continue. The owner was told the two defaults below and did not object, but has not confirmed them. The real-host checks in #333 are also pending.

- **One source.** `WslcSdk.PackageVersion` is the only SDK version in code. Tests keep it equal to `Directory.Packages.props`, reject a second literal, and scan the docs and all five languages of text for a stated SDK version. The exact SDK gate stays, because PodWin ships the SDK.
- **Owner decisions 1 and 2 above stay open.** The package moved to 3.1.0 on the default that NuGet's stable listing is enough, although GitHub marked the WSL 3.1.0 release as a pre-release on 2026-12-22. The minimums below are also a default: 3.0.3, or 3.0.5 for SDK routes on Windows builds 26100 and 26200. Newer WSLc versions are never blocked. If the owner decides differently, the package or the minimums change.
- **Load archive is off with SDK 3.1.0.** Its x64 proof used SDK 3.0.3. `ImageLoadQualification.QualifiedSdkVersion` records that. Repeating the check and changing that one line turns Load back on. The user guide says Load is off while it is. A session wrote that 2.0.0 must not ship before Load is proven again, and no owner decision records that. `ImageLoadTests` holds 2.0.0 to it, and the owner can change that test on purpose.
- **Load now accepts WSLc 3.1.0 or later** instead of exactly 3.1.0, to follow the rule that newer versions are not blocked.
- **No new SDK capability is switched on.** Host loopback, named networks and capability settings stay unused until their own issues.

### 2026-12-23: Routes for the 2.0.0 features

**By:** Copilot session working the 2.0.0 backlog
**Status:** Accepted for development, except where an owner decision is named. Based on the published WSLc 3.1.0 source. Nothing here was tried on a real session.

- **Run (#337).** The SDK stays the route. The CLI is used only when a restart policy is set, because the SDK has none. On the CLI route every environment value goes through a private temporary `--env-file`, never the command line.
- **Create and connect (#340).** The CLI for all four actions. WSLc accepts only the `bridge` network driver, so PodWin shows it and offers no choice. The SDK can't create `guest` volumes.
- **Local tags (#341).** The SDK's `Session.TagImage`, once. A list read after it decides whether the tag is there.
- **Usage and events (#342).** The CLI (`container stats`, `system events`), as in 1.6.0. The SDK has neither.
- **Copy (#339).** Only the stream forms of `container cp` (`-`). With file paths, WSLc unpacks a container's files with `tar.exe` before PodWin can check them. With a stream, PodWin checks every entry before anything is written.
- **Open shell (#338).** An independent review approved the design with changes, and they are in. The broker is a mode of the packaged MCP program (`podwin-mcp.exe --shell-broker <token>`), because MakeAppx refuses a second program alias in one package (error 80080204). It can't be reached through MCP. PodWin uses the exact package path of Windows Terminal, and an identity check runs on both ends of a local pipe. The core is built and reviewed; the user interface follows after #336. The token isn't a secret, because WSLc lets every normal program of a user open that user's sessions by name. **Owner decision needed:** if someone closes PodWin while a shell is open, the session runs until the shell ends and then stops with all its containers. PodWin asks first. This departs from the 2026-11-03 rule that PodWin holds the session for as long as an exec runs.
- **Compaction (#343).** WSLc mounts its data disk with `discard`. WSL 3.1.0 compacts distributions with `CompactVirtualDisk` on a detached disk, with the rights of the person who asked. PodWin takes the same route for its own stopped disks. It stays off until a real-host check on each architecture shows that it is safe and frees space.
- **Registry lookups (#334).** Microsoft Artifact Registry never receives the search text, because PodWin reads the public list and searches it on the PC. Docker Hub receives the exact repository name, and Quay.io the search text. Before the first lookup in each registry, PodWin says so and asks.
- **Guide screenshots (#332)** are taken again at the release candidate, because Waves 2 to 4 change those pages.

### 2026-12-23: 2.0.0 real-PC checks move to #351, and issues close before them

**By:** Owner (Brian Swiger), recorded by the Copilot session working the 2.0.0 backlog
**Status:** Accepted for milestone 2.0.0

- **Owner decision (verbatim).** Question: "May I move all real-PC checks into one checklist issue, and close each issue as soon as its code is reviewed, on dev and passing the automated tests? 2.0.0 would still ship only after you have worked through that checklist." Brian Swiger answered "Yes". The checklist is #351; "you" in the question is the owner.
- **Older rule.** This replaces the 2026-12-15 rule that left closing an issue whose owner qualification is unmet to the owner, for milestone 2.0.0 only.
- **Session rule.** #351 marks some features "Off until checked": 2.0.0 ships with such a feature switched off on every PC type whose box stays open. The session that wrote #351 made this rule; the owner's "Yes" didn't cover it, and he hasn't confirmed it.

### 2026-12-23: Hosted UI 200% checks add a 2.0.0 closure route

**By:** Copilot session working the 2.0.0 backlog
**Status:** Provisional. The owner hasn't confirmed it and can veto it.

- **Hosted workflow.** The GitHub workflow `ui-journeys.yml` runs PodWin's UI journeys with the fake runtime on hosted x64 Windows runners at 100% text, at 200% text and at 200% text in High Contrast. Every push to `dev` starts it, except pushes that change only `.squad`, `store-submission` or Markdown files in the root; it can be started by hand only once the file is on `main`. It was added because the test VM runs one journey at a time and blocks all builds on the owner's PC.
- **Closing rule.** For closing a 2.0.0 feature issue, a green hosted run of its UI journeys in `Text200` and `HighContrastText200` replaces their run in the test VM.
- **Lower evidence.** The hosted run proves less than the test VM: 100% display scale instead of 200%, Windows Server instead of Windows 11, and High Contrast switched on without a restart: through the API, or through the theme file when the API doesn't bring the colors within 30 seconds.
- **Release gate.** For closing only, this changes the 2026-12-22 rule that `Text200` and `HighContrastText200` run in the QA VM. #351 still requires every UI scenario to pass in the test VM at 100% text, at 200% text and at 200% text in High Contrast before the release.

### 2026-12-23: Load archive no longer blocks 2.0.0, and no release text offers a feature that ships off

**By:** Copilot session preparing the 2.0.0 release candidate
**Status:** Replaced for Load archive by the entry of 2026-12-24 about the check with real WSLc: Load is on. The table of features that ship off stays.

- **What changed.** `ImageLoadTests` no longer holds 2.0.0 to a Load archive that was proven with the bundled SDK. The theory `AMajorReleaseNeedsLoadProvenWithTheBundledSdk`, the test `ThisVersionMayShipWithTheCurrentLoadQualification` and the helper `ReleaseMayShip` are gone. Load stays off with SDK 3.1.0 until the real-host check is repeated.
- **Why.** The 2026-12-22 entry "WSLc SDK 3.1.0 is bundled and its version lives in one place" says that no owner decision stands behind that block. #351 lets a feature ship switched off while its box is open; a session made that rule and the owner hasn't confirmed it. A test that stops the whole release for one such feature contradicts that. It also stopped the version bump to 2.0.0.
- **What protects people instead.** When Load isn't proven with the bundled SDK, it is off (`LoadIsAvailableOnlyWhenItWasProvenWithTheBundledSdk`), and the user guide says so (`TheUserGuideSaysWhetherLoadIsOnOrOff`). Both stay. New: a table in `SwitchedOffFeatureTextTests` lists each feature that ships off, its switch or qualification and the words that must not appear while it is off. It reads What's new, the short description, the description and the feature bullets in all five languages, the screenshot captions, the English listing and the release notes of this version (`release-notes/<version>.md`). It doesn't read the release notes of earlier versions, because they still name what was on then. The rows today are Load archive, local tags (`SupportsImageTag`), approved destinations (`SandboxEgressFeature.IsEnabled`), the sandbox trial on Arm64 and Open shell (`ShellQualification`, on only when both architectures are proven). Compacting a disk and the temporary shell get a row, one line each, with the change that adds their switch.
- **Veto.** To make 2.0.0 wait for Load again, restore the three members from the history of `ImageLoadTests.cs`. To allow a feature's words, turn its switch on after its check on a real PC, or remove its row.

### 2026-12-24: The UI thread waits for a lock without letting messages in

**By:** Copilot session preparing the 2.0.0 release candidate
**Status:** Active. A workaround for .NET 11.0.0.

- **What happened.** In High Contrast, the window froze for good in three hosted runs of the pull and run journey. The last one, run 51562588921, left a dump that shows the cause. The released app would have the same fault, only more rarely, because the test build creates more WinRT objects.
- **Cause.** .NET 11 keeps its table of WinRT objects behind a `ReaderWriterLockSlim`; .NET 10 used a lock that lets nothing in. The UI thread waited to write into that table, because another thread, most likely the finalizer, held the lock for a moment. While a UI thread waits, .NET delivers messages to it. A timer ran in the middle of the wait and had to read the same table, and a new reader has to wait while a writer is waiting. Both were the same thread.
- **Decision.** `UiThreadSynchronizationContext` replaces WinUI's context on the UI thread. It waits without messages for up to one second (`QuietWait`), and then as .NET does. That holds for every wait that .NET makes on that thread, also for `lock`. The lock of the table is held for far less than a second. A longer wait may be for a thread that needs an answer from the UI thread, so messages come in again after that second.
- **Cost.** A wait on the UI thread that really needs messages ends up to one second later, and a wait of one second or less never lets messages in. If another thread holds the lock of the table for more than a second, for example because it gets no processor time, messages come in again and the freeze can still happen. PodWin never waits on the UI thread for work: the rule against `.Result`, `.Wait()` and `Thread.Sleep` there stays.
- **When it can go.** When the table of WinRT objects in .NET (`ComWrappers`, `RcwCache`) no longer uses a lock whose wait lets messages in. Look at it with each .NET update. `QuietWaitTests` repeats the freeze with a message in the place of the timer.
- **Reported.** The owner asked for a report with as much technical detail as possible. It is [dotnet/runtime#139864](https://github.com/dotnet/runtime/issues/139864), with a small program that freezes every time.

### 2026-12-24: 2.0.0 is checked with real WSLc, Load archive is on, and tables have lines

**By:** Owner (Brian Swiger), recorded by the Copilot session working the 2.0.0 backlog
**Status:** Accepted

- **Owner decisions (verbatim).** "A, and you may tag and publish. I do want "Load archive..." to be on and you to check with the new WSL Containers SDK." "A" was the choice that the session itself checks 2.0.0 with real WSLc on the owner's x64 PC, with test items named `podwin-qual-...` only. For the tables: "If we don't have tables with horizontal lines to show how each column of words aligns, it can be confusing. We should clean up any UX with grid data like this and make it clear to the user."
- **Tag and release.** For 2.0.0 only, the session creates the tag and publishes the GitHub release. For every other version this stays with the owner, and so does the Microsoft Store submission of 2.0.0.
- **Load archive is on** for x64 PCs with Windows build 26300 and WSLc 3.1.0 or later. Eighteen archives loaded with the bundled SDK: made with skopeo, crane, Podman, BuildKit (the engine of `docker buildx`) and `wslc image save`, as plain tar and as gzip, and two rebuilt in the layouts of older Docker versions and of Jib. The largest has 1.1 GB. Damaged files were refused before WSLc got them. Arm64 stays off until it is checked there.
- **Tables.** Every list with columns has a strong line under its heading and a thin line under each row, and a column name stands exactly over its column. `docs/fluent-presentation.rst` has the rule, and `XamlSharedStyleContractTests` holds every table to it.
- **What real WSLc and the real registries showed, and no stand-in could.** Each of these is fixed and has a test that fails with the old code:
  1. Copying **into** a container was cut off, or reported success with nothing copied. `wslc container cp -` asks for the length of its input, and a pipe answers only with what waits in it. PodWin now gives it a private temporary file.
  2. **Kill Switch** failed with `RPC_E_WRONG_THREAD` and the sandbox kept running. SDK objects answer only the kind of thread that created them, even for the ID of a container. After a stop the card then said "Stopping…" for good, because PodWin waited for the end of the whole session, and WSLc reports none. The state now follows what WSLc says about the container.
  3. After a VHD volume was created, PodWin refused to open its own session, because WSLc keeps a `volumes` folder that PodWin didn't know.
  4. PostgreSQL and other databases from the starter list ended at once, because their data folder was shared read-only.
  5. While WSLc loaded an archive, the status still said that the copy was being checked.
  6. Each call of WSLc kept two pipes open until the next garbage collection.
  7. In the session events and in Resource usage, a long ID or name pushed columns away from their names.
  8. Closing the session events canceled a read, and PodWin took that for a failure of its session. Networks, resource usage, new volumes and copying were off until **Check state**. A read that its caller cancels no longer changes what PodWin knows about the session; a read that fails or runs into its limit still does.
  9. An image with several tags could not be removed. WSLc does that only with `--force`, and PodWin offered no way to use it. The confirmation now names every tag, says so, and removes the image. An image that a container uses keeps its own protection.
  10. A search in Quay.io showed the start of a README as it is: HTML, badges and codes such as `\u000a`. In Microsoft Artifact Registry, two words such as "dotnet runtime" found nothing. A description is now one line of plain words, and every word of a search has to be in the name.
- **Two promotions.** #353 brought 2.0.0 to `main` as `fa977cf2` on 2026-12-24, before this check. A second pull request brings what the check found. The tag `v2.0.0` goes on the merge of the second one.
- **A stop is proven by the container, not by the session.** A kill returns only after WSLc said that the container ended (`Exited` or `Deleted`); "not running" is not enough. The card, the trial and `list_sandboxes` then say "Stopped". The test runtime does the same.
- **Lesson.** A fake that takes a pipe, an object or a folder the way PodWin expects can't find these. Before a release, each action that changes something runs once with real WSLc.
- **Arm64.** The owner runs the Arm64 checks on his Surface Laptop with Scout after the release. The results go to #351. Until then 2.0.0 claims no check on Arm64.
- **Evidence boundary.** One x64 PC, Windows 11 build 26300, WSL 3.1.0, a test build of the release code registered in developer mode, not the package that the Store signs.

### 2026-12-24: The UI journeys of the 2.0.0 release candidate run on hosted machines

**By:** Copilot session preparing the 2.0.0 release candidate
**Status:** Provisional. The owner hasn't confirmed it and can veto it.

- **Change.** #351 asks for every UI journey on the hosted runners at 100% text, at 200% text and at 200% text in High Contrast. This replaces the release gate of the 2026-12-23 entry "Hosted UI 200% checks add a 2.0.0 closure route", which asked for the same runs in the test VM.
- **Why.** The test VM runs one journey at a time and would need most of a day for each release candidate. It is still used for journeys that fail and for changes that depend on the display scale or on Windows 11.
- **No UX audit by routine.** The owner said on 2026-12-23: "We should NOT be doing a UX audit EVERY time, but only when requested." An audit with screenshots of the whole app runs only when he asks for it.

### 2026-12-25: Load archive and Try in sandbox are on for x64 and Arm64 from Windows build 26100 on

**By:** Owner (Brian Swiger), recorded by the Copilot session working on 2.0.1
**Status:** Accepted

- **Owner decision (verbatim).** "If it is supported on older Windows builds and ARM64, enable it." On builds 26100 and 26200: "We won't be able to test, but if the specifications of those builds are supported for what we require with PodWin, enable and allow those versions to run and function with PodWin and WSLc." And: "I have manually tested on ARM64, so we can enable all features there."
- **What the specifications say.** All of this is from Microsoft, for WSLc 3.1.0:
  - The README of the NuGet package `Microsoft.WSL.Containers` says "Supported platforms: x64 and ARM64". The package has a native library for both.
  - In the public source of WSL (tag `3.1.0`), the highest Windows build that the container code asks for is 26100, in `HcsVirtualMachineBackend.cpp` and `WSLCVirtualMachineHost.cpp`. It treats 26200 and 26300 like 26100. The package of WSL itself names 26100 as the newest tested build.
  - `WSLCSession::LoadImage` hands the archive to the engine and looks at no build and no processor. Microsoft's load tests don't skip ARM64. Only two container tests do (kernel messages and page reporting), and PodWin uses neither. That is no proof of a test there: the public test pipeline of 3.1.0 runs on x64 only.
- **What changes.** `ImageLoadQualification` has a row for x64 and one for Arm64, both from build 26100 on, and a newer Windows build no longer turns Load off. `HumanSandboxTrialPcs` gets an Arm64 row from build 26100 on. Everything else was on for these PCs already. This replaces the two sentences on where Load archive is on in the entry "2.0.0 is checked with real WSLc" of 2026-12-24.
- **Not tested when this was decided.** Load passed on a real x64 PC with build 26300, and the trial on x64 PCs with builds 26100, 26200 and 26300. The owner's Arm64 test could not cover either of them, because 2.0.0 keeps both off there. His Scout run on the Surface Laptop is their first check on Arm64 (#351). Nobody has a PC with build 26100 or 26200 for Load. The guide says so, and no Store text claims a test. The guide and About now also name Run, Start and Restart among the actions that were tested by hand on an Arm64 PC. That comes from the owner's report of 2026-12-21 on 1.6.0 (#317).
- **Still off on every PC.** Add tag, Open shell, compacting a disk and approved destinations have never passed on a real PC, x64 included. This decision doesn't change them.
- **Version.** This ships as 2.0.1. 2.0.0 is published on GitHub, and a published version doesn't change. The Microsoft Store never got 2.0.0, so it goes from 1.6.0 to 2.0.1. The tag and the release of 2.0.1 stay with the owner.

### 2026-12-26: 2.0.1 is published a second time, with two small changes

**By:** Owner (Brian Swiger), recorded by the Copilot session working on 2.0.1
**Status:** Accepted. Replaces the "Version" bullet of the entry of 2026-12-25 for 2.0.1.

- **Owner decisions (verbatim).** On 2026-12-25: "Yes, tag and publish. We need to get it out to the app store as well." On 2026-12-26: "The two small changes for the next version, can we bundle them into this version instead and update the GitHub release since no one has downloaded it, and I've not distributed to the store yet?"
- **What was done.** The session deleted the release and the tag `v2.0.1` on `11b05aee`, after a backup of the six files, and created both again on `104126fd` (#356). This covers `v2.0.1` only. It is no general delegation of tags or releases.
- **Downloads before that.** GitHub counted the downloads of the release checks and one more of all six files by somebody unknown. The Microsoft Store never got the first files.
- **Store folder.** The owner uploads the listing as one folder: "I want to simply upload a folder for the store listing like we do for media match and other projects." The folder holds the pictures and a CSV with only the changed fields. Partner Center keeps every field whose row is missing, so no export is needed first, and the CSV can carry the short description too. The folder for 2.0.1 was built by hand. The release check still builds its own folder from an export.

### 2026-12-26: The release check builds the folder for Partner Center

**By:** Owner (Brian Swiger), recorded by the Copilot session working on 2.0.1
**Status:** Accepted. Replaces the last two sentences of the entry above and the rules for the listing import of 2026-12-17.

- **Owner decision.** Asked whether PodWin's release should build the Store folder by itself from now on, the owner answered "yes".
- **What changes.** `tools\New-StoreFolder.ps1` builds the folder from the files of the checkout, and the release check runs it after publication. The 30 pictures are in `store-submission\screenshots` now. The generator that worked from an export of Partner Center is gone, and so is the export.
- **Record of the imports.** On 2026-12-17 the owner asked to "record the CSV we used for import". From now on the tag of a version is that record, because the script makes the same CSV from the same files. The tag `v2.0.1` doesn't have the script, so the CSV of 2.0.1 is in `store-submission\listing-imports`.
- **`runFullTrust` text.** The field in Partner Center cuts off after 500 characters and doesn't say so. The text has 471 characters now, and the script refuses a longer one.

### 2026-12-27: Squad runs on Claude and GitHub Copilot

**By:** Owner (Brian Swiger), recorded by the Claude session that made the change
**Status:** Accepted. Follows the reconciliation rule of the entry of 2026-11-21.

- **Owner decision (verbatim).** "I need this project to be able to use both GitHub Copilot and Claude with Squad and have all the context, rights, tooling, skills, used between both Claude and GitHub Copilot."
- **Branches (verbatim).** "I want the rule that only dev and main are to be used, where development lands in the dev branch and we must create a PR and we must then merge from dev to main."
- **What changed.** `squad upgrade --client copilot,claude` (CLI 2.0.0) added the Claude files. The 16 customized files it overwrote were restored, and the seven optional workflows it created were removed.
- **Shared rules.** `CLAUDE.md` imports `.github/copilot-instructions.md`, so both clients follow one text. It also holds the branch policy and the model routing for Claude.
- **Models for Claude only (verbatim).** "I want Squad to use Claude Opus 5.6 for the lead, Sonnet 5.6 for developers and testers, and Haiku for the Scribe agents." `CLAUDE.md` and `.claude/settings.json` hold these. `.squad/config.json` and the charters keep the models for Copilot. Do not set a model in the generated `.claude/agents/squad.md`, because `squad client sync` removes it.
- **Skills.** Claude's copies come from `.squad/templates/skills/`. The `git-workflow` template there still described branches from `main`; it now equals `.github/skills/git-workflow/SKILL.md`. Change both together, then run `squad client sync`.
- **Next upgrade.** After restoring the customized files, run `squad client sync` so that `.claude/skills/` is built from PodWin's versions.

### 2026-12-27: WSLc's own error text is shown and logged with Serilog

**By:** Owner (Brian Swiger), recorded by the Claude session that plans 2.0.2
**Status:** Accepted. Replaces the rules of the 2.0.1 audit against exception text, folder paths and IDs in the log (#363).

- **Owner decision (verbatim).** "WSLc's own error text is very important. The whole point of this is to surface WSLc error messages and log properly using Serilog, so please update and make changes accordingly."
- **Owner decision on paths and IDs (verbatim), later the same day.** "Yes, we need to log the real ones, since it helps with troubleshooting, and should not be redacted. Only PII should be redacted, not useful information to help troubleshoot a WSLc or PodWin issue."
- **How the plan reads it.** The next four bullets are the plan's reading, from #357, #358, #360, #363, #377 and #380. They aren't the owner's words, and the owner can change them.
  - **Shown and logged.** The operation and step, WSLc's message with its real folder paths and IDs, the code, the exception type and stack, the image reference and the container name. Personal data is replaced, such as the Windows user name inside a path, and the rest of the path stays. #357 shows the message, #360 logs it through `Microsoft.Extensions.Logging` with Serilog behind it, and #358 is the viewer.
  - **Never logged.** Registry credentials, environment values and files, hidden Run fields, Run arguments, inspect data, container output, and MCP pipe names. They are removed before any sink. The rule in `.github/copilot-instructions.md`, with its exception for Run presets (#337), stays as it is.
  - **Local only.** No telemetry, upload or network sink. `diagnostics.log` keeps its fixed events.
  - **Checks on real PCs.** The owner does them later, by hand or with an agent on the PC. The steps, the expected results and a prompt are in #380 for 2.0.2 and in #377 for 2.1.0. The prompt is written for both the Scout desktop app and Claude Code. No other issue waits for them. Pasting a prompt approves exactly the changes that it lists, on that PC.
- **Less waiting for the owner (verbatim).** "We need to reduce the need for "me" in this loop process of development and automate as much as possible."

### 2026-12-27: Only the owner is shown as a contributor on GitHub, not Claude

**By:** Owner (Brian Swiger), recorded by the Claude session that made the change
**Status:** Accepted

- **Owner decision (verbatim).** "I only want to see me as the Contributor on GitHub, not Claude at all."
- **Rule.** Claude commits as Brian Swiger with the GitHub no-reply address and adds no Claude trailer, session link or "Generated with" line. The full rule is in `CLAUDE.md`, and `.claude/settings.json` turns the default text off. Copilot's trailers do not change.
- **Why both files.** Threads of a claude.ai project may not apply `.claude/settings.json`, but they read `CLAUDE.md`.

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction
