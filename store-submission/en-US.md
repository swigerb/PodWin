# en-US

## Short description

```text
PodWin is a free Windows 11 app for Microsoft WSLc containers. Use owned sessions; browse, filter, sort and inspect containers, images and read-only inventories; review logs; and run consent-gated local MCP Agent Sandboxes with zero telemetry.
```

## Description

```text
Requirements: PodWin requires Microsoft WSLc client 3.0.3 or later and has tested with WSLc 3.0.3, 3.0.4 and 3.0.5. Newer WSLc versions are not blocked. After successful discovery, PodWin shows the informational "Newer than tested" notice and never blocks, including when the Windows build is newer than the builds PodWin reviewed. PodWin refuses missing, malformed or older-than-3.0.3 WSLc client and runtime versions, with the reason shown. PodWin runs on x64 and Arm64 PCs with Windows 11 24H2 (build 26100) or later. Install Microsoft WSL 2.9.3 or later and the WSLc client and installed runtime separately. PodWin-owned sessions, image pull and Agent Sandboxes are SDK-owner routes that require Windows 11 build 26100 or later, and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200. On build 26300 and later, installed runtime 3.0.3 or later is required. The exact SDK package remains pinned to 3.0.3. Ordinary container actions use the SDK-owner route and keep every SDK gate, plus the WSLc client 3.0.3 or later floor. Agent Sandbox streaming also requires installed WSLc runtime 3.0.5 or later on every build. CLI-route reads and image, network and volume removal require Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later.

PodWin is a free, native Windows 11 desktop app with Fluent 2 design for Microsoft WSLc containers.

STARTUP AND OWNED SESSIONS
At startup, PodWin checks the WSLc prerequisite and provides setup guidance if WSLc is missing. It discovers existing WSLc sessions and connects only after confirmation.

With consent, PodWin can create, reconnect to, check state for, and terminate a dedicated PodWin-owned WSLc session.

CONTAINERS AND IMAGES
Browse, filter, and sort containers, inspect container details, and view bounded logs with Follow, including WSLc 3.0.5. Open published loopback ports in the default browser.

Browse the local image inventory and image details. Pull an image into the PodWin-owned session only after explicit consent.

From the Images page, start a container from a local image. Run opens a form, then asks you to review and confirm before anything starts.

NETWORKS AND VOLUMES
List and inspect networks read-only in a running PodWin-owned session. Browse volume inventory and details, and delete unused volumes, with values redacted by default. Volume Delete uses the CLI route and requires Windows 11 24H2 (build 26100) or later, and WSLc client 3.0.3 or later. PodWin cannot create volumes, remove in-use volumes, force-remove volumes, prune volumes, or reclaim VHDX or disk space.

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
Browse local OCI image inventories and details, pull with consent, or start a local image with review and confirmation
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
PodWin 1.5.0 supports native Arm64 PCs and shows a notice, without blocking, when Windows is newer than the builds PodWin reviewed. When the WSLc session VM is unavailable, PodWin shows a fixed hint that does not guess the cause before retry. Session event rows have shorter localized names for screen readers. The Images pull outcome card can be dismissed and clears after an inventory refresh. Consent, allowlist and trial text is translated in German, Spanish, French and Japanese. These translations are machine-verified by offline back-translation and agent-reviewed, not native-speaker reviewed. PodWin also refuses an unqualified owned-session create and the trial reports honest refusal reasons. Reconnect, Create and Remove empty root appear only when they apply to the retained session state. After deleting a container, the footer shows refreshed container and image counts, and the lifecycle menu summarizes disabled reasons only when every action is unavailable. Image removal and prune consent show each image container usage as a sentence, such as Not in use (0 containers), instead of a bare count. A failed agent sandbox creation is announced on the Agent Sandboxes page with a fixed message. Run can start a container from a local image. Run shows a form and asks you to review and confirm before starting.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 no longer blocks newer WSLc versions or newer Windows builds. It requires WSLc client 3.0.3 or later and was tested with WSLc 3.0.3 through 3.0.5. After successful discovery, PodWin shows an informational notice if the client is newer than 3.0.5 or the Windows build is newer than the builds PodWin reviewed. PodWin from the Microsoft Store requires Windows 11 build 26100 or later and runs on x64 and Arm64 PCs. The SDK's three-build restriction does not apply to WSLc command-line features such as container, image and volume lists, logs, and image and volume removal. Container start, stop, restart and delete still require WSLc client 3.0.3 or later. These actions, PodWin-owned sessions, image pulls and Agent Sandboxes also require all of the following: Windows 11 build 26100 or later; PodWin's built-in WSLc SDK at exactly version 3.0.3; and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200, or 3.0.3 or later on later builds. All other conditions, including consent and ownership requirements, still apply.
```
