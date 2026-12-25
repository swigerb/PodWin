Shared Fluent presentation
==========================

``src\PodWin.App\Styles\DesignResources.xaml`` is merged after WinUI's
``XamlControlsResources``. Use its semantic page, header, reading, inventory,
command-layout, and card styles instead of repeating layout values. Spacing uses
8/12/16-unit tokens; shell padding is separate from card padding. Card corners
use WinUI's ``OverlayCornerRadius``. Titles, section titles, body descriptions,
and captions inherit the native typography ramp; do not fix text heights.

A table is a heading and rows that share their columns. Give the heading
``PodWinTableHeaderStyle``, the root of the row template ``PodWinTableRowStyle``
and the list ``PodWinTableItemStyle`` as its item container style. The heading
gets a strong line and each row a thin one (``PodWinTableHeaderLineBrush`` and
``PodWinTableRowLineBrush``, a system color in high contrast), and both get the
same padding and column spacing, so a column name stands exactly over its
column. Do not add padding to the item container or give the heading other
column definitions than the row. A list whose rows have a gap between their
columns, such as a name at the left and a button at the right edge, takes the
row style as well.

Keep Mica at the window backdrop (the existing ``MicaBackdrop``); do not apply
Mica or acrylic to individual cards. Leave page backgrounds transparent so the
NavigationView's native content layering remains in charge. Group related
controls with ``PodWinCardStyle``, whose fill and stroke use dynamic theme brushes.
Do not introduce custom palette colors, opacity-based status, or forced themes;
retain native control focus, disabled, and high-contrast states.

Use WinUI theme resources and dynamic theme brushes for text, fills, strokes,
and states. Do not hard-code colors or force themes. Verify Light, Dark, and
Windows high-contrast rendering, including live theme switching and native
focus, disabled, and high-contrast states.
