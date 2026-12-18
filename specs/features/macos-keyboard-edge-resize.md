# macOS keyboard edge resize

MP-02, equivalent to Windows SelectionTools.Adjust for a finalized single-
display selection. Ctrl+arrow expands the named edge by one physical pixel.
Ctrl+Shift+arrow shrinks that same edge. Keep all other raster edges fixed.
At a screen boundary or the one-pixel minimum, resizing returns no change.
No drag, toolbar, other window, cross-display, global shortcut or output is
affected. Plain/Shift arrows remain movement only.

First obtain the current raster crop with the unchanged CaptureImage helper.
Adjust one integer raster edge, build an inset view-point representation,
and require an exact round trip through the same helper before replacing the
selection. The stroke may move fractionally, but unchanged raster edges stay
fixed. A non-representable mapping fails closed; the existing crop remains.

| | DP1: overlay-only modifier dispatch | DP2: one raster edge update | DP3: verified inverse mapping |
|---|---|---|---|
| FR1: explicit modifier shortcut | X | 0 | 0 |
| FR2: fixed-anchor, one-pixel adjustment and bounds | 0 | X | 0 |
| FR3: preserve exact exported pixels and other actions | 0 | X | X |

Tests exercise all four edges, one-pixel minimum, boundary and repeated
expand/shrink at a fractional display scale. Native key routing, accessibility
and selected PNG comparison remain separately unverified.
