## Summary

## Changes

## Tests

## Screenshots

For UI changes, include light/dark screenshots or explain why unavailable.

## Accessibility checklist

Synthetic proof (not native UIA or final accessibility acceptance):
- [ ] Numeric navigation mapping, invalid inputs, repeat selection, and back/history tests pass.
- [ ] Actual shell XAML source contracts pass: names/unique IDs, access keys, accelerators, polite status.
- [ ] Source contracts for Volumes, Compose, Environment, Settings, and About pass: localized control names, stable IDs, nonconflicting access keys, keyboard defaults, text status, and theme brushes.
- [ ] Built-in Settings code-behind wiring independently reviewed; source assertions are not UIA proof.

See the [contributor accessibility checklist](../docs/accessibility.rst) for coverage boundaries.

Deferred native verification (owner-gated; leave unchecked until actually verified; record evidence/blockers):
- [ ] Keyboard-only navigation, access keys, logical Tab/Shift+Tab order, and visible native focus.
- [ ] Narrator names, roles, selection, shortcut help, and polite status announcements.
- [ ] Light, dark, and high-contrast themes; 200% text scaling without clipping or lost controls.
- [ ] Accessibility Insights for Windows FastPass, including UIA name/ID smoke checks.

Refs #
