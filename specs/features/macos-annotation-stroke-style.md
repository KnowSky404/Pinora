# macOS annotation color and width

MP-04. A keyboard-accessible, named palette with current-color swatch and an
integer 1–16 px width menu control the next mark in the open annotation panel.
Palette: original Pinora red and the six Windows solid RGB presets. Preserve
the existing opaque Pinora red and 4 px macOS defaults for each new panel.

| | DP1: named palette | DP2: integer width menu | DP3: immutable gesture-start style |
|---|---|---|---|
| FR1: expose color without a color-only state indicator | X | 0 | 0 |
| FR2: expose width in physical pixels | 0 | X | 0 |
| FR3: preview, export and history retain each original style | X | X | X |

Style changes are not edit-history entries and affect subsequent marks only.
No settings persistence, custom color, system color panel, eyedropper, media
access or extra output. Controls are disabled during a drag/apply. Visible text
identifies selected color and width as well as the swatch.

Portable tests cover palette RGB/default, width boundaries and independence of
next mark, preview, undo and redo. Native acceptance needs keyboard and
VoiceOver control navigation, min-width layout, swatch and visual comparison of
preview/export. Windows and other capture surfaces do not change.

## Line pattern

Solid remains the default. The editor's line-pattern picker also offers dashed and
dotted outlines for newly drawn rectangles, ellipses, lines, arrows and pencil
strokes. Each mark keeps its own pattern through preview, export and undo/redo.
Text, numbers and highlighter behavior are unchanged. Pattern lengths are expressed
in physical pixels relative to stroke width, with a 3-pixel minimum dotted gap.
Real-device layout, accessibility and raster appearance remain acceptance checks.
