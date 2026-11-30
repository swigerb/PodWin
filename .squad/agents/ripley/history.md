# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration is planned.
- **Created:** 2026-11-03
- **Role:** Lead and .NET architect; architecture, MVVM, DI, code review, scope, triage.

## Learnings

- Foundation preview with direct publishing today; Store MSIX and Compose execution are planned, not implemented.
- Core is UI-independent and fake-testable; App owns presentation and consent. Runtime failures must not look like empty successful inventories.
- No Docker Engine/API, Kubernetes, or full Compose compatibility; no source-code license selected.
- Six Alien specialist identifiers and four fixed built-ins; repository-local state only, one accountable owner per concern.
- A `dev` → `main` promotion carries every unpromoted `dev` commit. Disclose any carried owner commit and keep the PR a draft until the owner decides (#489).
- Independent exact-head reviews verify tree equality and diff identity before judging content; #494's rejection caught a wrong Store artifact-retention model from run evidence.
- Exact-head source reviews caught a real flyout text-clipping defect by reading WinUI source and `generic.xaml` (#496 B1).
- Reviewing gate screenshots caught raw `x:Bind` text bindings that hid published-port host text even though native name gates had passed (#497).
- Exact-head reviews reproduced the CI restore defect independently (#503, #504) and proved two run-book errors with temporary tests before blocking (#508).
