# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration and independent Store MSIX are planned.
- **Created:** 2026-11-03
- **Role:** WSLc CLI/SDK, sessions, containers, images, volumes, networks, logs, exec, stats, Compose translation.

## Learnings

- Foundation preview has explicit discovery/session selection, consented inventory and bounded logs; lifecycle mutation, Compose execution and other roadmap operations are not implemented.
- Explicit session before subcommand, ArgumentList only; lists are NDJSON, inspect a JSON array, info a document. Failure is not empty success.
- Core is fake-testable; never mutate real WSL/WSLc or Docker Desktop during tests.
- Compose requires both installed runtime and translator capabilities. No Docker Engine/API, Kubernetes, or full Compose compatibility; no source license selected.
- I produced the reassigned #497 revision `c1e17b4`, applied as `e52f10e` (#497).
- I produced the reassigned #498 revision `3d55808`, applied as `6565485` (#498).
- The #498 `DialogGeometry` resize target is 1280×1000 effective pixels, scaled by rasterization and clamped to the work area; the cycle restores exact bounds (#498).
- WSLc 3.0.5 added `RestartPolicy`, `CapAdd` and `CapDrop` to `InspectHostConfig`, and `IPv6Address` to the endpoint IPAM config. Inspect fixtures must match each admitted version's schema (#505, #507).
- The 3.0.5 runtime accepts SDK 3.0.3, because its client minimum is 2.9.5 (#509).
