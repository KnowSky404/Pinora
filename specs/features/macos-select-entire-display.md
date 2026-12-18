# macOS-select-entire-display

- **FR1:** In the single-display overlay, right-click the frozen image or press Command-A while the selection canvas has focus to select the entire current display. Before or after making a selection, this is the same one-display action. Unlike the Windows A shortcut, repeating it does not expand to multiple displays.
- **FR2:** Select exactly the captured image's full physical pixel rectangle or leave the existing selection alone if the overlay no longer has matching bounds, is closed, or is actively dragging. Reuse toolbar, loupe, size label, explicit exports, and cancellation; no repeated capture, output, or permission change.
- **DP1:** Canvas-local native menu command and key handler; the issued menu carries the view bounds.
- **DP2:** Validate via the existing crop path and refresh the existing selection state, never invoking an output action.

| FR / DP | DP1 | DP2 |
| --- | --- | --- |
| FR1 | X | 0 |
| FR2 | X | X |

Geometry acceptance covers Retina and fractional view-to-raster ratios plus malformed dimensions. Platform acceptance should cover the native menu and shortcut from the canvas, toolbar/loupe placement for the full selection, Escape, blocked drag/stale actions, and no second-capture or output side effects. Synthetic geometry tests do not establish native interaction.
