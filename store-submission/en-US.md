# en-US

## Short description

```text
Run and manage Linux containers on Windows 11 without typing commands. Pull images, follow logs, and open web apps in your browser, or give a local AI coding agent a sandbox you control. Free, native, and no telemetry. Requires WSL.
```

## Description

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

## Feature bullets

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

## What's new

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
