# macOS translucent highlighter

MP-04. Add a keyboard-accessible segmented toolbar choice sharing the existing
bounded freehand gesture, preview and edit history. Match Windows at five
times the physical-pixel stroke width, with 40% opacity multiplied by the
mark's alpha. Use round caps/joins and a single dot on tap. Clip paint to the
selected image. The canvas and Apply use one renderer.

| | DP1: bounded gesture and immutable mark | DP2: bounded per-mark composite | DP3: shared editor/render transaction |
|---|---|---|---|
| FR1: draw and undo/redo one highlighter mark | X | 0 | 0 |
| FR2: constant opacity across self-overlap, distinct marks compound | X | X | 0 |
| FR3: same preview/flattening, never privacy redaction | 0 | X | X |

Use an opaque mark inside a [CoreGraphics transparency layer](https://developer.apple.com/documentation/coregraphics/cgcontext/begintransparencylayer(auxiliaryinfo:)),
clipped to its padded bounds intersected with the existing image clip, then
composite the whole mark once. At most the clipped image bounds are allocated
for the transient layer, one mark at a time. Underlying content remains visible;
the UI explicitly says this is not redaction. Original layer, other marks,
clipboard/export guards, Windows and permissions are unchanged.

Portable tests cover width/alpha/bounds, draft/history/cancel and point limit.
Apple-only synthetic raster fixture checks transparent alpha around 102 then
163 with overlap across two separate marks, opaque alpha remains 255 and
source unchanged. Native SDK/renderer/interactive acceptance is separate.
