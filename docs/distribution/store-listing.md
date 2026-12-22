# Microsoft Store submission manifest and metadata: PodWin 1.0

**Status:** PodWin is live in the Microsoft Store.
**Official Store listing:** https://apps.microsoft.com/detail/9P48Q1CXZ8KH
**Publisher:** MightyB, the Microsoft Store publisher handle for Brian Swiger
(mightybs.com), with https://podwin.app as the official website.
**Localized next-release copy:** `store-submission/` at the repository root.
**Next-release status:** Sections changed after `main` commit `e002479` describe
the next release. The 1.0.0 submission uses the `e002479` text.
Brian Swiger owns and operates the Partner Center submission.

**Listing truth:** PodWin's Store submission waits until every listed Store
feature passes final qualification. If a feature fails, do not describe it as
available in the submitted listing.

## Partner Center field map

| Field | Limit or exact value | Paste-ready value |
|---|---|---|
| Product name | Exact | PodWin |
| Publisher display name | Exact | MightyB |
| Developed by | Up to 255 characters | Brian Swiger |
| Category | Exact | Developer tools |
| Pricing | Exact | Free |
| Package identity | Exact | MightyB.PodWin |
| Package version | First section cannot be 0; fourth section must be 0 | 1.6.0.0 |
| Store package minimum | Read from the Store `TargetDeviceFamily` in `src\PodWin.App\PodWin.App.csproj` | Windows 11 24H2 (build 26100); `10.0.26100.0` |
| Package architecture | Exact for the first upload | Native x64 and Arm64 packages |
| Short description | Up to 1,000 characters; 270 or fewer recommended | Use the short description below |
| Description | Up to 10,000 characters; plain text; no URLs | Use the full description below |
| Product features | Up to 20 bullets; 200 characters per bullet | Use the product features below |
| Keywords, formerly Search terms | Up to 7 terms; 40 characters per term; 21 words or fewer | Use the keywords below |
| What's new in this version | Up to 1,500 characters | Use the 1.6.0 release notes below |
| Website | Dedicated field | https://podwin.app |
| Support contact / email | Dedicated field | support@podwin.app |
| Privacy policy URL | Dedicated field | https://podwin.app/privacy |
| Restricted capability justification | One block for every restricted capability declared by the package manifest | Use the `runFullTrust` justification below |
| Notes for certification | Plain text | Use the certification notes below |
| Screenshots | 1 required; up to 10 desktop screenshots; 4 or more recommended | Use the screenshot plan below |
| GitHub repository | No Partner Center field | The public repository can be linked from the website, not the listing description |

Partner Center website, support, privacy, and screenshot links belong in their
dedicated fields. The listing description is plain text and contains no URLs.

## Paste-ready copy

### Short description

```text
PodWin is a free Windows 11 app for Microsoft WSLc containers. Use owned sessions; browse, filter, sort and inspect containers, images and read-only inventories; review logs; and run consent-gated local MCP Agent Sandboxes with zero telemetry.
```

**Character count:** 243. **Limit:** 270 characters recommended; 1,000 characters
allowed.

### Description

