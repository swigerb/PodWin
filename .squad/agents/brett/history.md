# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration is planned.
- **Created:** 2026-11-03
- **Role:** Velopack, MSIX, signing, release pipelines, Partner Center, Store policy/certification.

## Learnings

- Foundation preview is DIRECT ONLY; independent Store MSIX is planned and must exclude Velopack with Store-managed updates.
- Direct is self-contained with matching vpk, Velopack before UI, EnableMsixTooling and PodWin.pri retained.
- No public release, configured update feed, Store listing, or certification guarantee is implied; signing remains a gate.
- Agents never merge, tag, publish, or submit to Store. No source license selected; no Docker Engine/API, Kubernetes, or full Compose compatibility.
- Store artifact retention is measured from workflow run evidence before modeling savings: run 42082539619 showed 192 MB was already one copy (#494).
- In `build.yml`'s build job, the RID-specific app restore must be the last project restore. A RID-less restore after it rewrites the McpServer executable reference's assets and breaks `-r win-x64 --no-restore` with NETSDK1047 (#504).
