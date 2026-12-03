# en-US

## Short description

```text
PodWin is a free Windows 11 app for Microsoft WSLc containers. Use owned sessions; browse, filter, sort and inspect containers, images and read-only inventories; review logs; and run consent-gated local MCP Agent Sandboxes with zero telemetry.
```

## Description

```text
Requirements: PodWin runs on x64 and Arm64 PCs with Windows 11 24H2 (build 26100) or later. On Arm64 PCs, PodWin runs natively, but every WSLc operation stays unavailable until Arm64 support is verified. Install Microsoft WSL 2.9.3 or later and Microsoft WSLc client and runtime 3.0.3, 3.0.4, or 3.0.5 separately. On x64 PCs running a build later than 26300, WSLc 3.0.3 and 3.0.4 can still provide reviewed read-only discovery, inventory, details, and logs without an owned session. PodWin-owned sessions, image pull, Agent Sandboxes, network reads, and all WSLc 3.0.5 reads require Windows 11 24H2, 25H2 or 26H2 (builds 26100, 26200 or 26300), x64. On builds 26100 and 26200, owned-session, image-pull, and Agent Sandbox SDK routes require installed WSLc runtime 3.0.5; installed runtimes 3.0.3 and 3.0.4 remain qualified for those SDK routes only on build 26300. CLI reads remain independent of the installed runtime.

PodWin is a free, native Windows 11 desktop app with Fluent 2 design for Microsoft WSLc containers.

STARTUP AND OWNED SESSIONS
At startup, PodWin checks the WSLc prerequisite and provides setup guidance if WSLc is missing. It discovers existing WSLc sessions and connects only after confirmation.

With consent, PodWin can create, reconnect to, check state for, and terminate a dedicated PodWin-owned WSLc session.

CONTAINERS AND IMAGES
Browse, filter, and sort containers, inspect container details, and view bounded logs with Follow, including WSLc 3.0.5. Open published loopback ports in the default browser.

Browse the local image inventory and image details. Pull an image into the PodWin-owned session only after explicit consent.

NETWORKS AND VOLUMES
List and inspect networks read-only in a running PodWin-owned session. Browse volume inventory and details, and delete unused volumes, with values redacted by default. Delete supports WSLc 3.0.3 and 3.0.4 on x64 Windows 11 build 22621 or later, and WSLc 3.0.5 on x64 builds 26100, 26200 and 26300; it stays unavailable on Arm64. PodWin cannot create volumes, remove in-use volumes, force-remove volumes, prune volumes, or reclaim VHDX or disk space.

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
PodWin 1.3.0 makes everyday use safer and clearer. Closing PodWin while a dialog is open now closes cleanly without executing the queued action. The title bar and navigation have re-indexed keyboard shortcuts from Ctrl+1 through Ctrl+5, single-line session pills, and a command palette that restores keyboard focus. First-run setup and session consent are now unified, with a clearer Arm64 flow. Inventory pages hide toolbars when no session is connected, and filtered empty states offer Clear filters. Containers keep a last-known snapshot and clearly show when a refresh fails or the session stops. Container details add Overview and Inspect views, and log options explain when they apply. Image details show configuration including the command, entrypoint, ports, labels, and more. Environment values are masked by default, and copy actions stay out of clipboard history. Volumes have improved layout and sorting. Networks refresh more clearly and show endpoints, and network deletion asks for consent. Environment and Agent Sandboxes pages show clearer session text, provide container log access, and show stop progress. The user guide renders richer content and opens HTTPS links in your browser. The crash dialog follows dark theme. This update also includes accessibility, localization, and reliability improvements.
```