```text
Requirements: PodWin requires Microsoft WSLc client 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. Newer WSLc versions are not blocked. After successful discovery, PodWin shows the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0 or the Windows build is unreviewed. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin runs on x64 and Arm64 PCs with Windows 11 24H2 (build 26100) or later. Install Microsoft WSL 2.9.3 or later and the WSLc client and installed runtime separately. PodWin-owned sessions, image pull and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming also requires installed WSLc runtime 3.0.5 or later on every build. CLI-route reads and image, network and volume removal require Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later.

PodWin is a free, native Windows 11 desktop app with Fluent 2 design for Microsoft WSLc containers.

STARTUP AND OWNED SESSIONS
At startup, PodWin checks the WSLc prerequisite and provides setup guidance if WSLc is missing. It discovers existing WSLc sessions and connects only after confirmation.

With consent, PodWin can create, reconnect to, check state for, and terminate a dedicated PodWin-owned WSLc session.

CONTAINERS AND IMAGES
Browse, filter, and sort containers, inspect container details, and view bounded logs with Follow, including WSLc 3.0.5. Open published loopback ports in the default browser.

Browse the local image inventory and image details. Pull an image into the PodWin-owned session only after explicit consent.

From the Images page, start a container from a local image. Run opens a form, then asks you to review and confirm before anything starts.

NETWORKS AND VOLUMES
Browse networks and delete unused networks in a running PodWin-owned session with consent. Browse volume inventory and details, and delete unused volumes, with values redacted by default. Volume Delete uses the CLI route and requires Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later. PodWin cannot create volumes, remove in-use volumes, force-remove volumes, prune volumes, or reclaim VHDX or disk space.

AGENT SANDBOXES
A built-in local MCP server exposes four tools for local AI coding agents. Agent Sandboxes use private WSLc session containers with networking disabled. The MCP listener is off by default. Select Enable MCP for this launch; PodWin then asks "Enable agent MCP for this launch?" and requires "Enable for this launch"; enablement applies only to that launch. Each create, execute, and destroy request requires fresh confirmation. PodWin never treats an agent request as user consent and performs no background polling. A sidecar running under a different Windows account or elevation is refused with "PodWin refused this MCP sidecar." Kill Switch stops one exact sandbox with one click and no confirmation dialog. Isolation has not been independently qualified; no secure isolation or reclaimed bytes are claimed.

INTERFACE AND PRIVACY
Ctrl+K opens the Command Palette from anywhere in the main window. Use Ctrl+1 through Ctrl+6 for page navigation and Ctrl+, for Settings; Ctrl+7 and Ctrl+8 are unassigned. Keyboard navigation and screen-reader support are included. Choose Light, Dark, or Use Windows setting; the interface uses Fluent 2 and Mica. Turn Start at sign-in on or off in Settings > Updates and startup.

PodWin sends zero telemetry. Diagnostics remain local, redacted, and size-bounded. The owned-session disk and ownership record and Agent Sandboxes disks and ownership records are kept outside the package. Owned-session data survives session termination, uninstall, and Reset; sandbox data survives Destroy, uninstall, and Reset. PodWin never deletes them, and WSLc registrations can remain. The removal steps are in the app's User Guide and on the PodWin website.

ABOUT AND COMPATIBILITY
PodWin is developed by Brian Swiger and published by MightyB. This is not a Docker client: PodWin makes no Docker API, Kubernetes, or Docker compatibility claims.

Microsoft Store manages updates.
```

**Character count:** 4497. **Limit:** 10,000 characters.

### Product features

```text
Discover WSLc prerequisites and existing sessions; connect only after explicit confirmation
Create, reconnect to, check state and terminate a dedicated owned WSLc session with consent
Retain owned-session and sandbox disks and ownership records after termination or Destroy, uninstall and Reset
Filter, sort and inspect containers and container details
View bounded container logs with Follow, including WSLc 3.0.5
Open published loopback ports in the default browser
Browse local OCI image inventories and details, pull with consent, or start a local image with review and confirmation
Browse networks and delete unused networks in a running PodWin-owned session with consent
Browse volume inventory and details, and delete unused volumes with consent
Keep volume creation, in-use removal, force removal, pruning and reclamation unavailable
Expose four MCP tools for private, network-disabled Agent Sandboxes
Keep the MCP listener off by default and require consent
Require fresh confirmation for MCP create, execute and destroy; agent requests never grant permission
Navigate with Ctrl+K, Ctrl+1 through Ctrl+6, and Ctrl+,
Support keyboard and screen-reader use with Light, Dark and Windows setting themes
Use Fluent 2 and Mica in a Windows UI
Send zero telemetry and keep diagnostics local, redacted and size-bounded
Open the built-in User Guide
Find retained-data removal steps in the User Guide and on the PodWin website
Use clear, WSLc-focused session, inventory and container workflows
```

