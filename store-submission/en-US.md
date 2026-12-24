# en-US

## Short description

```text
Run and manage Linux containers on Windows 11 without typing commands. Pull images, follow logs, and open web apps in your browser, or give a local AI coding agent a sandbox you control. Free, native, and no telemetry. Requires WSL.
```

## Description

```text
PodWin is a free, native Windows 11 app for running and managing Linux containers with WSLc, the container feature in Windows Subsystem for Linux (WSL). WSL comes from Microsoft and is installed separately.

Pull an image, run it, follow its logs, and open it in your browser without typing a command. PodWin shows you exactly what it will do and asks before it downloads, runs, changes, or deletes anything.

RUN AND MANAGE CONTAINERS
• Pull public images and run them with a name, arguments, and a local port
• Start, stop, restart, and delete containers
• Copy a file or folder into or out of a container after you review it
• Open a container's web page in your browser
• Try an image in a sandbox with networking off (supported x64 PCs only)
• Remove images, volumes, and networks you no longer need

FIND PROBLEMS FASTER
• Follow, search, and save container logs
• See whether a container with a health check is healthy, unhealthy, or starting
• See a snapshot of CPU and memory use
• Watch session events as they happen
• Check ports, mounts, and networks. Environment values stay hidden until you reveal them

SANDBOXES FOR AI CODING AGENTS
• Connect a local coding agent through the Model Context Protocol (MCP)
• Each sandbox is a separate Linux container with networking turned off
• You approve every sandbox and every command. An agent's request never counts as your consent
• Stop a sandbox with one click, with no extra prompt
• Agent access is off by default, and you turn it on for one launch at a time

Sandbox isolation has not been independently verified.

PRIVATE BY DEFAULT
PodWin has no account, sends no telemetry, and reads your containers only when you ask, or while you keep live usage on. It looks up images at a registry only when you ask, and only after you allow it.

Its diagnostic logs stay on your PC and never contain container output.

MADE FOR WINDOWS 11
Fluent design in light, dark, or high contrast. Keyboard shortcuts, a command palette (Ctrl+K), and screen reader support. Available in English, German, Spanish, French, and Japanese.

GOOD TO KNOW
• Your session and sandbox disks stay on your PC if you uninstall or reset PodWin. The built-in User Guide and the PodWin website explain how to remove them.
• PodWin is not a Docker client. It does not support the Docker API or Kubernetes.

SYSTEM REQUIREMENTS
• Windows 11 24H2 (build 26100) or later, on x64 or Arm64
• WSL 3.0.5 or later. To get it, run "wsl --update" in a terminal. WSL 3.0.3 and 3.0.4 work with limits.

PodWin is developed by Brian Swiger and published by MightyB.
```

## Feature bullets

```text
Pull public container images
Run an image with a name, arguments, and a local port
Start, stop, restart, and delete containers, or copy files in and out
Open a container's web page in your browser
Follow, search, and save container logs
See a snapshot of CPU and memory use
Watch session events as they happen
Check container health, ports, mounts, and networks
Environment values stay hidden until you reveal them
Remove unused images, volumes, and networks
Try an image in a sandbox with networking off (supported x64 PCs)
Give a local AI coding agent a sandbox through MCP
Approve every agent sandbox and command yourself
Stop an agent sandbox with one click
Review the exact change before you confirm it
No account and no telemetry
Native Windows 11 design in light, dark, or high contrast
Keyboard shortcuts and a command palette (Ctrl+K)
Available in English, German, Spanish, French, and Japanese
Built-in User Guide that works offline
```

## What's new

```text
PodWin 1.6.0 is available through the Microsoft Store, the supported public distribution channel. The interface is now available in English, German, Spanish, French and Japanese, follows your Windows display language and falls back to English for other languages. A failed agent sandbox creation is now announced reliably on the Agent Sandboxes page. Logs Follow waits briefly for newest output before Stop, so the last lines are less likely to be cut off. Consent dialogs stop moving focus to Cancel three seconds after first focusing it, so they never pull focus away from where you or Narrator put it. The Container Stop, Restart and Delete and Image Remove and Prune confirmations now open with keyboard focus on Cancel, the safe default. On PCs with an unrecognized processor architecture, PodWin shows an honest status instead of an invisible checklist item.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 no longer blocks newer WSLc versions or newer Windows builds. It requires WSLc client 3.0.3 or later and was tested with WSLc 3.0.3 through 3.0.5. After successful discovery, PodWin shows an informational notice if the client is newer than 3.0.5 or the Windows build is newer than the builds PodWin reviewed. PodWin from the Microsoft Store requires Windows 11 build 26100 or later and runs on x64 and Arm64 PCs. The SDK's three-build restriction does not apply to WSLc command-line features such as container, image and volume lists, logs, and image and volume removal. Container start, stop, restart and delete still require WSLc client 3.0.3 or later. These actions, PodWin-owned sessions, image pulls and Agent Sandboxes also require all of the following: Windows 11 build 26100 or later; PodWin's built-in WSLc SDK at exactly version 3.0.3; and installed WSLc runtime 3.0.5 or later on builds 26100 and 26200, or 3.0.3 or later on later builds. All other conditions, including consent and ownership requirements, still apply.
```
