# macOS numbered steps

MP-04. Select the Numbered step tool, then explicitly click the image to add
one visible marker. Each sequence in the document starts at one.
Match Windows numbering within a series: highest current step plus one. Undo
removes the last edit and can make its highest number available again; redo
restores the existing mark and number. A new edit drops redo. No renumbering,
custom start or arbitrary prefixes. Values are 1–999 and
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
sets the size for new steps. Changing the picker alone leaves existing steps
intact. Existing clipping and explicit output gates are unchanged. Placement
adds no filesystem, clipboard or network access.

Portable checks: one-click placement, bounds, uniqueness/range, style snapshot,
undo/redo and high-contrast palette rule. Native SDK, input/VoiceOver, symbol
layout at minimum window width and preview/flattened pixel equivalence are
separate acceptance cases.

The Numbered Step tool offers four independent in-memory sequences:
1…, A1…, B1…, C1…. Switching sequence does not alter existing marks. Each
sequence starts at one and advances from the maximum currently present in that
sequence. Undo, redo, and removal affect only the relevant sequence.

Pick an existing numbered marker in the marks list and choose **Edit Step
Caption** to add or change a short plain-text caption. Saving empty text
clears the caption, while cancellation and invalid input make no change.
Preview and export place the caption on the right when it fits. Otherwise
they use the side with more room, preferring the right on a tie. If neither
side fits, the caption clips within that space without covering the marker.
Number, sequence, anchor, layer, and appearance stay unchanged. The edit
can be undone once. Captions are limited to 48 characters and 192 UTF-8 bytes.

**Duplicate Numbered Step** in Marks adds a frontmost copy with a fresh ID,
the original caption and style, and the next number in the original series
even when a different series is selected. Undo removes just the copy. Redo
restores the same ID, position and number.

Shift the center by 12 image pixels per axis, preferring right and down.
Reverse an axis if needed to keep the center inside the image, or leave that
axis unchanged if neither direction fits. If neither axis can move, the
selection is stale or not a step, drawing is active, the series has reached
999, or the document has 512 marks, preserve the document and redo history.

## Recolor a numbered step

Choose a palette color, select a numbered step in Marks and use **Apply Current
Color to Step**. Preview and Apply use the new RGB for the circle and caption.
The number retains automatic black or white contrast. Keep the same ID, center,
layer, series, number, caption, opacity, width and pattern. This consumes no
sequence number and takes one undo or redo. A stale ID, a different mark type,
an unchanged RGB or an active draft leaves the document and redo history intact.

## Resize a numbered step

Select a width, choose an existing numbered step in Marks, then use **Set Step
Font Size**. The action displays the resulting number and caption size in image
pixels (14 plus the selected width, from 15 to 30 px). The circle fits the new
number. Existing caption placement and clipping still apply. Keep the ID, center,
layer, series, number, caption, color, opacity and pattern. Undo and redo each
take one edit. An unchanged or invalid width, stale ID, other mark type or active
draft leaves edit history intact.
