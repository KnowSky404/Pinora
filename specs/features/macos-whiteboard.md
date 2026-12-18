# MP-04: native whiteboard

New Whiteboard explicitly opens the existing annotation panel on a fixed,
opaque white 800 × 600 physical-pixel image, the Windows dialog's default.
This slice does not expose arbitrary dimensions or transparency. It allocates
one tightly packed sRGB RGBA8 source (1,920,000 bytes), independent of any
display. It does not start capture or request Screen Recording permissions.

| | DP1: fixed offscreen raster | DP2: existing single-flight editor and validity token | DP3: explicit Copy/Save only |
|---|---|---|---|
| FR1: bounded non-capture drawing canvas | X | 0 | 0 |
| FR2: one editor, cancel or stale work does not output | 0 | X | 0 |
| FR3: Apply stages edits; user separately opts into output | 0 | X | X |

The whiteboard command cancels a pending delayed screenshot and refuses while
another screenshot/editor is active. The existing annotation editor and
canvas model handle all editing. Whiteboard token and display revision gate
asynchronous completion. Editor cancel/close, app termination or invalidation
does not publish pixels. Apply opens a Cancel/Copy/Save prompt without a
default output key; Copy and Save use the existing PNG/JPEG flow (copy PNG).
No automatic persistence, quick save, pin, OCR/QR or network. Other capture
sources retain their existing action set.

Verification: portable fixture checks dimension, packed row stride, all bytes
and four corner samples. An Apple-only fixture checks CGImage metadata and
sRGB. Separately, native UI acceptance must check re-entry, pending timer
supersession, panel cancel, Apply then output cancel, and explicit Copy/Save
using an isolated test destination.
