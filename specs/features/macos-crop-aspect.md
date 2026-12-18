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

## Exact pixel size presets

An explicit selection context submenu offers Square (512 × 512), HD (1280 × 720) and Full HD (1920 × 1080) where the frozen single-display raster can fit them. Each target is centered on the existing crop, floors a half-pixel tie and moves inward at a boundary; exact size never shrinks. The standard view-to-pixel conversion must return the target exactly before the selection changes. No new capture, export, remembered location or settings. This is not a replacement for editable position or user-defined presets.
