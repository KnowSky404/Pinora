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

## Custom sizes

The menu bar **Manage Exact Sizes** dialog explicitly adds or deletes a local preset: only name, width, and height are stored. There are up to eight unique, normalized names, each up to 64 UTF-8 bytes, and dimensions are whole pixels from 1 to 8192. Cancel makes no change; deleting the last item clears the preference. Saving never starts capture. The single-display selection context menu applies a fitting preset only on explicit choice with the existing exact crop check. No pixels, display identity, location, capture history, or cross-display geometry are stored.

| Requirement | Validated local dimensions | Explicit menu action and existing crop conversion |
|---|---|---|
| Manage named sizes without capture or history | X | 0 |
| Change the current selection using an exact saved size | X | X |
