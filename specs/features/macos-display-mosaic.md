# MP-02: offline display-mosaic plan

This slice adds a pure coordinate planner, not a shipped multi-display capture feature. The existing single-display selection and PNG path remain unchanged. It neither reads the desktop nor acquires frames, permissions, or output destinations.

| Functional requirement | DP1: frozen display rectangles | DP2: half-open raster sampling | DP3: revision and size validation |
| --- | --- | --- | --- |
| FR1. Locate selected points across normalized desktop origins | X | 0 | 0 |
| FR2. Map output pixels to at most one source tile | X | X | 0 |
| FR3. Reject ambiguous, stale, or oversized input | X | X | X |

The caller supplies a top-left desktop coordinate system, unique display identities, actual frame pixel dimensions, and a layout revision. One shared grid uses the largest participating density. Samples come from the center of each cell’s intersection with the selection, including partial last rows and columns. Clip only beyond the desktop bounding rectangle; retain gaps at a selection edge within that rectangle. A selection intersecting only gaps does not create a plan. Touching edges are half-open; real gaps have no source sample. The future renderer must paint these gaps black to match Windows, reject an invalid or stale sample rather than treating it as a gap, and validate the revision again before making any output visible. Overlapping displays require explicit adapter normalization (for example, mirrored displays); this planner rejects ambiguous input. The provisional 48-million-pixel cap bounds pixel count before dimension multiplication, not total runtime memory. Revisit frame and renderer memory budgets before wiring the adapter.

The isolated test fixture covers a 1×/2× seam with negative origins, reverse drag, missing pixels in a gap, stale layout, overlap and size rejection. Pixel color, PNG encoding, rotated displays, missing capture frames, overlay interaction, display hot-plug, and ScreenCaptureKit integration are separate acceptance checks.
