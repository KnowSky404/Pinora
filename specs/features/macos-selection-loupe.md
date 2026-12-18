# macOS single-display magnifier

MP-02 slice. Ordinary region capture starts off. The menu offers a capture
with magnifier; L toggles it while the overlay has focus, for that capture
only. It tracks pointer/drag, hides outside and closes with the existing
overlay. It reuses the one frozen frame: no second capture, permission,
clipboard, disk or network action.

Draw up to 11 × 11 known physical pixels as nearest-neighbor cells and mark
the actual pointer pixel. Try exterior quadrants first, then a sufficiently
inset interior clear of the selection edges and handles. Avoid the size badge
and toolbar in either case. Hide when no candidate fits. The
preview cannot receive input or change the selection/export.

| | DP1: session entry/tracking | DP2: bounded sample geometry | DP3: draw-only placement |
|---|---|---|---|
| FR1: explicit session-local activation | X | 0 | 0 |
| FR2: sample the exact frozen pixel | X | X | 0 |
| FR3: no input interception or crop changes | 0 | X | X |

Synthetic tests cover fractional scale, edges, small/invalid sources, and
placement. Native follow-up must verify orientation and the marked pixel
against a known synthetic image, nearest-neighbor rendering, hover/drag/exit,
key focus, and unchanged PNG output. Cross-display magnification, zoom/grid
controls, color formats and persistent appearance settings are not included.