**Character counts:** 20 entries; 1,473 characters total without newlines; each
entry is 200 characters or fewer.
**Limit:** 20 entries; 200 characters per entry.

| Product feature | Characters |
|---|---:|
| Discover WSLc prerequisites and existing sessions; connect only after explicit confirmation | 91 |
| Create, reconnect to, check state and terminate a dedicated owned WSLc session with consent | 91 |
| Retain owned-session and sandbox disks and ownership records after termination or Destroy, uninstall and Reset | 110 |
| Filter, sort and inspect containers and container details | 57 |
| View bounded container logs with Follow, including WSLc 3.0.5 | 61 |
| Open published loopback ports in the default browser | 52 |
| Browse local OCI image inventories and details, pull with consent, or start a local image with review and confirmation | 118 |
| Browse networks and delete unused networks in a running PodWin-owned session with consent | 89 |
| Browse volume inventory and details, and delete unused volumes with consent | 75 |
| Keep volume creation, in-use removal, force removal, pruning and reclamation unavailable | 88 |
| Expose four MCP tools for private, network-disabled Agent Sandboxes | 67 |
| Keep the MCP listener off by default and require consent | 56 |
| Require fresh confirmation for MCP create, execute and destroy; agent requests never grant permission | 101 |
| Navigate with Ctrl+K, Ctrl+1 through Ctrl+6, and Ctrl+, | 55 |
| Support keyboard and screen-reader use with Light, Dark and Windows setting themes | 82 |
| Use Fluent 2 and Mica in a Windows UI | 37 |
| Send zero telemetry and keep diagnostics local, redacted and size-bounded | 73 |
| Open the built-in User Guide | 28 |
| Find retained-data removal steps in the User Guide and on the PodWin website | 76 |
| Use clear, WSLc-focused session, inventory and container workflows | 66 |

### Keywords

```text
WSLc
WSL containers
container browser
MCP server
AI agent sandbox
container logs
OCI containers
```

**Character counts:** 7 terms. **Word count:** 14 words.
**Limit:** 7 terms; 40 characters per term; 21 words or fewer.

| Keyword | Characters |
|---|---:|
| WSLc | 4 |
| WSL containers | 14 |
| container browser | 17 |
| MCP server | 10 |
| AI agent sandbox | 16 |
| container logs | 14 |
| OCI containers | 14 |

### What's new

```text
PodWin 1.6.0 is available through the Microsoft Store, the supported public distribution channel. The interface is now available in English, German, Spanish, French and Japanese, follows your Windows display language and falls back to English for other languages. A failed agent sandbox creation is now announced reliably on the Agent Sandboxes page. Logs Follow waits briefly for newest output before Stop, so the last lines are less likely to be cut off. Consent dialogs stop moving focus to Cancel three seconds after first focusing it, so they never pull focus away from where you or Narrator put it. The Container Stop, Restart and Delete and Image Remove and Prune confirmations now open with keyboard focus on Cancel, the safe default. On PCs with an unrecognized processor architecture, PodWin shows an honest status instead of an invisible checklist item.
```

**Character count:** 864. **Limit:** 1,500 characters.

### Website

```text
https://podwin.app
```

**Character count:** 18.

### Support contact / email

```text
support@podwin.app
```

**Character count:** 18.

### Privacy policy URL

```text
https://podwin.app/privacy
```

**Character count:** 26.

### Restricted capability justification (runFullTrust)

```text
PodWin is a desktop (Win32) app that must run as full trust to launch the Microsoft wslc CLI and use the WSLc SDK for local container sessions. The same package includes a second full-trust executable, PodWin.McpServer.exe, exposed as the podwin-mcp.exe execution alias. The user's MCP client launches that sidecar, which connects to PodWin through a current-user local named pipe. No elevation is requested for normal use. The sidecar must match PodWin's Windows account and elevation; a mismatch is refused before MCP data is sent.
```

**Character count:** 533.

### Notes for certification

