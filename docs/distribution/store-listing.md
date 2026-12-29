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

**Writing rules:** Write for someone who has never seen PodWin.

- Open with what PodWin does. In the same paragraph, say that WSL comes from
  Microsoft and is installed separately. Store policy 10.2.4 requires that
  disclosure at the beginning. It does not require version details there.
- Put system requirements last and keep them to a few lines.
- Use short bullets and plain words. Describe what people can do, not what is
  unavailable or how it is built.
- Keep tested versions, notices, internal names and evidence in the user guide
  and the certification notes.
- Change all five languages together.

## Partner Center field map

| Field | Limit or exact value | Paste-ready value |
|---|---|---|
| Product name | Exact | PodWin |
| Publisher display name | Exact | MightyB |
| Developed by | Up to 255 characters | Brian Swiger |
| Category | Exact | Developer tools |
| Pricing | Exact | Free |
| Package identity | Exact | MightyB.PodWin |
| Package version | First section cannot be 0; fourth section must be 0 | 2.1.0.0 |
| Store package minimum | Read from the Store `TargetDeviceFamily` in `src\PodWin.App\PodWin.App.csproj` | Windows 11 24H2 (build 26100); `10.0.26100.0` |
| Package architecture | Exact for the first upload | Native x64 and Arm64 packages |
| Short description | Up to 1,000 characters; 270 or fewer recommended | Use the short description below |
| Description | Up to 10,000 characters; plain text; no URLs | Use the full description below |
| Product features | Up to 20 bullets; 200 characters per bullet | Use the product features below |
| Keywords, formerly Search terms | Up to 7 terms; 40 characters per term; 21 words or fewer | Use the keywords below |
| What's new in this version | Up to 1,500 characters | Use the 2.1.0 release notes below |
| Website | Dedicated field | https://podwin.app |
| Support contact / email | Dedicated field | support@podwin.app |
| Privacy policy URL | Dedicated field | https://podwin.app/privacy |
| Restricted capability justification | Up to 500 characters; one block for every restricted capability declared by the package manifest | Use the `runFullTrust` justification below |
| Notes for certification | Plain text | Use the certification notes below |
| Screenshots | 1 required; up to 10 desktop screenshots; 4 or more recommended | Use the screenshot plan below |
| GitHub repository | No Partner Center field | The public repository can be linked from the website, not the listing description |

Partner Center website, support, privacy, and screenshot links belong in their
dedicated fields. The listing description is plain text and contains no URLs.

## Paste-ready copy

### Short description

```text
Run and manage Linux containers on Windows 11 without typing commands. Pull images, follow logs, and open web apps in your browser, or give a local AI coding agent a sandbox you control. Free, native, and no telemetry. Requires WSL.
```

**Character count:** 232. **Limit:** 270 characters recommended; 1,000 characters
allowed.

### Description

