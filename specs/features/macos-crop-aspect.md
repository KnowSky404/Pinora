# MP-02: one-shot aspect presets

Right-click inside a finalized single-display selection for 1:1, 4:3 or 16:9.
Fit the largest inscribed exact integer raster ratio and center it, biasing an
odd leftover toward the leading edge by flooring the offset. Windows starts
at the top-left; macOS centers intentionally. Never expand, recapture,
persist, or output. Tiny and invalid selections do not change, and a stale
menu or active drag cannot replace current geometry. Verify target round-trip
through the unchanged raster conversion before replacing the editable box.
No cross-screen or Return routing changes.

Synthetic tests cover min/odd/edge/fractional mapping. Native acceptance
still needs right-click hit routing, context menu focus and Escape, unchanged
keyboard/output, and Retina PNG dimensions. No permission or history added.