```text
The x64 and Arm64 packages require Windows 11 24H2 (build 26100) or later. Hands-on verification covers x64 and one Arm64 device (build 28000, WSLc 3.1.0). PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions. After successful discovery, it shows the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0 or the Windows build is unreviewed; it never blocks. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin-owned sessions, image pull, Run and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. PodWin never installs WSL or WSLc and never changes Windows features.

On a host without a qualified WSLc runtime, launch PodWin and verify that it shows prerequisite guidance and remains usable for Settings and the built-in User Guide without crashing. Use Check again. No runtime setup action is required from the tester.

On a qualified host, use session discovery. Connect to an existing session only after confirming consent, or create the PodWin-owned session with consent. Verify reconnect, check state and terminate. Browse, filter, and sort containers; inspect details; view bounded logs and open published loopback ports. Verify image inventory and pull consent, unused-network Delete with consent, in PodWin-owned session, and redacted Volumes inventory. From Images, run a local image. Review and confirm in the dialog; nothing starts before confirmation, with no elevation. Verify unused-volume Delete with WSLc client 3.0.3 or later on Windows 11 24H2 (build 26100) or later; cancel or confirm. Use Ctrl+K from anywhere in the main window to open the Command Palette.

No account or login is required. Most user-initiated operations that change state ask for confirmation. Kill Switch is the deliberate exception: one click stops the exact owned sandbox with no second dialog and no disk deletion. An agent request is never user consent. The MCP listener is off by default. On the top-level Agent Sandboxes page (Ctrl+6), select Enable MCP for this launch. PodWin then asks "Enable agent MCP for this launch?" and requires "Enable for this launch". Enablement applies only to that launch. Use a stdio MCP client with the configuration produced by Copy client config, which uses the podwin-mcp.exe alias. If the sidecar runs under a different Windows account or elevation, it reports "PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)" and sends no MCP data.

Exercise the four MCP tools. Each create, execute, and destroy request still requires fresh, specific confirmation in PodWin. The create confirmation says, "Create pulls this image from its registry into a new private WSLc session and starts one container with networking disabled."

The owned-session disk and ownership record stay outside the package at %USERPROFILE%\.podwin\PodWin.Sessions.Store and survive session termination, uninstall, and Reset. Agent Sandbox disks and ownership records stay at %USERPROFILE%\.podwin\PodWin.Sandboxes.Store and survive Destroy, uninstall, and Reset. WSLc registrations can also outlive PodWin. PodWin never deletes them. The removal steps are in the app's User Guide and on the PodWin website, including verification that a WSLc registration is absent before deleting retained data.

Verify that Settings > Updates and startup > Start at sign-in can be turned on or off in the Store build. Verify that Microsoft Store manages updates and PodWin performs no in-app update check.

Open the in-app User Guide from Settings > About PodWin. Test only the Store build and do not require real credentials or private data.
```

**Character count:** 3972.

## Interface shortcut map

The shortcut names correspond to the existing PodWin pages:

- Ctrl+1: Containers
- Ctrl+2: Images
- Ctrl+3: Volumes
- Ctrl+4: Networks
- Ctrl+5: Environment
- Ctrl+6: Agent Sandboxes
- Ctrl+7: Unassigned
- Ctrl+8: Unassigned
- Ctrl+,: Settings

Ctrl+K opens the Command Palette.

Compose is not a navigation destination. PodWin does not load or run Compose
files; the compatibility note is in Settings > About PodWin > Release notes.

## Owner checklist before submitting

- **BLOCKING:** Merge the `swigerb/podwin.app` pull request that updates
  `https://podwin.app/privacy` for this release and publishes the retained-data
  removal steps, then verify both pages are live. The privacy page and support
  references must use `support@podwin.app`.
- The owner approved shipping the x64 and Arm64 packages on November 25. Arm64
  runs natively; hands-on verification covers one Arm64 device (build 28000,
  WSLc 3.1.0), recorded in #75. Do not advertise Arm64 verification beyond it.
- Confirm all Partner Center fields from the field map. Set Pricing to Free,
  keep the product name, package identity, publisher display name and
  architecture as listed, and paste the ready copy in full.
