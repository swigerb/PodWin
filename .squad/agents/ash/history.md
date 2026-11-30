# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration is planned.
- **Created:** 2026-11-03
- **Role:** xUnit, contract fixtures, UI automation, accessibility checks, CI gates.

## Learnings

- Foundation preview, direct only; Store MSIX and Compose execution remain planned.
- Tests use fakes/harmless processes only, never real WSL/WSLc/Docker mutations. Prove framing, session scope, cancellation and failure-not-empty behavior.
- Lambert defines accessibility acceptance; I verify it independently with Dallas's presentation.
- No source license selected; no Docker Engine/API, Kubernetes, or full Compose compatibility.
- Hover-reset pointer moves must stay on the window's own monitor: resolve it with `MonitorFromWindow`/`GetMonitorInfo` and intersect pointer bounds with that monitor, not the virtual-screen box (#492, #495).
- `tools\Test-Startup.ps1` withholds exception messages. An assertion that needs failure context writes one sanitized `<Name>Failed; ...` line with `[Console]::Error.WriteLine` before it throws (#480).
- NativeSmoke `smoke-container` reports an unpublished `5432/tcp` and `80/tcp` → `127.0.0.1:8080`, and `-ContainerDetails` asserts their row names (#480).
- `SelectorBar` is UIA `ControlType.Group` and exposes its tabs as `ListItem` items (#495).
- `HyperlinkButton` lacks `ScrollItemPattern`, so re-scroll hyperlinks with `Wait-InViewport` (#495).
- Disconnected inventories are replaced by empty-state titles, so PseudoLocale checks disconnected empty-state titles (#495).
- UIA reports clipped bounds, so flyout clipping checks look for a horizontal `ScrollPattern` or the `HorizontalScrollBar` template part (#498).
- `$Host` is a constant `AllScope` automatic variable, so assigning it throws under Windows PowerShell 5.1; an AST contract now guards this (#498).
- #498's four focus-failure lines use `Format-FocusedElementFailureDetails`, which prints focused-element details only for PodWin's own UIA element and otherwise reports `Process=other` or `Process=missing`. The older reads in `Assert-RefreshRetention`'s failure path and `Assert-ConsentFocusRestored`'s `MEASURED` line still lack that guard, tracked in #502.
- Native smoke focus reads print element details only through `Format-FocusedElementFailureDetails`; the AST taint contract in `NativeSmokeRuntimeTests` catches the known direct output patterns. File and script-scope output, member and loop-variable flows, helper parameters and top-level code remain blind spots tracked in #517 (#506).
