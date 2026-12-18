# MP-04a: macOS annotation document

**Status:** C2/R1 isolated core slice, based on `f049e33`. One writer for this spec,
`AnnotationDocument.swift` and its test file. The parent integrates after an
independent review. MP-02 capture and MP-03 output remain separate inputs and
consumers. If parallel work is unavailable, run capture → annotation → output
adapter integration in that order.

Reference: [parity MP-04](macos-windows-parity.md) and the Windows
[AnnotationLayer](../../apps/windows/src/Pinora.App/Presentation/AnnotationLayer.cs)
and [editor controls](../../apps/windows/src/Pinora.App/Presentation/EditorWindow.xaml).

## Functional requirements and design parameters

| Functional requirement | DP1 Validated vector marks in original pixels | DP2 Ordered, bounded edit journal |
| --- | --- | --- |
| FR1 Store rectangles, lines and pencil points with a style, without touching source bytes | X | 0 |
| FR2 Preserve stacking and undo one edit at a time; reject invalid edits without side effects | X | X |

The lower triangular dependency permits testing coordinates and individual
objects before history. The design uses one in-memory value type and edit
deltas; it does not put AppKit, pixel copies, persistence or a command
framework in the core. Coordinate conversion and stroke clipping belong at
the adapter boundary.

## Acceptance

- FR1: Coordinates are continuous physical image-pixel positions, top-left
  origin, including image edges. Rectangle drags in either direction remain
  representable; both extents must be positive. Lines keep their endpoint
  order and cannot be collapsed into a point. Pencil supports a tap or a path.
  Non-finite/out-of-canvas coordinates and stroke widths outside 1–16 are
  rejected. A caller clips input to the canvas and clips painted strokes.
- FR2: Add, replace in place and remove run as single edits. Undo/redo restores
  an immutable mark's identity, style and stacking order. Only a successful
  new change discards redo. Windows' 512 marks and 512 undo entries are the
  base limits. Pencil input additionally has a provisional 4,096-point guard
  to bound retained history; real input sampling and any practical behavior
  difference need evidence before declaring parity.
- Evidence: run `swift test --package-path apps/macos --filter AnnotationDocumentTests`
  on macOS. An isolated SwiftPM harness with the same source/test bytes may
  check this pure slice on Linux before Apple SDK build and adapter integration.

No editor UI or render path is connected in this slice. Flattened pixels,
secure redaction, other tools, selection/rotation UI, whiteboard, keyboard
routing and per-tool preference persistence have separate acceptance steps.

## MP-04b: minimal flattening adapter

`AnnotationRenderer` is a separate core-to-CoreGraphics adapter; it is not
called by the app yet. It draws the existing image first and paints rectangles,
lines and pencil marks in document order. No screen or permission is used.

| Functional requirement | DP1 Matched source and bounded bitmap extent | DP2 Clipped Quartz paths in top-left coordinates |
| --- | --- | --- |
| FR3 Preserve dimensions and reject invalid or over-budget raster requests before drawing | X | 0 |
| FR4 Render only the chosen marks in order, with alpha and top-left positioning, without changing the source | X | X |

The lower triangular dependency lets Linux verify the extent check without
Apple frameworks. For the actual renderer, a single output bitmap uses up to
192 MB of pixel storage (48 million pixels × 4); this excludes the input and
framework overhead. Empty documents return the original image unchanged.
Edited output is premultiplied 8-bit sRGB; wide gamut/HDR preservation is not
an acceptance claim. Quartz provides rasterization, clipping, antialiasing and
source-over blending; no alternate renderer is maintained for Linux.

Run `swift test --package-path apps/macos --filter 'AnnotationRender'` on macOS
for dimension, clipped strokes, asymmetric source/mark orientation, stacking
and transparency fixtures. The Linux subset proves only extent validation and
document behavior. Editor and export integration, the rest of the annotation
tools and any real device verification remain separate.

## MP-04c: gesture-to-document adapter

AppKit can supply the image's displayed top-left rectangle after fitting,
zoom and pan; it must exclude the letterbox and cancel or update the session
when that rectangle changes. A gesture cannot start in the letterbox. Drag
points can leave the displayed rectangle; the adapter clamps them to image
edges in the original pixel grid. Non-finite samples or a changed viewport
cancel the draft, not the last committed annotation.

| Functional requirement | DP1 Validated viewport snapshot and original-pixel mapping | DP2 Draft gesture with one commit on completion |
| --- | --- | --- |
| FR5 Map input at the current fit, pan and zoom to physical image pixels | X | 0 |
| FR6 Preview, cancel or finish one rectangle, line or pencil mark without partial history | X | X |

The lower triangular dependency keeps geometry below the gesture state and
uses the existing document journal rather than a second undo stack. Clicks on
line/rectangle do not commit degenerate marks; a pencil click is a dot.
Consecutive duplicate pencil samples do not exhaust the point limit. On overflow the whole
gesture is rejected; the prior document remains intact. Undo or redo while
drawing first cancels the draft. The preview mark can be rendered separately
from the committed document. View event routing, drawing the preview, and
keyboard/VoiceOver behavior remain unconnected.

Run `swift test --package-path apps/macos --filter AnnotationDraftSessionTests`
for zoom/pan mapping, clamping, letterboxing, cancellation, degenerate tools,
tap/undo, overflow and invalid viewport fixtures. No live input, capture or
permissions are used.
