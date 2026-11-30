# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration is planned.
- **Created:** 2026-11-03
- **Role:** Fluent 2 design/accessibility; tokens, layout, icons, themes, high contrast, keyboard, Narrator, localization.

## Learnings

- Foundation preview, direct only; Store MSIX and Compose execution are planned.
- Use native theme resources and original assets, with honest errors and explicit consent.
- I define acceptance, Dallas implements, Ash independently verifies accessibility.
- No Docker Engine/API, Kubernetes, or full Compose compatibility; no source license selected.
- I wrote the #491 follow-up acceptance specification, which left three owner decisions open: OD1, whether to bracket IPv6 hosts (default no); OD2, whether 225% text also gates item 5 (default evidence only; 200% gates); and OD3, whether to add the `-AgentSandboxes` scenario in that work (recommended). The coordinator decided OD1-OD3 later, under the owner's 2026-11-22 direction, as `decisions.md` records.
- I amended spec G2 to require both horizontal-scroll setters for text-only info flyouts (#496).
- I produced the reassigned #496 revision `1e928be`, applied as `4ac7254` (#496).
