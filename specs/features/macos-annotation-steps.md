# macOS numbered steps

MP-04. Select the Numbered step tool, then explicitly click the image to add
one visible marker. Each sequence in the document starts at one.
Match Windows numbering within a series: highest current step plus one. Undo
removes the last edit and can make its highest number available again; redo
restores the existing mark and number. A new edit drops redo. No renumbering,
custom start, arbitrary prefixes, or captions. Values are 1–999 and
existing per-document mark limits remain. Out-of-image/inactive clicks and
invalid values do not change the document.

| | DP1: explicit single click and thumbnail-independent pixel mapping | DP2: immutable step value, sequence, and style | DP3: shared renderer/history |
|---|---|---|---|
| FR1: add one anchored step with the selected tool | X | 0 | 0 |
| FR2: stable numbering and bounds | X | X | 0 |
| FR3: visible marker, same preview/Apply and undo/redo | 0 | X | X |

Draw a selected-color circle with a local-font centered sequence label, like the
Windows marker. Choose the higher-contrast black/white text on the opaque
palette rather than using white indiscriminately. Current stroke width
determines label size, not an edit to existing marks. Existing clipping and
explicit output gates are unchanged; no filesystem/clipboard/network access
is added by placement.

Portable checks: one-click placement, bounds, uniqueness/range, style snapshot,
undo/redo and high-contrast palette rule. Native SDK, input/VoiceOver, symbol
layout at minimum window width and preview/flattened pixel equivalence are
separate acceptance cases.

The Numbered Step tool offers four independent in-memory sequences:
1…, A1…, B1…, C1…. Switching sequence does not alter existing marks. Each
sequence starts at one and advances from the maximum currently present in that
sequence. Undo, redo, and removal affect only the relevant sequence.