- Complete the live IARC questionnaire for Developer tools and the submitted
  app and metadata.
- Paste the restricted-capability justification for `runFullTrust` in full.
- Paste the Notes for certification in full; the runtime block already tells
  testers the required host and that PodWin never installs or changes WSL.
- Run WACK on the final x64 and ARM64 MSIX packages and record passing evidence on
  Package/Certifier-ready builds. The ARM64 package's static tests run on an x64
  VM because the kit cannot install on Arm64.
- After uploading `PodWin.msixupload`, record its exact SHA-256 hash in the
  release evidence. SHA-256 of the submitted package, not a directory or source
  archive, is required.
- Capture and upload the six current screenshots listed in the Screenshot and
  asset plan.
- Complete final Store-feature qualification. Wait to submit if any listed
  owned-session, image, network, MCP, log, shortcut or UI feature fails.
- The owner clicks Submit. No agent or automated process submits the package.
- After the repository is public, include approved open-source wording only
  where the listing and legal review require it. The public repository address
  belongs on the website, not in the Partner Center description.

## Screenshot and asset plan

- Use fictional sample data from the fake-runtime NativeSmoke build. Capture
  PodWin's real interface at 1920 × 1080 PNG, 1366 × 768 or larger and at most
  50 MB per screenshot. The fake runtime's session name is "UI smoke"; do not
  present it as a real WSLc session.
- Replace these synthetic-data captures with real-WSLc Store-build captures
  from the qualification VM as a follow-up after the first submission.
- Required screenshots in this order:
  1. containers-light.png
  2. container-logs-dark.png
  3. session-flyout-light.png
  4. images-light.png
  5. networks-light.png
  6. agentsandboxes-dark.png
