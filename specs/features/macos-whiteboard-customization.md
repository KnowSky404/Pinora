# macOS whiteboard size and background

Extend the [offscreen whiteboard](macos-whiteboard.md) with an explicit local
setup dialog. Defaults match Windows: 800 × 600, opaque white. Each axis
accepts 1–8192 ASCII decimal pixels, with a conservative macOS area cap of
16,000,000 pixels (64,000,000 bytes for the packed source alone; rendering and
export can use more). No clamp, resizing, or persistence. This cap is tighter
than Windows. Distinguish invalid text, axis bounds, and area feedback. The
other option is transparent premultiplied RGBA8 (all zero bytes).

| | DP1: explicit dialog and validation | DP2: validated raster size/background | DP3: existing editor and explicit output |
|---|---|---|---|
| FR1: keyboard-accessible defaults/clear limits and cancel | X | 0 | 0 |
| FR2: exact bounded size and background | X | X | 0 |
| FR3: no auto output; PNG keeps alpha, JPEG uses existing white matte | 0 | X | X |

Only validated Create allocates raster bytes, on a detached bounded task.
Cancel/Esc, invalid input, or stale state before allocation does not start it.
A cancellation arriving after allocation begins discards any late result; the
single transaction also validates identity before editor and export. Neither
generation nor controls use the screen, window enumeration or permissions.
Apply still only presents explicit Copy/Save or Cancel.

Portable tests cover packed white/transparent buffers, corners, defaults, exact
area and axis boundaries, and malformed input. Native SDK build, dialog focus,
error/cancel behavior, visual transparent PNG and flattened JPEG remain
separate acceptance checks.
