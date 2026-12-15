# en-US

## Short description

```text
PodWin is a free Windows 11 app for Microsoft WSLc containers. Use owned sessions; browse, filter, sort and inspect containers, images and read-only inventories; review logs; and run consent-gated local MCP Agent Sandboxes with zero telemetry.
```

## Description

```text
Requirements: PodWin requires Microsoft WSLc client 3.0.3 or later and has tested with WSLc 3.0.3, 3.0.4 and 3.0.5. Newer WSLc versions work. After successful discovery, PodWin shows the informational "WSLc is newer than tested" notice and never blocks. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin runs on x64 and Arm64 PCs with Windows 11 24H2 (build 26100) or later, but every WSLc operation remains unavailable on Arm64. The Direct and Store channel gates apply. Install Microsoft WSL 2.9.3 or later and the WSLc client and installed runtime separately. PodWin-owned sessions, image pull and Agent Sandboxes are SDK-owner routes that require x64, Windows 11 builds 26100, 26200 or 26300, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming also requires installed WSLc runtime 3.0.5 or later on every build. CLI-route reads and image, network and volume removal require x64, Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later.

PodWin is a free, native Windows 11 desktop app with Fluent 2 design for Microsoft WSLc containers.

STARTUP AND OWNED SESSIONS
At startup, PodWin checks the WSLc prerequisite and provides setup guidance if WSLc is missing. It discovers existing WSLc sessions and connects only after confirmation.

With consent, PodWin can create, reconnect to, check state for, and terminate a dedicated PodWin-owned WSLc session.

CONTAINERS AND IMAGES
Browse, filter, and sort containers, inspect container details, and view bounded logs with Follow, including WSLc 3.0.5. Open published loopback ports in the default browser.

Browse the local image inventory and image details. Pull an image into the PodWin-owned session only after explicit consent.

NETWORKS AND VOLUMES
List and inspect networks read-only in a running PodWin-owned session. Browse volume inventory and details, and delete unused volumes, with values redacted by default. Volume Delete uses the CLI route and requires x64, Windows 11 24H2 (build 26100) or later, Direct or Store, and WSLc client 3.0.3 or later; it stays unavailable on Arm64. PodWin cannot create volumes, remove in-use volumes, force-remove volumes, prune volumes, or reclaim VHDX or disk space.

AGENT SANDBOXES
A built-in local MCP server exposes four tools for local AI coding agents. Agent Sandboxes use private WSLc session containers with networking disabled. The MCP listener is off by default. Select Enable MCP for this launch; PodWin then asks "Enable agent MCP for this launch?" and requires "Enable for this launch"; enablement applies only to that launch. Each create, execute, and destroy request requires fresh confirmation. PodWin never treats an agent request as user consent and performs no background polling. A sidecar running under a different Windows account or elevation is refused with "PodWin refused this MCP sidecar." Kill Switch stops one exact sandbox with one click and no confirmation dialog. Isolation has not been independently qualified; no secure isolation or reclaimed bytes are claimed.

INTERFACE AND PRIVACY
Ctrl+K opens the Command Palette from anywhere in the main window. Use Ctrl+1 through Ctrl+6 for page navigation and Ctrl+, for Settings; Ctrl+7 and Ctrl+8 are unassigned. Keyboard navigation and screen-reader support are included. Choose Light, Dark, or Use Windows setting; the interface uses Fluent 2 and Mica. Turn Start at sign-in on or off in Settings > Updates and startup.

PodWin sends zero telemetry. Diagnostics remain local, redacted, and size-bounded. The owned-session disk and ownership record and Agent Sandboxes disks and ownership records are kept outside the package. Owned-session data survives session termination, uninstall, and Reset; sandbox data survives Destroy, uninstall, and Reset. PodWin never deletes them, and WSLc registrations can remain. The removal steps are in the app's User Guide and on the PodWin website.

ABOUT AND COMPATIBILITY
PodWin is developed by Brian Swiger and published by MightyB. This is not a Docker client: PodWin makes no Docker API, Kubernetes, or Docker compatibility claims.

Microsoft Store manages updates.
```

## Feature bullets

```text
Discover WSLc prerequisites and existing sessions; connect only after explicit confirmation
Create, reconnect to, check state and terminate a dedicated owned WSLc session with consent
Retain owned-session and sandbox disks and ownership records after termination or Destroy, uninstall and Reset
Filter, sort and inspect containers and container details
View bounded container logs with Follow, including WSLc 3.0.5
Open published loopback ports in the default browser
Browse local OCI image inventories and details, then pull with consent
List and inspect networks read-only in a running PodWin-owned session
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

## What's new

```text
PodWin 1.4.1 no longer blocks newer WSLc versions. It requires WSLc client 3.0.3 or later and was tested with WSLc 3.0.3 through 3.0.5. After successful discovery, PodWin shows an informational notice if the client is newer than 3.0.5. PodWin from the Microsoft Store requires Windows 11 build 26100 or later. WSLc features need an x64 PC and the Direct or Store channel. The SDK's three-build restriction does not apply to WSLc command-line features such as container, image and volume lists, logs, and image and volume removal. Container start, stop, restart and delete still require WSLc client 3.0.3 or later. These actions, PodWin-owned sessions, image pulls and Agent Sandboxes also require all of the following: an x64 PC; the Direct or Store channel; Windows 11 build 26100, 26200 or 26300; PodWin's built-in WSLc SDK at exactly version 3.0.3; and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200, or 3.0.3 or later on build 26300. All other conditions, including consent and ownership requirements, still apply.
```

## Previous release notes (1.4.0)

```text
PodWin 1.4.0 makes everyday tasks clearer and works better at large text sizes. You can now remove or prune images, each after a specific confirmation. The Resource usage dialog spaces memory units, shows short container IDs with the full ID in the tooltip, and adds Copy snapshot. When prerequisites are missing, PodWin shows a single Check again action without a redundant empty state, and Read resource usage stays hidden while a setup or prerequisite card is shown. The command palette adds Refresh inventory and lists containers by name with their state, image and short ID. The session picker explains when discovery failed instead of showing an empty list. Volumes keep Details and More visible at 200% text and mark Delete volume as destructive, and image and volume confirmations use clearer wording. Agent Sandboxes shows its heading and Refresh above the empty state, and the sandbox consent lists allowed hosts as readable rows. Environment cards stack at large text sizes, and container details and network labels wrap instead of clipping. Close-only dialogs keep a neutral Close button, and the update failure dialog shows an error icon. This update also includes right-to-left title bar fixes, keyboard focus improvements, and reliability fixes.
```
