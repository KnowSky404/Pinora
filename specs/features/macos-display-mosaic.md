# MP-02: offline display-mosaic plan

This slice adds a pure coordinate planner and RGBA8 compositor, not a shipped multi-display capture feature. The existing single-display selection and PNG path remain unchanged. It neither reads the desktop nor acquires frames, permissions, or output destinations.

| Functional requirement | DP1: frozen display rectangles | DP2: half-open raster sampling | DP3: revision and size validation |
| --- | --- | --- | --- |
| FR1. Locate selected points across normalized desktop origins | X | 0 | 0 |
| FR2. Map output pixels to at most one source tile | X | X | 0 |
| FR3. Reject ambiguous, stale, or oversized input | X | X | X |

The caller supplies a top-left desktop coordinate system, unique display identities, actual frame pixel dimensions, and a layout revision. One shared grid uses the largest participating density. Samples come from the center of each cell’s intersection with the selection, including partial last rows and columns. Clip only beyond the desktop bounding rectangle; retain gaps at a selection edge within that rectangle. A selection intersecting only gaps does not create a plan. Touching edges are half-open; real gaps have no source sample. The pure renderer paints gaps opaque black to match Windows and rejects missing, stale, or malformed required frames. Its output is a local raster; the future Apple adapter must normalize incoming frames to tightly packed, top-left-first straight-alpha RGBA8 and recheck the live revision before publication. Overlapping displays require explicit adapter normalization (for example, mirrored displays); this planner rejects ambiguous input. The provisional 48-million-pixel cap separately bounds the output and combined required input frames before raster allocation; it does not bound other runtime memory. Revisit frame and renderer memory budgets before wiring the adapter.

The isolated test fixture covers a 1×/2× seam with negative origins, reverse drag, missing pixels in a gap, stale layout, overlap and size rejection. Asymmetric-color fixtures verify gap color, alpha, source orientation, and rejection of missing or invalid buffers. Apple-side pixel normalization, PNG encoding, rotated displays, live capture failures, overlay interaction, display hot-plug, and ScreenCaptureKit integration are separate acceptance checks.

## Frozen layout and acquisition boundary

| Functional requirement | DP1: frozen ID, frame and scale | DP2: display acquisition | DP3: measured-frame projection |
| --- | --- | --- | --- |
| FR1. Preserve display geometry and detect layout drift | X | 0 | 0 |
| FR2. Acquire only the requested display for a current request | X | X | 0 |
| FR3. Reject incomplete or stale inputs and plan raster samples | X | X | X |

Dependency order: observed display signature → explicit capture → measured frame dimensions → top-left raster coordinates. The existing single-display flow uses the acquisition adapter, still performs permission preflight, excludes the app’s windows and revalidates the display before presenting selection. The pure layout flips AppKit coordinates once and does not require frames from untouched displays. The actual cross-display capture session, interactive overlays and Apple frame normalization are not connected yet.

## Cross-display selection preflight

| Functional requirement | DP1: layout signature | DP2: one-shot drag state | DP3: explicit acquisition request |
| --- | --- | --- | --- |
| FR1. Reject ambiguous or changed display geometry | X | 0 | 0 |
| FR2. Invalidate cancelled or stale selections | X | X | 0 |
| FR3. Hand off only the positively intersected display IDs | X | X | X |

The gesture layer starts over a single, non-mirrored display. One cancelled or stale gesture cannot be resumed or emit a second request. Completion freezes the geometric inputs without reading any frames; a capture consumer must recheck the layout before acquiring, processing or publishing. The current macOS UI does not use this cross-display gesture state yet.

## Across-display menu integration

| Functional requirement | DP1: per-display drag overlays | DP2: bounded selected-display acquisition | DP3: explicit validated output |
| --- | --- | --- | --- |
| FR1. Extend one opt-in region across multiple displays | X | 0 | 0 |
| FR2. Collect only intersected display frames after valid drag completion | X | X | 0 |
| FR3. Offer Copy or Save only while the frozen layout remains current | X | X | X |

The distinct **Capture Across Displays…** entry retains the original **Capture Region…** and its shortcut. Cross-display drag operates over transparent overlays; closing them precedes any acquisition. Acquisition is sequential, so moving content on separate displays is not an atomic desktop snapshot. Layout changes and cancelled gestures discard the selection; no result is written automatically. Escape and right-click dismiss the gesture; becoming inactive before the output dialog discards the pending acquisition. The output dialog has Escape for Cancel, no default output button, and separate explicit Copy and Save actions. Extended displays are supported by design; mirrored or overlapping logical layouts are rejected. Review the Apple-only raster round-trip and native app build before claiming it works, then verify cross-display event delivery, Spaces, and moved/resized selections in a controlled test desktop. This slice does not implement cross-display editing handles.