```text
PodWin is a free, native Windows 11 app for running and managing Linux containers with WSLc, the container feature in Windows Subsystem for Linux (WSL). WSL comes from Microsoft and is installed separately.

Pick an image, run it, follow its logs, and open it in your browser without typing a command. PodWin shows you exactly what it will do and asks before it downloads, runs, changes, or deletes anything.

START QUICKLY
• Choose a checked starter image, or search a public registry
• Pull and run a service such as NGINX or PostgreSQL in one flow
• Save your run settings as a preset

RUN AND MANAGE CONTAINERS
• Run with ports, environment values, folders, volumes, and a restart policy
• Start, stop, restart, and delete containers, and open their web pages in your browser
• Copy files between Windows and a container
• Create networks and volumes, and connect containers to a network
• Fill in the run settings from a docker run command
• Check whether a registry offers a newer version of your images
• Clean up containers, images, and volumes that nothing uses
• Load a saved image from an archive file (.tar or .tar.gz)
• Try an image in a sandbox with networking off

FIND PROBLEMS FASTER
• See which containers are healthy
• Follow, filter, search, and save container logs
• Watch CPU and memory use live, and session events as they happen
• Check ports, mounts, and networks. Environment values stay hidden until you reveal them
• See how much disk space your sessions and sandboxes use

SANDBOXES FOR AI CODING AGENTS
• Connect GitHub Copilot, Visual Studio Code, Claude Desktop, or another agent through the Model Context Protocol (MCP)
• Each sandbox is a separate Linux container with networking turned off
• You approve every sandbox and every command. An agent's request never counts as your consent
• Stop a sandbox with one click, with no extra prompt
• Agent access is off by default, and you turn it on for one launch at a time

Sandbox isolation has not been independently verified.

PRIVATE BY DEFAULT
PodWin has no account, sends no telemetry, and reads your containers only when you ask, or while you keep live usage on. It looks up images at a registry only when you ask, and names the registry first.

Its diagnostic logs stay on your PC and never contain container output.

MADE FOR WINDOWS 11
Fluent design in light, dark, or high contrast. Keyboard shortcuts, a command palette (Ctrl+K), and screen reader support. Available in English, German, Spanish, French, and Japanese.

GOOD TO KNOW
• Your session and sandbox disks stay on your PC if you uninstall or reset PodWin. The built-in User Guide and the PodWin website explain how to remove them.
• PodWin is not a Docker client. It does not support the Docker API or Kubernetes.

SYSTEM REQUIREMENTS
• Windows 11 24H2 (build 26100) or later, on x64 or Arm64
• WSL 3.0.5 or later. To get it, run "wsl --update" in a terminal. WSL 3.0.3 and 3.0.4 work with limits. Some features need WSL 3.1.0 or later.

PodWin is developed by Brian Swiger and published by MightyB.
```

**Character count:** 3049. **Limit:** 10,000 characters.

### Product features

```text
Choose from checked starter images or search a public registry
Pull and run a service in one flow
Run with ports, environment values, folders, volumes, and a restart policy
Save run settings as presets
Start, stop, restart, and delete containers
Open a container's web page in your browser
Copy files between Windows and a container
See which containers are healthy
Follow, filter, search, and save container logs
Watch CPU and memory use live
Watch session events as they happen
Create networks and volumes
Remove unused images, volumes, and networks
See how much disk space sessions and sandboxes use
Try an image in a sandbox with networking off
Give a local AI coding agent a sandbox, and approve every command
No account and no telemetry
Native Windows 11 design in light, dark, or high contrast, readable at 200% text size
Available in English, German, Spanish, French, and Japanese
Built-in User Guide that works offline
```

**Character counts:** 20 entries; 908 characters total without newlines; each
entry is 200 characters or fewer.
**Limit:** 20 entries; 200 characters per entry.

| Product feature | Characters |
|---|---:|
| Choose from checked starter images or search a public registry | 62 |
| Pull and run a service in one flow | 34 |
| Run with ports, environment values, folders, volumes, and a restart policy | 74 |
| Save run settings as presets | 28 |
| Start, stop, restart, and delete containers | 43 |
| Open a container's web page in your browser | 43 |
| Copy files between Windows and a container | 42 |
| See which containers are healthy | 32 |
| Follow, filter, search, and save container logs | 47 |
| Watch CPU and memory use live | 29 |
| Watch session events as they happen | 35 |
| Create networks and volumes | 27 |
| Remove unused images, volumes, and networks | 43 |
| See how much disk space sessions and sandboxes use | 50 |
| Try an image in a sandbox with networking off | 45 |
| Give a local AI coding agent a sandbox, and approve every command | 65 |
| No account and no telemetry | 27 |
| Native Windows 11 design in light, dark, or high contrast, readable at 200% text size | 85 |
| Available in English, German, Spanish, French, and Japanese | 59 |
| Built-in User Guide that works offline | 38 |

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
PodWin 2.1.0 starts faster, has a smaller package, and tells you why something failed.

