# Project Context

- **Owner:** Brian Swiger
- **Project:** PodWin, an original, free-to-use native Windows 11 desktop app for WSLc container management.
- **Stack:** C# 14, .NET 11 (SDK 11.0.100), WinUI 3, Windows App SDK 2.6.5, Fluent 2, Velopack 1.2.161, xUnit; Microsoft.WSL.Containers SDK integration is planned.
- **Created:** 2026-11-03
- **Role:** WinUI 3 engineer; XAML, controls, windowing, navigation, tray, notifications, Windows shell integration.

## Learnings

- Foundation preview, direct only; Store MSIX and Compose execution are planned.
- App owns presentation and consent, not runtime orchestration. Connection may activate a VM and requires user confirmation.
- Lambert defines design/accessibility acceptance; Ash verifies; Parker owns runtime.
- No Docker Engine/API, Kubernetes, or full Compose compatibility; no source license selected.
- A ListView row whose template root is one TextBlock exposes that text to UI Automation. A multi-element template exposes the item's `ToString()` (natively `PodWin.Core.PublishedPortLink`) unless `ContainerContentChanging` sets `AutomationProperties.Name` (#477, #480).
- Row-name formatters must omit missing nullable fields rather than leave dangling separators, and must never return an empty name for a realized row (#480).
- Text-only flyouts based on `DefaultFlyoutPresenterStyle` must set `ScrollViewer.HorizontalScrollMode` and `ScrollViewer.HorizontalScrollBarVisibility` to `Disabled`, or `TextWrapping` has no effect (#496).
- In a ListView `DataTemplate`, `x:Bind` applies after `ContainerContentChanging`, so don't combine an `x:Bind` `Text` with code-behind writes to the same `TextBlock` (#497).
- Produced the #508 revision under reassignment.
- The owned-session status the UI shows is `SessionLaunchFlowViewModel.StatusText` (`OwnedSessionStatusText`), not `SessionLifecycleViewModel` (#508).
