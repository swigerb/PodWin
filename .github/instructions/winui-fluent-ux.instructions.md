---
name: winui-fluent-ux
description: Enforces Windows 11 Fluent 2 design standards, WinUI 3 layout patterns, and closed-loop visual verification for WSLc session management.
applyTo: "**/*.xaml,**/*.cs"
---

# WinUI 3 & Fluent 2 UX Standards

## 1. Visual Hierarchy & Materials
- **Window Chrome:** Always use `ExtendsContentIntoTitleBar = true` with a custom `TitleBar` control (or `AppWindow.TitleBar`) housing the app icon, title, and session status badge. Never leave the default Win32 caption bar.
- **Backdrop:** Use `MicaBackdrop` (`MicaAlt` for tabbed/navigation-heavy shells) on the main `Window`. Use `DesktopAcrylicBackdrop` strictly for transient surfaces (`Flyout`, `CommandBarFlyout`, `TeachingTip`).
- **Color & Theme Tokens:** Zero hardcoded hex colors in XAML (except terminal ANSI palettes). Bind exclusively to WinUI 3 theme resources (`LayerFillColorDefaultBrush`, `CardBackgroundFillColorDefaultBrush`, `SubtleFillColorSecondaryBrush`, `TextFillColorPrimaryBrush`, `ControlStrokeColorDefaultBrush`) so Light, Dark, and High Contrast themes switch cleanly.
- **Typography:** Follow the Windows 11 type ramp (`TitleLargeTextBlockStyle`, `SubtitleTextBlockStyle`, `BodyStrongTextBlockStyle`, `BodyTextBlockStyle`, `CaptionTextBlockStyle`). Use `PodWinMonospaceFont` (Cascadia Mono, Consolas) strictly for WSLc stdout/stderr logs, distro names, and command arguments.

## 2. Layout & Navigation (WSLc Session Controls)
- **Primary Shell:** Use `NavigationView` (`PaneDisplayMode="Left"` or `LeftCompact`) or a master-detail `SplitView` / `TabView` for active WSLc sessions.
- **Spacing & Rhythm:** Enforce a strict **4px / 8px grid** (`Spacing="8"` or `"12"` on `StackPanel`, `Padding="16"` or `"24"` on page containers, `CornerRadius="{ThemeResource ControlCornerRadius}"` / `OverlayCornerRadius`).
- **Session Cards & Lists:** Use `ItemsRepeater` or `ListView` with `CardBackgroundFillColorDefaultBrush` containers (`BorderThickness="1"`, `BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"`). Never use unstyled `Border` blocks floating on raw window backgrounds.
- **Destructive Actions:** Terminate/kill/unregister WSLc session buttons must use `Style="{StaticResource SubtleButtonStyle}"` or secondary styling until hovered, and require a `ContentDialog` with `DefaultButton="Close"` (never defaulting Enter to a destructive action).
- **Empty & Loading States:** Every session list and terminal pane must implement an intentional empty state (icon + concise headline + primary CTA button to launch a WSLc instance) and non-blocking `ProgressRing` / `InfoBar` feedback.

## 3. Accessibility & Input
- Set `AutomationProperties.Name` and `AutomationProperties.AutomationId` on every interactive control, icon-only button, and custom terminal surface.
- Ensure full keyboard navigation (`TabIndex`, `KeyboardAccelerators` for New Session `Ctrl+N`, Close Session `Ctrl+W`, Command Palette `Ctrl+K`).

## 4. Mandatory Verification Loop (Do Not Skip)
Before finishing any UI change:
1. Build and launch the app with `winapp run . --devtools headless`.
2. Run `winapp ui inspect -a <AppProcessName>` to verify every interactive element has a valid `AutomationId`, non-zero bounds, and no clipped text.
3. Run `winapp ui screenshot -a <AppProcessName> --output .tmp/ui-check.png` and visually inspect the screenshot for alignment, padding consistency, contrast, and Fluent 2 material layering.
4. Fix any visual defects before concluding.