• When a Run fails, PodWin shows the step, WSLc's own message and its error code. It also checks whether a container was left behind.
• Open the new log with a button at the bottom of the window. Search, filter, copy or export it. The log stays on your PC, and PodWin takes out secrets and personal details that it recognizes.
• Check for updates tells you whether a registry offers a newer version of your images. PodWin names the registry first.
• Clean up removes the stopped containers, unused images and unused volumes that you select.
• Paste a docker run command, and PodWin fills in the Run form. Nothing runs until you confirm.
• The new podwin command shows the version and the log in a terminal.
• Windows now encrypts the hidden values that you save in a preset.
• With WSL 3.1.0 or later, sandboxes run without Linux privileges.
• The forms for networks and volumes show each error beside its field, and more texts are shown whole at 200% text size.
```

**Character count:** 1050. **Limit:** 1,500 characters.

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
PodWin is a Windows desktop (Win32) app. It needs full trust to start Microsoft's wslc command-line tool and to use the WSLc SDK, which run Linux containers on the user's PC. Its second full-trust program, PodWin.McpServer.exe, has two aliases. The user's AI coding tool starts podwin-mcp.exe, which connects to PodWin by a local named pipe. PodWin refuses it if its Windows account or elevation differs. podwin.exe is a read-only command line. PodWin needs no administrator rights for normal use.
```

**Character count:** 497. **Limit:** 500 characters. Partner Center cuts off the
rest and doesn't say so.

### Notes for certification

```text
The x64 and Arm64 packages require Windows 11 24H2 (build 26100) or later. Hands-on verification covers x64 and one Arm64 device (build 28000, WSLc 3.1.0). PodWin requires WSLc 3.0.3 or later. Tested versions: 3.0.3, 3.0.4, 3.0.5 and 3.1.0. PodWin does not block newer WSLc versions. After successful discovery, it shows the informational "Newer than tested" notice when the WSLc client is newer than 3.1.0 or the Windows build is unreviewed; it never blocks. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin-owned sessions, image pull, Run and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.1.0. PodWin never installs WSL or WSLc and never changes Windows features.

On a host without a qualified WSLc runtime, launch PodWin and verify that it shows prerequisite guidance and remains usable for Settings and the built-in User Guide without crashing. Use Check again. No runtime setup action is required from the tester.

On a qualified host, use session discovery. Connect to an existing session only after confirming consent, or create the PodWin-owned session with consent. Verify reconnect, check state and terminate. Browse, filter, and sort containers; inspect details; view bounded logs and open published loopback ports. Verify image inventory and pull consent, unused-network Delete with consent, in PodWin-owned session, and redacted Volumes inventory. Pull image contacts a registry only after you choose Allow. Not now sends nothing to it. From Images, run a local image. Review and confirm in the dialog; nothing starts before confirmation, with no elevation. Verify unused-volume Delete; cancel or confirm. Use Ctrl+K from anywhere in the main window to open the Command Palette.

No account or login is required. Most user-initiated operations that change state ask for confirmation. Kill Switch and Stop sandbox are the exceptions: one click stops the exact owned sandbox with no second dialog and no disk deletion. An agent request is never user consent. The MCP listener is off by default. On the top-level Agent Sandboxes page (Ctrl+6), select Enable MCP for this launch. PodWin then asks "Enable agent MCP for this launch?" and requires "Enable for this launch". Enablement applies only to that launch. Use a stdio MCP client with the configuration produced by "Copy JSON config", which uses the podwin-mcp.exe alias. If the sidecar runs under a different Windows account or elevation, it reports "PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)" and sends no MCP data.

Exercise the four MCP tools. Each create, execute, and destroy request still requires fresh, specific confirmation in PodWin. The create confirmation says, "Create pulls this image from its registry into a new private WSLc session and starts one container with networking disabled."

The owned-session disk and ownership record stay outside the package at %USERPROFILE%\.podwin\PodWin.Sessions.Store and survive session termination, uninstall, and Reset. Agent Sandbox disks and ownership records stay at %USERPROFILE%\.podwin\PodWin.Sandboxes.Store and survive Destroy, uninstall, and Reset. WSLc registrations can also outlive PodWin. PodWin never deletes them on its own. The removal steps are in the app's User Guide and on the PodWin website, including verification that a WSLc registration is absent before deleting retained data.

Verify that Settings > Updates and startup > Start at sign-in can be turned on or off. Verify that Microsoft Store manages updates and PodWin performs no in-app update check.

Open the in-app User Guide from Settings > About PodWin. Test only the Store build and do not require real credentials or private data.
```

**Character count:** 3987.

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
- Check that the six pictures in the Screenshot and asset plan still show the
  current app.