- Each listing language needs at least one Desktop screenshot. To refresh all
  five languages, including English, use **Import listings > Import folder**.
  Follow [Prepare localized screenshots](release-runbook.rst#prepare-localized-screenshots)
  to create six numbered PNGs and `CAPTIONS.txt` per language. Review the
  captions (at most 200 characters each), then run `Check-StoreRelease.cmd`.
  Select `ListingImport` once. Check the images and captions in slots 01-06
  and confirm each listing is Complete. A text-only CSV cannot upload PNGs.
- The Store logo upload is optional for desktop. Package logos come from the
  package manifest.
- Optional 16:9 promotional art is 1920 × 1080 or 3840 × 2160 with no text.
- Do not show personal names, host paths, environment values, credentials,
  tokens, registry secrets, private container logs, or private registry data.

## Age rating (IARC)

Answer the live IARC questionnaire for the submitted app and Store metadata.
This document assigns no regional age rating.

- Use the Developer tools category.
- Do not select violence, sexual content, controlled substances, gambling,
  multiplayer, location sharing, or digital-goods purchase features for the
  bundled app or examples.
- Reassess content-access questions for user-supplied containers, logs, images,
  registries, and workloads that PodWin can display.

## Privacy facts the published policy must match (Store build)

- PodWin sends no telemetry, analytics, advertising, or remote crash reporting.
- Settings are stored in the package `LocalFolder` using
  schema v2 (from `JsonSettingsStore.CurrentSchemaVersion`).
- Diagnostics are stored in `LocalFolder\logs`. They contain fixed event names
  from a closed list and numeric HRESULTs only: no credentials, environment
  values, inspect payloads, command input or output, container logs, paths, IDs,
  file sizes, or event content. Event names cover discovery, crash, startup and
  shutdown, sandbox, placement, settings-migration, and retained-sandbox
  storage.
- Container log copy and save happen only after explicit user action.
- The owned-session disk and ownership record and Agent Sandboxes disks and
  ownership records are kept outside the package. Store paths are
  `%USERPROFILE%\.podwin\PodWin.Sessions.Store` and
  `%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`. Direct paths are
  `%LOCALAPPDATA%\PodWin.Sessions.Direct` and
  `%LOCALAPPDATA%\PodWin.Sandboxes.Direct`.
- Owned-session disks and ownership records survive session termination and
  uninstall; Store data also survives Reset. Agent Sandbox disks and ownership
  records survive Destroy and uninstall; Store data also survives Reset.
  PodWin never deletes them, and WSLc registrations can remain. The removal
  steps are in the app's User Guide and on the PodWin website.
- Because `.podwin` is under the classic user profile, it roams with classic
  roaming profiles unless an administrator excludes it with
  `ExcludeProfileDirs`.
- Most user-initiated operations that change state are confirmation-gated. The
  Agent Sandboxes Kill Switch is a deliberate one-click stop with no second
  dialog and no disk deletion.
- Network inventory is read-only and requires a running PodWin-owned session.
- Volume values are redacted by default. PodWin deletes unused volumes with
  WSLc 3.0.3 or later on qualified hosts.
  Creation, in-use removal, force removal,
  pruning and reclamation are unavailable.
- The MCP listener is off by default. Agent requests never replace user
  consent, and PodWin performs no background polling. A sidecar under a
  different Windows account or elevation is refused before MCP data is sent.
- Settings > Updates and startup > Start at sign-in is off by default. It
  uses the package's Windows startup-task state, not PodWin settings or
  diagnostic files. The Store build lets the user ask Windows to turn the
  setting off; policy may keep it on.
- Opening a published port asks Windows to open the default browser.
- Microsoft Store manages updates. PodWin performs no in-app update check.
- Windows may remove `LocalFolder` data during reset or uninstall.

## Character count summary

| Paste-ready block | Characters | Limit |
|---|---:|---:|
| Short description | 243 | 270 recommended; 1,000 allowed |
| Description | 4497 | 10,000 |
| Product features | 20 entries; 1,473 characters without newlines | 20 entries; 200 per entry |
| Keywords | 7 terms; 14 words | 7 terms; 40 per term; 21 words |
| What's new | 864 | 1,500 characters |
| Website | 18 | Exact field value |
| Support email | 18 | Exact field value |
| Privacy policy URL | 26 | Exact field value |
| Restricted capability justification (runFullTrust) | 533 | Plain text; one per declared restricted capability |
| Certification notes | 3972 | PodWin ceiling 4,000; no verified Partner Center limit |

## Accuracy review

| Owner copy claim | 1.0 Store package status | Required listing wording |
|---|---|---|
| Free, native Windows 11 app | Paste-ready copy omits open-source and Apache License 2.0 claims pending legal/listing review | Add open-source wording only after the public repository state and legal copy are approved |
| Windows 11 24H2 (build 26100) or later, x64 and Arm64 | Native x64 and Arm64 Store packages; both require build 26100 or later; Arm64 hands-on verification covers one device (build 28000, WSLc 3.1.0); SDK routes use the installed-runtime floors stated below | State the bundle architecture and exact SDK-runtime floor at the start of the description, and do not advertise Arm64 verification beyond that device |
| WSLc client 3.0.3 or later | The floor is 3.0.3; PodWin tested 3.0.3, 3.0.4, 3.0.5 and 3.1.0 and accepts newer versions without blocking; PodWin refuses missing, malformed or older-than-3.0.3 client and runtime versions | State that the client and runtime are installed separately and that a client newer than 3.1.0 or an unreviewed Windows build shows the informational notice |
| Discover and connect to existing sessions | Available on Windows 11 build 26100 or later | State the qualification scope and connect only after confirmation |
| Dedicated PodWin-owned session | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc 3.0.5 | Describe create, reconnect, check state and terminate with consent |
| Retained owned-session and Agent Sandboxes disks and ownership records | Kept outside the package | Distinguish termination from Destroy, list both channel paths, and publish manual removal in the User Guide and on the website |
| Pull OCI images | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc 3.0.5 | Require explicit consent and name the PodWin-owned session |
| Network reads | Available in Store 1.0 only with a running owned session on Windows 11 build 26100 or later | State read-only and the owned-session requirement |
| Container logs and Follow | Available on Windows 11 build 26100 or later; newer WSLc versions are not blocked, and a client newer than 3.1.0 or an unreviewed Windows build shows the informational notice after successful discovery | Describe bounded logs and Follow |
| Volume inventory and Delete | Reads and Delete use WSLc 3.0.3 or later with Windows 11 24H2 (build 26100) or later | State redacted values, unused-volume consent and confirmation, and no create, in-use removal, force removal, pruning or reclamation |
| MCP server and Agent Sandboxes | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc runtime 3.0.5 or later | State four tools, private containers with networking disabled, the independent-isolation caveat, per-operation confirmation and an off-by-default per-launch listener |
| Compose files | No top-level destination; not loaded or run | State the limitation in About and keep Compose out of paste-ready feature copy |
| Page shortcuts | Ctrl+1 through Ctrl+6 and Ctrl+, are assigned; Ctrl+7 and Ctrl+8 are unassigned | List Ctrl+K, the assigned shortcuts, and the two inert keys in the paste copy and shortcut map |
| Keyboard and screen-reader support | Accurate | Describe support, not certification |
| Light, Dark and Windows setting | Accurate | State all three choices |
| Fluent 2 and Mica | Accurate | State both |
| Zero telemetry | Accurate | State no telemetry and local, redacted, size-bounded diagnostics |
| Not a Docker client | Required | State no Docker API, Kubernetes or Docker compatibility claims |
| GitHub repository | No Partner Center field | Link it from the public website only |

## Owner's original copy (for reference)

Headings, labels and link markup are normalized to plain text; the wording is
otherwise verbatim in substance. It predates the final Store decisions and is
superseded by the paste-ready copy above.

```text
Here is the ready-to-paste copy for the remaining Partner Center Store listings fields, formatted to fit Microsoft Store character limits and plain-text rules (no Markdown or inline hyperlinks in the main description).

Short Description (owner noted "max 200 characters - 169 chars"):
Free, open-source, native Windows 11 desktop manager (WinUI 3 & Fluent 2) for Microsoft WSLc containers and consent-gated local MCP sandboxes for AI coding agents.

Full Description (owner noted "max 10,000 characters - plain text"):
PodWin is a free, open-source, native Windows 11 desktop app (WinUI 3 & Fluent 2) purpose-built for managing Microsoft WSLc containers. Designed for speed, clarity, and explicit user control, PodWin gives developers a clean Windows-native interface to discover WSLc sessions, inspect container and image inventories, manage a dedicated PodWin-owned session, and run isolated local sandboxes for AI coding agents.

KEY FEATURES

WSLc Session & Container Management
- Prerequisite Verification & Discovery: Automatically check your Windows 11 and WSLc setup with built-in guidance, discover active WSLc sessions, and connect only after explicit confirmation.
- Dedicated Owned Session: Create, reconnect to, inspect, and terminate a PodWin-owned WSLc session without unexpected background actions.
- Containers & Loopback Ports: Filter, sort, and inspect running or stopped containers, view container details and bounded logs, and launch published loopback ports directly in your default browser.
- OCI Images & Networks: Browse local image inventories, inspect usage details, pull images into your PodWin-owned session with explicit UI confirmation, and view session network endpoints.

Local AI Agent Sandboxes (MCP)
- Built-In Local MCP Server: Spin up isolated, deny-all network sandboxes for local AI coding agents using four built-in Model Context Protocol (MCP) tools.
- Consent-Gated Safety: The MCP listener is disabled by default, no background polling runs, and PodWin asks before starting any session VM, changing state, or using the network.

Native Windows 11 Experience & Privacy
- Fluent 2 & Keyboard-First Design: Navigate effortlessly with the Command Palette (Ctrl+K), quick page shortcuts (Ctrl+1 to Ctrl+6 and Ctrl+,), screen-reader accessibility support, and Light/Dark Fluent 2 themes.
- Zero Telemetry: PodWin sends no usage or personal data. Diagnostic logs remain strictly local on your machine, automatically redacted and size-bounded.
- Built-In Documentation: Includes an in-app User Guide accessible anytime from Settings > About PodWin.

SYSTEM REQUIREMENTS
- Windows 11 24H2 (build 26100) or later, x64 and Arm64. Newer Windows builds run with an informational notice.
- Microsoft WSLc runtime and client 3.0.3 or later, installed separately; PodWin tested 3.0.3 through 3.0.5.

ABOUT THE PUBLISHER
PodWin is an open-source project licensed under Apache 2.0, developed by Brian Swiger (mightybs.com) and published on the Microsoft Store under MightyB.

Product Features (owner noted "up to 20 bullets, max 200 characters each"):
Discover and connect to Microsoft WSLc sessions with explicit user confirmation
Create, reconnect to, inspect, and terminate a dedicated PodWin-owned WSLc session
Filter, sort, and inspect WSLc containers, details, and bounded logs
Launch published container loopback ports directly in your browser
Browse local OCI image inventories, inspect usage details, and pull images with consent
Inspect session network endpoints with full keyboard navigation
Run consent-gated, deny-all network sandboxes for AI coding agents via a local MCP server
Navigate rapidly using the Command Palette (Ctrl+K) and shortcuts (Ctrl+1 to Ctrl+6 and Ctrl+,)
Native Windows 11 WinUI 3 and Fluent 2 interface with Light and Dark themes
Zero telemetry with local, redacted, size-bounded diagnostic logs and an in-app User Guide

Search Terms (owner noted "up to 7 terms, max 30 characters each"):
WSLc
WSL containers
container manager
MCP server
AI agent sandbox
WinUI 3
OCI containers

Website, Support & Notes for Certification fields:
- Website: https://podwin.app
- Support Contact / Email: support@podwin.app
- GitHub Repository: https://github.com/swigerb/PodWin
- Notes for Certification:
PodWin is a desktop management UI for the Microsoft WSLc container runtime on Windows 11 build 26100 or later, x64 and Arm64.

Testing instructions:
1. Launch PodWin. On startup, the app automatically runs a prerequisite check for Windows 11 and the Microsoft WSLc runtime (3.0.3 or later).
2. If WSLc is missing or older than 3.0.3, malformed or unavailable, PodWin displays clear setup guidance and remains usable for browsing Settings and the built-in User Guide (Settings > About PodWin) without crashing.
3. If WSLc 3.0.3 or later is installed and the host gates pass, connect an existing session or create the PodWin-owned session and confirm consent to view containers, images, networks, and optional local MCP agent sandbox controls.
4. No login credentials, paid subscriptions, or external accounts are required.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 no longer blocks newer WSLc versions or newer Windows builds. It requires WSLc client 3.0.3 or later and was tested with WSLc 3.0.3 through 3.0.5. After successful discovery, PodWin shows an informational notice if the client is newer than 3.0.5 or the Windows build is newer than the builds PodWin reviewed. PodWin from the Microsoft Store requires Windows 11 build 26100 or later and runs on x64 and Arm64 PCs. The SDK's three-build restriction does not apply to WSLc command-line features such as container, image and volume lists, logs, and image and volume removal. Container start, stop, restart and delete still require WSLc client 3.0.3 or later. These actions, PodWin-owned sessions, image pulls and Agent Sandboxes also require all of the following: Windows 11 build 26100 or later; PodWin's built-in WSLc SDK at exactly version 3.0.3; and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200, or 3.0.3 or later on later builds. All other conditions, including consent and ownership requirements, still apply.
```

## Sources

- Microsoft Store Policies: https://learn.microsoft.com/windows/apps/publish/store-policies
- MSIX Store listing fields: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/add-and-edit-store-listing-info
- Additional information: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/add-additional-information
- Screenshots and images: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/screenshots-and-images
- Age ratings: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/age-ratings
- WSL container overview: https://learn.microsoft.com/windows/wsl/wsl-container
