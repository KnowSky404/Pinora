# macOS numbered steps

MP-04. Select the Numbered step tool, then explicitly click the image to add
one visible decimal marker. Each document starts at 1 and has one series.
Match Windows numbering within a series: highest current step plus one. Undo
removes the last edit and can make its highest number available again; redo
restores the existing mark and number. A new edit drops redo. No renumbering,
custom start, prefixes, series controls, or captions. Values are 1–999 and
existing per-document mark limits remain. Out-of-image/inactive clicks and
invalid values do not change the document.

| | DP1: explicit single click and thumbnail-independent pixel mapping | DP2: immutable unique step value and style | DP3: shared renderer/history |
|---|---|---|---|
| FR1: add one anchored step with the selected tool | X | 0 | 0 |
| FR2: stable numbering and bounds | X | X | 0 |
| FR3: visible marker, same preview/Apply and undo/redo | 0 | X | X |

Draw a selected-color circle with a local-font centered decimal, like the
Windows marker. Choose the higher-contrast black/white digit on the opaque
palette rather than using white indiscriminately. Current stroke width
determines label size, not an edit to existing marks. Existing clipping and
explicit output gates are unchanged; no filesystem/clipboard/network access
is added by placement.

Portable checks: one-click placement, bounds, uniqueness/range, style snapshot,
undo/redo and high-contrast palette rule. Native SDK, input/VoiceOver, symbol
layout at minimum window width and preview/flattened pixel equivalence are
separate acceptance cases.
