# macOS ellipse and arrow annotations

MP-04 adds outlined ellipses and open-headed arrows to the existing annotation
panel. An ellipse normalizes reverse drags to the same bounds; an arrow points
from drag start to drag end. The head follows the Windows construction: axial
length is min(shaft length, 5 × stroke width); wings spread one-half that
distance symmetrically. Existing canvas clipping handles wings near edges.

| | DP1: mark geometry and validation | DP2: existing draft, renderer and edit transaction |
|---|---|---|
| FR1: valid reversible ellipse/arrow in source pixels | X | 0 |
| FR2: identical preview/apply mark, undo and cancellation behavior | X | X |

A valid mark adds one existing undo entry. A degenerate ellipse or arrow, or
canceling a draft, adds none. Rendering uses one mark path for preview and
Apply. The panel does not save or copy, mutate the original, expand the canvas,
or create another output path. Existing limits, clipboard, export and Windows
behavior are unchanged.

Portable acceptance: reverse ellipse, preview/commit equality, undo/redo,
clamped arrow endpoints, cancellation, degenerate rejection and capped arrow
geometry. Native visual/PNG acceptance additionally compares reverse ellipse
directions, arrow orientation near edges, and same preview/flattened stroke.

The macOS marks menu can rotate a line or arrow 90° clockwise around its
midpoint. This is an explicit edit of existing geometry and can be undone
once. If either new endpoint is out of bounds, nothing changes. Other mark
types and angle presets are not supported by this action.

Choose a palette color, select a vector mark in the marks list, then choose
**Apply Current Color to Shape**. The operation changes only the selected mark's
RGB channels, is undoable once, and does not change width, opacity, stroke
pattern, geometry, or stacking. Highlight, text and numbered marks are excluded.

On a focused macOS canvas, plain Return finishes an in-progress polyline once
it has at least two valid distinct vertices, just like the Finish Path button.
It never applies the editor or exports. Return with one point leaves the
draft active, key repeat never adds marks, and the text field keeps its own
Return behavior.

Choose a width and pattern, then **Apply Current Width and Pattern** in the
marks list to restyle an existing vector. The action preserves the mark's color,
opacity, geometry and layer, and is one undo operation. Highlighters, text and
numbered marks do not support this action.