- Complete final Store-feature qualification. Wait to submit if any listed
  owned-session, image, network, MCP, log, shortcut or UI feature fails.
- The owner clicks Submit. No agent or automated process submits the package.
- After the repository is public, include approved open-source wording only
  where the listing and legal review require it. The public repository address
  belongs on the website, not in the Partner Center description.

## Screenshot and asset plan

- Use fictional sample data from the fake-runtime NativeSmoke build (its listing scenario). Capture
  PodWin's real interface at 1366 × 768 PNG (the size that the capture tool makes, and the smallest that the
  Store takes) and at most 50 MB per screenshot. The PodWin session, containers, images, networks, and agent
  sandboxes in the pictures are made up; do not present them as a real WSLc session.
- Replace these synthetic-data captures with real-WSLc Store-build captures
  from the qualification VM as a follow-up after the first submission.
- Required screenshots in this order:
  1. containers-light.png
  2. pull-image-light.png
  3. run-container-light.png
  4. live-usage-dark.png
  5. networks-light.png
  6. agentsandboxes-dark.png
- Each of the five languages has its six pictures in `store-submission\screenshots`
  and their captions, at most 200 characters each, in
  `store-submission\screenshot-captions`. The folder for Partner Center takes them
  from there. To make new pictures, follow
  [Prepare localized screenshots](release-runbook.rst#prepare-localized-screenshots).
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
- PodWin contacts a public registry only when the user asks in Pull image
  (Search, Look up, opening a repository, applying a tag filter, looking up a
  tag, or Show more) and has allowed that registry in a first-use notice that
  names its hosts and what it receives. Microsoft Artifact Registry
  (`mcr.microsoft.com`) receives the name of a repository that the user opens
  and of a tag that the user looks up, and no search text or tag filter,
  because PodWin searches its public lists on the PC. Docker Hub
  (`hub.docker.com`) receives the exact repository name and tag name. To show
  the anonymous pull limit, PodWin also contacts `auth.docker.io` and
  `registry-1.docker.io` with a fixed test name. `auth.docker.io` issues an
  anonymous token, which PodWin presents only to `registry-1.docker.io`. Quay.io
  (`quay.io`) receives the search text, the repository name, the tag filter and
  the tag name. Each host also receives the PC's IP address. PodWin sends no
  account, cookie or identifier of the user or the PC, and uses the fixed user
  agent `PodWin`.
- PodWin also contacts these registries when the user selects Check in Check for
  updates on the Images page, after the dialog named the registries and what they
  receive. Docker Hub (`hub.docker.com`), Microsoft Artifact Registry and Quay.io
  receive the names and tags of the images that came from them; the last two can
  also receive the digest of such an image. PodWin never checks
  by itself.
- Registry requests use HTTPS to those five hosts only, refuse redirects, stop
  after 15 seconds and 4 MB, and are never repeated by PodWin on its own.
  Search text and results are neither logged nor saved; results stay in memory
  for a short time. The answer to the first-use notice is kept in the same
  small file in `LocalFolder` as the Recent and Pinned image lists, which
  Reset removes.
- Settings are stored in the package `LocalFolder` using
  schema v2 (from `JsonSettingsStore.CurrentSchemaVersion`).
- Diagnostics are stored in `LocalFolder\logs`. `diagnostics.log` contains fixed event names
  from a closed list and numeric HRESULTs only: no credentials, environment
  values, inspect payloads, command input or output, container logs, paths, IDs,
  file sizes, or event content. Event names cover discovery, crash, startup and
  shutdown, sandbox, placement, settings-migration, and retained-sandbox
  storage.
- `podwin-<date>.log` in the same folder is kept for up to 14 days and never
  leaves the PC. It contains PodWin's version, the architecture, the Windows
  build, the steps of WSLc operations, error codes, exception types, messages
  and method names. It also contains the error text of WSLc. Before PodWin
  writes a text, it removes environment values, credentials, Run arguments,
  email addresses and the Windows user name in a path. A text can hold real
  folder paths and IDs, and name a container, an image or a registry.
- Container log copy and save happen only after explicit user action.
- Resource usage readings, including live usage, stay in memory. PodWin never
  logs them or saves them to a file. Copy snapshot writes the rows on screen to
  the clipboard, and only on request.
- The owned-session disk and ownership record and Agent Sandboxes disks and
  ownership records are kept outside the package. Store paths are
  `%USERPROFILE%\.podwin\PodWin.Sessions.Store` and
  `%USERPROFILE%\.podwin\PodWin.Sandboxes.Store`.
- Owned-session disks and ownership records survive session termination and
  uninstall; Store data also survives Reset. Agent Sandbox disks and ownership
  records survive Destroy and uninstall; Store data also survives Reset.
  PodWin never deletes them on its own. A user can remove the retained data of one
  or several sandboxes in PodWin after a separate confirmation. WSLc registrations can remain.
  The removal steps are in the app's User Guide and on the PodWin website.
- Because `.podwin` is under the classic user profile, it roams with classic
  roaming profiles unless an administrator excludes it with
  `ExcludeProfileDirs`.
- Most user-initiated operations that change state are confirmation-gated. **Kill
  Switch** and **Stop sandbox** are deliberate one-click stops with no second
  dialog and no disk deletion.
- The network list, and the containers that use each network, are read only from a
  running PodWin-owned session. PodWin creates a network, connects a container to
  one, disconnects it and deletes an unused network only after a review that
  names the exact targets and defaults to Cancel. Pruning and force removal are
  unavailable.
- Volume values are redacted by default. PodWin creates a volume, in a running
  PodWin-owned session only, with WSLc 3.1.0
  or later and deletes unused volumes with WSLc 3.0.3 or later on qualified
  hosts, each only after a review that defaults to Cancel.
  In-use removal, force removal,
  pruning and reclamation are unavailable.
- The MCP listener is off by default. Agent requests never replace user
  consent. PodWin reads a session only when the user asks, or while the user
  keeps live usage on. Live usage is off at every start and asks first. A
  sidecar under a different Windows account or elevation is refused before MCP
  data is sent.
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
| Short description | 232 | 270 recommended; 1,000 allowed |
| Description | 3049 | 10,000 |
| Product features | 20 entries; 908 characters without newlines | 20 entries; 200 per entry |
| Keywords | 7 terms; 14 words | 7 terms; 40 per term; 21 words |
| What's new | 1050 | 1,500 characters |
| Website | 18 | Exact field value |
| Support email | 18 | Exact field value |
| Privacy policy URL | 26 | Exact field value |
| Restricted capability justification (runFullTrust) | 497 | 500; one per declared restricted capability |
| Certification notes | 3987 | PodWin ceiling 4,000; no verified Partner Center limit |

## Accuracy review

| Owner copy claim | 1.0 Store package status | Required listing wording |
|---|---|---|
| Free, native Windows 11 app | Paste-ready copy omits open-source and Apache License 2.0 claims pending legal/listing review | Add open-source wording only after the public repository state and legal copy are approved |
| Windows 11 24H2 (build 26100) or later, x64 and Arm64 | Native x64 and Arm64 Store packages; both require build 26100 or later; Arm64 hands-on verification covers one device (build 28000, WSLc 3.1.0); SDK routes use the installed-runtime floors stated below | Name the Windows minimum and both architectures under System requirements. Do not advertise Arm64 verification beyond that device |
| WSLc client 3.0.3 or later | The floor is 3.0.3; PodWin tested 3.0.3, 3.0.4, 3.0.5 and 3.1.0 and accepts newer versions without blocking; PodWin refuses missing, malformed or older-than-3.0.3 client and runtime versions | Name WSL 3.0.5 under System requirements, because it is the first version that enables every general feature on every reviewed Windows build. Add that 3.0.3 and 3.0.4 work with limits. Leave out the newest tested version, so that it does not read as a ceiling |
| Discover and connect to existing sessions | Available on Windows 11 build 26100 or later | Optional. If described, say that PodWin connects only after confirmation |
| Dedicated PodWin-owned session | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc 3.0.5 | Describe what people do in it, not how it is managed |
| Retained owned-session and Agent Sandboxes disks and ownership records | Kept outside the package | Say that session and sandbox disks stay after uninstall or Reset, and that the User Guide and website explain how to remove them |
| Pull OCI images | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc 3.0.5 | Say that images are public and that PodWin asks first |
| Network reads | Available in Store 1.0 only with a running owned session on Windows 11 build 26100 or later | Say that unused networks can be removed |
| Container logs and Follow | Available on Windows 11 build 26100 or later; newer WSLc versions are not blocked, and a client newer than 3.1.0 or an unreviewed Windows build shows the informational notice after successful discovery | Describe following, searching and saving logs |
| Container health | Rows and Details show healthy, unhealthy or starting for a running container that has a health check. PodWin reads it from the list or the inspect data when it refreshes or opens Details, and never by itself | Say that PodWin shows the result. Do not claim monitoring, alerts, restarts or that PodWin runs the check |
| Container file copy | Copies one file or folder out of or into a container in the PodWin session after a review. A copy out saves into a folder that the person chooses, after PodWin checks everything that the container sent. A copy into a container replaces files with the same names, deletes a folder there that has the name of a file that is sent, and keeps the other files of a folder with the same name as a folder that is sent, whose owner becomes root. A container that is not running needs WSLc 3.0.4 or later. Available with a running PodWin session on Windows 11 build 26100 or later | Say that the person reviews each copy first, and that a copy into a container can replace or delete what is there. Do not claim folder sync, several paths at once, links, permissions, backups or that PodWin can undo a copy |
| Volume inventory and Delete | Reads and Delete use WSLc 3.0.3 or later with Windows 11 24H2 (build 26100) or later | Say that unused volumes can be removed. Keep the unavailable operations in the user guide |
| Load archive and the sandbox trial | On for x64 and Arm64 PCs with Windows 11 build 26100 or later. Load archive needs WSLc 3.1.0 or later. When they shipped, only tests on x64 were recorded | Say what they do. Do not claim a test on Arm64 or on builds 26100 and 26200 |
| MCP server and Agent Sandboxes | Available in Store 1.0 on Windows 11 build 26100 or later; builds 26100 and 26200 require installed WSLc runtime 3.0.5 or later | Say that networking is off, that each sandbox and command needs approval, that agent access is off by default and per launch, and that isolation is not independently verified |
| Compose files | No top-level destination; not loaded or run | State the limitation in About and keep Compose out of paste-ready feature copy |
| Page shortcuts | Ctrl+1 through Ctrl+6 and Ctrl+, are assigned; Ctrl+7 and Ctrl+8 are unassigned | Name Ctrl+K only. The shortcut map has the rest |
| Keyboard and screen-reader support | Accurate | Describe support, not certification |
| Light, Dark and Windows setting | Accurate | Say light, dark and high contrast |
| Fluent 2 and Mica | Accurate | Say Fluent design |
| Zero telemetry | Accurate | Say that there is no telemetry and that diagnostic logs stay on the PC without container output |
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

## Previous release notes (2.0.1)

```text
PodWin 2.0.1 went to the Microsoft Store with these notes:

PodWin 2.0 makes it easier to find, run and manage containers.

• Start from a list of safe starter images, or search a registry. PodWin contacts a registry only after you allow it.
• Pull and run a service such as NGINX or PostgreSQL in one flow. You review each step.
• Run with more ports, environment values, folders, volumes and a restart policy, and save the settings as a preset.
• Set up your first session with one confirmation. Switch between sessions without disconnecting first.
• Create networks and volumes, and connect containers to a network.
• Load a saved image from an archive file, and try an image in a sandbox with networking off, on x64 and Arm64 PCs.
• See a container's health, copy files in and out, watch live CPU and memory use, and filter logs.
• See how much disk space sessions and sandboxes use, and remove several retained sandboxes at once.
• Connect GitHub Copilot, Visual Studio Code or Claude Desktop with a ready-made configuration.
• Lists and dialogs stay readable at 200% text size.
```

## Sources

- Microsoft Store Policies: https://learn.microsoft.com/windows/apps/publish/store-policies
- MSIX Store listing fields: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/add-and-edit-store-listing-info
- Additional information: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/add-additional-information
- Screenshots and images: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/screenshots-and-images
- Age ratings: https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/age-ratings
- WSL container overview: https://learn.microsoft.com/windows/wsl/wsl-container
